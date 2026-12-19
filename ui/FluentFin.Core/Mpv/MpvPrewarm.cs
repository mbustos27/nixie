using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Mpv;

/// <summary>
/// fluentfin-mpv (startup-perf): once signed in, when the first item, season or episode page is shown (Nixie 1.16: not at Home), with the mpv player selected, the backend is started and connected in the
/// background with <c>prewarm</c> (docs/BRIDGE.md §3, §4), so pressing Play skips both (measured on a real server: backend
/// start ~0.24 s + connect ~0.5 s). With FluentFin's own player controls it is only started: their in-process mpv is made at
/// the first play, which connects (<see cref="IMpvVideoSurface.CanConnectAhead"/>). Idle, the backend holds no video window of mpv's (no input queues attached to FluentFin's,
/// no GPU surface) and has made no request but the connect's user check; it reports nothing. A crash while idle is harmless:
/// there is no play session to report (§6), and the next play starts it again. Signing out cancels a pre-warm in flight and
/// shuts the backend down, so no process keeps the login the sign-out revokes; the next sign-in pre-warms again, as whoever
/// signed in. Closing FluentFin cancels it (<see cref="Cancel"/>); the close shuts the backend down. Never throws.
/// </summary>
public sealed class MpvPrewarm(IMpvBackend backend, ISettings settings, ILogger<MpvPrewarm> logger)
{
	private readonly Lock _lock = new();
	private CancellationTokenSource? _cts;
	private Task _current = Task.CompletedTask;
	private bool _closed;
	private bool _watching;
	private bool _played;
	private bool _armed;
	private CancellationTokenSource? _idle;

	/// <summary>
	/// Nixie 1.16 (optimization, stage 0b): how long after a play ends, with nothing played since, the backend is shut down and
	/// started ahead again. With FluentFin's controls the mpv inside Nixie lives as long as the backend (docs/BRIDGE.md, attached
	/// mode): after one play it kept about 100 MB (its video output, shaders, the decoder's buffers) for as long as Nixie ran. The
	/// next Play makes them again (about 0.75 s, the pre-warm's own measure). Zero or less: never.
	/// </summary>
	public TimeSpan IdleRelease { get; set; } = TimeSpan.FromSeconds(90);

	/// <summary>True while a player page is open (the app sets it): a page showing the end of a play is not left without its mpv.</summary>
	public Func<bool> PlayerOpen { get; set; } = () => false;

	/// <summary>How long after sign-in it starts: the home page's first requests go first.</summary>
	public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>Who to connect as: FluentFin's login when it is asked for (null = nobody signed in).</summary>
	public Func<BridgeIdentity?> Identity { get; set; } = () => MpvIdentity.FromSession(settings);

	/// <summary>The latest pre-warm, or the shutdown of a sign-out; completes, never faults.</summary>
	public Task Current
	{
		get
		{
			lock (_lock)
			{
				return _current;
			}
		}
	}

	/// <summary>
	/// FluentFin signed in (its shell is shown). Nixie 1.16 (optimization, memory): this only arms the pre-warm. The Python backend
	/// (about 25 MB at Home) is started when the first item, season or episode page is shown (<see cref="ItemPageOpened"/>), the
	/// first screen where Play is one click away; Home idle carries no backend. A Play with no pre-warm starts it itself (cold start).
	/// </summary>
	public void SignedIn()
	{
		Watch();
		lock (_lock)
		{
			_armed = true;
		}
	}

	/// <summary>
	/// An item, season or episode page was shown (the shell reports it): if armed, pre-warm the backend as the signed-in login, if the
	/// mpv player is selected. Later pages and a backend already started change nothing.
	/// </summary>
	public void ItemPageOpened()
	{
		try
		{
			lock (_lock)
			{
				if (!_armed || _closed)
				{
					return;
				}
			}

			if (settings.MediaPlayer != MediaPlayerType.Mpv)
			{
				logger.LogInformation("Not pre-warming the mpv backend: the selected player is {Player}", settings.MediaPlayer);
				return;
			}

			if (Identity() is not { } identity)
			{
				logger.LogInformation("Not pre-warming the mpv backend: nobody is signed in");
				return;
			}

			lock (_lock)
			{
				if (_closed || !_armed)
				{
					return;
				}

				_armed = false;
				_cts?.Cancel();
				var cts = _cts = new CancellationTokenSource();
				var previous = _current;
				// off the caller's thread (the UI thread): starting the process and reading its pipes happen there
				_current = Task.Run(() => PrewarmAfterAsync(previous, identity, cts.Token));
			}
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Pre-warming the mpv backend failed");
		}
	}

