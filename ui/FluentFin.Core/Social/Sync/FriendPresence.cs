using System.Text.Json;
using System.Threading.Channels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social.Inbox;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Sync;

/// <summary>What one friend gets to see of this PC. Nothing until the person picks, for each friend.</summary>
public enum ShareLevel
{
	Nothing = 0,

	/// <summary>Online or away, never a title.</summary>
	Online = 1,

	/// <summary>Also the title that plays here, when it has an id every server shares.</summary>
	Watching = 2,
}

/// <summary>
/// What friend status keeps on this PC: who gets what, and what the relay still holds, so it can be taken back after a restart; and the lists shared
/// with friends, with the ones left and the ones a friend asks for. No key is in it. A file from Nixie 1.23 has no lists.
/// </summary>
public sealed record StatusSaved(
	string Box,
	IReadOnlyDictionary<string, int> Shares,
	long Stamp,
	IReadOnlyList<string> Granted,
	IReadOnlyList<SentSlot> Sent,
	IReadOnlyList<SharedListSave>? Lists = null,
	IReadOnlyList<ListLeft>? Left = null,
	IReadOnlyList<ListAsk>? Asked = null)
{
	/// <summary>The shape of the file. One with a higher number is a newer Nixie's: it isn't used and nothing is written over it.</summary>
	public int Format { get; init; } = CurrentFormat;

	public const int CurrentFormat = 1;
}

/// <summary>What a friend's row says: where they are, and whether they ever shared it in this run.</summary>
public sealed record FriendPresenceNow(Presence Presence, bool Known);

/// <summary>
/// Nixie 1.23 (friend status): <see cref="FriendSync"/> as the app runs it, for presence alone. It lives beside the friend inbox and only while that
/// is on and connected: sleep, offline and close stop it (a goodbye goes out first when there is time), and it starts again where it was (design rule 5).
/// <list type="bullet">
/// <item><b>Sharing is per friend and off</b> (<see cref="ShareLevel"/>). Taking a choice back, removing a friend, turning status or the inbox off:
/// each deletes what the relay held of it (design rule 9).</item>
/// <item><b>Friends' status is read</b> as soon as the inbox is on: each mutual friend's key is let in to leave a sealed status in this PC's box.
/// The relay takes 16 such keys a box, so status works with the first <see cref="MaxFriends"/> friends: those shared with, those with a list, then by name.</item>
/// <item><b>What this PC says:</b> Online while Nixie is in front or something plays, Away once it has been behind for <see cref="AwayAfter"/>, and
/// the title that plays for a friend at <see cref="ShareLevel.Watching"/>. Never a position: it would be a write a second.</item>
/// </list>
/// Events come on any thread, and none of the calls throws.
/// </summary>
public sealed partial class FriendPresence : IAsyncDisposable
{
	/// <summary>The relay's limit of keys let into one box (tools/friend-inbox, MAX_GRANTS).</summary>
	public const int MaxFriends = 16;

	public static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(5);

	/// <summary>With the relay's push up and nothing shared there is nothing to renew: the box is only looked at this often, in case a push was lost.</summary>
	internal static readonly TimeSpan QuietWait = TimeSpan.FromMinutes(15);

	/// <summary>The longest a presence is kept by the relay (<see cref="FriendSync"/>): what a saved slot may have been renewed by since the file was written.</summary>
	private static readonly TimeSpan LongestKeep = TimeSpan.FromMinutes(15);

	private readonly FriendInbox _inbox;
	private readonly IStatusStore _store;
	private readonly ILocalSettingsService _settings;
	private readonly ILogger? _log;
	private readonly SemaphoreSlim _turn = new(1, 1);
	// one waiting wake at most; a second is dropped without an exception (a full semaphore throws, and every first-chance exception is logged)
	private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
	private readonly Lock _lock = new();

	private Dictionary<string, int>? _shares; // under _lock; read again when this window takes the inbox, and before a window without it changes a choice
	private StatusSaved? _loaded;
	private bool _unread; // under _lock: the file is there and couldn't be read (in use, or a newer Nixie's): nothing is written until it can be
	private bool _newer; // under _lock: it is a newer Nixie's, so trying again doesn't help
	private bool _lost; // under _lock: the file and its copy were both damaged in this run, and the person hasn't chosen anything since
	private long _triedAt; // under _lock: when it was last tried
	private int _tries; // how often in a row, for the wait before the next
	private int _trying; // 1: the next try is under way
	private string _kept = "";
	private long _keptStamp;
	private FriendRequests? _book;
	private volatile FriendSync? _sync;
	private CancellationTokenSource? _stop;
	private Task _loop = Task.CompletedTask;
	private volatile bool _mayContact;
	private long _slowUntil; // the clock's milliseconds until which the relay asked for no request
	private int _urgent; // 1: a wake that came from the person's own choice
	private volatile bool _leaving; // the inbox was switched off: nobody is a contact, so a step takes everything back
	private volatile bool _goodbye; // the status switch went off: the friends who saw this PC are told "offline" before that
	private FriendRequests? _left; // the inbox that is closing: not followed again while it does
	private bool _closed;
	private bool _started;

	// what this PC does now, under _lock
	private bool _inFront = true;
	private DateTimeOffset _behindSince;
	private string? _item;
	private bool _paused;
	private WatchedTitle? _title;
	private Func<Task<WatchedTitle?>>? _readTitle;
	private bool _reading;
	private bool? _mayName; // the signed-in profile may send titles (it has no age limit); null: not asked yet
	private int _profile; // goes up when the profile or its limits change: an answer asked for before that is not this profile's
	private bool _asking;
	private bool _wasOn; // IsOn as ApplyAsync last saw it: the limit is asked when status comes on
	private volatile bool _noLine; // the last step didn't get through to the relay
	private readonly Dictionary<string, int> _unsaved = []; // under _lock: by friend, a choice of less that couldn't be written down; it outlives a reread of the file

