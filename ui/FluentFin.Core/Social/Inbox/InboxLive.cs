using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Inbox;

/// <summary>How packs are arriving now.</summary>
public enum InboxLiveState
{
	Stopped,

	/// <summary>The socket is down: the box is asked every 30 seconds.</summary>
	Polling,

	/// <summary>The socket is up: packs arrive as they are written.</summary>
	Live,
}

/// <summary>
/// Nixie 1.21 (friend inbox): the inbox while it is on. Two loops:
/// <list type="bullet">
/// <item><b>The socket</b> gives packs as they are written. When it ends it is dialed again after 1, 2, 4… up to 60 seconds
/// (±20%, never under the relay's Retry-After; 5 minutes after a refusal, which is a wrong clock or key).</item>
/// <item><b>The poll</b> sends the queue as soon as something is in it, and reads the box: at the start, at once when the socket drops,
/// every 30 seconds while it is down, and every 30 minutes behind one that is up. Sending and reading wait apart, so a relay that
/// says "slow down" to a sender still delivers.</item>
/// </list>
/// <paramref name="received"/> is called on a background thread, one item at a time; the pack is taken off the relay after it returns.
/// The caller starts it only when the user turned the inbox on, and stops it on sleep, offline and close (design rule 5). It can start again.
/// </summary>
public sealed class InboxLive(InboxPoller poller, IInboxSocket socket, Action<InboxArrival> received, ILogger? log = null) : IAsyncDisposable
{
	internal static readonly TimeSpan MostBackoff = TimeSpan.FromSeconds(60);
	internal static readonly TimeSpan AfterRefusal = TimeSpan.FromMinutes(5);
	internal static readonly TimeSpan SteadyFor = TimeSpan.FromSeconds(60);

	private readonly Lock _gate = new();
	private readonly SemaphoreSlim _wake = new(0, 1);
	private CancellationTokenSource? _stop;
	private Task _loops = Task.CompletedTask;
	private int _state;
	private volatile bool _readNow;
	private volatile bool _sendNow;

	internal TimeProvider Time { get; init; } = TimeProvider.System;

	/// <summary>0 to 1: where in its spread a wait falls (tests).</summary>
	internal Func<double> Jitter { get; init; } = Random.Shared.NextDouble;

	public InboxLiveState State => (InboxLiveState)Volatile.Read(ref _state);

	/// <summary>Raised on a background thread when <see cref="State"/> changes.</summary>
	public event Action<InboxLiveState>? StateChanged;

	public void Start()
	{
		lock (_gate)
		{
			if (_stop is not null)
			{
				return;
			}

			_stop = new CancellationTokenSource();
			var ct = _stop.Token;
			_readNow = true;
			if (poller.Requests is { } requests)
			{
				requests.HelloDue += SendNow; // an "I added you" goes out at once
			}

			Become(InboxLiveState.Polling);
			_loops = Task.WhenAll(Task.Run(() => GuardAsync(SocketLoopAsync, ct)), Task.Run(() => GuardAsync(PollLoopAsync, ct)));
		}
	}

	/// <summary>Closes the socket and stops asking. What is queued stays queued.</summary>
	public async Task StopAsync()
	{
		CancellationTokenSource? stop;
		Task loops;
		lock (_gate)
		{
			stop = _stop;
			loops = _loops;
		}

		if (stop is null)
		{
			return;
		}

		await stop.CancelAsync().ConfigureAwait(false);
		await loops.ConfigureAwait(false);
		lock (_gate)
		{
			if (_stop != stop)
			{
				return; // another StopAsync got here first
			}

			_stop = null;
			if (poller.Requests is { } requests)
			{
				requests.HelloDue -= SendNow;
			}

			Become(InboxLiveState.Stopped);
		}

		stop.Dispose();
	}

	public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

	/// <summary>Sends a suggestion now; false when it can't be sealed.</summary>
	public bool Send(InboxAddress to, SuggestionPack pack) => Woken(poller.Enqueue(to, pack));

	/// <summary>Sends a watch invite, or a direct invite's answer, now; false when it isn't one.</summary>
	public bool SendWatch(InboxAddress to, string code) => Woken(poller.EnqueueWatch(to, code));

	/// <summary>1.23: a word about a watch invite ("not now", "through the room", "it's off").</summary>
	public bool SendNote(InboxAddress to, WatchNote note) => Woken(poller.EnqueueNote(to, note));

	/// <summary>1.26: a word about a Watch together lock.</summary>
	public bool SendLock(InboxAddress to, Locks.LockWord word) => Woken(poller.EnqueueLock(to, word));

	private bool Woken(bool queued)
	{
		if (queued)
		{
			SendNow();
		}

		return queued;
	}

