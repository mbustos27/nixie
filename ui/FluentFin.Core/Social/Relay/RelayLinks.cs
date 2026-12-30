using System.Text.Json;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Social.Relay;

public static class RelayText
{
	public const string Trying = "Could not connect directly. Connecting through the relay…";
	// 1.23: the relay's switch is the friend inbox's (there never was a "Friend sync's relay" switch to turn on)
	public const string Failed = "Could not connect directly or through the relay. Both of you need the friend inbox turned on. Make a new invite and try again.";
	public const string Lost = "The watch party ended: the relay lost your friend.";

	/// <summary>1.23: the friend's Nixie said it leaves (Leave, or Nixie closed), so nobody waits out the silence.</summary>
	public const string Left = "The watch party ended: your friend left.";

	public const string Joining = "Connecting through the relay…";
	public const string NeedsInboxToInvite = "Nixie's relay is only used while the friend inbox is on. Turn it on in Settings > Other devices, then invite again.";

	/// <summary>1.23: an invite for the relay's room, with the friend inbox off on this PC: nothing is contacted.</summary>
	public const string NeedsInbox = "This invite goes through Nixie's relay, which is only used while the friend inbox is on. Turn it on in Settings > Other devices, then join again.";
}

/// <summary>The waits of a relayed link. Tests shorten them.</summary>
public sealed record RelayTiming
{
	/// <summary>Nothing good from the friend for this long ends the party; a dropped socket is opened again meanwhile.</summary>
	public TimeSpan Idle { get; init; } = TimeSpan.FromSeconds(45);

	/// <summary>The first wait before opening the socket again; it doubles, up to <see cref="LongestRetry"/>.</summary>
	public TimeSpan Retry { get; init; } = TimeSpan.FromSeconds(1);

	public TimeSpan LongestRetry { get; init; } = TimeSpan.FromSeconds(10);