	public FriendPresence(FriendInbox inbox, IStatusStore store, ILocalSettingsService settings, ILogger? log = null)
	{
		(_inbox, _store, _settings, _log) = (inbox, store, settings, log);
		_behindSince = inbox.Now();
	}

	/// <summary>How long a burst of changes (pause, play, pause) is gathered before it is written: each write counts against the relay's hour.</summary>
	internal TimeSpan Gather { get; init; } = TimeSpan.FromSeconds(1.5);

	/// <summary>Tests: the wait between two steps, in place of the engine's own pace (30 seconds to 15 minutes).</summary>
	internal TimeSpan? Every { get; init; }

	/// <summary>Tests and the off-screen friends: <see cref="AwayAfter"/>, sooner.</summary>
	internal TimeSpan AwayIn { get; init; } = AwayAfter;

	/// <summary>Tests: <see cref="FriendSync.RefusedSooner"/>, sooner still.</summary>
	internal TimeSpan[]? RetrySooner { get; init; }

	/// <summary>The wait before the file is tried again while another program has it; twice as long each time, a minute at most.</summary>
	internal TimeSpan FileRetry { get; init; } = TimeSpan.FromSeconds(2);

	internal TimeSpan GoodbyeWithin { get; init; } = TimeSpan.FromSeconds(2);

	internal TimeSpan CleanUpWithin { get; init; } = TimeSpan.FromSeconds(5);

	/// <summary>This app's, for the player and the window; null in a test host.</summary>
	public static FriendPresence? App { get; set; }

	/// <summary>The switch (More options on the Friends page). It does nothing while the friend inbox is off.</summary>
	public bool Enabled => _settings.ReadSetting(SettingKeys.FriendStatus);

	/// <summary>Status can be seen and shared now: the inbox is on and so is this.</summary>
	public bool IsOn => Enabled && _inbox.Enabled && !_closed;

	/// <summary>A friend's status, a share or the switch changed.</summary>
	public event Action? Changed;

	/// <summary>The app is up: follows the inbox from now on.</summary>
	public void Start()
	{
		if (_started)
		{
			return;
		}

		_started = true;
		_inbox.Changed += OnInboxChanged;
		_inbox.Nudged += OnNudged;
		_inbox.Leaving = LeaveAsync;
		_ = ApplyAsync();
	}

	public async Task SetEnabledAsync(bool on)
	{
		if (Enabled != on)
		{
			_settings.SaveSetting(SettingKeys.FriendStatus, on);
			if (!on)
			{
				await _turn.WaitAsync().ConfigureAwait(false);
				try
				{
					_goodbye = true;
					await StopLoopAsync(goodbye: true).ConfigureAwait(false);
				}
				finally
				{
					_goodbye = false;
					_turn.Release();
				}
			}
		}

		await ApplyAsync().ConfigureAwait(false);
		Wake(urgent: true); // off: the running loop takes back what the relay holds, then ends
		Changed?.Invoke();
	}

	// ---- who gets what

	public ShareLevel ShareWith(string friendId)
	{
		lock (_lock)
		{
			return Level(Known().GetValueOrDefault(friendId));
		}
	}

	/// <summary>True when some friend gets something: the relay then hears from this PC every few minutes while Nixie is open.</summary>
	public bool SharesAnything
	{
		get
		{
			lock (_lock)
			{
				return Known().Values.Any(v => Level(v) != ShareLevel.Nothing);
			}
		}
	}

	/// <summary>Why nobody sees anything and no list shows, said on the Friends page; empty when the file was read, or there is none.</summary>
	public string FileProblem
	{
		get
		{
			lock (_lock)
			{
				_ = Known();
				return !_unread ? "" : _newer ? NewerFileText : BusyFileText;
			}
		}
	}

	/// <summary><see cref="FileProblem"/>; else that the choices and the lists were lost to a damaged file, until the person chooses again or Nixie closes.</summary>
	public string FileNotice
	{
		get
		{
			if (FileProblem is { Length: > 0 } problem)
			{
				return problem;
			}

			lock (_lock)
			{
				return _lost ? LostFileText : "";
			}
		}
	}

	public const string LostFileText = "Nixie couldn't read what you share with friends and your lists: the file was damaged. Both start empty, and nobody sees your status until you choose again. The damaged file is kept in Nixie's data folder.";

	public const string NewerFileText = "What you share with friends and your lists were saved by a newer Nixie, and this one can't read them. Nobody sees your status until you update Nixie.";

	public const string BusyFileText = "Nixie can't read what you share with friends and your lists right now: another program has the file. Nobody sees your status until it can.";

	/// <summary>Why <see cref="ShareAsync"/> said no.</summary>
	public const string TooManyText = "Status can be shared with 16 friends at most. Choose Nothing for someone else first.";

	/// <summary>What <see cref="ShareAsync"/> says when less than before couldn't be written down: it counts all the same, until Nixie closes at least.</summary>
	public const string NotKeptText = "Nixie couldn't save that on this PC, so the earlier choice may be back after Nixie restarts.";

