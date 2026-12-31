using System.Security.Cryptography;
using System.Text.Json;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Sync;

/// <summary>What a friend gets to see. Nothing until the user picks it, for each friend.</summary>
[Flags]
public enum SyncShare
{
	None = 0,

	/// <summary>Online or away, never a title.</summary>
	Presence = 1,

	/// <summary>The titles watched lately and where they were left; with <see cref="Presence"/>, also what is playing now.</summary>
	Watching = 2,
}

/// <summary>Someone the user added: a friend, or another device of their own (which gets everything).</summary>
public sealed record SyncContact(InboxAddress Address, bool IsMine = false, SyncShare Share = SyncShare.None);

/// <summary>What was last written to one slot: a print of the value, when, and until when the relay keeps it.</summary>
public sealed record SentSlot(string Box, string Tag, string Print, DateTimeOffset At, DateTimeOffset Until);

/// <summary>What to keep between runs. The key isn't in it.</summary>
public sealed record FriendSyncSave(
	long Stamp,
	WatchHistory History,
	IReadOnlyList<SharedListSave> Lists,
	IReadOnlyList<string> Granted,
	IReadOnlyList<SentSlot> Sent,
	IReadOnlyDictionary<string, long> Seen,
	IReadOnlyList<ListLeft>? Left = null,
	IReadOnlyList<(InboxAddress From, string Id, ListCopy Copy)>? Asked = null);

/// <summary>A list a friend shared that the user hasn't accepted yet.</summary>
public sealed record ListInvitation(InboxAddress From, string Id, string Name, int Titles);

/// <summary>What one step did.</summary>
public sealed record SyncTick(bool Changed, int Written, InboxFailure Failure, TimeSpan NextIn);

/// <summary>
/// Nixie 1.21 (friend sync, docs/FRIEND-INBOX.md): keeps this device, the user's other devices and the friends they picked up to date through the relay,
/// which holds only sealed values. The app says what happens here (<see cref="Record"/>, <see cref="Now"/>, the lists) and calls <see cref="TickAsync"/>
/// when <see cref="SyncTick.NextIn"/> has passed; a step sends only what changed or is about to run out, then reads what others changed.
/// Off by default: while <c>enabled</c> says no, a step contacts nobody.
/// </summary>
public sealed partial class FriendSync
{
	/// <summary>A write that was turned away (they haven't let this key in yet) is tried again after this long.</summary>
	public static readonly TimeSpan RefusedWait = TimeSpan.FromMinutes(10);

	/// <summary>
	/// 1.23: the first two times it is sooner. Two people who just became friends let each other in within seconds of each other, and the one
	/// who writes first is turned away: ten minutes of "not there" for a race of a second.
	/// </summary>
	internal static readonly TimeSpan[] RefusedSooner = [TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(2)];

	/// <summary>
	/// 1.23: after this many tries in a row the box is asked only every <see cref="RefusedLater"/>: a friend on an older Nixie, one with friend
	/// status off, or one whose 16 places are taken would otherwise be asked every ten minutes for as long as Nixie is open. It starts over
	/// when something of theirs arrives here (<see cref="ShowedUp"/>), and when the person chooses for them again (<see cref="TryAgain"/>).
	/// </summary>
	internal const int RefusedTries = 5;

	internal static readonly TimeSpan RefusedLater = TimeSpan.FromHours(1);

	/// <summary>Tests: <see cref="RefusedSooner"/>, sooner still.</summary>
	internal TimeSpan[] Sooner { get; init; } = RefusedSooner;

	/// <summary>1.23: the person chose for <paramref name="to"/> again: a write their box turned away is tried at the next step, not when its wait is over. A box that asked for time (429) keeps it.</summary>
	public void TryAgain(InboxAddress to)
	{
		lock (_lock)
		{
			foreach (var key in _refusals.Keys.Where(k => k.Box == to.BoxHash).ToList())
			{
				_refusals.Remove(key);
				_refused.Remove(key);
			}
		}
	}

	/// <summary>
	/// 1.25.1, under <see cref="_lock"/>: something of <paramref name="from"/>'s arrived, so their Nixie is there and lets friends in: what their
	/// box turned away is due now, not when its wait is over (an hour, for someone who had Friends off for a while), and the waits start over.
	/// A list is written when it changed or when Friends came on again; a status every few minutes, so of those only the first counts until a
	/// write got in: a box that goes on turning writes away isn't asked at every one. A box that asked for time (429) keeps it.
	/// </summary>
	private void ShowedUp(InboxAddress from, bool isStatus)
	{
		var waiting = _refused.Keys.Where(k => k.Box == from.BoxHash && _refusals.ContainsKey(k)).ToList();
		if (waiting.Count == 0 || (isStatus && !_heard.Add(from.BoxHash)))
		{
			return;
		}

		foreach (var key in waiting)
		{
			_refusals[key] = 0; // still not let in, as far as a page can say
			_refused.Remove(key);
			var due = WaitOf(key) ?? _now();
			_nextDue = _nextDue < due ? _nextDue : due;
		}
	}