	/// <summary>An unchanged position is sent this often.</summary>
	public TimeSpan Repeat { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// One end of a relayed link: opens the room, says hello when the other side is there, passes messages, and opens the room again when the socket drops. The
/// messages are the direct link's (<see cref="LinkWire"/>), sealed by <see cref="RelayCipher"/>.
/// </summary>
internal sealed class RelayPeer : IDisposable
{
	public const int MaxFrame = 4096;
	private const string PeerIsHere = "{\"r\":\"peer\"}";
	private const string PeerIsGone = "{\"r\":\"gone\"}";
	private const string Ready = "{\"t\":\"ready\"}";

	private readonly Func<CancellationToken, Task<IRelaySocket>> _open;
	private readonly RelayCipher _cipher;
	private readonly string _name;
	private readonly TimeProvider _time;
	private readonly RelayTiming _timing;
	private readonly CancellationTokenSource _stop = new();
	private readonly SemaphoreSlim _write = new(1, 1);
	private IRelaySocket? _socket;
	private string? _helloName;
	private long _deadline;
	private int _ended;

	/// <param name="within">How long to wait for the friend the first time.</param>
	public RelayPeer(Func<CancellationToken, Task<IRelaySocket>> open, byte[] secret, bool host, string name, TimeSpan within, TimeProvider time, RelayTiming timing)
	{
		(_open, _cipher, _name, _time, _timing) = (open, new RelayCipher(secret, host), name, time, timing);
		Extend(within);
	}

	/// <summary>The friend's name once a frame of theirs has proved the keys; null until then.</summary>
	public string? FriendName { get; private set; }

	public event Action? Connected;

	/// <summary>It is over, and why in words when it isn't the usual. Raised once, not after <see cref="Dispose"/>.</summary>
	public event Action<string?>? Closed;

	public event Action<LinkState>? State;

	public event Action<PingSample>? Pinged;

	public event Action<string, JsonElement>? Heard;

	/// <summary>
	/// The party is on, and this socket or (by the relay's word, which ends nothing) the friend's has dropped: both are opened again by themselves
	/// until <see cref="RelayTiming.Idle"/> has passed. The friend's next good frame ends it.
	/// </summary>
	public bool IsAway { get; private set; }

	/// <summary>Opens the room. Nothing once disposed.</summary>
	public void Start()
	{
		if (Volatile.Read(ref _ended) == 0)
		{
			_ = Task.Run(RunAsync);
		}
	}

	internal TimeSpan Repeat => _timing.Repeat;

	/// <summary>How long leaving may take to say so.</summary>
	internal static readonly TimeSpan ByeWait = TimeSpan.FromMilliseconds(400);

	private void Extend(TimeSpan by) => Volatile.Write(ref _deadline, Environment.TickCount64 + (long)by.TotalMilliseconds);

	private TimeSpan Left => TimeSpan.FromMilliseconds(Math.Max(0, Volatile.Read(ref _deadline) - Environment.TickCount64));

	private async Task RunAsync()
	{
		var retry = _timing.Retry;
		try
		{
			while (!_stop.IsCancellationRequested && Left > TimeSpan.Zero)
			{
				try
				{
					using var opening = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
					opening.CancelAfter(Left);
					using var socket = await _open(opening.Token).ConfigureAwait(false);
					_socket = socket;
					if (await ReadAsync(socket).ConfigureAwait(false))
					{
						retry = _timing.Retry; // it worked for a while: the next try is quick again
					}
				}
				catch (RelayRefusedException)
				{
					break;
				}
				catch (Exception) when (!_stop.IsCancellationRequested)
				{
					// offline, a timeout, a dropped socket: opened again below while there is time left
				}
				finally
				{
					_socket = null;
					IsAway = FriendName is not null;
				}

				await Task.Delay(retry < Left ? retry : Left, _stop.Token).ConfigureAwait(false);
				retry = retry * 2 < _timing.LongestRetry ? retry * 2 : _timing.LongestRetry;
			}
		}
		catch (Exception)
		{
			// disposed while waiting
		}

		End(FriendName is null ? RelayText.Failed : RelayText.Lost);
	}

	/// <summary>Reads until the socket closes or the time is up. True when a good frame came.</summary>
	private async Task<bool> ReadAsync(IRelaySocket socket)
	{
		var good = false;
		while (true)
		{
			// one receive at a time, whatever the deadline does: a good frame moves it while this waits
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
			limit.CancelAfter(Left);
			if (await socket.ReceiveAsync(limit.Token).ConfigureAwait(false) is not { } frame)
			{
				return good;
			}

			good |= await OnFrameAsync(frame).ConfigureAwait(false);
		}
	}

	private async Task<bool> OnFrameAsync(string frame)
	{
		if (frame == PeerIsHere)
		{
			string hello;
			await _write.WaitAsync(_stop.Token).ConfigureAwait(false);
			try
			{
				hello = _cipher.Restart(_name);
				await SendNowAsync(hello).ConfigureAwait(false);
			}
			finally
			{
				_write.Release();
			}

			return false;
		}

		if (frame.StartsWith("H.", StringComparison.Ordinal))
		{
			await _write.WaitAsync(_stop.Token).ConfigureAwait(false);
			try
			{
				if (_cipher.TakeHello(frame) is { } name)
				{
					_helloName = name;
					await SendNowAsync(_cipher.Seal(Ready)!).ConfigureAwait(false);
				}
			}
			finally
			{
				_write.Release();
			}

			return false; // a hello could be an old one played back: only a frame under the new keys proves the friend
		}

		if (_cipher.Open(frame) is not { } json || LinkWire.Read(json) is not { } m)
		{
			IsAway |= frame == PeerIsGone && FriendName is not null;
			return false; // the relay's "gone", or junk
		}

		IsAway = false;
		Extend(_timing.Idle);
		if (FriendName is null)
		{
			FriendName = _helloName;
			Connected?.Invoke();
		}

		switch (m.Type)
		{
			case "ping" when LinkWire.TryPing(m.Body, out var sent):
				await SendAsync(LinkWire.Pong(sent, _time.GetUtcNow().UtcTicks)).ConfigureAwait(false);
				break;
			case "pong" when LinkWire.TryPong(m.Body, out var sent, out var remote):
				Pinged?.Invoke(new PingSample(TimeSpan.FromTicks(sent), TimeSpan.FromTicks(_time.GetUtcNow().UtcTicks), TimeSpan.FromTicks(remote)));
				break;
			case "state" when LinkWire.ReadState(m.Body) is { } state:
				State?.Invoke(state);
				break;
			case "bye": // 1.23: under the party's keys, so only the friend can say it (the relay's own "gone" ends nothing)
				End(RelayText.Left);
				break;
		}

		Heard?.Invoke(m.Type, m.Body);
		return true;
	}

	/// <summary>Sends one message; nothing happens while the friend or the socket is away (the next one says where things are). Never throws.</summary>
	public async Task SendAsync(string json)
	{
		try
		{
			await _write.WaitAsync(_stop.Token).ConfigureAwait(false);
			try
			{
				if (_cipher.Seal(json) is { } frame)
				{
					await SendNowAsync(frame).ConfigureAwait(false);
				}
			}
			finally
			{
				_write.Release();
			}
		}
		catch (Exception)
		{
			// the socket went: the reader sees it too, and opens it again
		}
	}

	private async Task SendNowAsync(string frame)
	{
		if (_socket is { } socket)
		{
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
			limit.CancelAfter(TimeSpan.FromSeconds(10));
			await socket.SendAsync(frame, limit.Token).ConfigureAwait(false);
		}
	}

	private void End(string? why)
	{
		if (Interlocked.Exchange(ref _ended, 1) == 0)
		{
			Closed?.Invoke(why);
		}
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _ended, 1) == 0 && FriendName is not null && _socket is { } socket)
		{
			// 1.23: a party that is on is left with a word, so the friend is told at once and not after 45 s of silence. Never waited for here: Leave runs
			// on the window's thread inside the party's lock, and a stalled socket would hold both for as long as the word is given
			_ = Task.Run(async () =>
			{
				try
				{
					await SendAsync(LinkWire.Bye()).WaitAsync(ByeWait).ConfigureAwait(false);
				}
				catch (Exception)
				{
					// the socket went first, or stalls: the friend's side waits out the silence, as before
				}
				finally
				{
					_stop.Cancel();
					socket.Dispose();
				}
			});
			return;
		}

		_stop.Cancel();
		_socket?.Dispose();
	}
}