	/// <summary>
	/// The person's choice for one friend. More than before is kept before it counts: null, or why not (<see cref="TooManyText"/>,
	/// <see cref="FriendRequests.NotSavedText"/>). Less than before counts at once, also when the file can't be written (<see cref="NotKeptText"/>
	/// then): it is taken back from the relay now when it can be reached, else at the next connection.
	/// </summary>
	public async Task<string?> ShareAsync(InboxAddress friend, ShareLevel level)
	{
		var problem = await Task.Run(() =>
		{
			lock (_lock)
			{
				ReadAgainUnlessHeld();
				_sync?.TryAgain(friend); // chosen again: a write their Nixie turned away is tried now
				var shares = Shares();
				var had = shares.TryGetValue(friend.Id, out var before);
				if (level != ShareLevel.Nothing && Level(before) == ShareLevel.Nothing && shares.Values.Count(v => Level(v) != ShareLevel.Nothing) >= MaxFriends)
				{
					return TooManyText;
				}

				if (level == ShareLevel.Nothing)
				{
					shares.Remove(friend.Id);
				}
				else
				{
					shares[friend.Id] = (int)level;
				}

				if (Keep(force: true))
				{
					_lost = false; // chosen again
					return null;
				}

				if (_unread)
				{
					// the file may say more than this: once it is read, this friend gets no more than was chosen now
					_unsaved[friend.Id] = (int)level;
					shares.Remove(friend.Id);
					return level == ShareLevel.Nothing ? NotKeptText : FriendRequests.NotSavedText;
				}

				if ((int)level < (int)Level(before))
				{
					// less than before counts at once, kept or not; each step tries the file again. Until one is written, the choice also
					// stands when the file is read again (the inbox turned off and on, another window): Shares() puts it back on top.
					_unsaved[friend.Id] = (int)level;
					return NotKeptText;
				}

				if (had)
				{
					shares[friend.Id] = before;
				}
				else
				{
					shares.Remove(friend.Id);
				}

				return FriendRequests.NotSavedText;
			}
		}).ConfigureAwait(false);
		if (problem is null or NotKeptText)
		{
			ReadTitleIfShared();
			await ApplyAsync().ConfigureAwait(false);
			Wake(urgent: true);
			Changed?.Invoke();
		}

		return problem;
	}

	/// <summary>A friend was removed for good: their choice goes with them, so adding them again starts at nothing.</summary>
	public void Forget(string friendId)
	{
		lock (_lock)
		{
			ReadAgainUnlessHeld();
			var had = Shares().Remove(friendId);
			_sync?.ForgetOurs(friendId);
			if (_unread)
			{
				_unsaved[friendId] = (int)ShareLevel.Nothing;
			}
			else if (had || _sync is not null)
			{
				Keep(force: true);
			}
		}

		Wake(urgent: true);
	}

	/// <summary>Where a friend is; offline and not known while status is off, or for someone who shares nothing.</summary>
	public FriendPresenceNow Of(InboxAddress friend) =>
		IsOn && _sync is { } sync ? new(sync.PresenceOf(friend), sync.HasPresenceOf(friend)) : new(new Presence(PresenceState.Offline), false);

	/// <summary>
	/// The friend's Nixie took this PC's status at the last write: only then is "they see it" true. Not yet for a friend whose Nixie hasn't let
	/// this key in (an older Nixie, friend status off there, their 16 places taken), nor while the relay has no status at all.
	/// </summary>
	public bool Reaches(InboxAddress friend) => IsOn && _sync?.Reaches(friend) == true;

	/// <summary>
	/// This PC's status isn't getting to the friend inbox's server now: the last step failed, or the inbox has no connection. What friends hold
	/// of it runs out, and that is this PC's side, not a friend who hasn't let it in: a page says which.
	/// </summary>
	public bool NoLine => IsOn && _sync is not null && (_noLine || _inbox.State == InboxLiveState.Stopped);

	// ---- what this PC does

	/// <summary>Nixie's window came to the front, or left it.</summary>
	public void Active(bool inFront)
	{
		lock (_lock)
		{
			if (_inFront == inFront)
			{
				return;
			}

			_inFront = inFront;
			if (!inFront)
			{
				_behindSince = _inbox.Now();
			}
		}

		Wake();
	}

	/// <summary>
	/// The player has <paramref name="item"/> (any text that is another for another title), playing or paused. <paramref name="readTitle"/> gives its
	/// shared ids; it is only called while some friend is at <see cref="ShareLevel.Watching"/>, once for each item.
	/// </summary>
	public void Playing(string? item, bool paused, Func<Task<WatchedTitle?>>? readTitle)
	{
		lock (_lock)
		{
			if (item == _item && paused == _paused)
			{
				return;
			}

			var watched = _item is not null && !_paused;
			if (item != _item)
			{
				(_item, _title, _reading, _readTitle) = (item, null, false, readTitle);
			}

			_paused = paused;
			if (watched && (_item is null || _paused) && !_inFront)
			{
				_behindSince = _inbox.Now(); // behind, and it no longer plays: away five minutes from now
			}
		}

		ReadTitleIfShared();
		Wake();
	}

	/// <summary>The player page was left.</summary>
	public void Stopped() => Playing(null, false, null);

	// ---- a profile with an age limit never sends a title

	/// <summary>
	/// The app: true when the signed-in profile has no age limit, so the title that plays may go to a friend at <see cref="ShareLevel.Watching"/>;
	/// false when it has one; null when that can't be told now. Not set (a test host): there are no profiles, and titles go. With a limit, such
	/// a friend is told that something plays ("Watching") and never what: the title isn't even read. While it can't be told, no title goes
	/// either, and nothing is said about a limit: it is asked again.
	/// </summary>
	public Func<CancellationToken, Task<bool?>>? MayNameTitles { get; set; }