	/// <summary>
	/// 1.25.2, under <see cref="_lock"/>: <paramref name="from"/>'s copy of a list came. Friends going off there empties their box, with what they hadn't
	/// read yet, and this PC took it for delivered: the title came only with the next change here, or after 15 days. A copy without what was sent
	/// is the sign of it, so the list is written once more; at most once an hour, for two copies that never become the same.
	/// </summary>
	private void SendAgainIfMissed(InboxAddress from, SharedList list, ListCopy theirs)
	{
		var key = (from.BoxHash, FriendSyncClient.Tag(_me, ValueKind.List, list.Id, from));
		if (!SharedList.Misses(theirs, list.CopyToSend()))
		{
			_again.Remove(key);
			_againAt.Remove(key);
			return;
		}

		var now = _now();
		var due = _againAt.TryGetValue(key, out var last) && last + RefusedLater > now ? last + RefusedLater : now;
		_again[key] = due;
		due = WaitOf(key) is { } wait && wait > due ? wait : due; // a 429's wait is kept
		_nextDue = _nextDue < due ? _nextDue : due;
	}

	/// <summary>The longest a presence is good for after its writer's signed time: 15 minutes, and the 10 two clocks the relay takes can be apart.</summary>
	private static readonly TimeSpan PresenceLasts = TimeSpan.FromMinutes(25);

	/// <summary>How far ahead of this PC's clock a friend's value may be dated (clocks differ; nobody's differs by more).</summary>
	internal static readonly TimeSpan AheadMost = TimeSpan.FromDays(1);

	/// <summary>How many values were dropped as unusable (a date out of range, or one that threw), and the last one's kind: "date", or an exception's type.</summary>
	public int BadValues { get; private set; }

	public string? LastBadValue { get; private set; }

	/// <summary>How long the relay keeps an "offline": long enough for a friend's Nixie to read it, and then it is gone by itself.</summary>
	internal static readonly TimeSpan GoodbyeKeep = TimeSpan.FromMinutes(1);

	private const int MaxPages = 20;
	private const int MaxInvitationsEach = 5;
	internal static readonly TimeSpan Keep = TimeSpan.FromDays(30);

	private readonly FriendSyncClient _client;
	private readonly InboxIdentity _me;
	private readonly Func<IReadOnlyList<SyncContact>?> _contacts;
	private readonly Func<bool> _enabled;
	private readonly Func<DateTimeOffset> _now;
	private readonly SyncPace _pace;
	private readonly object _lock = new();
	private readonly SemaphoreSlim _step = new(1, 1);

	private readonly Dictionary<string, SharedList> _lists = [];
	private readonly Dictionary<(string From, string Id), (InboxAddress From, ListCopy Copy)> _invitations = [];
	private readonly Dictionary<string, WatchHistory> _histories = [];
	private readonly Dictionary<string, (Presence Presence, DateTimeOffset Until)> _presences = [];
	private readonly Dictionary<string, long> _seen;
	private readonly HashSet<string> _granted;
	private readonly Dictionary<(string Box, string Tag), SentSlot> _sent;
	private readonly Dictionary<(string Box, string Tag), DateTimeOffset> _refused = [];
	private readonly Dictionary<(string Box, string Tag), int> _refusals = [];
	private readonly HashSet<string> _heard = []; // by box: their status ended a wait since the last write that got in; the next one doesn't
	private readonly Dictionary<(string Box, string Tag), DateTimeOffset> _again = []; // 1.25.2: a list to write once more, and from when (SendAgainIfMissed)
	private readonly Dictionary<(string Box, string Tag), DateTimeOffset> _againAt = []; // when that was last done, until a copy of theirs has it all
	// 1.23: a box that answered "slow down" (429), until when. Apart from _refused: nothing on this PC shortens what the relay asked for, not
	// the person choosing again (TryAgain), not the friend's status arriving
	private readonly Dictionary<(string Box, string Tag), DateTimeOffset> _slowed = [];

	/// <summary>Under <see cref="_lock"/>: until when <paramref name="key"/> isn't written to, the later of a turned-away write's wait and what the relay asked for; null: no wait.</summary>
	private DateTimeOffset? WaitOf((string Box, string Tag) key)
	{
		var refused = _refused.TryGetValue(key, out var a) ? a : (DateTimeOffset?)null;
		var slowed = _slowed.TryGetValue(key, out var b) ? b : (DateTimeOffset?)null;
		return refused is null || slowed > refused ? slowed ?? refused : refused;
	}
	private readonly HashSet<string> _forgotten = []; // by id: removed for good (ForgetOurs) and not a contact since; what they left in the box is nobody's
	private DateTimeOffset? _nextDue;
	private readonly Dictionary<string, InboxAddress> _known = []; // by box: who was a contact in this run, to say "offline" to after they were removed
	private WatchHistory _history;
	private Presence _presence = new(PresenceState.Online);
	private long _stamp;
	private long _cursor; // from 0 on each start: the box holds a few dozen values at most, and what they said isn't kept

