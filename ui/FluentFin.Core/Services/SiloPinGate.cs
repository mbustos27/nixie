using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22: how a PIN prompt ended.</summary>
public enum SiloPinAnswer
{
	/// <summary>The PIN was right and its new proof is in use.</summary>
	Renewed,

	/// <summary>The person closed it (Not now, Escape): it doesn't open by itself again for this refusal.</summary>
	Declined,

	/// <summary>It couldn't be shown (another dialog was open, no window yet): asked again at the next page.</summary>
	NotShown,
}

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Major 1): when Silo asks for the profile's PIN again
/// (<see cref="SiloSessions.ProofRefusalNoted"/>), ONE prompt opens by itself, however many requests were refused. The rules, in one place:
/// <list type="bullet">
/// <item>one prompt at a time, and one per refusal: closed by the person, it doesn't open by itself again for that refusal (the page's
/// words and the Account menu stay; <see cref="AskNowAsync"/> is the person asking);</item>
/// <item>never over a video (<see cref="OverVideo"/>: the player page, with its full screen, mini player and Cinematic): it waits, and
/// opens once the player is left; one that is open when the player page shows (a video started by another device) closes and waits
/// the same way;</item>
/// <item>a new proof Silo refuses within <see cref="Settle"/> of the PIN being entered opens nothing by itself (a server that refuses
/// every proof would ask for the PIN in a loop);</item>
/// <item>a sign-out or a profile switch while it is open closes it (its token is cancelled).</item>
/// </list>
/// It never sees the PIN or the proof: <see cref="Ask"/> shows the prompt and says how it ended.
/// </summary>
public sealed class SiloPinGate : IDisposable
{
	/// <summary>How long after a PIN was entered a new refusal opens nothing by itself.</summary>
	public static readonly TimeSpan Settle = TimeSpan.FromMinutes(1);

	private readonly SiloSessions _sessions;
	private readonly TimeProvider _time;
	private readonly ILogger _logger;
	private readonly Lock _lock = new();
	private Func<SiloProofRefusal, CancellationToken, Task<SiloPinAnswer>>? _ask;
	private bool _overVideo;
	private bool _open;
	private bool _forVideo; // the open prompt is being closed because a video started under it
	private long _declined; // the refusal the person turned down (or that came right after a PIN): not asked for by itself again
	private string? _waiting; // the session whose prompt waits (a video plays, nothing can show it yet)
	private SiloProofRefusal? _shown;
	private CancellationTokenSource? _closing;
	private DateTimeOffset? _renewedAt;

	public SiloPinGate(SiloSessions sessions, ILogger<SiloPinGate>? logger = null, TimeProvider? time = null)
	{
		_sessions = sessions;
		_time = time ?? TimeProvider.System;
		_logger = logger ?? NullLogger<SiloPinGate>.Instance;
		sessions.ProofRefusalNoted += OnRefused;
		sessions.ProofRenewed += OnRenewed;
		sessions.Changed += OnChanged;
	}

	/// <summary>Runs an action on the UI thread (the app's dispatcher); tests run it in place.</summary>
	public Action<Action> Post { get; set; } = action => action();

	/// <summary>
	/// Shows the prompt for a refusal and says how it ended (the title bar sets it). The token is cancelled when the refusal is no longer
	/// in force (signed out, another profile): the prompt closes. A prompt that waited for this is asked for now.
	/// </summary>
	public Func<SiloProofRefusal, CancellationToken, Task<SiloPinAnswer>>? Ask
	{
		get => _ask;
		set
		{
			string? waiting;
			lock (_lock)
			{
				_ask = value;
				waiting = value is null ? null : _waiting;
			}

			if (waiting is not null)
			{
				Post(() => _ = ConsiderAsync(waiting, byPerson: false));
			}
		}
	}

	/// <summary>The PIN was entered and its proof is in use (raised through <see cref="Post"/>): the pages that said "needs its PIN" load again.</summary>
	public event EventHandler? Renewed;

	/// <summary>A prompt is open (tests, and the title bar's own state).</summary>
	public bool IsOpen
	{
		get
		{
			lock (_lock)
			{
				return _open;
			}
		}
	}

	/// <summary>A prompt waits for the video to be left.</summary>
	public bool IsWaiting
	{
		get
		{
			lock (_lock)
			{
				return _waiting is not null;
			}
		}
	}

	/// <summary>
	/// The player page is shown (true) or another page is (false), said at every page shown. While it is, nothing opens by itself; on
	/// leaving it the prompt that waited opens, once. Called on the UI thread.
	/// </summary>
	public void OverVideo(bool over)
	{
		string? waiting;
		CancellationTokenSource? closing = null;
		lock (_lock)
		{
			_overVideo = over;
			waiting = over ? null : _waiting;
			if (over && _open)
			{
				// a video starts under the open prompt (another device's Play or a SyncPlay group's, over the Jellyfin socket of a
				// sign-in with "Sign in to Silo too"): it closes, and waits for the player to be left like any other
				_forVideo = true;
				closing = _closing;
			}
		}

		try
		{
			closing?.Cancel();
		}
		catch (ObjectDisposedException)
		{
			// it closed meanwhile
		}

		if (waiting is not null)
		{
			_ = ConsiderAsync(waiting, byPerson: false);
		}
	}