	/// <summary>
	/// The signed-in profile is known to have an age limit, so its titles are never sent: the menu, the notice and the card say so. False while
	/// that isn't known (not asked yet, or no answer): a page then says nothing about a limit. No title goes out until it is known that there is none.
	/// </summary>
	public bool TitlesLimited
	{
		get
		{
			lock (_lock)
			{
				return MayNameTitles is not null && _mayName == false;
			}
		}
	}

	/// <summary>
	/// Another profile signed in, or this one's limits changed: the title that was read and the answer on the limit were the last one's. Neither
	/// is used again, and one still on its way is dropped when it arrives.
	/// </summary>
	public void ProfileChanged()
	{
		lock (_lock)
		{
			_profile++;
			(_mayName, _title, _reading, _asking) = (null, null, false, false);
		}

		CheckTitles();
		ReadTitleIfShared();
		Wake(urgent: true); // a title that was out is taken back with the next step
		Changed?.Invoke();
	}

	/// <summary>Asks whether this profile may send titles, for what the menu says (<see cref="TitlesLimited"/>). The Friends page calls it when it opens.</summary>
	public void CheckTitles()
	{
		int profile;
		lock (_lock)
		{
			if (MayNameTitles is null || _asking || !IsOn)
			{
				return;
			}

			(_asking, profile) = (true, _profile);
		}

		_ = AskAsync();

		async Task AskAsync()
		{
			var may = await MayNameAsync().ConfigureAwait(false);
			bool changed;
			lock (_lock)
			{
				if (_profile != profile)
				{
					return;
				}

				_asking = false;
				if (may is null && _mayName is not null)
				{
					return; // no answer now: what is known of this profile stands; each title asks again
				}

				changed = _mayName != may;
				_mayName = may;
				if (may != true)
				{
					_title = null;
				}
			}

			if (changed)
			{
				ReadTitleIfShared(); // known to have no limit now: a title that waited for that goes out
				Wake();
				Changed?.Invoke();
			}
		}
	}

