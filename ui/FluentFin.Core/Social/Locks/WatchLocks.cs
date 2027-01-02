using FluentFin.Core.Social.Inbox;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Locks;

/// <summary>What became of a press.</summary>
/// <param name="Done">It was done, and saved.</param>
/// <param name="Text">What to say.</param>
public sealed record LockAnswer(bool Done, string Text);

/// <summary>
/// Nixie 1.26: the locks of this PC (docs/WATCH-TOGETHER.md). Two friends agree that a film or a show plays for either of them only while both are in a
/// watch party. This holds what was asked and agreed, tells the friend through the friend inbox until they have seen it, and takes in what they say. It works
/// with Friends off and offline: what was agreed holds, and what is to be said waits. It knows nothing of players: <see cref="WatchLockGate"/> does.
/// One of these per app; events come on any thread, and none of the calls throws but <see cref="Receive"/>.
/// </summary>
public sealed class WatchLocks : IDisposable
{
	/// <summary>A word the friend hasn't seen is sent again after this long.</summary>
	internal static readonly TimeSpan AgainAfter = TimeSpan.FromDays(3);

	/// <summary>With no sign of the friend's Nixie for this long, the page says what it needs.</summary>
	internal static readonly TimeSpan SilentAfter = TimeSpan.FromDays(1);

	/// <summary>A lock that is over is remembered for this long: the relay keeps a pack 30 days, and an old one must not bring it back.</summary>
	internal static readonly TimeSpan Remember = TimeSpan.FromDays(60);

	/// <summary>Questions one friend can have waiting here, and locks and questions with one friend in all.</summary>
	internal const int MostQuestions = 20;
	internal const int MostWithOne = 200;

	public const string NotSavedText = "Nixie couldn't save that, so nothing changed. Try again in a moment.";
	public const string NoIdsText = "This title has no public id a friend's Nixie could find it by.";
	public const string GoneText = "That has changed meanwhile.";
	public const string NewerText = "A newer Nixie saved these locks. Update Nixie to change them.";

	private readonly ILockStore _store;
	private readonly FriendInbox _inbox;
	private readonly Func<string?> _profile;
	private readonly TimeProvider _time;
	private readonly ILogger? _log;
	private readonly Lock _lock = new();
	private readonly Dictionary<(string Id, string Friend), LockEntry> _entries = [];
	private readonly Dictionary<(string Id, string Friend), int> _queued = []; // given to the inbox in this run, by counter
	private bool _read;
	private bool _newer;
	private bool _askedWho;
	private bool _disposed;
	private Timer? _timer;

	/// <param name="profile">The server and user who is signed in; null on the sign-in screen.</param>
	public WatchLocks(ILockStore store, FriendInbox inbox, Func<string?> profile, TimeProvider? time = null, ILogger? log = null)
	{
		(_store, _inbox, _profile, _time, _log) = (store, inbox, profile, time ?? TimeProvider.System, log);
		inbox.TakesLock = Receive;
		inbox.Changed += LookSoon;
	}

	/// <summary>The app's, for menus; null in a test host.</summary>
	public static WatchLocks? App { get; set; }

	/// <summary>What is asked, agreed or over changed.</summary>
	public event Action? Changed;

	/// <summary>The friend's word changed a lock: the one before (null: new), and now. For a line in the window.</summary>
	public event Action<LockEntry?, LockEntry>? Heard;

	/// <summary>Looks each minute for what is to be sent. The app calls it once; tests call <see cref="Look"/>.</summary>
	public void Start() => _timer ??= new Timer(_ =>
	{
		try
		{
			Look();
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[watch lock] a look failed: {Kind}", ex.GetType().Name); // nothing may escape a timer's thread
		}
	}, null, TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(1));

	private long Now => _time.GetUtcNow().ToUnixTimeMilliseconds();

	/// <summary>The saved locks couldn't be read just now: what is locked isn't known.</summary>
	public bool IsUnread
	{
		get
		{
			lock (_lock)
			{
				return !Read();
			}
		}
	}

