using System.Net.NetworkInformation;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): the inbox as the app has it. Off until the user turns it on: then nothing is made, read or contacted. On, it opens the key
/// and the people (<see cref="FriendRequests"/>), keeps <see cref="InboxLive"/> running, puts what arrives in <see cref="SocialStore"/> (Home's
/// "Suggested by friends" row and the Friends page read it), and says so. Sleep and offline hold it (<see cref="Hold"/>); what waits to be sent stays
/// waiting then, and goes with the switch. One window of a data folder runs it: two would each write their own list of friends.
/// Events come on any thread, and none of the calls throws.
/// </summary>
public sealed class FriendInbox : IAsyncDisposable
{
	public const string Sleep = "sleep";
	public const string Offline = "offline";

	/// <summary>What it does and what its server sees, for the question that turns it on. PRIVACY.md has the long form.</summary>
	public const string WhatItDoes = "Lets friends send you suggestions and watch invites while you are offline, through a small server run for Nixie. That server sees that one key wrote to another and when, when your Nixie is connected, and your IP address. It can't see names, titles or what was sent. Messages are deleted once read, or after 30 days. Nothing about you goes to a friend until you choose it on the Friends page or send it yourself.";

	/// <summary>The same by the switch.</summary>
	public const string PrivacyLine = WhatItDoes + " Off by default.";

	public const string OtherWindowText = "Friends is running in another Nixie window.";
	public const string NotStartedText = "Friends couldn't start. Turn it off and on again.";
	public const string BadRelayText = "The server address for Friends in Nixie's settings isn't one Nixie can use.";

	private readonly ILocalSettingsService _settings;
	private readonly SocialStore _social;
	private readonly IInboxStore _store;
	private readonly Func<IDisposable?> _claim;
	private readonly ILogger? _log;
	private readonly SemaphoreSlim _turn = new(1, 1);
	private readonly Lock _lock = new();
	private readonly HashSet<string> _holds = [];
	private int _telling; // 1.21.1: 1 while a request waits for others that come with it

	/// <summary>How long a request waits for others that come with it: ten at once are one line, not ten.</summary>
	internal TimeSpan AskGather { get; init; } = TimeSpan.FromSeconds(1);
	private bool _started;
	private bool _closed;
	private Running? _running;
	private Timer? _claimAgain;
	private InboxArrival[] _invites = []; // 1.23: one per friend, the oldest first (1.21 kept one in all: a second friend's took the first one's place unseen)
	private volatile IReadOnlyList<InboxArrival> _answers = []; // each friend's newest, by who answered first; replaced under _lock

	/// <param name="claim">Takes this data folder's one inbox; null while another window has it (<see cref="ClaimFile"/>).</param>
	public FriendInbox(ILocalSettingsService settings, SocialStore social, IInboxStore store, Func<IDisposable?> claim, ILogger? log = null)
	{
		_settings = settings;
		_social = social;
		_store = store;
		_claim = claim;
		_log = log;
	}

	private sealed record Running(FriendRequests Book, InboxPoller Poller, InboxLive Live, HttpClient Http, IDisposable Claim, InboxClient Client);

	// ---- 1.23 (friend status): what Sync/FriendPresence needs of the running inbox

	/// <summary>The relay's client while the inbox runs, for the relay's other calls (friend status); null while it is off.</summary>
	public InboxClient? Relay => _running?.Client;

	/// <summary>The relay said something else of this key's changed ("slot"); on the socket's thread.</summary>
	public event Action<string>? Nudged;

	/// <summary>
	/// Awaited before the inbox closes, while the relay can still be reached: true when the switch was turned off (what the relay holds is taken
	/// back), false when Nixie closes. Whoever sets it bounds its own time.
	/// </summary>
	public Func<bool, Task>? Leaving { get; set; }

	/// <summary>
	/// Awaited first of all before the inbox closes, while a word can still be queued and sent (one-click watch invites): true when the switch was
	/// turned off, false when Nixie closes. Whoever sets it bounds its own time.
	/// </summary>
	public Func<bool, Task>? LeavingWatch { get; set; }

	// ---- end 1.23

	/// <summary>Tests: the client and the socket for a relay; the app's follow no redirect.</summary>
	internal Func<HttpClient> NewHttp { get; init; } = InboxClient.NewHttp;

	internal Func<Uri, InboxIdentity, IInboxSocket>? NewSocket { get; init; }

	internal Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;