	/// <summary>True: no limit. False: a limit. Null: it can't be told now, and no title goes.</summary>
	private async Task<bool?> MayNameAsync()
	{
		if (MayNameTitles is not { } ask)
		{
			return true;
		}

		try
		{
			return await ask(CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_log?.LogDebug("[status] the profile's limit couldn't be read ({Error})", ex.GetType().Name);
			return null;
		}
	}

	/// <summary>How long after an answer on the limit that told nothing it is asked again, while a title waits for it.</summary>
	internal TimeSpan TitleRetry { get; init; } = TimeSpan.FromSeconds(30);

	private long _titleAsked; // Stopwatch's, when the limit was last asked for a title

	/// <summary>
	/// A title plays for a friend who gets titles, and it isn't out because the limit couldn't be told (the server didn't answer): it is asked
	/// again, <see cref="TitleRetry"/> apart at most, and the title goes out when the answer is "no limit". Called at each step of the loop.
	/// </summary>
	private void AskAgainForTheTitle()
	{
		lock (_lock)
		{
			if (_item is null || _title is not null || _reading || _readTitle is null || _mayName is not null || MayNameTitles is null
				|| System.Diagnostics.Stopwatch.GetElapsedTime(_titleAsked) < TitleRetry)
			{
				return;
			}
		}

		ReadTitleIfShared();
	}

	/// <summary>A title plays for a friend who gets titles and is held back only because the limit couldn't be told: the loop comes round within <see cref="TitleRetry"/>.</summary>
	private bool TitleWaitsForTheLimit()
	{
		lock (_lock)
		{
			return _item is not null && _title is null && _readTitle is not null && _mayName is null && MayNameTitles is not null
				&& IsOn && Shares().Values.Any(v => Level(v) == ShareLevel.Watching);
		}
	}

	private void ReadTitleIfShared()
	{
		Func<Task<WatchedTitle?>> read;
		string item;
		int profile;
		lock (_lock)
		{
			if (_item is null || _title is not null || _reading || _readTitle is null || !IsOn || !Shares().Values.Any(v => Level(v) == ShareLevel.Watching))
			{
				return;
			}

			(_reading, read, item, profile) = (true, _readTitle, _item, _profile);
			_titleAsked = System.Diagnostics.Stopwatch.GetTimestamp();
		}

		_ = ReadAsync();

		async Task ReadAsync()
		{
			WatchedTitle? title = null;
			bool? may = null;
			try
			{
				may = await MayNameAsync().ConfigureAwait(false); // asked for each title: the limit may be newer than the last answer
				if (may == true)
				{
					title = WatchedTitle.Clean(await read().ConfigureAwait(false));
				}
			}
			catch (Exception ex)
			{
				_log?.LogDebug("[status] the title's ids couldn't be read ({Error})", ex.GetType().Name);
			}

			bool changed;
			lock (_lock)
			{
				if (_profile != profile)
				{
					return; // another profile, or other limits, since this was asked: neither the answer nor the title is this one's
				}

				if (may is null && _mayName == false)
				{
					may = false; // no answer now, and this profile is known to have a limit
				}

				changed = _mayName != may;
				_mayName = may;
				if (_item != item)
				{
					return; // another title by now: its own read is on the way
				}

				_reading = false;
				_title = title;
				if (may == true && title is null)
				{
					_readTitle = null; // no shared id: not asked again for this item
				}

				// no answer on the limit: no title for now, and the loop asks again at a later step (AskAgainForTheTitle)
			}

			if (title is not null || changed)
			{
				Wake();
			}

			if (changed)
			{
				Changed?.Invoke();
			}
		}
	}

	/// <summary>
	/// The app: how long since the last key, mouse or gamepad input on this PC, in any program; zero when that can't be told. Null (a test
	/// host): not known. Nixie in front on a PC nobody is at would otherwise say Online for as long as it is open.
	/// </summary>
	public Func<TimeSpan>? IdleFor { get; set; }

	/// <summary>While away because nobody is at the PC, this often Nixie looks whether someone is back. It asks Windows, not the relay.</summary>
	internal TimeSpan IdleCheck { get; init; } = TimeSpan.FromSeconds(20);

	private TimeSpan Idle()
	{
		try
		{
			return IdleFor?.Invoke() ?? TimeSpan.Zero;
		}
		catch (Exception)
		{
			return TimeSpan.Zero;
		}
	}

	/// <summary>
	/// What to say now; whether Nixie counts as in front (it asks and renews more often then); when it turns away by itself; and whether it is
	/// away because nobody is at the PC (any input ends that, in any program).
	/// </summary>
	private (Presence Presence, bool Front, DateTimeOffset? AwayAt, bool Unattended) Current(DateTimeOffset now)
	{
		lock (_lock)
		{
			var plays = _item is not null && !_paused; // a film runs for two hours with nobody touching anything: that is not away
			var front = _inFront || plays;
			var idle = plays ? TimeSpan.Zero : Idle();
			if (!plays && idle >= AwayIn)
			{
				return (new Presence(PresenceState.Away), false, null, true);
			}

			if (!front && now - _behindSince >= AwayIn)
			{
				return (new Presence(PresenceState.Away), false, null, false);
			}

			// with an age limit on the profile, a friend who gets titles is told that something plays, and never what
			var playing = _paused ? PresenceState.Paused : PresenceState.Playing;
			var presence = _item is null ? new Presence(PresenceState.Online)
				: _title is { } title ? new Presence(playing, title)
				: MayNameTitles is not null && _mayName == false ? new Presence(playing)
				: new Presence(PresenceState.Online);
			DateTimeOffset? behind = front ? null : _behindSince + AwayIn;
			DateTimeOffset? unattended = plays || IdleFor is null ? null : now + (AwayIn - idle);
			return (presence, front, behind is null || unattended < behind ? unattended ?? behind : behind, false);
		}
	}

	// ---- the relay

	private void OnInboxChanged() => _ = ApplyAsync();

	private void OnNudged(string what)
	{
		if (what == "slot")
		{
			Wake();
		}
	}

	private static ShareLevel Level(int saved) => saved switch
	{
		1 => ShareLevel.Online,
		2 => ShareLevel.Watching,
		_ => ShareLevel.Nothing, // a level of a newer Nixie counts as nothing here
	};

	/// <summary>Under <see cref="_lock"/>.</summary>
	private Dictionary<string, int> Shares()
	{
		if (_shares is null)
		{
			var read = _store.Read();
			(_loaded, _unread, _newer, _triedAt) = (read.Saved, read.Busy || read.Newer, read.Newer, Environment.TickCount64);
			if (read.SetAside)
			{
				_lost |= read.Saved is null;
				_log?.LogWarning("[status] the file was damaged and was moved aside; {What}", read.Saved is null ? "it starts empty" : "the rest of it, or its copy, is used");
			}

			_shares = new(_loaded?.Shares ?? new Dictionary<string, int>());
			foreach (var (id, less) in _unsaved)
			{
				// chosen in this run and never written: the file still says more than the person allows
				if (_shares.TryGetValue(id, out var file) && file > less)
				{
					if (Level(less) == ShareLevel.Nothing)
					{
						_shares.Remove(id);
					}
					else
					{
						_shares[id] = less;
					}
				}
			}
		}

		return _shares;
	}

	/// <summary>
	/// Under <see cref="_lock"/>. The file is the truth, and only the window that holds the inbox may trust its own copy of it: another window
	/// can have written a choice since this one read it. What this window last wrote counts as unknown too, so its next save is a real one.
	/// </summary>
	private void ReadAgain() => (_shares, _loaded, _kept, _keptStamp) = (null, null, "", 0);

	/// <summary>Under <see cref="_lock"/>, for a page: who gets what, the file tried again when it couldn't be read a second ago.</summary>
	private Dictionary<string, int> Known()
	{
		if (_unread && !_newer && _book is null && Environment.TickCount64 - _triedAt > 1000)
		{
			ReadAgain();
			var shares = Shares();
			if (!_unread)
			{
				_ = Task.Run(ApplyAsync); // read at last: status and the lists start now, not when the wait for the next try is over
			}

			return shares;
		}

		return Shares();
	}

	/// <summary>The file couldn't be read: friend status and the lists wait for it, and it is tried again by itself.</summary>
	private void TryTheFileAgain()
	{
		if (Interlocked.Exchange(ref _trying, 1) == 0)
		{
			_ = LaterAsync();
		}

		async Task LaterAsync()
		{
			var wait = FileRetry * Math.Pow(2, Math.Min(_tries++, 5));
			await Task.Delay(wait < LongestFileRetry ? wait : LongestFileRetry).ConfigureAwait(false);
			Volatile.Write(ref _trying, 0);
			await ApplyAsync().ConfigureAwait(false);
		}
	}

	private static readonly TimeSpan LongestFileRetry = TimeSpan.FromMinutes(1);

	/// <summary>Under <see cref="_lock"/>. A window without the inbox changes a choice on top of what the file says now, never on top of what it read earlier.</summary>
	private void ReadAgainUnlessHeld()
	{
		if (_book is null)
		{
			ReadAgain();
		}
	}

	/// <summary>Who the engine talks to: null while that isn't known (it then changes nothing on the relay), nobody when status is off (everything is taken back).</summary>
	private IReadOnlyList<SyncContact>? Contacts()
	{
		if (_book is not { } book)
		{
			return null;
		}

		if (_leaving || (!Enabled && !_goodbye))
		{
			return [];
		}

		Dictionary<string, int> shares;
		lock (_lock)
		{
			shares = new(Shares());
		}

		var lists = _sync?.OursFriends;
		return [.. book.CanSuggestTo()
			.Select(f => (Friend: f, Level: Level(shares.GetValueOrDefault(f.Id))))
			.OrderByDescending(f => f.Level != ShareLevel.Nothing).ThenByDescending(f => lists?.Contains(f.Friend.Id) == true).ThenBy(f => f.Friend.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Friend.Id, StringComparer.Ordinal)
			.Take(MaxFriends)
			.Select(f => new SyncContact(f.Friend, false, f.Level switch
			{
				ShareLevel.Online => SyncShare.Presence,
				ShareLevel.Watching => SyncShare.Presence | SyncShare.Watching,
				_ => SyncShare.None,
			}))];
	}

	/// <summary>Makes what runs what it should be, one at a time: an engine for the inbox's key, and its loop while the inbox is connected.</summary>
	private async Task ApplyAsync()
	{
		await _turn.WaitAsync().ConfigureAwait(false);
		var swapped = false;
		try
		{
			var book = _closed ? null : _inbox.Book;
			if (ReferenceEquals(book, _left))
			{
				book = null; // LeaveAsync let it go, and the inbox hasn't finished closing
			}
			else
			{
				_left = null;
			}

			if (!ReferenceEquals(book, _book))
			{
				await StopLoopAsync(goodbye: _closed).ConfigureAwait(false);
				var had = _sync is not null;
				var built = book is not null && _inbox.Relay is { } relay ? await Task.Run(() => Build(book, relay)).ConfigureAwait(false) : null;
				bool unread, newer;
				lock (_lock)
				{
					(unread, newer) = (book is not null && _unread, _newer);
				}

				// with the file unread there is no engine: one without its lists would write a file without them
				(_book, _sync) = (unread ? null : book, built);
				swapped = had || !unread || _tries == 0;
				if (!unread)
				{
					_tries = 0;
				}
				else if (!newer)
				{
					TryTheFileAgain();
				}
			}

			if (_sync is not { } sync)
			{
				return;
			}

			var wanted = _inbox.State != InboxLiveState.Stopped && (Enabled || sync.HoldsAnything);
			var running = _stop is not null && !_loop.IsCompleted;
			if (wanted && !running)
			{
				await StopLoopAsync(goodbye: false).ConfigureAwait(false); // one that ended by itself: its token goes
				_stop = new CancellationTokenSource();
				var ct = _stop.Token;
				_mayContact = true;
				_loop = Task.Run(() => LoopAsync(sync, ct));
			}
			else if (!wanted && running)
			{
				await StopLoopAsync(goodbye: Enabled).ConfigureAwait(false); // sleep or offline: said, when there is still a line to say it on
			}
			else if (running)
			{
				Wake(); // the push came up or went: the pace follows
			}
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[status] it could not follow the inbox ({Error})", ex.GetType().Name);
		}
		finally
		{
			_turn.Release();
			// status came on (its switch, or the inbox's): whether this profile may send titles is asked now, not at the first title. Until
			// the answer is in, a page says nothing about a limit.
			var on = IsOn;
			if (on && !_wasOn)
			{
				CheckTitles();
			}

			_wasOn = on;
		}

		if (swapped)
		{
			Changed?.Invoke();
		}
	}

	/// <summary>The engine for this key; null while the file couldn't be read.</summary>
	private FriendSync? Build(FriendRequests book, InboxClient relay)
	{
		StatusSaved? saved;
		HashSet<string> friends;
		lock (_lock)
		{
			ReadAgain(); // this window has the inbox from here on: what the window before it chose is in the file, not in what this one read at its start
			var shares = Shares();
			if (_unread)
			{
				return null;
			}

			saved = _loaded is { } loaded && loaded.Box == book.Me.Me.BoxHash ? loaded : null;
			friends = book.Friends().Select(f => f.Id).ToHashSet();
			// another key's choices, or those of people removed since (an Undo that was never taken): nobody gets them
			foreach (var id in shares.Keys.Where(id => saved is null || !friends.Contains(id)).ToList())
			{
				shares.Remove(id);
			}
		}

		// a slot may have been renewed after the file was written: it is taken back as if it had been
		var sent = (saved?.Sent ?? []).Select(s => s with { Until = s.Until + LongestKeep }).ToList();
		var sync = new FriendSync(new FriendSyncClient(relay, book.Me), book.Me, Contacts, () => _mayContact, _inbox.Now,
			saved is null ? null : new FriendSyncSave(saved.Stamp, WatchHistory.Empty, ListsOf(saved, friends), saved.Granted, sent, new Dictionary<string, long>(),
				[.. (saved.Left ?? []).Where(l => friends.Contains(l.Friend))],
				[.. (saved.Asked ?? []).Select(a => (From: book.Friends().FirstOrDefault(f => f.Id == a.Friend), a.Id, a.Copy)).Where(a => a.From is not null).Select(a => (a.From!, a.Id, a.Copy))]))
		{
			Sooner = RetrySooner ?? FriendSync.RefusedSooner,
		};
		sync.Changed += () => Changed?.Invoke();
		return sync;
	}

	private int _badSaid;

	private async Task LoopAsync(FriendSync sync, CancellationToken ct)
	{
		try
		{
			while (true)
			{
				ct.ThrowIfCancellationRequested();
				AskAgainForTheTitle();
				Interlocked.Exchange(ref _urgent, 0); // what the person chose until here goes out with this step
				var now = _inbox.Now();
				var (presence, front, awayAt, unattended) = Current(now);
				sync.InFront = front;
				sync.HasPush = _inbox.State == InboxLiveState.Live;
				sync.Now(presence);
				var tick = await sync.TickAsync(ct).ConfigureAwait(false);
				if (sync.BadValues != _badSaid)
				{
					_badSaid = sync.BadValues;
					_log?.LogWarning("[status] {Count} value(s) from friends could not be used and were dropped ({Kind})", sync.BadValues, sync.LastBadValue); // the kind only, never the value
				}

				lock (_lock)
				{
					Keep(force: false);
				}

				if (!Enabled && !sync.HoldsAnything)
				{
					return; // status is off and the relay holds nothing of this PC's any more
				}

				var wait = tick.NextIn;
				var shares = SharesAnything;
				if (tick.Failure == InboxFailure.None && sync.HasPush && !shares && wait < QuietWait)
				{
					wait = QuietWait;
				}

				// the relay is out, or asked for time (Retry-After): nothing brings the next request forward, not a change of focus, not a
				// status about to run out. A choice of the person's does while the relay is only out; never when it said "slow down".
				var held = tick.Failure != InboxFailure.None;
				if (_noLine != held)
				{
					_noLine = held;
					Changed?.Invoke(); // a card says whether this PC's status gets out
				}

				Volatile.Write(ref _slowUntil, tick.Failure == InboxFailure.Busy ? (now + wait).ToUnixTimeMilliseconds() : 0);
				if (!held)
				{
					// what comes by itself: away, a value at half its time, a box that may be tried again
					// with nobody shared with, nobody is told "away": that deadline is no reason for a step (a request every 5 minutes for nothing)
					foreach (var at in new[] { shares ? awayAt : null, sync.NextDue })
					{
						if (at is { } then && then - now < wait)
						{
							wait = then - now;
						}
					}
				}

				// a title waits for an answer on the limit that told nothing: the step that asks again is no further off than TitleRetry. With the
				// relay's push up the pace is 90 seconds (and 15 minutes with nothing else to renew), so "asked again every 30 seconds" was untrue
				if (!held && wait > TitleRetry && TitleWaitsForTheLimit())
				{
					wait = TitleRetry;
				}

				await RestAsync(sync, Every ?? (wait < Shortest ? Shortest : wait), held, tick.Failure == InboxFailure.Busy, unattended && shares, ct).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[status] the loop stopped ({Error})", ex.GetType().Name);
		}
	}

	private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1);

	/// <summary>
	/// Until the next step is due: <paramref name="wait"/> at most, sooner when something on this PC changed (after <see cref="Gather"/>). While
	/// <paramref name="held"/>, a wake changes nothing, except the person's own choice when the relay isn't <paramref name="busy"/>. A friend's
	/// status that runs out meanwhile is said, with no request. While <paramref name="unattended"/>, it ends when someone is back at the PC.
	/// </summary>
	private async Task RestAsync(FriendSync sync, TimeSpan wait, bool held, bool busy, bool unattended, CancellationToken ct)
	{
		var started = System.Diagnostics.Stopwatch.GetTimestamp();
		while (true)
		{
			var left = wait - System.Diagnostics.Stopwatch.GetElapsedTime(started);
			if (left <= TimeSpan.Zero)
			{
				return;
			}

			var lapse = sync.NextLapse;
			if (lapse is { } then && then - _inbox.Now() is var until && until < left)
			{
				left = until < Shortest ? Shortest : until;
			}

			if (unattended && IdleCheck < left)
			{
				left = IdleCheck;
			}

			var woken = await WokenAsync(left, ct).ConfigureAwait(false);
			if (lapse is { } gone && _inbox.Now() >= gone)
			{
				Changed?.Invoke(); // a friend's status ran out with no word from them
			}

			if (woken && (!held || (!busy && Interlocked.Exchange(ref _urgent, 0) == 1)))
			{
				await Task.Delay(Gather, ct).ConfigureAwait(false);
				Drain();
				return;
			}

			if (unattended && !held && Idle() < AwayIn)
			{
				return; // someone is back: said with the next step, now
			}
		}
	}

	/// <summary>True when woken before the time came.</summary>
	private async Task<bool> WokenAsync(TimeSpan wait, CancellationToken ct)
	{
		using var timer = new CancellationTokenSource(wait);
		using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token);
		try
		{
			await _wake.Reader.ReadAsync(either.Token).ConfigureAwait(false);
			return true;
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			return false;
		}
	}