	/// <param name="contacts">Who the user added; null while that isn't loaded yet (nothing is sent, and nobody's access is taken back).</param>
	public FriendSync(FriendSyncClient client, InboxIdentity me, Func<IReadOnlyList<SyncContact>?> contacts, Func<bool> enabled, Func<DateTimeOffset> now, FriendSyncSave? save = null, SyncPace? pace = null)
	{
		(_client, _me, _contacts, _enabled, _now, _pace) = (client, me, contacts, enabled, now, pace ?? new SyncPace());
		_stamp = save?.Stamp ?? 0;
		_history = save?.History ?? WatchHistory.Empty;
		_seen = new(save?.Seen ?? new Dictionary<string, long>());
		_granted = [.. save?.Granted ?? []];
		_sent = (save?.Sent ?? []).ToDictionary(s => (s.Box, s.Tag));
		foreach (var list in save?.Lists ?? [])
		{
			_lists[list.Id] = SharedList.Load(list, _me.Me.Id);
		}

		foreach (var left in save?.Left ?? [])
		{
			_left[left.Id] = left;
		}

		foreach (var (from, id, copy) in save?.Asked ?? [])
		{
			if (!_lists.ContainsKey(id))
			{
				_invitations[(from.Id, id)] = (from, copy);
			}
		}
	}

	/// <summary>Something a page shows changed. Raised on the thread that ran the step.</summary>
	public event Action? Changed;

	/// <summary>Nixie is in front or playing: it asks more often.</summary>
	public bool InFront { get; set; }

	/// <summary>The inbox's socket is open: the relay says when something changed (<see cref="InboxSocket"/>'s nudge, "slot"; the app then runs a step), so it need not be asked.</summary>
	public bool HasPush { get; set; }

	public FriendSyncSave Save()
	{
		lock (_lock)
		{
			return new(_stamp, _history, [.. _lists.Values.Select(l => l.Save())], [.. _granted], [.. _sent.Values], new Dictionary<string, long>(_seen), [.. _left.Values],
				[.. _invitations.Where(i => i.Key.Id == OursId(i.Value.From)).Select(i => (i.Value.From, i.Key.Id, i.Value.Copy))]);
		}
	}

	// ---- what happens on this PC

	/// <summary>A title was stopped, paused, finished or got further: remembered here, and shared as the contacts allow.</summary>
	public void Record(WatchEntry entry)
	{
		if (WatchEntry.Clean(entry) is { } clean)
		{
			lock (_lock)
			{
				_history = _history.With(clean);
			}
		}
	}

	/// <summary>What this device is doing now. Call it when that changes (a play, a pause, a jump), not on every second of a film: each change is a write.</summary>
	public void Now(Presence presence)
	{
		lock (_lock)
		{
			_presence = Presence.Clean(presence) ?? _presence;
		}
	}

	/// <summary>Reads or changes the shared lists. <paramref name="use"/> runs under the lock: keep it short.</summary>
	public T WithLists<T>(Func<IReadOnlyDictionary<string, SharedList>, T> use)
	{
		lock (_lock)
		{
			return use(_lists);
		}
	}

	/// <summary>Starts a list with <paramref name="members"/>; its id.</summary>
	public string CreateList(string name, IEnumerable<InboxAddress> members)
	{
		var list = SharedList.Create(name, _me.Me.Id, members.Select(m => m.Id), _now());
		lock (_lock)
		{
			_lists[list.Id] = list;
		}

		return list.Id;
	}

	/// <summary>Leaves a list: this PC's copies are taken back, the others keep theirs.</summary>
	public void LeaveList(string id)
	{
		lock (_lock)
		{
			_lists.Remove(id);
		}
	}

	public IReadOnlyList<ListInvitation> Invitations
	{
		get
		{
			lock (_lock)
			{
				return [.. _invitations.Select(i => new ListInvitation(i.Value.From, i.Key.Id, Friend.CleanName(i.Value.Copy.Name), i.Value.Copy.Entries?.Count(e => e is { Removed: false }) ?? 0))];
			}
		}
	}

	public bool Accept(ListInvitation invitation)
	{
		lock (_lock)
		{
			if (!_invitations.Remove((invitation.From.Id, invitation.Id), out var found) || _lists.ContainsKey(invitation.Id))
			{
				return false;
			}

			_lists[invitation.Id] = SharedList.Join(invitation.Id, _me.Me.Id, found.From.Id, found.Copy, _now());
			return true;
		}
	}

	// ---- what the others said

	/// <summary>Who is there and what they're watching; offline once the relay's time for it is up.</summary>
	public Presence PresenceOf(InboxAddress who)
	{
		lock (_lock)
		{
			return _presences.TryGetValue(who.Id, out var p) && p.Until > _now() ? p.Presence : new Presence(PresenceState.Offline);
		}
	}

	/// <summary>1.23: <paramref name="who"/> shared a presence in this run, also one that has run out since: "Offline" can be said of them, and not of someone who shares nothing.</summary>
	public bool HasPresenceOf(InboxAddress who)
	{
		lock (_lock)
		{
			return _presences.ContainsKey(who.Id);
		}
	}

	/// <summary>
	/// 1.23: <paramref name="to"/>'s box took this device's status at the last write and still holds it. False before the first write, after one
	/// their box turned away (they haven't let this key in: an older Nixie, friend status off, their places taken; or the relay has no such
	/// route), and once it has run out. Only then may a page say they see it.
	/// </summary>
	public bool Reaches(InboxAddress to)
	{
		var key = (to.BoxHash, FriendSyncClient.Tag(_me, ValueKind.Presence, "", to));
		var now = _now();
		lock (_lock)
		{
			return _sent.TryGetValue(key, out var sent) && sent.Print.Length > 0 && sent.Until > now && !_refusals.ContainsKey(key);
		}
	}