	/// <summary>Everything that isn't over, whoever's profile it is.</summary>
	public IReadOnlyList<LockEntry> Live
	{
		get
		{
			lock (_lock)
			{
				Read();
				return [.. _entries.Values.Where(e => e.IsLive && !IsShadowed(e))];
			}
		}
	}

	/// <summary>What is locked for who is signed in.</summary>
	public IReadOnlyList<LockEntry> Locked
	{
		get
		{
			var who = _profile();
			lock (_lock)
			{
				Read();
				return who is null ? [] : [.. _entries.Values.Where(e => e.IsLocked && e.Profile == who)];
			}
		}
	}

	/// <summary>Whether a lock is the business of who is signed in: their own, or a question (anybody's at this PC until one answers).</summary>
	public bool Concerns(LockEntry entry) => _profile() is { } who && (entry.Profile == who || entry.Profile is null);

	/// <summary>Where a lock stands, in words, for a page.</summary>
	public string LineOf(LockEntry entry, DateTimeOffset now) =>
		_inbox.Book?.HasNewerTwin(entry.FriendId) == true ? $"{WatchLockText.Line(entry, now)} {WatchLockText.Earlier(entry)}" : WatchLockText.Line(entry, now);

	/// <summary>Questions that wait for who is signed in.</summary>
	public int Waiting => Live.Count(e => e.State is LockState.Question or LockState.EndQuestion && Concerns(e));

	/// <summary>What stands about a title for who is signed in: the lock first, then a question, then what was asked. A question is anybody's at this PC.</summary>
	public LockEntry? Of(PackTitle? title, Guid? item = null)
	{
		var who = _profile();
		return who is null ? null : Live.Where(e => (e.State == LockState.Question || e.Profile == who) && Is(e, title, item, who)).MinBy(e => e.IsLocked ? 0 : e.State == LockState.Question ? 1 : 2);
	}

	internal static bool Is(LockEntry entry, PackTitle? title, Guid? item, string? profile) =>
		(item is not null && entry.Item == item && entry.Profile == profile) || (title is not null && LockEntry.Same(entry.Title, title));

	/// <summary>The entry as it is now; null when it is gone.</summary>
	public LockEntry? Get(LockEntry entry)
	{
		lock (_lock)
		{
			Read();
			return _entries.GetValueOrDefault((entry.Id, entry.FriendId));
		}
	}

	// ---- what the person does

	/// <summary>"Only watch with Alex": asks, or says yes when Alex has asked the same.</summary>
	public LockAnswer Ask(InboxAddress friend, PackTitle title, Guid? item)
	{
		if (_profile() is not { } who || LockWord.CleanTitle(title) is not { } clean)
		{
			return new(false, NoIdsText);
		}

		LockEntry? question;
		lock (_lock)
		{
			if (Blocked() is { } why)
			{
				return new(false, why);
			}

			var there = _entries.Values.Where(e => e.IsLive && !IsShadowed(e) && Is(e, clean, item, who)).ToList();
			if (there.FirstOrDefault(e => e.State != LockState.Question && e.Profile == who) is { } mine)
			{
				return new(false, mine.IsLocked ? WatchLockText.Together(mine) : $"You already asked {mine.FriendName}.");
			}

			if (there.Any(e => e.State != LockState.Question && e.FriendId == friend.Id))
			{
				return new(false, $"Another profile on this PC has this with {friend.Name}.");
			}

			question = there.FirstOrDefault(e => e.FriendId == friend.Id);
			if (question is null)
			{
				if (_entries.Values.Count(e => e.FriendId == friend.Id) >= MostWithOne)
				{
					return new(false, $"That is as many as you and {friend.Name} can have.");
				}

				var entry = new LockEntry(LockWord.NewId(), friend.ToCode(), friend.Id, friend.Name, clean, new(), new(), who, item).Say(LockWord.Ask, Now);
				if (!Keep(entry))
				{
					return new(false, NotSavedText);
				}
			}
		}

		if (question is not null)
		{
			return Answer(question, yes: true, item);
		}

		_log?.LogInformation("[watch lock] asked");
		Sent();
		return new(true, $"Asked {friend.Name}. Nothing is locked until they say yes.");
	}