	/// <param name="urgent">The person's own choice (less shared, a friend removed, the switch): it also ends a wait for a relay that was out.</param>
	private void Wake(bool urgent = false)
	{
		if (urgent)
		{
			Volatile.Write(ref _urgent, 1);
		}

		_wake.Writer.TryWrite(true);
	}

	/// <summary>The person changed who their friends are (a friend removed, or put back): what the relay holds follows now.</summary>
	public void FriendsChanged() => Wake(urgent: true);

	private void Drain() => _wake.Reader.TryRead(out _);

	/// <summary>Stops the loop; with <paramref name="goodbye"/>, friends are told this PC is gone instead of finding out when its time runs out. Under <see cref="_turn"/>.</summary>
	private async Task StopLoopAsync(bool goodbye)
	{
		if (_stop is not { } stop)
		{
			return;
		}

		var ran = !_loop.IsCompleted;
		await stop.CancelAsync().ConfigureAwait(false);
		await _loop.ConfigureAwait(false);
		stop.Dispose();
		_stop = null;
		if (goodbye && ran && _sync is { } sync)
		{
			await GoodbyeAsync(sync).ConfigureAwait(false);
		}

		_mayContact = false;
		lock (_lock)
		{
			Keep(force: true);
		}
	}

	/// <summary>"Offline" to the friends who see this PC; not while the relay asked for time: the value then runs out by itself.</summary>
	private Task GoodbyeAsync(FriendSync sync) =>
		_inbox.Now().ToUnixTimeMilliseconds() < Volatile.Read(ref _slowUntil) ? Task.CompletedTask : BoundedAsync(GoodbyeWithin, sync.GoOfflineAsync);