	/// <summary>1.23: when the next presence that still counts runs out, so a page can stop saying "Online" then; null when none does.</summary>
	public DateTimeOffset? NextLapse
	{
		get
		{
			var now = _now();
			lock (_lock)
			{
				return _presences.Values.Where(p => p.Until > now && p.Presence.State != PresenceState.Offline).Select(p => (DateTimeOffset?)p.Until).Min();
			}
		}
	}

	/// <summary>
	/// 1.23: when the next write is due with nothing else changing: a value at half its time, or one a box turned away, at the time it may be
	/// tried again. Null when nothing is. The app wakes a step for it, so neither waits for the pace.
	/// </summary>
	public DateTimeOffset? NextDue
	{
		get
		{
			lock (_lock)
			{
				return _nextDue;
			}
		}
	}

	/// <summary>1.23: the relay still holds something of this device's: someone let in, or a value written and not yet run out.</summary>
	public bool HoldsAnything
	{
		get
		{
			var now = _now();
			lock (_lock)
			{
				return _granted.Count > 0 || _sent.Values.Any(s => s.Until > now);
			}
		}
	}

	public WatchHistory HistoryOf(InboxAddress who)
	{
		lock (_lock)
		{
			return _histories.GetValueOrDefault(who.Id, WatchHistory.Empty);
		}
	}

	/// <summary>Where another of the user's own devices left <paramref name="title"/>, when that is worth offering here.</summary>
	public ResumeOffer? ResumeFor(WatchedTitle title, TimeSpan here, DateTimeOffset? hereAt) =>
		ResumeOffer.For(title, here, hereAt, (_contacts() ?? []).Where(c => c.IsMine).Select(c => (c.Address.Name, HistoryOf(c.Address))));

	// ---- the relay

	/// <summary>
	/// The longest the read before somebody is shut out may take: a relay that answers everything else must not use up the few seconds there are to
	/// take things back when Friends goes off.
	/// </summary>
	private static readonly TimeSpan FirstReadWithin = TimeSpan.FromSeconds(2);

	/// <summary>
	/// 1.25.2: shutting somebody out deletes what they left here, and their Nixie takes that for delivered: a title for our list, or the question about
	/// one, is read first. Best effort: a read that fails or hangs never keeps anybody let in. True when the box was asked. With nobody of them known
	/// (what an earlier run left is being taken back), or only people removed for good, nothing could be used, and it isn't.
	/// </summary>
	private async Task<bool> ReadBeforeShutOutAsync(IReadOnlyList<SyncContact> contacts, Run run, CancellationToken ct)
	{
		var wanted = contacts.Select(c => c.Address.BoxHash).ToHashSet();
		lock (_lock)
		{
			if (!_granted.Any(box => !wanted.Contains(box) && _known.TryGetValue(box, out var who) && !_forgotten.Contains(who.Id)))
			{
				return false;
			}
		}

		var first = new Run();
		using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
		limit.CancelAfter(FirstReadWithin);
		try
		{
			await ReadAsync(contacts, first, limit.Token);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			// too slow: the step goes on without it
		}

		run.Changed |= first.Changed;
		return true;
	}

	/// <summary>Someone removed for good who is a contact again counts again, with what they left in the box meanwhile: it is read from the start.</summary>
	private void Remember(IReadOnlyList<SyncContact> contacts)
	{
		lock (_lock)
		{
			if (_forgotten.RemoveWhere(id => contacts.Any(c => c.Address.Id == id)) > 0)
			{
				_cursor = 0;
			}
		}
	}

	/// <summary>One step: lets contacts in and takes access back, sends what changed, reads what others changed. Steps never overlap.</summary>
	public async Task<SyncTick> TickAsync(CancellationToken ct = default)
	{
		await _step.WaitAsync(ct);
		SyncTick result;
		try
		{
			if (!_enabled() || _contacts() is not { } contacts)
			{
				return new SyncTick(false, 0, InboxFailure.None, _pace.Next(InFront, HasPush));
			}

			// what is no longer shared is taken back before anyone's key is shut out: a friend who was removed is told "offline" first, as one
			// set to Nothing is, and only then loses their way into this box
			var run = new Run();
			Remember(contacts);
			if (await ReadBeforeShutOutAsync(contacts, run, ct))
			{
				// that can have taken a while: who gets what is asked again, so nothing goes out at a level the person has changed since
				if (!_enabled() || _contacts() is not { } fresh)
				{
					return new SyncTick(run.Changed, 0, InboxFailure.None, _pace.Next(InFront, HasPush));
				}

				contacts = fresh;
				Remember(contacts);
			}

			// 1.25.1: friends are let in before anything is written to them: what they get tells their Nixie that this one is there, and its
			// answer, a second later, was turned away. With somebody to shut out it is after that: the box may be full
			var wanted = contacts.Select(c => c.Address.BoxHash).ToHashSet();
			var someoneGoes = _granted.Except(wanted).Any();
			// with nobody to read from (friend status off and the rest being taken back, or no friends) the box isn't asked: nobody is let in
			if ((someoneGoes || await LetInAsync(wanted, run, ct)) && await WriteAsync(contacts, run, ct) && await ShutOutAsync(contacts, wanted, run, ct)
				&& (!someoneGoes || await LetInAsync(wanted, run, ct)) && contacts.Count > 0)
			{
				await ReadAsync(contacts, run, ct);
			}

			result = new SyncTick(run.Changed, run.Written, run.Failure, run.Failure == InboxFailure.None ? _pace.Next(InFront, HasPush) : _pace.Failed(run.RetryAfter));
		}
		finally
		{
			_step.Release();
		}

		if (result.Changed)
		{
			Changed?.Invoke();
		}

		return result;
	}