	private void SendNow()
	{
		_sendNow = true;
		Wake();
	}

	private async Task GuardAsync(Func<CancellationToken, Task> loop, CancellationToken ct)
	{
		try
		{
			await loop(ct).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
		}
		catch (Exception ex)
		{
			log?.LogWarning("[inbox] a loop stopped ({Error})", ex.GetType().Name);
		}
	}

	private async Task SocketLoopAsync(CancellationToken ct)
	{
		var tries = 0;
		while (true)
		{
			var open = await socket.OpenAsync(ct).ConfigureAwait(false);
			TimeSpan wait;
			if (open.Value is { } connection)
			{
				var since = Time.GetTimestamp();
				await using (connection.ConfigureAwait(false))
				{
					Become(InboxLiveState.Live);
					while (await connection.ReadAsync(ct).ConfigureAwait(false) is { } row)
					{
						if (poller.Take(row, received) != InboxTaken.NotSaved)
						{
							await connection.ReadDoneAsync(row.Id, ct).ConfigureAwait(false);
						}
						else
						{
							log?.LogWarning("[inbox] a pack couldn't be saved; it waits on the relay");
						}
					}
				}

				ct.ThrowIfCancellationRequested();
				_readNow = true; // what was written while nothing listened
				Become(InboxLiveState.Polling);
				Wake();
				tries = Time.GetElapsedTime(since) >= SteadyFor ? 1 : tries + 1;
				wait = Backoff(tries, Jitter());
				log?.LogDebug("[inbox] the socket closed; again in {Seconds:0} s", wait.TotalSeconds);
			}
			else
			{
				tries++;
				wait = open.Failure == InboxFailure.Refused ? AfterRefusal : Backoff(tries, Jitter());
				wait = open.RetryAfter is { } asked && asked > wait ? (asked > InboxSchedule.Longest ? InboxSchedule.Longest : asked) : wait; // a wait of months would end this loop
			}

			await Task.Delay(wait, Time, ct).ConfigureAwait(false);
		}
	}

	/// <summary>1, 2, 4… up to 60 seconds, ±20%.</summary>
	internal static TimeSpan Backoff(int tries, double jitter) =>
		TimeSpan.FromSeconds(Math.Min(MostBackoff.TotalSeconds, Math.Pow(2, Math.Clamp(tries, 1, 16) - 1)) * (0.8 + 0.4 * Math.Clamp(jitter, 0, 1)));

	private async Task PollLoopAsync(CancellationToken ct)
	{
		var sending = InboxSchedule.Fallback(Jitter);
		var down = InboxSchedule.Fallback(Jitter);
		var behind = new InboxSchedule(Jitter);
		var sendAt = Time.GetUtcNow();
		var readAt = sendAt;
		var onlyFull = false; // what waits is for full boxes: anything else still goes out at once
		while (true)
		{
			if (poller.Waiting > 0 && (Time.GetUtcNow() >= sendAt || (onlyFull && _sendNow)))
			{
				_sendNow = false;
				var sent = await poller.SendAsync(ct).ConfigureAwait(false);
				sendAt = Time.GetUtcNow();
				onlyFull = sent.IsFullBox;
				if (sent.Failure == InboxFailure.None)
				{
					sending.Succeeded();
				}
				else
				{
					sendAt += sending.Failed(sent.RetryAfter);
				}
			}

			if (_readNow || Time.GetUtcNow() >= readAt)
			{
				_readNow = false;
				var read = await poller.ReadAsync(received, ct).ConfigureAwait(false);
				var pace = State == InboxLiveState.Live ? behind : down;
				readAt = Time.GetUtcNow() + (read.Failure == InboxFailure.None ? pace.Succeeded() : pace.Failed(read.RetryAfter));
			}

			if (_readNow)
			{
				continue; // the socket dropped meanwhile
			}

			var now = Time.GetUtcNow();
			var until = poller.Waiting > 0 && sendAt < readAt ? sendAt : readAt;
			if (until > now)
			{
				await WaitAsync(until - now, ct).ConfigureAwait(false);
			}
		}
	}

	/// <summary>Waits for the time or a <see cref="Wake"/>, whichever is first.</summary>
	private async Task WaitAsync(TimeSpan wait, CancellationToken ct)
	{
		using var timer = new CancellationTokenSource(wait, Time);
		using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token);
		try
		{
			await _wake.WaitAsync(either.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			// the time came
		}
	}

	private void Wake()
	{
		try
		{
			_wake.Release();
		}
		catch (SemaphoreFullException)
		{
			// already woken
		}
	}

	private void Become(InboxLiveState state)
	{
		if (Interlocked.Exchange(ref _state, (int)state) != (int)state)
		{
			StateChanged?.Invoke(state);
		}
	}
}