	/// <summary>1.21.1: how often a window without the inbox looks whether the window, or the program, that has it is done.</summary>
	internal TimeSpan ClaimAgainEvery { get; init; } = TimeSpan.FromSeconds(15);

	/// <summary>The inbox of this app, for the menus; null in a test host.</summary>
	public static FriendInbox? App { get; set; }

	public bool Enabled => _settings.ReadSetting(SettingKeys.FriendInbox);

	/// <summary>Who is added and who asks; null while the inbox is off or couldn't be opened.</summary>
	public FriendRequests? Book => _running?.Book;

	public InboxLiveState State => _running?.Live.State ?? InboxLiveState.Stopped;

	/// <summary>Why it is on and yet not running; empty otherwise.</summary>
	public string Problem { get; private set; } = "";

	/// <summary>The switch, the connection, the people or what waits changed.</summary>
	public event Action? Changed;

	/// <summary>One line for the window's notice. True: worth saying over a film too (an invite, a request).</summary>
	public event Action<string, bool>? Said;

	/// <summary>One line for Settings and the Friends page.</summary>
	public string StatusText => !Enabled ? "Off."
		: Problem.Length > 0 ? Problem
		: IsHeld(Offline) ? "This PC is offline. Nixie connects when it is back."
		: State switch
		{
			InboxLiveState.Live => "Connected. What friends send arrives at once.",
			InboxLiveState.Polling => "Not connected yet. Nixie keeps trying, and checks for messages meanwhile.",
			_ => "Starting.",
		};

	/// <summary>The app is up: starts the inbox if it is on.</summary>
	public Task StartAsync()
	{
		_started = true;
		return ApplyAsync();
	}

	/// <summary>The switch. Off stops what runs and forgets what still waited to be sent; the key and the friends stay on this PC.</summary>
	public Task SetEnabledAsync(bool on)
	{
		if (Enabled != on)
		{
			_settings.SaveSetting(SettingKeys.FriendInbox, on);
		}

		_started = true;
		return ApplyAsync();
	}

	/// <summary>Stops the connection for a while (<see cref="Sleep"/>, <see cref="Offline"/>), or lets it go on.</summary>
	public Task Hold(string why, bool on)
	{
		lock (_lock)
		{
			if (!(on ? _holds.Add(why) : _holds.Remove(why)))
			{
				return Task.CompletedTask;
			}
		}

		return ApplyAsync();
	}

	/// <summary>Follows Windows' word on the network, from now on.</summary>
	public void FollowNetwork()
	{
		NetworkChange.NetworkAvailabilityChanged += (_, e) => _ = Hold(Offline, !e.IsAvailable);
		_ = Hold(Offline, !NetworkInterface.GetIsNetworkAvailable());
	}

	private bool IsHeld(string why)
	{
		lock (_lock)
		{
			return _holds.Contains(why);
		}
	}

	private bool MayConnect()
	{
		lock (_lock)
		{
			return _holds.Count == 0;
		}
	}

	/// <summary>Makes what runs what it should be. One at a time, and each reads the switch afresh, so the last change wins.</summary>
	private async Task ApplyAsync(bool again = false)
	{
		await _turn.WaitAsync().ConfigureAwait(false);
		var before = Problem;
		try
		{
			if (_closed || !Enabled)
			{
				await CloseRunningAsync().ConfigureAwait(false);
				Problem = "";
			}
			else if (_started)
			{
				if (_running is null)
				{
					await Task.Run(Open).ConfigureAwait(false); // the disk and DPAPI, never on the window's thread
				}

				if (_running is { } running)
				{
					if (MayConnect())
					{
						running.Live.Start();
					}
					else
					{
						await running.Live.StopAsync().ConfigureAwait(false);
					}
				}
			}
		}
		finally
		{
			_claimAgain?.Dispose();
			_claimAgain = _running is null && Problem is OtherWindowText or FriendRequests.BusyText ? new Timer(_ => _ = ApplyAsync(true), null, ClaimAgainEvery, Timeout.InfiniteTimeSpan) : null;
			_turn.Release();
		}

		if (!again || Problem.Length == 0 || Problem != before)
		{
			Changed?.Invoke(); // nothing is new while the other window, or program, still has it
		}
	}