	/// <summary>Nixie closes or the PC sleeps: friends see it at their next look instead of when the time runs out. Best effort.</summary>
	public async Task GoOfflineAsync(CancellationToken ct = default)
	{
		Now(new Presence(PresenceState.Offline));
		await _step.WaitAsync(ct);
		try
		{
			if (_enabled() && _contacts() is { } contacts)
			{
				await WriteAsync(contacts, new Run(), ct);
			}
		}
		finally
		{
			_step.Release();
		}
	}

	/// <summary>
	/// The user turned friend sync off (design rule 9): this device's values are taken back from the others' boxes, its own box is emptied, and what others
	/// shared is forgotten here. The user's own history and lists stay. When the relay can't be reached the answer says so: call it again later.
	/// </summary>
	public async Task<InboxFailure> TurnOffAsync(CancellationToken ct = default)
	{
		await _step.WaitAsync(ct);
		try
		{
			foreach (var sent in _sent.Values.Where(s => s.Until > _now()).ToList())
			{
				var back = await _client.TakeBackAsync(sent.Box, sent.Tag, ct);
				if (!back.IsOk)
				{
					return back.Failure;
				}

				lock (_lock)
				{
					_sent.Remove((sent.Box, sent.Tag));
				}
			}

			var wiped = await _client.WipeAsync(ct);
			if (wiped.IsOk)
			{
				lock (_lock)
				{
					_granted.Clear();
					_sent.Clear();
					_refused.Clear();
					_slowed.Clear();
					_refusals.Clear();
					_heard.Clear();
					_again.Clear();
					_againAt.Clear();
					_histories.Clear();
					_presences.Clear();
					// a friend's question about "our list" stays: it isn't answered, and their Nixie writes it again only after days
					foreach (var other in _invitations.Where(i => i.Key.Id != OursId(i.Value.From)).Select(i => i.Key).ToList())
					{
						_invitations.Remove(other);
					}

					_cursor = 0;
				}
			}

			return wiped.Failure;
		}
		finally
		{
			_step.Release();
		}
	}

	private sealed class Run
	{
		public bool Changed;
		public int Written;
		public InboxFailure Failure;
		public TimeSpan? RetryAfter;

		/// <summary>True to go on. What only this one call can't do (turned away, a refused value) doesn't stop a step; no answer, a wrong clock or "slow down" does.</summary>
		public bool Goes<T>(InboxCall<T> call)
		{
			if (call.Failure is InboxFailure.None or InboxFailure.NotLetIn or InboxFailure.Failed)
			{
				return true;
			}

			(Failure, RetryAfter) = (call.Failure, call.RetryAfter);
			return false;
		}
	}

	private async Task<bool> ShutOutAsync(IReadOnlyList<SyncContact> contacts, HashSet<string> wanted, Run run, CancellationToken ct)
	{
		foreach (var box in _granted.Except(wanted).ToList())
		{
			var call = await _client.RevokeAsync(box, ct);
			if (!run.Goes(call))
			{
				return false;
			}

			if (call.IsOk)
			{
				lock (_lock)
				{
					_granted.Remove(box);
				}
			}
		}

		Forget(contacts, run);
		return true;
	}

	private async Task<bool> LetInAsync(HashSet<string> wanted, Run run, CancellationToken ct)
	{
		foreach (var box in wanted.Except(_granted).ToList())
		{
			var call = await _client.GrantAsync(box, ct);
			if (!run.Goes(call))
			{
				return false;
			}

			if (call.IsOk)
			{
				lock (_lock)
				{
					_granted.Add(box);
				}
			}
		}

		return true;
	}

	/// <summary>What people who are no longer contacts said is dropped.</summary>
	private void Forget(IReadOnlyList<SyncContact> contacts, Run run)
	{
		var ids = contacts.Select(c => c.Address.Id).ToHashSet();
		lock (_lock)
		{
			foreach (var gone in _histories.Keys.Concat(_presences.Keys).Where(id => !ids.Contains(id)).Distinct().ToList())
			{
				run.Changed |= _histories.Remove(gone) | _presences.Remove(gone);
			}

			// but a question about "our list": Friends off and on, or an Undo of Remove, brings it back. ForgetOurs drops it with the friend
			foreach (var gone in _invitations.Where(i => !ids.Contains(i.Key.From) && i.Key.Id != OursId(i.Value.From)).Select(i => i.Key).ToList())
			{
				run.Changed |= _invitations.Remove(gone);
			}
		}
	}

