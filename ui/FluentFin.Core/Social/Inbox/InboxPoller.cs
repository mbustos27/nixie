namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): when to ask the relay next. Slow by design (the free plan's 100,000 requests a day, docs/FRIEND-INBOX.md):
/// 30 minutes, once more on start, never faster. A failure backs off (design rule 5): double each time up to 6 hours, and a
/// relay's own Retry-After is never undercut. A spread of up to 10% either way keeps 1,000 PCs from asking in the same second.
/// Sleep, standby and offline are the caller's: it stops asking and calls <see cref="Reset"/> on wake.
/// </summary>
public sealed class InboxSchedule(Func<double>? random = null)
{
	public static readonly TimeSpan Normal = TimeSpan.FromMinutes(30);
	public static readonly TimeSpan Longest = TimeSpan.FromHours(6);
	private readonly Func<double> _random = random ?? Random.Shared.NextDouble;
	private int _failures;

	public int Failures => _failures;

	/// <summary>A good poll: back to the normal pace, or to what the relay asked of a sender (<paramref name="retryAfter"/>) when that is longer.</summary>
	public TimeSpan Succeeded(TimeSpan? retryAfter = null)
	{
		_failures = 0;
		return Spread(retryAfter is { } asked && asked > Normal ? (asked > Longest ? Longest : asked) : Normal);
	}

	/// <summary>A failed poll: the wait doubles (30 min, 1 h, 2 h, 4 h, 6 h), never under <paramref name="retryAfter"/>.</summary>
	public TimeSpan Failed(TimeSpan? retryAfter = null)
	{
		_failures = Math.Min(_failures + 1, 8);
		var wait = TimeSpan.FromTicks(Math.Min(Normal.Ticks << Math.Min(_failures, 4), Longest.Ticks));
		if (retryAfter is { } asked && asked > wait)
		{
			wait = asked > Longest ? Longest : asked;
		}

		return Spread(wait);
	}

	/// <summary>After sleep or a return online: the next ask is the start-up one, at once.</summary>
	public void Reset() => _failures = 0;

	private TimeSpan Spread(TimeSpan wait) => wait * (0.9 + 0.2 * Math.Clamp(_random(), 0, 1));
}

/// <summary>
/// The packs already read, so the relay (or anyone who kept a copy) can't bring one back: a pack is refused when its sender and id were
/// seen, or when it was made longer ago than the relay keeps packs. So an entry is only needed for <see cref="Window"/>. Keep
/// <see cref="Entries"/> beside <see cref="InboxPoller.Since"/>; they are hashes and times, no names.
/// </summary>
public sealed class InboxSeen(IEnumerable<KeyValuePair<string, DateTimeOffset>>? kept = null)
{
	/// <summary>The relay's 30 days and a day for clocks that differ.</summary>
	public static readonly TimeSpan Window = TimeSpan.FromDays(31);

	public const int Max = 5000;

	private static readonly TimeSpan Ahead = TimeSpan.FromDays(1);
	private readonly Dictionary<string, DateTimeOffset> _entries = Kept(kept);

	public IReadOnlyDictionary<string, DateTimeOffset> Entries => _entries;

	/// <summary>True the first time a pack in its time window comes; false for a repeat, an old one, or one dated over a day ahead.</summary>
	public bool TryAdd(InboxAddress from, SuggestionPack pack, DateTimeOffset now)
	{
		foreach (var old in _entries.Where(e => now - e.Value > Window).Select(e => e.Key).ToList())
		{
			_entries.Remove(old);
		}

		if (now - pack.At > Window || pack.At - now > Ahead)
		{
			return false;
		}

		var key = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData([.. from.PublicKey, .. System.Text.Encoding.UTF8.GetBytes(pack.Id)]));
		if (!_entries.TryAdd(key, pack.At))
		{
			return false;
		}

		if (_entries.Count > Max)
		{
			_entries.Remove(_entries.MinBy(e => e.Value).Key);
		}

		return true;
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

/// <summary>What one poll did. A <see cref="InboxFailure.Busy"/> may still have read the box: a friend's full box only holds back what is for them.</summary>
public sealed record InboxPollResult(IReadOnlyList<(InboxAddress From, SuggestionPack Pack)> Received, int Dropped, int Sent, int Waiting, InboxFailure Failure, TimeSpan NextIn);

/// <summary>
/// Nixie 1.21 (friend inbox): one poll, batched. Outgoing packs wait in a queue and go out together on the tick (so the relay sees
/// a burst, not a trickle), then the box is read once (up to 50 packs) and each pack is opened, kept if from a friend the user added,
/// and deleted from the relay either way; one read before (<see cref="InboxSeen"/>) is dropped. The last pack id read is kept so the next ask starts after it. Opt-in: the caller doesn't
/// run it unless the user turned the inbox on.
/// </summary>
public sealed class InboxPoller(InboxClient client, InboxIdentity me, Func<IReadOnlyList<InboxAddress>> friends, InboxSchedule schedule, long since = 0, InboxSeen? seen = null)
{
	/// <summary>Boxes that may say "busy" in one poll before the rest waits: past that it is this sender's own limit.</summary>
	private const int MaxBusy = 3;

	private readonly Queue<(InboxAddress To, string Sealed)> _outbox = new();

	/// <summary>The last pack id read: keep it (settings) and pass it back to the next poller.</summary>
	public long Since { get; private set; } = since;

	/// <summary>The packs already read: keep its entries (settings) and pass them back to the next poller.</summary>
	public InboxSeen Seen { get; } = seen ?? new InboxSeen();

	public int Waiting => _outbox.Count;

	/// <summary>Queues a pack for the next tick; false when it can't be sealed under the relay's size.</summary>
	public bool Enqueue(InboxAddress to, SuggestionPack pack)
	{
		if (SealedPack.Seal(pack, me, to) is not { } text)
		{
			return false;
		}

		_outbox.Enqueue((to, text));
		return true;
	}

	public async Task<InboxPollResult> PollAsync(CancellationToken ct = default)
	{
		var sent = 0;
		var failure = InboxFailure.None;
		TimeSpan? retry = null;
		var busy = new HashSet<string>();
		for (var left = _outbox.Count; left > 0 && failure == InboxFailure.None && busy.Count < MaxBusy; left--)
		{
			var (to, text) = _outbox.Peek();
			if (busy.Contains(to.BoxHash))
			{
				_outbox.Enqueue(_outbox.Dequeue());
				continue;
			}

			var put = await client.PutAsync(to, text, ct);
			if (put.IsOk)
			{
				_outbox.Dequeue();
				sent++;
			}
			else if (put.Failure == InboxFailure.Failed)
			{
				_outbox.Dequeue(); // the relay won't take this one (too large, a bad box): not tried again
			}
			else if (put.Failure == InboxFailure.Busy)
			{
				// a full box (anyone can fill one) keeps its pack waiting, behind the others: it stops neither them nor reading this PC's box
				_outbox.Enqueue(_outbox.Dequeue());
				busy.Add(to.BoxHash);
				retry = put.RetryAfter > retry || retry is null ? put.RetryAfter : retry;
			}
			else
			{
				failure = put.Failure;
				retry = put.RetryAfter;
			}
		}

		var received = new List<(InboxAddress, SuggestionPack)>();
		var dropped = 0;
		if (failure == InboxFailure.None)
		{
			var list = await client.ListAsync(Since, ct);
			if (!list.IsOk)
			{
				failure = list.Failure;
				retry = list.RetryAfter;
			}
			else
			{
				var known = friends();
				foreach (var row in list.Value!)
				{
					var opened = SealedPack.Open(row.Body, me, known);
					if (opened.IsOk && Seen.TryAdd(opened.From!, opened.Pack!, client.Now))
					{
						received.Add((opened.From!, opened.Pack!));
					}
					else
					{
						dropped++;
					}

					// read or dropped, it leaves the relay; the id moves on even if the delete is lost (30 days sweeps it)
					Since = Math.Max(Since, row.Id);
					await client.DeleteAsync(row.Id, ct);
				}
			}
		}

		var next = failure == InboxFailure.None ? schedule.Succeeded(retry) : schedule.Failed(retry);
		if (failure == InboxFailure.None && busy.Count > 0)
		{
			failure = InboxFailure.Busy;
		}

		return new InboxPollResult(received, dropped, sent, _outbox.Count, failure, next);
	}
}