	private void Open()
	{
		if (!Uri.TryCreate(_settings.ReadSetting(SettingKeys.FriendInboxRelay), UriKind.Absolute, out var relay) || !InboxClient.IsUsable(relay))
		{
			Problem = BadRelayText;
			return;
		}

		if (_claim() is not { } claim)
		{
			Problem = OtherWindowText;
			return;
		}

		try
		{
			Problem = Open(relay, claim) ?? "";
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[inbox] it could not start: {Error}", ex.GetType().Name);
			Problem = NotStartedText;
		}
		finally
		{
			if (_running is null)
			{
				claim.Dispose(); // so another window, or the next try, can have it
			}
		}
	}

	/// <summary>Starts it with the claim held; null, or why not.</summary>
	private string? Open(Uri relay, IDisposable claim)
	{
		string name;
		using (var me = _social.Identity(FriendsViewModel.DefaultName))
		{
			name = me.Name;
		}

		var (book, problem) = FriendRequests.Open(_store, name, AddOldFriend);
		if (book is null)
		{
			return problem;
		}

		book.Rename(name); // changed while the inbox was off
		var http = NewHttp();
		var client = new InboxClient(http, relay, book.Me, Now, _log);
		var poller = new InboxPoller(client, book.Me, book.Friends, new InboxSchedule(), Now, book.Seen(), book);
		poller.Refused += to => Said?.Invoke($"Nixie couldn't send that to {to.Name}.", true);
		var live = new InboxLive(poller, NewSocket?.Invoke(relay, book.Me) ?? new InboxSocket(relay, book.Me, Now, _log, what => Nudged?.Invoke(what)), Received, _log);
		live.StateChanged += _ => Changed?.Invoke();
		book.Changed += OnBookChanged;
		_running = new Running(book, poller, live, http, claim, client);
		SayWhoAsks(); // one the last run never got to say
		return null;
	}

	private async Task CloseRunningAsync()
	{
		if (_running is not { } running)
		{
			return;
		}

		if (LeavingWatch is { } watch)
		{
			try
			{
				await watch(!_closed).ConfigureAwait(false); // 1.23: an invite that is out is taken back while its word can still go
			}
			catch (Exception ex)
			{
				_log?.LogWarning("[inbox] watch together could not leave: {Error}", ex.GetType().Name);
			}
		}

		if (Leaving is { } leaving)
		{
			try
			{
				await leaving(!_closed).ConfigureAwait(false); // 1.23: friend status says goodbye, or takes back what the relay holds
			}
			catch (Exception ex)
			{
				_log?.LogWarning("[inbox] friend status could not leave: {Error}", ex.GetType().Name);
			}
		}

		await running.Live.StopAsync().ConfigureAwait(false);
		running.Book.Changed -= OnBookChanged;
		running.Book.Keep(running.Poller);
		_running = null;
		lock (_lock)
		{
			_invites = [];
		}

		DropAnswers();
		running.Http.Dispose();
		running.Claim.Dispose();
	}

	/// <summary>A pack or a watch code from a friend. A throw leaves it on the relay, to come again.</summary>
	private void Received(InboxArrival arrival)
	{
		if (_running is not { } running || !Enabled)
		{
			throw new InvalidOperationException("the inbox is off");
		}

		if (arrival.Pack is { } pack)
		{
			var isNew = _social.Deliver(arrival.From.Id, arrival.From.Name, pack, Now());
			running.Book.Keep(running.Poller);
			if (isNew && pack.Titles.Count > 0)
			{
				_ = SaySuggestedAsync(arrival.From.Name, pack.Titles);
			}
		}
		else if (arrival.WatchCode is { } code)
		{
			var isInvite = code.StartsWith(WatchInvite.Prefix, StringComparison.Ordinal);
			if (isInvite)
			{
				lock (_lock)
				{
					_invites = [.. _invites.Where(i => i.From.Id != arrival.From.Id), arrival]; // a friend's newer invite takes their own older one's place, nobody else's
				}
			}
			else
			{
				lock (_lock)
				{
					var from = arrival.From.Id;
					_answers = _answers.Any(a => a.From.Id == from) ? [.. _answers.Select(a => a.From.Id == from ? arrival : a)] : [.. _answers, arrival];
				}
			}

			running.Book.Keep(running.Poller);
			if (TakesWatch?.Invoke(arrival) != true) // 1.23: the invite's card, or the invite that waits for this answer, has it: no line to act on
			{
				Said?.Invoke(isInvite ? $"{arrival.From.Name} invites you to watch together. Open Watch together to join."
					: $"{arrival.From.Name} answered your invite. Open Watch together to connect.", true);
			}
		}
		else if (arrival.Lock is not null)
		{
			// 1.26: it stays on the relay until something keeps it
			(TakesLock ?? throw new InvalidOperationException("nothing keeps the locks"))(arrival);
			running.Book.Keep(running.Poller);
			return;
		}
		else if (arrival.Note is not null)
		{
			running.Book.Keep(running.Poller);
			try
			{
				Noted?.Invoke(arrival);
			}
			catch (Exception)
			{
				// the listener's fault: the note is read, and must not come again
			}

			return;
		}

		Changed?.Invoke();
	}

