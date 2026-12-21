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

	/// <summary>A good poll: back to the normal pace.</summary>
	public TimeSpan Succeeded()
	{
		_failures = 0;
		return Spread(Normal);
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

/// <summary>What one poll did.</summary>
public sealed record InboxPollResult(IReadOnlyList<(InboxAddress From, SuggestionPack Pack)> Received, int Dropped, int Sent, int Waiting, InboxFailure Failure, TimeSpan NextIn);

/// <summary>
/// Nixie 1.21 (friend inbox): one poll, batched. Outgoing packs wait in a queue and go out together on the tick (so the relay sees
/// a burst, not a trickle), then the box is read once (up to 50 packs) and each pack is opened, kept if from a friend the user added,
/// and deleted from the relay either way. The last pack id read is kept so the next ask starts after it. Opt-in: the caller doesn't
/// run it unless the user turned the inbox on.
/// </summary>
public sealed class InboxPoller(InboxClient client, InboxIdentity me, Func<IReadOnlyList<InboxAddress>> friends, InboxSchedule schedule, long since = 0)
{
	private readonly Queue<(InboxAddress To, string Sealed)> _outbox = new();

	/// <summary>The last pack id read: keep it (settings) and pass it back to the next poller.</summary>
	public long Since { get; private set; } = since;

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
		while (_outbox.Count > 0 && failure == InboxFailure.None)
		{
			var (to, text) = _outbox.Peek();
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
					if (opened.IsOk)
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

		var next = failure == InboxFailure.None ? schedule.Succeeded() : schedule.Failed(retry);
		return new InboxPollResult(received, dropped, sent, _outbox.Count, failure, next);
	}
}
