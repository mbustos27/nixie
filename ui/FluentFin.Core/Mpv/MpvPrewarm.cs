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
			_signedIn = true;
			_itemPageSince = false;
		}
	}

	private bool _signedIn; // between SignedIn and SignedOut
	private bool _itemPageSince; // an item page was shown since the pre-warm was last armed: a backend started from Home stays

	/// <summary>
	/// An item, season or episode page was shown (the shell reports it): if armed, pre-warm the backend as the signed-in login, if the
	/// mpv player is selected. Later pages and a backend already started change nothing. A backend started ahead from Home
	/// (<see cref="PlayIntended"/>) stays from here on, as one this page started would: Play is one click away.
	/// </summary>
	public void ItemPageOpened()
	{
		lock (_lock)
		{
			// review m2: also when the start from Home is still under way (no wait to cancel yet: the wait is not begun then), and
			// when the unused backend is being shut down this moment (it is armed again after, and started for this page)
			_itemPageSince = true;
			_unused?.Cancel();
			_unused = null;
		}

		StartAhead(fromHome: false);
	}

	/// <summary>
	/// play start (124): how long a backend started ahead from Home (<see cref="PlayIntended"/>) may wait for its Play. With none
	/// (and no item page opened, no pointer or keyboard on a Play control again) it is shut down and armed again, so Home idle
	/// carries no backend (Nixie 1.16's 24 to 32 MB). Zero or less: never.
	/// </summary>
	public TimeSpan UnusedRelease { get; set; } = TimeSpan.FromSeconds(60);

	private CancellationTokenSource? _unused;
	private long _intendedAt;

	/// <summary>
	/// play start (124): the person put the pointer on, or moved the keyboard to, a Play control of a Home page (the app's
	/// PlayAhead says so; never the focus a page gives itself on arrival), or a player page is opening (a cold Play: the start
	/// then runs beside the page's read of what it plays): the backend is started ahead now, with no wait, so the
	/// press that follows finds it started or starting. Nothing when it is already started or was never armed (not signed in,
	/// another player). Not used within <see cref="UnusedRelease"/>, it is shut down again. Never throws.
	/// </summary>
	public void PlayIntended()
	{
		lock (_lock)
		{
			_intendedAt = Environment.TickCount64; // a backend already started ahead waits this much longer for its Play
		}

		StartAhead(fromHome: true);
	}

	/// <summary>Why libmpv can't be used, "" when it can, null when Nixie's own controls aren't chosen (nothing is loaded then). The app sets it.</summary>
	public Func<string?>? LibmpvProbe { get; set; }

	private bool _probed;

	/// <summary>The libmpv probe started by <see cref="HomeShown"/>, or done already (tests wait for it); never faults.</summary>
	public Task Probe { get; private set; } = Task.CompletedTask;

	/// <summary>
	/// play start (124): Home's first rows are in. With the mpv player and Nixie's own controls, libmpv is loaded and probed now, once
	/// a run, on the thread pool: the first Play from Home otherwise did it on the UI thread (the player page asks whether Nixie's
	/// controls can be had), loading libmpv and its FFmpeg DLLs from disk while the window waited. No backend is started here: only
	/// the DLLs are mapped and a test core made and destroyed. Never throws.
	/// </summary>
	public void HomeShown()
	{
		try
		{
			if (LibmpvProbe is not { } probe || settings.MediaPlayer != MediaPlayerType.Mpv)
			{
				return;
			}

			lock (_lock)
			{
				if (_probed || _closed)
				{
					return;
				}

				_probed = true;
				Probe = Task.Run(() => ProbeLibmpv(probe));
			}
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Probing libmpv ahead of the first Play failed");
		}
	}

	private void ProbeLibmpv(Func<string?> probe)
	{
		try
		{
			var before = PrivateBytes();
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var why = probe();
			if (why is null)
			{
				lock (_lock)
				{
					_probed = false; // Nixie's controls aren't chosen now: asked again at the next Home, in case they are then
				}

				return;
			}

			logger.LogInformation("[perf] libmpv probed off the UI thread in {Ms} ms, ahead of the first Play ({Result}; private bytes {Delta:+0.0;-0.0} MB)",
				watch.ElapsedMilliseconds, why.Length == 0 ? "usable" : "not usable: " + why, (PrivateBytes() - before) / 1048576.0);
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Probing libmpv ahead of the first Play failed");
		}
	}

	private static long PrivateBytes()
	{
		try
		{
			using var process = System.Diagnostics.Process.GetCurrentProcess();
			return process.PrivateMemorySize64;
		}
		catch (Exception)
		{
			return 0;
		}
	}

	private void StartAhead(bool fromHome)
	{
		try
		{
			lock (_lock)
			{
				if (!_armed || _closed)
				{
					if (fromHome && !_closed)
					{
						// at most one every few seconds (the app's PlayAhead says an intent again only then)
						logger.LogDebug("[perf] a Play control of Home is under the pointer or the keyboard, or a player page is opening: nothing to start ahead (the backend is started, or nobody is signed in)");
					}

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
				_current = Task.Run(() => PrewarmAfterAsync(previous, identity, fromHome, cts.Token));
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
			_unused?.Cancel();
			_unused = null;
			_played = false;
			_armed = false;
			_signedIn = false;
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
			_unused?.Cancel();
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
				_unused?.Cancel(); // play start (124): a backend started ahead from Home got its Play
				_unused = null;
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

	private async Task PrewarmAfterAsync(Task previous, BridgeIdentity identity, bool fromHome, CancellationToken cancellationToken)
	{
		// a sign-out's shutdown first: whatever it is shutting down is not this login's
		await Quietly(previous);
		try
		{
			if (!fromHome)
			{
				await Task.Delay(Delay, cancellationToken); // play start (124): a Play control under the pointer or the keyboard doesn't wait
			}

			if (backend.LastState is { IsActive: true })
			{
				logger.LogInformation("Not pre-warming the mpv backend: it is playing");
				return;
			}

			var watch = System.Diagnostics.Stopwatch.StartNew();
			logger.LogInformation("Pre-warming the mpv backend for {Identity} (backend {Status}){Why}", identity, backend.Status.State,
				fromHome ? ": a Play control of Home is under the pointer or the keyboard, or a player page is opening" : "");
			if (fromHome)
			{
				// review m5: from Home only the process is started. With mpv's own controls a pre-warm also connects: the login's
				// token goes to the backend and the backend asks the server who it is, which resting the pointer on a card for
				// 150 ms must not do. The connect is the Play's (or an item page's pre-warm's), as before this change
				await backend.StartAsync(false, cancellationToken);
			}
			else
			{
				await backend.PrewarmAsync(identity, cancellationToken);
			}

			logger.LogInformation("[perf] the mpv backend is pre-warmed ({Ms} ms): Play skips its start{Connect}", watch.ElapsedMilliseconds,
				backend.Status.MpvVersion is null ? "" : " and connect");
			if (fromHome)
			{
				WatchUnused();
			}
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

	// play start (124): a backend started ahead from Home is watched until its Play, an item page, a sign-out or the close
	private void WatchUnused()
	{
		lock (_lock)
		{
			if (_closed || _played || _itemPageSince || UnusedRelease <= TimeSpan.Zero)
			{
				return; // an item page shown while it started: Play is one click away there, it stays
			}

			_unused?.Cancel();
			var cts = _unused = new CancellationTokenSource();
			_ = Task.Run(() => ReleaseUnusedAsync(cts.Token));
		}
	}

	private async Task ReleaseUnusedAsync(CancellationToken cancellationToken)
	{
		try
		{
			while (true)
			{
				long since;
				lock (_lock)
				{
					since = Environment.TickCount64 - _intendedAt;
				}

				var left = UnusedRelease - TimeSpan.FromMilliseconds(since);
				if (left <= TimeSpan.Zero)
				{
					break;
				}

				await Task.Delay(left, cancellationToken);
			}

			// a player page open (its start may still be loading its queue): once it plays, the backend is the play's (this wait is
			// cancelled); a start that failed or was left without playing leaves it unused still
			while (PlayerOpen())
			{
				await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
			}

			if (backend.LastState is { IsActive: true })
			{
				return;
			}

			lock (_lock)
			{
				if (_closed || _played || cancellationToken.IsCancellationRequested)
				{
					return;
				}
			}

			logger.LogInformation("[memory] the mpv backend was started ahead from Home and no Play followed for {Seconds} s: ending it; the next Play control under the pointer or the keyboard, or the next Play, starts it again",
				(int)UnusedRelease.TotalSeconds);
			await backend.ShutdownAsync();
			bool itemPage;
			lock (_lock)
			{
				if (_closed || !_signedIn)
				{
					return; // a sign-out or the close meanwhile: nothing to arm
				}

				itemPage = _itemPageSince;
			}

			// armed again, whatever cancelled the wait during the shutdown (review m2: an item page shown in that moment cancelled
			// it, and nothing was ever started ahead again until the next sign-in)
			SignedIn();
			if (itemPage)
			{
				ItemPageOpened(); // that page's pre-warm, which found nothing armed while the backend was ending
			}
		}
		catch (OperationCanceledException)
		{
			// a play began, an item page opened, a sign-out, or Nixie is closing
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Ending the unused mpv backend failed");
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
			}

			// review m3: always asked for, whatever the status says: a start whose process is being found or made this moment (off
			// the caller's thread since 124) ends that process when a shutdown was asked for meanwhile. With nothing started it does nothing
			await backend.ShutdownAsync();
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