	/// <summary>One last word to the relay, for at most <paramref name="within"/>.</summary>
	private async Task BoundedAsync(TimeSpan within, Func<CancellationToken, Task> last)
	{
		using var bound = new CancellationTokenSource(within);
		_mayContact = true;
		try
		{
			await last(bound.Token).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException or ObjectDisposedException)
		{
			// it runs out on the relay by itself, in 15 minutes at most
		}
	}

	/// <summary>The inbox closes (<see cref="FriendInbox.Leaving"/>): switched off, everything is taken back; Nixie closing, a goodbye.</summary>
	private async Task LeaveAsync(bool switchedOff)
	{
		await _turn.WaitAsync().ConfigureAwait(false);
		try
		{
			var ran = _stop is not null && !_loop.IsCompleted;
			await StopLoopAsync(goodbye: false).ConfigureAwait(false);
			if (_sync is { } sync)
			{
				if (switchedOff && sync.HoldsAnything)
				{
					if (ran && Enabled)
					{
						await GoodbyeAsync(sync).ConfigureAwait(false); // friends stop seeing Online now, not when it runs out
					}

					_leaving = true;
					await BoundedAsync(CleanUpWithin, ct => sync.TickAsync(ct)).ConfigureAwait(false);
				}
				else if (!switchedOff && ran && Enabled)
				{
					await GoodbyeAsync(sync).ConfigureAwait(false);
				}

				_mayContact = false;
				lock (_lock)
				{
					Keep(force: true);
				}
			}

			(_left, _book, _sync) = (_book, null, null);
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[status] it could not leave ({Error})", ex.GetType().Name);
		}
		finally
		{
			_leaving = false;
			_mayContact = false;
			_turn.Release();
		}

		Changed?.Invoke();
	}

