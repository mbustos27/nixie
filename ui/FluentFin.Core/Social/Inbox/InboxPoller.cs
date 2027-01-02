
namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): when to ask the relay next. Two paces: <see cref="Fallback"/> (30 seconds, up to 5 minutes when it fails)
/// while the socket is down, and the slow one (30 minutes, up to 6 hours) that checks behind a socket that is up. A failure backs off
/// (design rule 5): double each time, and a relay's own Retry-After is never undercut (up to 6 hours). The other waits spread by up to 10% either way.
/// Sleep, standby and offline are the caller's: it stops <see cref="InboxLive"/> and starts it again on wake.
/// </summary>
public sealed class InboxSchedule(Func<double>? random = null, TimeSpan? normal = null, TimeSpan? longest = null)
{
	public static readonly TimeSpan Normal = TimeSpan.FromMinutes(30);
	public static readonly TimeSpan Longest = TimeSpan.FromHours(6);
	public static readonly TimeSpan FallbackPace = TimeSpan.FromSeconds(30);
	public static readonly TimeSpan FallbackLongest = TimeSpan.FromMinutes(5);
	private readonly Func<double> _random = random ?? Random.Shared.NextDouble;
	private readonly TimeSpan _normal = normal ?? Normal;
	private readonly TimeSpan _longest = longest ?? Longest;
	private int _failures;

	/// <summary>The pace while the socket is down.</summary>
	public static InboxSchedule Fallback(Func<double>? random = null) => new(random, FallbackPace, FallbackLongest);

	public int Failures => _failures;

	/// <summary>A good poll: back to the normal pace.</summary>
	public TimeSpan Succeeded()
	{
		_failures = 0;
		return Spread(_normal);
	}

	/// <summary>A failed poll: the wait doubles up to the longest, never under <paramref name="retryAfter"/>.</summary>
	public TimeSpan Failed(TimeSpan? retryAfter = null)
	{
		_failures = Math.Min(_failures + 1, 8);
		var wait = TimeSpan.FromTicks(Math.Min(_normal.Ticks << Math.Min(_failures, 4), _longest.Ticks));
		if (retryAfter is { } asked && asked > wait)
		{
			return asked > Longest ? Longest : asked; // no spread: a tenth less would be too soon
		}

		return Spread(wait);
	}

	/// <summary>After sleep or a return online: the next ask is the start-up one, at once.</summary>
	public void Reset() => _failures = 0;

	private TimeSpan Spread(TimeSpan wait) => wait * (0.9 + 0.2 * Math.Clamp(_random(), 0, 1));
}

/// <summary>
/// The packs already read, so the relay (or anyone who kept a copy) can't bring one back: a pack is refused when that sealing (<see cref="SealStamp"/>)
/// was seen, or when it was made longer ago than the relay keeps packs. So an entry is only needed for <see cref="Window"/>. Keep
/// <see cref="Entries"/> in the settings; they are hashes and times, no names.
/// </summary>
public sealed class InboxSeen(IEnumerable<KeyValuePair<string, DateTimeOffset>>? kept = null)
{
	/// <summary>The relay's 30 days and a day for clocks that differ.</summary>
	public static readonly TimeSpan Window = TimeSpan.FromDays(31);

	public const int Max = 5000;

	private static readonly TimeSpan Ahead = TimeSpan.FromDays(1);
	private readonly Dictionary<string, DateTimeOffset> _entries = Kept(kept);

	/// <summary>A copy to keep.</summary>
	public IReadOnlyDictionary<string, DateTimeOffset> Entries
	{
		get
		{
			lock (_entries)
			{
				return new Dictionary<string, DateTimeOffset>(_entries);
			}
		}
	}

	/// <summary>True the first time a pack in its time window comes; false for a repeat, an old one, or one dated over a day ahead.</summary>
	public bool TryAdd(SealStamp stamp, DateTimeOffset now)
	{
		lock (_entries)
		{
			foreach (var old in _entries.Where(e => now - e.Value > Window).Select(e => e.Key).ToList())
			{
				_entries.Remove(old);
			}

			if (now - stamp.At > Window || stamp.At - now > Ahead || !_entries.TryAdd(stamp.Id, stamp.At))
			{
				return false;
			}

			if (_entries.Count > Max)
			{
				_entries.Remove(_entries.MinBy(e => e.Value).Key);
			}

			return true;
		}
	}