	/// <summary>The answer to a friend's question. A yes is the agreement: it is locked here from now on.</summary>
	public LockAnswer Answer(LockEntry question, bool yes, Guid? item = null)
	{
		var who = _profile();
		lock (_lock)
		{
			if (Blocked() is { } why)
			{
				return new(false, why);
			}

			if (who is null || _entries.GetValueOrDefault((question.Id, question.FriendId)) is not { State: LockState.Question } now)
			{
				return new(false, GoneText);
			}

			List<LockEntry> change = [];
			if (yes)
			{
				var same = _entries.Values.Where(e => e.Id != now.Id && e.Profile == who && e.IsLive && e.State != LockState.Question && Is(e, now.Title, item, who)).ToList();
				if (same.FirstOrDefault(e => e.IsLocked) is { } other)
				{
					return new(false, WatchLockText.Together(other)); // one lock for a title
				}

				change.AddRange(same.Select(e => e.Say(LockWord.Back, Now))); // asked of somebody else meanwhile: taken back
				now = now with { Profile = who, Item = item };
			}

			change.Add(now.Say(yes ? LockWord.Yes : LockWord.No_, Now));
			if (!Keep([.. change]))
			{
				return new(false, NotSavedText);
			}
		}

		_log?.LogInformation("[watch lock] answered: {Answer}", yes ? "yes" : "no");
		Sent();
		return new(true, yes ? WatchLockText.Together(question) : $"You said no to {question.FriendName}.");
	}

	/// <summary>Takes back this side's question, or its ask to end.</summary>
	public LockAnswer TakeBack(LockEntry entry) => Change(entry, e => e.State switch
	{
		LockState.Asked => (e.Say(LockWord.Back, Now), $"{e.FriendName} isn't asked any more."),
		LockState.EndAsked => (e.Say(LockWord.Keep, Now), WatchLockText.Together(e)),
		_ => null,
	}, "taken back");

	/// <summary>Asks to end it, or says yes when the friend asks the same.</summary>
	public LockAnswer AskToEnd(LockEntry entry) => Change(entry, e => e.State switch
	{
		LockState.Locked => (e.Say(LockWord.End, Now), $"Asked {e.FriendName} to end it. It holds until they say yes."),
		LockState.EndQuestion => (e.Say(LockWord.End, Now), WatchLockText.Ended(e)),
		_ => null,
	}, "end asked or agreed");

	/// <summary>The no to a friend who asks to end it.</summary>
	public LockAnswer KeepIt(LockEntry entry) => Change(entry, e => e.State == LockState.EndQuestion ? (e.Say(LockWord.Keep, Now), WatchLockText.Together(e)) : null, "kept");

	/// <summary>This side asked to end it and had no answer for <see cref="LockEntry.EndAloneAfter"/>.</summary>
	public bool CanEndAlone(LockEntry entry) => WatchLockText.CanEndAlone(entry, _time.GetUtcNow());

	public LockAnswer EndAlone(LockEntry entry) => Change(entry, e => CanEndAlone(e) ? (e.Say(LockWord.Over, Now), $"{WatchLockText.Ended(e)} {e.FriendName} is told.") : null, "ended alone");

	/// <summary>A friend was removed for good: nothing is locked with them any more. Their Nixie is told that it ended, not why.</summary>
	public void Forget(string friendId)
	{
		lock (_lock)
		{
			if (Blocked() is not null)
			{
				return;
			}

			var with = _entries.Values.Where(e => e.FriendId == friendId && e.IsLive).ToList();
			if (with.Count == 0 || !Keep([.. with.Select(e => e.Say(LockWord.Over, Now))]))
			{
				return;
			}
		}

		_log?.LogInformation("[watch lock] ended: the friend was removed");
		Sent();
	}

	private LockAnswer Change(LockEntry entry, Func<LockEntry, (LockEntry Next, string Text)?> how, string what)
	{
		string text;
		lock (_lock)
		{
			if (Blocked() is { } why)
			{
				return new(false, why);
			}

			if (_entries.GetValueOrDefault((entry.Id, entry.FriendId)) is not { } now || now.Profile != _profile() || how(now) is not { } change)
			{
				return new(false, GoneText);
			}

			if (!Keep(change.Next))
			{
				return new(false, NotSavedText);
			}

			text = change.Text;
		}

		_log?.LogInformation("[watch lock] {What}", what);
		Sent();
		return new(true, text);
	}