	/// <summary>
	/// Writes the file when who gets what, who is let in or which slots are out changed; with <paramref name="force"/>, when anything did. A renewed
	/// slot alone is not worth a write every two minutes. Under <see cref="_lock"/>. False when it couldn't be written, or the one there couldn't be read.
	/// </summary>
	private bool Keep(bool force)
	{
		var shares = Shares();
		if (_unread)
		{
			return false; // what is in it isn't known here, so nothing takes its place
		}

		var save = _sync?.Save();
		var box = _book?.Me.Me.BoxHash ?? _loaded?.Box ?? "";
		var now = save is null
			? new StatusSaved(box, new Dictionary<string, int>(shares), _loaded?.Stamp ?? 0, _loaded?.Granted ?? [], _loaded?.Sent ?? [], _loaded?.Lists, _loaded?.Left, _loaded?.Asked)
			: new StatusSaved(box, new Dictionary<string, int>(shares), save.Stamp, save.Granted, save.Sent, save.Lists.Count > 0 ? save.Lists : null, save.Left is { Count: > 0 } left ? left : null,
				save.Asked is { Count: > 0 } asked ? [.. asked.Select(a => new ListAsk(a.From.Id, a.Id, a.Copy))] : null);
		var shape = JsonSerializer.Serialize(new
		{
			now.Box,
			Shares = now.Shares.OrderBy(s => s.Key, StringComparer.Ordinal),
			Granted = now.Granted.Order(StringComparer.Ordinal),
			Sent = now.Sent.Select(s => s.Box + s.Tag).Order(StringComparer.Ordinal),
			now.Lists,
			now.Left,
			now.Asked,
		});
		if ((shape == _kept && (!force || now.Stamp == _keptStamp)) || (_loaded is null && now.Shares.Count == 0 && now.Granted.Count == 0 && now.Sent.Count == 0 && now.Lists is null && now.Left is null && now.Asked is null))
		{
			return true; // nothing new, or nothing at all: no file is made for someone who never used it
		}

		if (!_store.Save(now))
		{
			return false;
		}

		_unsaved.Clear();
		(_kept, _keptStamp, _loaded) = (shape, now.Stamp, now);
		return true;
	}

	/// <summary>Closing Nixie: a goodbye when there is time, and what the relay holds is written down.</summary>
	public async ValueTask DisposeAsync()
	{
		_closed = true;
		await ApplyAsync().ConfigureAwait(false);
	}
}