	/// <summary>1.23 (one-click invites): set by the app. True when a card or a waiting invite takes this watch code, so no notice asks the user to open a window for it.</summary>
	public Func<InboxArrival, bool>? TakesWatch { get; set; }

	/// <summary>1.23: a friend's word about a watch invite (<see cref="WatchNote"/>). On any thread.</summary>
	public event Action<InboxArrival>? Noted;

	/// <summary>1.23: queues a watch code for a friend. True: queued; false: it isn't one; null: the inbox isn't running.</summary>
	public bool? TrySendWatch(InboxAddress to, string code) => _running?.Live.SendWatch(to, code);

	/// <summary>1.23: queues a word about a watch invite. False when the inbox isn't running.</summary>
	public bool SendNote(InboxAddress to, WatchNote note) => _running?.Live.SendNote(to, note) == true;

	/// <summary>1.26 (Watch together lock): takes a friend's word about a lock and keeps it, or throws; then it comes again. On the inbox's thread.</summary>
	public Action<InboxArrival>? TakesLock { get; set; }

	/// <summary>1.26: queues a word about a Watch together lock. False when the inbox isn't running.</summary>
	public bool SendLock(InboxAddress to, Locks.LockWord word) => _running?.Live.SendLock(to, word) == true;

	/// <summary>1.23: something queued for this friend is not with the relay yet. What waits for another friend (a full box keeps its packs queued) says nothing about this one.</summary>
	public bool HasOutgoing(InboxAddress to) => _running?.Poller.OutgoingTo(to) > 0;

	/// <summary>
	/// 1.23: waits, not longer than <paramref name="within"/>, until what was queued for these friends is with the relay. For closing Nixie: the word that an
	/// invite is off must not be lost with the window. True when nothing is left for them (or the inbox is off).
	/// </summary>
	public async Task<bool> FlushAsync(TimeSpan within, IReadOnlyCollection<InboxAddress> to)
	{
		var until = Environment.TickCount64 + (long)within.TotalMilliseconds;
		while (_running is { } running && to.Any(friend => running.Poller.OutgoingTo(friend) > 0))
		{
			if (Environment.TickCount64 >= until)
			{
				return false;
			}

			await Task.Delay(25).ConfigureAwait(false);
		}

		return true;
	}

	/// <summary>1.23: the friends an invite can go to (added on both sides) include this one.</summary>
	public bool IsMutual(InboxAddress who) => Book?.CanSuggestTo().Any(f => f.Id == who.Id) == true;

	/// <summary>1.23: this PC's key for the relay's room; null while the inbox is off.</summary>
	public InboxIdentity? Me => Enabled ? _running?.Book.Me : null;

	/// <summary>1.23: the relay's address when it is one Nixie can use, else null.</summary>
	public Uri? RelayAddress => Uri.TryCreate(_settings.ReadSetting(SettingKeys.FriendInboxRelay), UriKind.Absolute, out var relay) && InboxClient.IsUsable(relay) ? relay : null;

	/// <summary>Whose names a profile may read; null (tests): anyone's.</summary>
	public SuggestionNames? Names { get; set; }

	// single titles whose names wait for a check; those that come together share one
	private readonly List<(string From, PackTitle Title)> _unnamed = [];
	private Task? _naming;
	private static readonly TimeSpan NameGather = TimeSpan.FromMilliseconds(300);
	private static readonly TimeSpan NameWait = TimeSpan.FromSeconds(2.7); // with the gathering, 3 s

	internal Task SaySuggestedAsync(string from, IReadOnlyList<PackTitle> titles)
	{
		if (titles.Count > 1 || Names is not { IsOpen: false } names)
		{
			Said?.Invoke($"{from} suggests {(titles.Count > 1 ? $"{titles.Count} titles" : titles[0].Name)}.", false);
			return Task.CompletedTask;
		}

		lock (_unnamed)
		{
			_unnamed.Add((from, titles[0]));
			return _naming ??= NameThemAsync(names);
		}
	}