	/// <summary>Forgets a pack that couldn't be saved after all, so it counts as new when it comes again.</summary>
	internal void Remove(SealStamp stamp)
	{
		lock (_entries)
		{
			_entries.Remove(stamp.Id);
		}
	}

	private static Dictionary<string, DateTimeOffset> Kept(IEnumerable<KeyValuePair<string, DateTimeOffset>>? kept)
	{
		var entries = new Dictionary<string, DateTimeOffset>();
		foreach (var (key, at) in (kept ?? []).Take(Max))
		{
			entries[key] = at;
		}

		return entries;
	}
}

/// <summary>One thing a friend sent: a suggestion pack, or a watch code (<see cref="WatchInvite"/> or a direct invite's answer).</summary>
public sealed record InboxArrival(InboxAddress From, SuggestionPack? Pack, string? WatchCode)
{
	/// <summary>1.23: a word about a watch invite, when that is what came.</summary>
	public WatchNote? Note { get; init; }

	/// <summary>1.26: a word about a Watch together lock.</summary>
	public Locks.LockWord? Lock { get; init; }
}

/// <summary>What became of one pack from the relay. All but <see cref="NotSaved"/> are deleted there.</summary>
public enum InboxTaken
{
	Kept,

	/// <summary>A stranger's, a forgery, junk, one that came before, or an invite that ran out.</summary>
	Dropped,

	/// <summary>An id already dealt with since Nixie started: it came by the socket and by a listing.</summary>
	Again,

	/// <summary>A <see cref="FriendHello"/>, handed to <see cref="FriendRequests"/>.</summary>
	Hello,

	/// <summary>Saving it failed: it stays on the relay and comes again.</summary>
	NotSaved,
}

/// <summary>What one poll did.</summary>
public sealed record InboxPollResult(IReadOnlyList<InboxArrival> Received, int Dropped, int Sent, int Waiting, InboxFailure Failure, TimeSpan NextIn);

/// <summary>How one half of a poll (sending, reading) ended.</summary>
public readonly record struct InboxStep(InboxFailure Failure, TimeSpan? RetryAfter, int Count, int Dropped)
{
	/// <summary>Sending: every box that took packs has them, and what still waits is for full ones. The relay gives a wait only to a sender over its own limit.</summary>
	public bool IsFullBox => Failure == InboxFailure.Busy && RetryAfter is null;
}