	/// <summary>One value for one person, not yet sealed.</summary>
	private sealed record Wanted(InboxAddress To, string Tag, ValueKind Kind, string Id, JsonElement Data, TimeSpan Keep)
	{
		public string Print { get; } = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Data)), 0, 16);
	}

	private List<Wanted> WantedNow(IReadOnlyList<SyncContact> contacts)
	{
		var wanted = new List<Wanted>();
		void Add<T>(InboxAddress to, ValueKind kind, string id, T value, TimeSpan keep) =>
			wanted.Add(new Wanted(to, FriendSyncClient.Tag(_me, kind, id, to), kind, id, JsonSerializer.SerializeToElement(value, SyncValue.Options), keep));

		lock (_lock)
		{
			foreach (var c in contacts)
			{
				var titles = c.IsMine || c.Share.HasFlag(SyncShare.Watching);
				if (c.IsMine || c.Share.HasFlag(SyncShare.Presence))
				{
					var keep = _presence.State == PresenceState.Offline ? GoodbyeKeep : InFront ? TimeSpan.FromMinutes(4) : TimeSpan.FromMinutes(15);
					Add(c.Address, ValueKind.Presence, "", titles ? _presence : _presence.WithoutTitle(), keep);
				}

				// 1.23: a friend gets no empty history: one slot fewer for the relay to count, and nothing says "titles" before there is one
				if (titles && (c.IsMine || _history.Entries.Count > 0))
				{
					Add(c.Address, ValueKind.Watch, "", c.IsMine ? _history : new WatchHistory([.. _history.Entries.Take(WatchHistory.ForFriends)]), Keep);
				}

				foreach (var list in _lists.Values.Where(l => l.Members.Contains(c.Address.Id) && !l.HasLeft(c.Address.Id)))
				{
					Add(c.Address, ValueKind.List, list.Id, list.CopyToSend(), Keep);
				}

				foreach (var left in _left.Values.Where(l => l.Friend == c.Address.Id && l.Tell && !_lists.ContainsKey(l.Id) && l.At > (_now() - Keep).ToUnixTimeMilliseconds()))
				{
					Add(c.Address, ValueKind.List, left.Id, new ListCopy("", left.At, [], [], Left: true), Keep); // in the place of this PC's titles, which go with it
				}
			}
		}

		return wanted;
	}

	private async Task<bool> WriteAsync(IReadOnlyList<SyncContact> contacts, Run run, CancellationToken ct)
	{
		var wanted = WantedNow(contacts);
		var keys = wanted.Select(w => (w.To.BoxHash, w.Tag)).ToHashSet();
		var now = _now();
		lock (_lock)
		{
			_nextDue = null;
			foreach (var c in contacts)
			{
				_known[c.Address.BoxHash] = c.Address;
			}
		}

		// no longer shared (a switch, a list left, a friend removed): the relay's copy goes
		foreach (var old in _sent.Values.Where(s => !keys.Contains((s.Box, s.Tag))).ToList())
		{
			var oldKey = (old.Box, old.Tag);
			if (old.Until > now && WaitOf(oldKey) is { } notYet && now < notYet)
			{
				continue; // this box asked for time
			}

			// 1.23: an "offline" is left to run out, within a minute: taken back at once, the friend's Nixie would never read it, and would
			// go on saying Online until the value it holds runs out
			if (old.Until > now && old.Until - old.At == GoodbyeKeep)
			{
				continue;
			}

			// 1.23: a friend who no longer gets presence (the person chose Nothing, or removed them) is told "offline" in the old value's place.
			// Someone removed before this run began isn't known here any more: their value is deleted, and runs out on their side.
			if (old.Until > now && _known.GetValueOrDefault(old.Box) is { } still
				&& old.Tag == FriendSyncClient.Tag(_me, ValueKind.Presence, "", still))
			{
				long at;
				lock (_lock)
				{
					at = _stamp = Math.Max(now.ToUnixTimeMilliseconds(), _stamp + 1);
				}

				var said = SyncValue.Of(ValueKind.Presence, "", at, new Presence(PresenceState.Offline)).Seal(_me, still) is { } bye
					? await _client.WriteAsync(old.Box, old.Tag, GoodbyeKeep, bye, ct)
					: new InboxCall<bool>(false, InboxFailure.Failed);
				if (Slowed(oldKey, said, now))
				{
					continue;
				}

				if (!run.Goes(said))
				{
					return false;
				}

				if (said.IsOk)
				{
					lock (_lock)
					{
						_sent[(old.Box, old.Tag)] = new SentSlot(old.Box, old.Tag, "", now, now + GoodbyeKeep);
					}

					run.Written++;
					continue;
				}
			}

			var call = old.Until > now ? await _client.TakeBackAsync(old.Box, old.Tag, ct) : InboxCall<bool>.Ok(true);
			if (Slowed(oldKey, call, now))
			{
				continue;
			}

			if (!run.Goes(call))
			{
				return false;
			}

			if (call.IsOk)
			{
				lock (_lock)
				{
					_sent.Remove(oldKey);
					_refused.Remove(oldKey);
					_slowed.Remove(oldKey);
				}
			}
		}

		foreach (var w in wanted)
		{
			var key = (w.To.BoxHash, w.Tag);
			var sent = _sent.GetValueOrDefault(key);
			// in front again after a while behind: the value the relay holds would outlast a crash by up to 15 minutes, so it is written anew
			// with the short time. Going behind writes nothing (a write for every change of focus): NextDue renews it at half its time.
			var due = sent is null || sent.Print != w.Print || now - sent.At >= (sent.Until - sent.At) / 2
				|| (w.Kind == ValueKind.Presence && w.Keep < sent.Until - sent.At && sent.Until - now > w.Keep)
				|| (_again.TryGetValue(key, out var again) && now >= again);
			if (!due || (w.Kind == ValueKind.Presence && sent is null && _presence.State == PresenceState.Offline) || (WaitOf(key) is { } wait && now < wait))
			{
				continue;
			}

			long stamp;
			lock (_lock)
			{
				stamp = _stamp = Math.Max(now.ToUnixTimeMilliseconds(), _stamp + 1);
			}

			var call = new SyncValue(w.Kind, w.Id, stamp, w.Data).Seal(_me, w.To) is { } text
				? await _client.WriteAsync(w.To.BoxHash, w.Tag, w.Keep, text, ct)
				: new InboxCall<bool>(false, InboxFailure.Failed);
			if (Slowed(key, call, now))
			{
				continue;
			}

			if (!run.Goes(call))
			{
				return false;
			}

			lock (_lock)
			{
				if (call.IsOk)
				{
					run.Changed |= w.Kind == ValueKind.Presence && (sent is not { Print.Length: > 0 } || _refusals.ContainsKey(key)); // it reaches them from here on: a page says so
					_sent[key] = new SentSlot(w.To.BoxHash, w.Tag, w.Print, now, now + w.Keep);
					_refused.Remove(key);
					_slowed.Remove(key);
					_refusals.Remove(key);
					_heard.Remove(key.BoxHash);
					if (_again.Remove(key) && sent?.Print == w.Print)
					{
						_againAt[key] = now;
					}

					run.Written++;
				}
				else
				{
					run.Changed |= w.Kind == ValueKind.Presence && !_refusals.ContainsKey(key); // and no longer
					var times = _refusals[key] = _refusals.GetValueOrDefault(key) + 1;
					_refused[key] = now + (times <= Sooner.Length ? Sooner[times - 1] : times < RefusedTries ? RefusedWait : RefusedLater);
				}
			}
		}

		lock (_lock)
		{
			// a value is due again at half its time; one a box turned away, when that box may be tried again
			_nextDue = wanted.Select(w => (w.To.BoxHash, w.Tag)).Concat(_sent.Keys.Where(k => !keys.Contains(k) && WaitOf(k) is not null))
				.Select(k => WaitOf(k) is { } wait && wait > now ? wait
					: _sent.TryGetValue(k, out var s) && keys.Contains(k)
						? (_again.TryGetValue(k, out var again) && again < s.At + ((s.Until - s.At) / 2) ? again : s.At + ((s.Until - s.At) / 2))
						: (DateTimeOffset?)null)
				.Min();
		}

		return true;
	}

	/// <summary>
	/// True when <paramref name="call"/> was a "slow down" for one slot: one friend's box is full, or took this device's writes for the hour.
	/// That friend's slot waits (for as long as the relay asked, six hours at most; ten minutes when it didn't say), and the step goes on:
	/// what is for the other friends still goes out, and what they said is still read.
	/// </summary>
	private bool Slowed((string Box, string Tag) key, InboxCall<bool> call, DateTimeOffset now)
	{
		if (call.Failure != InboxFailure.Busy)
		{
			return false;
		}

		var wait = call.RetryAfter is { } asked ? (asked > SyncPace.LongestAsked ? SyncPace.LongestAsked : asked < RefusedSooner[0] ? RefusedSooner[0] : asked) : RefusedWait;
		lock (_lock)
		{
			_slowed[key] = now + wait;
		}

		return true;
	}

	private async Task ReadAsync(IReadOnlyList<SyncContact> contacts, Run run, CancellationToken ct)
	{
		List<InboxAddress> known;
		lock (_lock)
		{
			// with those who are about to be shut out: what they left is read first (ReadBeforeShutOutAsync)
			known = [.. contacts.Select(c => c.Address).Concat(_granted.Select(box => _known.GetValueOrDefault(box)).OfType<InboxAddress>()).DistinctBy(a => a.BoxHash)
				.Where(a => !_forgotten.Contains(a.Id))];
		}

		for (var page = 0; page < MaxPages; page++)
		{
			var call = await _client.ReadAsync(_cursor, ct);
			if (!call.IsOk)
			{
				(run.Failure, run.RetryAfter) = (call.Failure, call.RetryAfter);
				return;
			}

			foreach (var row in call.Value!.Slots)
			{
				try
				{
					if (SyncValue.Open(row.Body, _me, known) is var (from, value))
					{
						lock (_lock)
						{
							run.Changed |= !_forgotten.Contains(from.Id) && Take(from, value, row.Left); // removed for good while this was read
						}
					}
				}
				catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
				{
					// S2: one friend's value is that friend's only. Thrown on, it ended the whole step, and with it everybody's status
					BadValues++;
					LastBadValue = ex.GetType().Name; // the type only: never what a friend wrote
				}

				_cursor = Math.Max(_cursor, row.Id);
			}

			if (!call.Value.More || call.Value.Slots.Count == 0)
			{
				return;
			}
		}
	}

	/// <summary>One opened value. True when something a page shows changed.</summary>
	private bool Take(InboxAddress from, SyncValue value, TimeSpan left)
	{
		// 1.23 (the security review's S2): the date is the sender's word. One near long.MaxValue made the arithmetic below throw, which ended the
		// status loop for every friend, at every start, for as long as the relay kept the value. A value dated before 1970 or more than a day
		// ahead of this PC's clock is nobody's real status: dropped before anything is done with it (and it could never be replaced by a real one)
		if (value.At < 0 || value.At > _now().ToUnixTimeMilliseconds() + (long)AheadMost.TotalMilliseconds)
		{
			BadValues++;
			LastBadValue = "date";
			return false;
		}

		var seen = $"{from.Id}|{value.Kind}|{value.Id}";
		if (_seen.TryGetValue(seen, out var last) && value.At < last)
		{
			return false; // an old value played back
		}

		switch (value.Kind)
		{
			case ValueKind.Presence when value.Read<Presence>() is { } read && Presence.Clean(read) is { } presence:
				_seen[seen] = value.At;
				if (presence.State != PresenceState.Offline)
				{
					ShowedUp(from, isStatus: true);
				}

				var fresh = PresenceLasts - TimeSpan.FromMilliseconds((double)_now().ToUnixTimeMilliseconds() - value.At); // the relay can't keep somebody online
				_presences[from.Id] = (presence, _now() + (left < fresh ? left : fresh));
				return true;

			case ValueKind.Watch when value.Read<WatchHistory>() is { } read:
				_seen[seen] = value.At;
				_histories[from.Id] = WatchHistory.Clean(read);
				return true;

			case ValueKind.List when value.Read<ListCopy>() is { } copy:
				ShowedUp(from, isStatus: false);
				if (copy.Left)
				{
					var noLonger = _invitations.Remove((from.Id, value.Id));
					return (_lists.TryGetValue(value.Id, out var theirs) && theirs.MemberLeft(from.Id, Math.Min(copy.NameAt, (_now() + SharedList.MaxAhead).ToUnixTimeMilliseconds()))) || noLonger; // by the list's own times: the writer's clock can be behind the one that asked
				}

				if (_lists.TryGetValue(value.Id, out var list))
				{
					if (!list.Members.Contains(from.Id))
					{
						return false; // knowing a list's id doesn't let someone edit it
					}

					_seen[seen] = value.At;
					var changed = list.Merge(from.Id, copy, _now());
					SendAgainIfMissed(from, list, copy);
					return changed;
				}

				if (_left.TryGetValue(value.Id, out var no) && copy.StartedAt <= no.At)
				{
					return false; // the ask the person said no to, or the list they left; only a new one is shown
				}

				if (!_invitations.ContainsKey((from.Id, value.Id)) && _invitations.Keys.Count(k => k.From == from.Id) >= MaxInvitationsEach)
				{
					return false;
				}

				_invitations[(from.Id, value.Id)] = (from, copy);
				return true;

			default:
				return false;
		}
	}
}