	private async Task NameThemAsync(SuggestionNames names)
	{
		while (true)
		{
			await Task.Delay(NameGather).ConfigureAwait(false);
			List<(string From, PackTitle Title)> now;
			lock (_unnamed)
			{
				now = [.. _unnamed];
				_unnamed.Clear();
				if (now.Count == 0)
				{
					_naming = null;
					return;
				}
			}

			var check = await names.CheckAsync([.. now.Select(n => n.Title)], longest: NameWait).ConfigureAwait(false);
			foreach (var (from, title) in now)
			{
				Said?.Invoke($"{from} suggests {(check.Open ? title.Name : check.Names?.GetValueOrDefault(title) ?? "a title")}.", false);
			}
		}
	}

	private void OnBookChanged()
	{
		SayWhoAsks();
		Changed?.Invoke();
	}

	/// <summary>
	/// 1.21.1: whether the user can be told of a request now: not over a film (whoever has the link can ask), nor on the sign-in screen. The
	/// request stays unsaid, in the file too, until <see cref="SayWhoAsks"/> after that, or the next start.
	/// </summary>
	public Func<bool> CanSay { get; set; } = () => true;

	/// <summary>Says who asks and wasn't said yet, all in one line. Call it when <see cref="CanSay"/> turns true; from any thread.</summary>
	public void SayWhoAsks()
	{
		if (_running?.Book.HasUnsaid == true && CanSay() && Interlocked.Exchange(ref _telling, 1) == 0)
		{
			_ = SayWhoAsksAsync();
		}
	}

	private async Task SayWhoAsksAsync()
	{
		await Task.Delay(AskGather).ConfigureAwait(false);
		Volatile.Write(ref _telling, 0);
		if (!CanSay() || _running?.Book.TakeUnsaid() is not { Count: > 0 } names)
		{
			return;
		}

		var who = names.Count switch
		{
			1 => $"{names[0]} wants",
			2 => $"{names[0]} and {names[1]} want",
			_ => $"{names[0]} and {names.Count - 1} others want",
		};
		Said?.Invoke($"{who} to add you as a friend. Open Friends to answer.", true); // CanSay looked: nothing plays
	}

	private bool AddOldFriend(Friend friend)
	{
		using var me = _social.Identity(FriendsViewModel.DefaultName);
		return _social.AddFriend(friend.ToCode(), me.Me) && !_social.SaveFailed;
	}

	/// <summary>What to ask or say for a link. Changes nothing, and works while the inbox is off (<see cref="AcceptAsync"/> then turns it on).</summary>
	public AddQuestion Ask(string? link)
	{
		if (Book is { } book)
		{
			return book.Ask(link);
		}

		return FriendLink.TryParse(link) is { } person
			? new AddQuestion(AddKind.Ask, $"Add {person.Name}?", person.Inbox is null ? "Their link is from an older Nixie, so suggestions won't arrive on their own." : "Only add them if this link came from them.", person)
			: new AddQuestion(AddKind.NotALink, "That isn't a Nixie friend link. Ask your friend to copy it again.");
	}

	/// <summary>Whether a yes to <paramref name="question"/> has to turn the inbox on first: the question then shows <see cref="WhatItDoes"/>.</summary>
	public bool NeedsTurningOn(AddQuestion question) => question.Person?.Inbox is not null && !Enabled;

	/// <summary>Yes to a question, after turning the inbox on where it needs it. What to say: that they were added, or why not.</summary>
	public async Task<(bool Added, string Text)> AcceptAsync(AddQuestion question)
	{
		if (question.Person is not { } person)
		{
			return (false, question.Text);
		}

		if (person.Inbox is null)
		{
			return await Task.Run(() => AddOldFriend(person.Friend!)).ConfigureAwait(false) ? (true, $"Added {person.Name}.") : (false, "Nixie couldn't add them. It may be your own link, or your list is full.");
		}

		if (!Enabled || Book is null)
		{
			await SetEnabledAsync(true).ConfigureAwait(false);
		}

		if (Book is not { } book)
		{
			return (false, Problem.Length > 0 ? Problem : FriendRequests.NotSavedText);
		}

		var now = book.Ask(FriendLink.ToNixieLink(person.Inbox)); // while it was off, nobody knew this was their own link, or a friend's
		if (now.Kind != AddKind.Ask)
		{
			return (now.Kind == AddKind.Already, now.Text);
		}

		if (!await Task.Run(() => book.Accept(now)).ConfigureAwait(false)) // the disk and DPAPI
		{
			return (false, book.Friends().Count >= FriendRequests.MaxFriends ? $"You can't add more than {FriendRequests.MaxFriends} friends." : FriendRequests.NotSavedText);
		}

		return (true, book.CanSuggestTo().Any(f => f.Id == person.Inbox.Id) ? $"You and {person.Name} are friends now." : $"Added {person.Name}. Once they add you too, you can send each other suggestions.");
	}