/// <summary>
/// Nixie 1.21 (friend inbox): the queue out and the box in. Outgoing packs wait in a queue until the relay takes them. Each incoming
/// pack is opened, kept if from a friend the user added, and taken off the relay either way. Packs come by a listing
/// (<see cref="ReadAsync"/>) or by the socket (<see cref="Take"/>), and one that comes both ways counts once. What is read is
/// deleted there, so every ask is for the whole box: a last id kept here would let one huge id from the relay hide all later packs. One the relay
/// brings back is dropped (<see cref="InboxSeen"/>). Opt-in: the caller doesn't run it unless the user turned the inbox on.
/// </summary>
public sealed class InboxPoller(InboxClient client, InboxIdentity me, Func<IReadOnlyList<InboxAddress>> friends, InboxSchedule schedule, Func<DateTimeOffset>? now = null, InboxSeen? seen = null,
	FriendRequests? requests = null)
{
	/// <summary>
	/// What waits for the relay, the oldest first. 1.23: it had no end. A friend whose box stays full (anyone can fill one), or a relay that can't
	/// be reached, kept every pack for as long as Nixie ran. No more than <see cref="MostPerFriend"/> wait for one friend (the oldest goes), and a
	/// watch invite or answer goes when it has run out: nobody could join it.
	/// </summary>
	private readonly List<Out> _outbox = [];
	private readonly Lock _outLock = new();

	/// <summary>The most that waits for one friend.</summary>
	public const int MostPerFriend = 50;

	private sealed class Out(InboxAddress to, string text, DateTimeOffset? until)
	{
		public InboxAddress To { get; } = to;

		public string Sealed { get; } = text;

		/// <summary>When it is no use any more, or null for what keeps (a suggestion, a word about an invite).</summary>
		public DateTimeOffset? Until { get; } = until;
	}
	private readonly Lock _gate = new();
	private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.UtcNow);
	private const int MostIds = 1000;
	private const int MostPages = 4; // the relay's 200 places
	private readonly HashSet<long> _done = [];
	private readonly Queue<long> _doneOrder = new();

	/// <summary>The packs already read: keep its entries (settings) and pass them back to the next poller.</summary>
	public InboxSeen Seen { get; } = seen ?? new InboxSeen();

	/// <summary>1.23: what is queued for friends and not yet taken by the relay.</summary>
	public int Outgoing
	{
		get
		{
			lock (_outLock)
			{
				return _outbox.Count;
			}
		}
	}

	/// <summary>1.23: what is queued for this friend and not yet taken by the relay. Another friend's full box keeps only that friend's packs waiting.</summary>
	public int OutgoingTo(InboxAddress to)
	{
		lock (_outLock)
		{
			return _outbox.Count(p => p.To.BoxHash == to.BoxHash);
		}
	}

	public int Waiting => Outgoing + (requests?.Due().Count ?? 0);

	internal FriendRequests? Requests => requests;

	/// <summary>1.21.1: the relay turned down a pack for this friend for good. It is out of the queue.</summary>
	public event Action<InboxAddress>? Refused;

	/// <summary>Queues a pack; false when it can't be sealed under the relay's size.</summary>
	public bool Enqueue(InboxAddress to, SuggestionPack pack) => Queue(to, SealedPack.Seal(pack, me, to, _now()));

	/// <summary>Queues a watch invite, or a direct invite's answer; false when it isn't one.</summary>
	public bool EnqueueWatch(InboxAddress to, string code) =>
		Queue(to, SealedPack.SealWatch(code, me, to, _now()), WatchInvite.TryParse(code, allowLoopback: true)?.ExpiresAt ?? _now() + WatchInvite.Lifetime); // an answer is to an invite, and none Nixie makes lasts longer

	/// <summary>1.23: queues a word about a watch invite; false when it isn't one.</summary>
	public bool EnqueueNote(InboxAddress to, WatchNote note) => Queue(to, SealedPack.SealNote(note, me, to, _now()));

	/// <summary>1.26: queues a word about a Watch together lock; false when it isn't one.</summary>
	public bool EnqueueLock(InboxAddress to, Locks.LockWord word) => Queue(to, SealedPack.SealLock(word, me, to, _now()));

	private bool Queue(InboxAddress to, string? text, DateTimeOffset? until = null)
	{
		if (text is null)
		{
			return false;
		}

		lock (_outLock)
		{
			DropRunOut();
			_outbox.Add(new Out(to, text, until));
			for (var over = _outbox.Count(p => p.To.BoxHash == to.BoxHash) - MostPerFriend; over > 0; over--)
			{
				_outbox.RemoveAt(_outbox.FindIndex(p => p.To.BoxHash == to.BoxHash)); // the oldest for this friend
			}
		}

		return true;
	}

	/// <summary>Call with <see cref="_outLock"/> held.</summary>
	private void DropRunOut()
	{
		var now = _now();
		_outbox.RemoveAll(p => p.Until is { } until && now >= until);
	}

	/// <summary>Sends the hellos and the queue until it is empty or the relay says wait. A full box (anyone can fill one) keeps its packs waiting, behind the others. One caller at a time.</summary>
	public async Task<InboxStep> SendAsync(CancellationToken ct = default)
	{
		var sent = 0;
		var full = new HashSet<string>();
		var failed = false;
		foreach (var (to, hello) in requests?.Due() ?? [])
		{
			var put = await client.PutAsync(to, FriendHello.Seal(hello, me, to, _now()), ct).ConfigureAwait(false);
			if (put.IsOk)
			{
				requests!.HelloSent(to, hello);
				sent++;
			}
			else if (put is { Failure: InboxFailure.Busy, RetryAfter: null })
			{
				full.Add(to.BoxHash);
			}
			else if (put.Failure == InboxFailure.Failed)
			{
				failed = true; // it stays due, for a later try
			}
			else
			{
				return new InboxStep(put.Failure, put.RetryAfter, sent, 0);
			}
		}

		Out[] waiting;
		lock (_outLock)
		{
			DropRunOut();
			waiting = [.. _outbox];
		}

		foreach (var next in waiting)
		{
			if (full.Contains(next.To.BoxHash))
			{
				continue; // it waits where it is, in its friend's order
			}

			lock (_outLock)
			{
				if (!_outbox.Contains(next))
				{
					continue; // it went meanwhile (too many for this friend)
				}
			}

			var put = await client.PutAsync(next.To, next.Sealed, ct).ConfigureAwait(false);
			if (put is { Failure: InboxFailure.Busy, RetryAfter: null })
			{
				full.Add(next.To.BoxHash);
				continue;
			}

			if (!put.IsOk && put.Failure != InboxFailure.Failed)
			{
				return new InboxStep(put.Failure, put.RetryAfter, sent, 0);
			}

			lock (_outLock)
			{
				_outbox.Remove(next); // taken, or one the relay won't take (too large, a bad box): not tried again
			}

			sent += put.IsOk ? 1 : 0;
			if (!put.IsOk)
			{
				Refused?.Invoke(next.To);
			}
		}

		return new InboxStep(failed ? InboxFailure.Failed : full.Count > 0 ? InboxFailure.Busy : InboxFailure.None, null, sent, 0);
	}

	/// <summary>
	/// Lists the box (up to 50 packs), hands each friend's one to <paramref name="received"/>, and deletes what it read. When <paramref name="received"/>
	/// throws, that pack stays; the rest of the box is then read past it, so packs that can't be saved don't hide the others.
	/// </summary>
	public async Task<InboxStep> ReadAsync(Action<InboxArrival> received, CancellationToken ct = default)
	{
		int count = 0, dropped = 0;
		long after = 0;
		for (var page = 0; page < MostPages; page++)
		{
			var list = await client.ListAsync(after, ct).ConfigureAwait(false);
			if (!list.IsOk)
			{
				return new InboxStep(list.Failure, list.RetryAfter, count, dropped);
			}

			var kept = false;
			foreach (var row in list.Value!)
			{
				after = Math.Max(after, row.Id);
				var taken = Take(row, received);
				count += taken == InboxTaken.Kept ? 1 : 0;
				dropped += taken == InboxTaken.Dropped ? 1 : 0;
				if (taken == InboxTaken.NotSaved)
				{
					kept = true;
					continue;
				}

				await client.DeleteAsync(row.Id, ct).ConfigureAwait(false); // if the delete is lost, the next read tries again
			}

			if (!kept || list.Value.Count < InboxClient.MaxRows)
			{
				break;
			}
		}

		return new InboxStep(InboxFailure.None, null, count, dropped);
	}

	/// <summary>Opens one pack and hands it on. Never throws: a <paramref name="received"/> that does means <see cref="InboxTaken.NotSaved"/>.</summary>
	public InboxTaken Take(InboxPackRow row, Action<InboxArrival> received)
	{
		lock (_gate)
		{
			if (_done.Contains(row.Id))
			{
				return InboxTaken.Again;
			}

			if (requests is not null && FriendHello.Open(row.Body, me) is { } hello)
			{
				requests.Received(hello.From, hello.Hello, hello.At);
				Done(row.Id);
				return InboxTaken.Hello;
			}

			var opened = SealedPack.Open(row.Body, me, friends());
			if (!opened.IsOk || !Seen.TryAdd(opened.Stamp!, _now()) || (opened.WatchCode is { } code && WatchInvite.TryParse(code)?.IsExpired(_now()) == true))
			{
				Done(row.Id);
				return InboxTaken.Dropped;
			}

			try
			{
				received(new InboxArrival(opened.From!, opened.Pack, opened.WatchCode) { Note = opened.Note, Lock = opened.Lock });
			}
			catch (Exception)
			{
				Seen.Remove(opened.Stamp!);
				return InboxTaken.NotSaved;
			}

			Done(row.Id);
			return InboxTaken.Kept;
		}
	}

	private void Done(long id)
	{
		_done.Add(id);
		_doneOrder.Enqueue(id);
		if (_doneOrder.Count > MostIds)
		{
			_done.Remove(_doneOrder.Dequeue());
		}
	}

	/// <summary>One whole poll: the queue out, then the box in.</summary>
	public async Task<InboxPollResult> PollAsync(CancellationToken ct = default)
	{
		var received = new List<InboxArrival>();
		var step = await SendAsync(ct).ConfigureAwait(false);
		var sent = step.Count;
		if (step.Failure == InboxFailure.None || step.IsFullBox)
		{
			step = await ReadAsync(received.Add, ct).ConfigureAwait(false);
		}

		var next = step.Failure == InboxFailure.None ? schedule.Succeeded() : schedule.Failed(step.RetryAfter);
		return new InboxPollResult(received, step.Dropped, sent, Waiting, step.Failure, next);
	}
}