	/// <summary>
	/// FluentFin is signing out (its shell is left, before the token is revoked): a pre-warm in flight is cancelled and the
	/// backend shut down in the background (bounded, docs/BRIDGE.md §3). Its playback was already stopped and reported by
	/// <see cref="MpvPlaybackService.StopForSignOutAsync"/>.
	/// </summary>
	public void SignedOut()
	{
		lock (_lock)
		{
			_idle?.Cancel();
			_played = false;
			_armed = false;
			_cts?.Cancel();
			_cts = null;
			if (!_closed)
			{
				var previous = _current;
				_current = Task.Run(() => ShutDownAfterAsync(previous));
			}
		}
	}

	/// <summary>FluentFin is closing: no pre-warm from now on, and one in flight is cancelled (the close shuts the backend down).</summary>
	public void Cancel(string reason)
	{
		lock (_lock)
		{
			_closed = true;
			_idle?.Cancel();
			if (_cts is { } cts)
			{
				logger.LogInformation("Cancelling the mpv backend's pre-warm: {Reason}", reason);
				cts.Cancel();
				_cts = null;
			}
		}
	}

	private void Watch()
	{
		lock (_lock)
		{
			if (_watching)
			{
				return;
			}

			_watching = true;
		}

		backend.Events.Subscribe(OnBackendEvent);
	}

	private void OnBackendEvent(BridgeEvent e)
	{
		if (e.Name != Bridge.Events.State)
		{
			return;
		}

		string? state = null;
		try
		{
			state = e.Data?["state"]?.GetValue<string>();
		}
		catch (Exception)
		{
			// a state this build can't read changes nothing
		}

		var active = state is Bridge.States.Opening or Bridge.States.Playing or Bridge.States.Paused;
		lock (_lock)
		{
			_idle?.Cancel();
			_idle = null;
			if (active)
			{
				_played = true;
				return;
			}

			if (!_played || _closed || IdleRelease <= TimeSpan.Zero)
			{
				return;
			}

			var cts = _idle = new CancellationTokenSource();
			_ = Task.Run(() => ReleaseAfterAsync(cts.Token));
		}
	}

	private async Task ReleaseAfterAsync(CancellationToken cancellationToken)
	{
		try
		{
			await Task.Delay(IdleRelease, cancellationToken);
			while (PlayerOpen())
			{
				await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
			}

			if (backend.LastState is { IsActive: true })
			{
				return;
			}

			lock (_lock)
			{
				if (_closed || cancellationToken.IsCancellationRequested)
				{
					return;
				}

				_played = false;
			}

			logger.LogInformation("[memory] nothing played for {Seconds} s: ending the mpv backend and the mpv inside Nixie; the next Play starts them again", (int)IdleRelease.TotalSeconds);
			await backend.ShutdownAsync();
			SignedIn(); // armed again: the next item page started ahead the backend for the Play after it
		}
		catch (OperationCanceledException)
		{
			// a play began, or Nixie is closing
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Ending the idle mpv backend failed");
		}
	}

	private async Task PrewarmAfterAsync(Task previous, BridgeIdentity identity, CancellationToken cancellationToken)
	{
		// a sign-out's shutdown first: whatever it is shutting down is not this login's
		await Quietly(previous);
		try
		{
			await Task.Delay(Delay, cancellationToken);
			if (backend.LastState is { IsActive: true })
			{
				logger.LogInformation("Not pre-warming the mpv backend: it is playing");
				return;
			}

			var watch = System.Diagnostics.Stopwatch.StartNew();
			logger.LogInformation("Pre-warming the mpv backend for {Identity} (backend {Status})", identity, backend.Status.State);
			await backend.PrewarmAsync(identity, cancellationToken);
			logger.LogInformation("[perf] the mpv backend is pre-warmed ({Ms} ms): Play skips its start{Connect}", watch.ElapsedMilliseconds,
				backend.Status.MpvVersion is null ? "" : " and connect");
		}
		catch (Exception ex) when (cancellationToken.IsCancellationRequested)
		{
			// a start cancelled while it waited for hello fails as a BridgeException, not as a cancellation
			logger.LogInformation("The mpv backend's pre-warm was cancelled ({Error})", BridgeRedaction.Redact(ex.Message));
		}
		catch (Exception ex)
		{
			// as text, redacted: a failure's message may quote a request (docs/BRIDGE.md §1)
			logger.LogWarning("Pre-warming the mpv backend failed; Play starts it instead: {Error}", BridgeRedaction.Redact(ex.Message));
		}
	}

	private async Task ShutDownAfterAsync(Task previous)
	{
		await Quietly(previous);
		try
		{
			if (backend.Status.State is MpvBackendState.Running or MpvBackendState.Starting)
			{
				logger.LogInformation("Signing out: shutting the mpv backend down (the login it holds is about to be revoked)");
				await backend.ShutdownAsync();
			}
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Shutting the mpv backend down for the sign-out failed");
		}
	}

	private static async Task Quietly(Task task)
	{
		try
		{
			await task;
		}
		catch
		{
			// logged where it ran
		}
	}
}