	/// <summary>The friends a suggestion or an invite can go to now, by name.</summary>
	public IReadOnlyList<InboxAddress> Recipients() => [.. (Book?.CanSuggestTo() ?? []).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)];

	/// <summary>Sends titles to a friend; what to tell the user.</summary>
	public string Suggest(InboxAddress to, SuggestionPack pack) => SentText(_running?.Live.Send(to, pack), to);

	/// <summary>Sends a watch invite, or a direct invite's answer; what to tell the user.</summary>
	public string SendWatch(InboxAddress to, string code) => SentText(_running?.Live.SendWatch(to, code), to);

	private string SentText(bool? queued, InboxAddress to) => queued switch
	{
		true => State == InboxLiveState.Live ? $"Sending it to {to.Name}." : $"Nixie sends it to {to.Name} once it is connected. Keep Nixie open until then.",
		false => "Nixie couldn't send that. Copy it instead.",
		null => "Friends isn't running, so nothing was sent.",
	};

	/// <summary>A friend's watch invite that still works, for the Watch together screen. It is only filled in there: joining asks as for any invite.</summary>
	public InboxArrival? WaitingInvite => WaitingInvites.FirstOrDefault();

	/// <summary>1.23: every friend's invite that still works, the oldest first.</summary>
	public IReadOnlyList<InboxArrival> WaitingInvites => [.. _invites.Where(invite => invite.WatchCode is { } code && IsFriend(invite.From) && WatchInvite.TryParse(code)?.IsExpired(Now()) == false)];

	/// <summary>A friend's answer to this PC's direct invite. Another friend's waits behind it: which one is right shows only when it is tried (<see cref="WatchDone"/>, then the next).</summary>
	public InboxArrival? WaitingAnswer => _answers.FirstOrDefault(a => IsFriend(a.From));

	/// <summary>The answers so far were for an earlier invite.</summary>
	public void DropAnswers()
	{
		lock (_lock)
		{
			_answers = [];
		}
	}

	/// <summary>1.21.1: still added here. What somebody sent before they were removed counts as a stranger's.</summary>
	public bool IsFriend(InboxAddress who) => Book?.Friends().Any(f => f.Id == who.Id) == true;

	/// <summary>1.21.1: the key's file is damaged, not only in use (<see cref="MakeNewKeyAsync"/> is the way on).</summary>
	public bool NeedsNewKey => Problem == FriendRequests.UnreadableText;

	/// <summary>1.21.1: starts over with a new key and nobody added, after a file that can't be read. That file is kept beside the new one.</summary>
	public async Task MakeNewKeyAsync()
	{
		await _turn.WaitAsync().ConfigureAwait(false);
		try
		{
			// the claim: another window may just have done this
			if (!NeedsNewKey || _running is not null || _claim() is not { } claim)
			{
				return;
			}

			using (claim)
			{
				if (!await Task.Run(() => _store.Load() is not { Unreadable: true } || _store.SetAside()).ConfigureAwait(false)) // read afresh: in use, or whole again, it stays
				{
					Said?.Invoke(FriendRequests.NotSavedText, true);
					return;
				}
			}
		}
		finally
		{
			_turn.Release();
		}

		await ApplyAsync().ConfigureAwait(false);
	}

	/// <summary>The screen used, or turned down, what waited.</summary>
	public void WatchDone(string? code)
	{
		lock (_lock)
		{
			_invites = [.. _invites.Where(i => i.WatchCode != code)];
			_answers = [.. _answers.Where(a => a.WatchCode != code)];
		}
	}

	/// <summary>Closing Nixie: the connection goes, and what was read is kept.</summary>
	public async ValueTask DisposeAsync()
	{
		_closed = true;
		await ApplyAsync().ConfigureAwait(false);
	}

	/// <summary>One holder of <c>inbox.lock</c> in <paramref name="folder"/> at a time, across this PC's Nixie windows; Windows frees it if one ends in any way.</summary>
	public static Func<IDisposable?> ClaimFile(string folder) => () =>
	{
		try
		{
			Directory.CreateDirectory(folder);
			return new FileStream(Path.Combine(folder, "inbox.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	};
}