	// ---- what the friend says

	/// <summary>
	/// A friend's word, on the inbox's thread. Throws when it can't be kept: the pack then stays on the relay and comes again. Only the friend's own side of a
	/// lock changes, and only of a lock with them: the inbox says who sealed it.
	/// </summary>
	private void Receive(InboxArrival arrival)
	{
		if (arrival.Lock is not { } word)
		{
			return;
		}

		LockEntry? before;
		LockEntry? after;
		lock (_lock)
		{
			if (!Read())
			{
				throw new IOException("the locks can't be read");
			}

			if (_newer)
			{
				return; // nothing can be kept, and nothing is answered: the friend's Nixie says it again in days
			}

			before = _entries.GetValueOrDefault((word.Id, arrival.From.Id));
			after = before is null ? First(arrival.From, word) : before.Take(word, Now);
			if (after is null)
			{
				return;
			}

			List<LockEntry> change = [after with { FriendName = arrival.From.Name, Friend = arrival.From.ToCode() }];
			// both asked at once: the smaller id is the one, on both PCs, and the other question is taken back by who made it
			if (before is null && after.State == LockState.Question && Twin(after) is { } own && string.CompareOrdinal(after.Id, own.Id) < 0)
			{
				change = [(change[0] with { Profile = own.Profile, Item = own.Item }).Say(LockWord.Yes, Now), own.Say(LockWord.Back, Now)];
			}
			else if (word.Reply == 1)
			{
				change[0] = change[0] with { Due = true, SentAt = 0 };
				_queued.Remove((word.Id, arrival.From.Id));
			}

			if (before is null && after.State == LockState.Question && _entries.Values.FirstOrDefault(e => e.Id != after.Id && e.FriendId == after.FriendId && e.IsLocked && LockEntry.Same(e.Title, after.Title)) is { } old)
			{
				// they ask for what is locked with them: their file may be lost. The old lock's word goes out again, and if so their Nixie ends it
				change.Add(old with { Due = true, SentAt = 0 });
				_queued.Remove((old.Id, old.FriendId));
			}

			after = change[0];
			if (!Keep([.. change]))
			{
				throw new IOException("the locks can't be saved");
			}
		}

		if (before?.State != after.State)
		{
			_log?.LogInformation("[watch lock] the friend's word: {State}", after.State);
		}

		Sent();
		if (before?.State != after.State || before.EndDeclined != after.EndDeclined)
		{
			Raise(() => Heard?.Invoke(before, after));
		}
	}

	private LockEntry? First(InboxAddress from, LockWord word)
	{
		var with = _entries.Values.Where(e => e.FriendId == from.Id).ToList();
		if (with.Count >= MostWithOne || (word.What == LockWord.Ask && with.Count(e => e.State == LockState.Question) >= MostQuestions))
		{
			return null;
		}

		return LockEntry.First(from, word, Now);
	}

	/// <summary>This side's own question to the same friend about the same title.</summary>
	private LockEntry? Twin(LockEntry of) => _entries.Values.FirstOrDefault(e => e.Id != of.Id && e.FriendId == of.FriendId && e.State == LockState.Asked && LockEntry.Same(e.Title, of.Title));

	/// <summary>A question about what this side asked too, or has with that friend: not shown, the other one is the one that counts.</summary>
	private bool IsShadowed(LockEntry entry) => entry.State == LockState.Question
		&& _entries.Values.Any(e => e.Id != entry.Id && e.FriendId == entry.FriendId && (e.IsLocked || e.State == LockState.Asked) && LockEntry.Same(e.Title, entry.Title));

	// ---- sending

	/// <summary>The inbox changed. On another thread: it says so while it holds its own locks.</summary>
	private void LookSoon() => _ = Task.Run(Look);