/// <summary>The host's end of a relayed party.</summary>
public sealed class RelayHostLink : IHostLink
{
	private readonly RelayPeer _peer;
	private readonly RelayTiming _timing;
	private readonly TaskCompletionSource<bool> _in = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private LinkState? _last;

	public event Action<string, JsonElement>? Heard;

	public bool IsAway => _peer.IsAway;

	public Task SendAsync(string json) => _peer.SendAsync(json);

	internal RelayHostLink(RelayPeer peer, RelayTiming timing)
	{
		(_peer, _timing) = (peer, timing);
		peer.Heard += (type, body) => Heard?.Invoke(type, body);
		peer.Connected += () => _in.TrySetResult(true);
		peer.Closed += why =>
		{
			EndReason = why;
			_in.TrySetResult(false);
			Closed?.Invoke();
		};
		peer.Start();
	}

	public string? GuestName => _peer.FriendName;

	public string? EndReason { get; private set; }

	public event Action? Closed;

	public async Task<bool> AcceptAsync(CancellationToken cancel)
	{
		using var reg = cancel.Register(() => _in.TrySetResult(false));
		return await _in.Task.ConfigureAwait(false);
	}

	/// <summary>Sends where the host is; the relay carries every message, so one that says only "still playing on from there" goes out every <see cref="RelayTiming.Repeat"/>.</summary>
	public Task SendStateAsync(LinkState state)
	{
		if (IsAway)
		{
			_last = null; // nobody hears this one: the first after the friend is back is sent, whatever it says
			return _peer.SendAsync(LinkWire.State(state));
		}

		if (_last is { } last && IsExpected(last, state) && state.AtTicks - last.AtTicks < _timing.Repeat.Ticks)
		{
			return Task.CompletedTask;
		}

		_last = state;
		return _peer.SendAsync(LinkWire.State(state));
	}

	internal static bool IsExpected(LinkState last, LinkState now)
	{
		var moved = last.Paused ? 0 : (long)((now.AtTicks - last.AtTicks) * last.Speed);
		return last.Paused == now.Paused && last.TitleId == now.TitleId && last.Speed.Equals(now.Speed) && now.AtTicks >= last.AtTicks
			&& (last.Version, last.Epoch, last.Title, last.Unnamed, last.Hold, last.Ack) == (now.Version, now.Epoch, now.Title, now.Unnamed, now.Hold, now.Ack)
			&& Math.Abs(now.PositionTicks - last.PositionTicks - moved) < TimeSpan.TicksPerMillisecond * 250;
	}

	public void Dispose()
	{
		_peer.Dispose();
		_in.TrySetResult(false);
	}
}

/// <summary>The friend's end of a relayed party.</summary>
public sealed class RelayGuestLink : IGuestLink
{
	private readonly RelayPeer _peer;
	private readonly TimeProvider _time;
	private LinkState? _last;

	public event Action<string, JsonElement>? Heard;

	public bool IsAway => _peer.IsAway;

	public Task SendAsync(string json) => _peer.SendAsync(json);

	internal RelayGuestLink(RelayPeer peer, TimeProvider time)
	{
		(_peer, _time) = (peer, time);
		peer.Heard += (type, body) => Heard?.Invoke(type, body);
		peer.Connected += () => Connected?.Invoke();
		peer.State += s => HostState?.Invoke(s);
		peer.Pinged += p => Pinged?.Invoke(p);
		peer.Closed += why =>
		{
			EndReason = why;
			Closed?.Invoke();
		};
	}

	public bool IsConnected => _peer.FriendName is not null;

	public string? EndReason { get; private set; }

	public event Action<LinkState>? HostState;

	public event Action<PingSample>? Pinged;

	public event Action? Closed;

	public event Action? Connected;

	public void Start() => _peer.Start();

	public Task PingAsync(TimeProvider? time = null) => _peer.SendAsync(LinkWire.Ping((time ?? _time).GetUtcNow().UtcTicks));

	/// <summary>As <see cref="RelayHostLink.SendStateAsync"/>, when this side leads.</summary>
	public Task SendStateAsync(LinkState state)
	{
		if (!IsAway && _last is { } last && RelayHostLink.IsExpected(last, state) && state.AtTicks - last.AtTicks < Repeat.Ticks)
		{
			return Task.CompletedTask;
		}

		_last = IsAway ? null : state;
		return _peer.SendAsync(LinkWire.State(state));
	}

	private TimeSpan Repeat => _peer.Repeat;

	public void Dispose() => _peer.Dispose();
}