/// <summary>
/// How often to run a step: in front or playing every 30 seconds, or every 90 while the relay's push is up (presence still has to be renewed); behind every 5 minutes. The caller stops asking while the PC sleeps. A failure doubles the wait up to
/// 30 minutes (design rule 5) and never undercuts the relay's Retry-After, up to 6 hours. 10% either way, so devices drift apart.
/// </summary>
public sealed class SyncPace(Func<double>? random = null)
{
	public static readonly TimeSpan Front = TimeSpan.FromSeconds(30);
	public static readonly TimeSpan FrontWithPush = TimeSpan.FromSeconds(90);
	public static readonly TimeSpan Behind = TimeSpan.FromMinutes(5);
	public static readonly TimeSpan Longest = TimeSpan.FromMinutes(30);
	public static readonly TimeSpan LongestAsked = TimeSpan.FromHours(6);
	private readonly Func<double> _random = random ?? Random.Shared.NextDouble;
	private int _failures;

	public TimeSpan Next(bool inFront, bool hasPush = false)
	{
		_failures = 0;
		return Spread(!inFront ? Behind : hasPush ? FrontWithPush : Front);
	}

	public TimeSpan Failed(TimeSpan? retryAfter = null)
	{
		_failures = Math.Min(_failures + 1, 6);
		var wait = Front * Math.Pow(2, _failures);
		wait = wait > Longest ? Longest : wait;
		return Spread(retryAfter is { } asked && asked > wait ? (asked > LongestAsked ? LongestAsked : asked) : wait);
	}

	private TimeSpan Spread(TimeSpan wait) => wait * (0.9 + 0.2 * Math.Clamp(_random(), 0, 1));
}