	/// <summary>Looks at what is to be sent, and sends it when the inbox runs. Cheap when nothing is.</summary>
	public void Look()
	{
		var changed = false;
		if (_inbox.Book is not { } book)
		{
			return;
		}

		var friends = book.Friends().Select(f => f.Id).ToHashSet(); // before the lock: the book raises its events under its own
		lock (_lock)
		{
			if (_disposed || !Read() || _newer)
			{
				return;
			}

			var now = Now;
			if (!_askedWho)
			{
				// friends removed in an earlier run, whose Undo was never taken: nothing is locked with them
				_askedWho = true;
				var gone = _entries.Values.Where(e => e.IsLive && !friends.Contains(e.FriendId)).Select(e => e.Say(LockWord.Over, now)).ToArray();
				changed = gone.Length > 0 && Keep(gone);
			}

			foreach (var (key, entry) in _entries.ToList())
			{
				var next = entry;
				if (next.Due && _queued.GetValueOrDefault(key) is var no && no == next.Mine.No + 1 && !_inbox.HasOutgoing(To(next)))
				{
					next = next with { Due = false, SentAt = now }; // with the relay
				}
				else if (!next.Due && !next.IsSeen && friends.Contains(next.FriendId) && now - next.SentAt >= AgainAfter.TotalMilliseconds)
				{
					next = next with { Due = true };
					_queued.Remove(key);
				}

				if (next.Due && _queued.GetValueOrDefault(key) != next.Mine.No + 1 && _inbox.SendLock(To(next), next.Word()))
				{
					_queued[key] = next.Mine.No + 1; // 0 is "none": a counter can be 0
				}

				if (!ReferenceEquals(next, entry))
				{
					_entries[key] = next;
					changed = true;
				}
			}

			foreach (var old in _entries.Where(e => !e.Value.IsLive && !e.Value.Due && now - Math.Max(e.Value.Mine.At, Math.Min(e.Value.Theirs.At, now)) > Remember.TotalMilliseconds).Select(e => e.Key).ToList())
			{
				_entries.Remove(old);
				changed = true;
			}

			if (changed)
			{
				_store.Save([.. _entries.Values]); // what was sent: lost, it is sent once more
			}
		}
	}

	private static InboxAddress To(LockEntry entry) => InboxAddress.TryParse(entry.Friend)!;

	private void Sent()
	{
		Look();
		Raise(() => Changed?.Invoke());
	}

	private void Raise(Action what)
	{
		try
		{
			what();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_log?.LogWarning("[watch lock] a listener failed: {Kind}", ex.GetType().Name);
		}
	}

	// ---- the file; all with the lock held

	private string? Blocked() => !Read() ? NotSavedText : _newer ? NewerText : null;

	private bool Read()
	{
		if (_read)
		{
			return true;
		}

		var load = _store.Read();
		if (load.Busy)
		{
			return false;
		}

		(_read, _newer) = (true, load.Newer);
		foreach (var entry in load.Entries.Where(e => InboxAddress.TryParse(e.Friend)?.Id == e.FriendId))
		{
			_entries[(entry.Id, entry.FriendId)] = entry;
		}

		return true;
	}

	/// <summary>Saves the changed entries with the rest; on a failure nothing is changed.</summary>
	private bool Keep(params LockEntry[] changed)
	{
		var before = changed.Select(e => ((e.Id, e.FriendId), _entries.GetValueOrDefault((e.Id, e.FriendId)))).ToList();
		foreach (var entry in changed)
		{
			_entries[(entry.Id, entry.FriendId)] = entry;
		}

		if (_store.Save([.. _entries.Values]))
		{
			return true;
		}

		foreach (var (key, old) in before)
		{
			if (old is null)
			{
				_entries.Remove(key);
			}
			else
			{
				_entries[key] = old;
			}
		}

		return false;
	}

	public void Dispose()
	{
		_timer?.Dispose();
		_inbox.Changed -= LookSoon;
		if (_inbox.TakesLock?.Target == this)
		{
			_inbox.TakesLock = null;
		}

		lock (_lock)
		{
			_disposed = true; // a look on another thread is done, and none begins
		}
	}
}