	/// <summary>
	/// The person asks for the prompt (a page's Enter PIN, the Account menu): it opens whatever was closed before, and on the player page
	/// too (a play that couldn't start: nothing plays). <see cref="SiloPinAnswer.NotShown"/> when Silo asks for no PIN for
	/// <paramref name="key"/>, or a prompt is open already. Called on the UI thread.
	/// </summary>
	public Task<SiloPinAnswer> AskNowAsync(string? key) => key is null ? Task.FromResult(SiloPinAnswer.NotShown) : ConsiderAsync(key, byPerson: true);

	/// <summary><see cref="AskNowAsync(string?)"/> for the session in use, whichever it is.</summary>
	public Task<SiloPinAnswer> AskNowAsync() => AskNowAsync(_sessions.ProofRefusalNow()?.Key);

	private void OnRefused(object? sender, SiloProofRefusal refusal) => Post(() => _ = ConsiderAsync(refusal.Key, byPerson: false));

	private async Task<SiloPinAnswer> ConsiderAsync(string key, bool byPerson)
	{
		SiloProofRefusal refusal;
		CancellationTokenSource closing;
		Func<SiloProofRefusal, CancellationToken, Task<SiloPinAnswer>> ask;
		lock (_lock)
		{
			if (_open)
			{
				return SiloPinAnswer.NotShown; // the one prompt is open
			}

			if (_sessions.ProofRefusalOf(key) is not { } inForce)
			{
				if (_waiting == key)
				{
					_waiting = null; // signed out, another profile, or the PIN was entered elsewhere meanwhile
				}

				return SiloPinAnswer.NotShown;
			}

			if (!byPerson)
			{
				if (inForce.Number == _declined)
				{
					return SiloPinAnswer.Declined;
				}

				if (_renewedAt is { } at && _time.GetUtcNow() - at < Settle)
				{
					_declined = inForce.Number;
					_logger.LogWarning("[silo] Silo refused a proof it issued under a minute ago: no prompt opens by itself for it (the page's words and the Account menu ask)");
					return SiloPinAnswer.Declined;
				}

				if (_overVideo || _ask is null)
				{
					_waiting = key;
					return SiloPinAnswer.NotShown;
				}
			}

			if (_ask is null)
			{
				return SiloPinAnswer.NotShown;
			}

			(refusal, ask) = (inForce, _ask);
			_open = true;
			_waiting = null;
			_shown = refusal;
			_closing = closing = new CancellationTokenSource();
		}

		var answer = SiloPinAnswer.NotShown;
		try
		{
			_logger.LogInformation("[silo] the PIN prompt opens ({Why})", byPerson ? "asked for" : "by itself, once for this refusal");
			answer = await ask(refusal, closing.Token);
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] the PIN prompt couldn't be shown ({Error})", ex.GetType().Name);
		}
		finally
		{
			lock (_lock)
			{
				_open = false;
				_shown = null;
				_closing = null;
				var forVideo = _forVideo;
				_forVideo = false;
				if (forVideo && answer != SiloPinAnswer.Renewed)
				{
					// closed for a video that started under it: it opens again once the player is left, whoever asked for it (one the
					// person asked for after a Not now was wanted again)
					_waiting = key;
					if (_declined == refusal.Number)
					{
						_declined = 0;
					}
				}
				else if (answer == SiloPinAnswer.Declined)
				{
					_declined = refusal.Number;
				}
				else if (answer == SiloPinAnswer.NotShown && !byPerson)
				{
					_waiting = key; // another dialog was open: asked again at the next page
				}
			}

			closing.Dispose();
		}

		return answer;
	}

	private void OnRenewed(object? sender, string key)
	{
		lock (_lock)
		{
			_renewedAt = _time.GetUtcNow();
			if (_waiting == key)
			{
				_waiting = null;
			}
		}

		Post(() => Renewed?.Invoke(this, EventArgs.Empty));
	}

	// a sign-out or a profile switch: the open prompt's refusal may no longer be the one in force
	private void OnChanged(object? sender, EventArgs e)
	{
		CancellationTokenSource? closing = null;
		lock (_lock)
		{
			if (_shown is { } shown && _sessions.ProofRefusalOf(shown.Key)?.Number != shown.Number)
			{
				closing = _closing;
			}
		}

		try
		{
			closing?.Cancel();
		}
		catch (ObjectDisposedException)
		{
			// it closed meanwhile
		}
	}

	public void Dispose()
	{
		_sessions.ProofRefusalNoted -= OnRefused;
		_sessions.ProofRenewed -= OnRenewed;
		_sessions.Changed -= OnChanged;
	}
}
