using FluentFin.Core.Contracts.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S10): <see cref="SiloClient"/>'s playback follows the native session (S5's HANDOFF, "S1/S10: wire one
/// <see cref="SiloPlays"/> per native session"):
/// <list type="bullet">
/// <item><see cref="BeginPlayback"/>: a native session begins one <see cref="SiloPlays"/> on its transport, its items' content ids from the
/// catalog's id map (S2's <see cref="SiloIds"/>). The last session's plays are stopped (bounded) and let go.</item>
/// <item><see cref="StopPlaysAsync"/>: every open play session stopped at its last spot, bounded: Sign out, Switch user, Switch profile and
/// closing the app call it while the session's token is still good, so no play is left for Silo to end 45 s later (with a stale spot).</item>
/// <item><see cref="EndPlaybackAsync"/>: the session ended (sign-out, another sign-in): its plays let go (their ends no longer told on),
/// then stopped.</item>
/// <item><see cref="PlaybackStopped"/>: the current plays' <see cref="ISiloPlayback.Stopped"/>, for the live rows (<see cref="SiloLive"/>),
/// whichever session's plays they are.</item>
/// </list>
/// </summary>
public sealed partial class SiloClient
{
	/// <summary>How long a sign-out or a close waits for Silo to take the open plays' stops (each stop's own retries last up to 30 s).</summary>
	public static readonly TimeSpan PlaysStopBound = TimeSpan.FromSeconds(3);

	private readonly Lock _playsLock = new();

	/// <summary>The current native session's play ended (<see cref="ISiloPlayback.Stopped"/>): Silo took its stop, or ended it.</summary>
	public event EventHandler<SiloPlaybackStopped>? PlaybackStopped;

	private void ForwardStopped(object? sender, SiloPlaybackStopped e) => PlaybackStopped?.Invoke(this, e);

	/// <summary>
	/// The app's built-in players, for the plays of every native session: their device profiles and which one is selected (Settings >
	/// Playback). Set once at start.
	/// </summary>
	public void UseBuiltInPlayers(IDeviceProfileFactory profiles, Func<SiloPlayer> builtInPlayer)
	{
		ArgumentNullException.ThrowIfNull(profiles);
		ArgumentNullException.ThrowIfNull(builtInPlayer);
		_profiles = profiles;
		_builtInPlayer = builtInPlayer;
		if (Plays is { } plays)
		{
			UsePlayback(plays, profiles, builtInPlayer);
		}
	}

	/// <summary>The app's built-in player as Silo's offer knows it (VLC decodes with FFmpeg, as Flyleaf does).</summary>
	public static SiloPlayer BuiltInPlayerOf(MediaPlayerType type) => type == MediaPlayerType.WindowsMediaPlayer ? SiloPlayer.WindowsMediaPlayer : SiloPlayer.Flyleaf;

	/// <summary>
	/// A native session begins its playback: one <see cref="SiloPlays"/> on <paramref name="transport"/> (the session's requests: its profile,
	/// its refresh), its items' content ids from the catalog's id map. The last session's plays are let go and stopped (bounded, not waited for).
	/// </summary>
	internal SiloPlays BeginPlayback(ISiloTransport transport)
	{
		ArgumentNullException.ThrowIfNull(transport);
		var plays = new SiloPlays(new SiloPlayback(transport, _logger), AppVersion.Current, _logger) { ContentIdOf = PlayContentIdOf, Preferences = () => KeptProfileSettings(copyIsFresh: true) };
		SiloPlays? before;
		lock (_playsLock)
		{
			before = Plays;
			_builtInSession = null;
			_reportedSession = null;
			plays.Playback.Stopped += ForwardStopped;
			UsePlayback(plays, _profiles, _builtInPlayer);
		}

		if (before is not null)
		{
			_ = LetGoAsync(before, PlaysStopBound);
		}

		_logger.LogInformation("[silo] playback is native for this sign-in");
		return plays;
	}

	/// <summary>
	/// Every open play session of the current sign-in stopped at its last spot (<see cref="SiloPlays.StopAllAsync"/>), for at most
	/// <paramref name="bound"/> (default <see cref="PlaysStopBound"/>): a stop still trying past it goes on alone, and Silo ends what it
	/// never took. Before the session's token goes (Sign out, Switch user or profile) and at the app's close. Nothing without native plays.
	/// Never throws.
	/// </summary>
	public async Task StopPlaysAsync(TimeSpan? bound = null)
	{
		if (Plays is not { } plays || plays.Open.Count == 0 && plays.Places.IsCompleted)
		{
			return;
		}

		await StopBoundedAsync(plays, bound ?? PlaysStopBound).ConfigureAwait(false);
	}

	/// <summary>The native session ended (sign-out, another sign-in): its plays let go, then stopped (bounded). Never throws.</summary>
	internal async Task EndPlaybackAsync(TimeSpan? bound = null)
	{
		SiloPlays? ended;
		lock (_playsLock)
		{
			ended = Plays;
			Plays = null;
			_builtInSession = null;
			_reportedSession = null;
		}

		if (ended is not null)
		{
			await LetGoAsync(ended, bound ?? PlaysStopBound).ConfigureAwait(false);
		}
	}

	// a session's plays let go: no longer told on at once (the live rows are another sign-in's now, or none), then stopped
	private Task LetGoAsync(SiloPlays plays, TimeSpan bound)
	{
		plays.Playback.Stopped -= ForwardStopped;
		plays.StreamRefreshed -= ForwardStreamDue;
		return StopBoundedAsync(plays, bound);
	}

	private async Task StopBoundedAsync(SiloPlays plays, TimeSpan bound)
	{
		var open = plays.Open.Count;
		if (open == 0 && plays.Places.IsCompleted)
		{
			return;
		}

		var watch = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			await plays.StopAllAsync().WaitAsync(bound).ConfigureAwait(false);
			_logger.LogInformation("[silo] {Count} open play session(s) stopped in {Ms} ms", open, watch.ElapsedMilliseconds);
		}
		catch (TimeoutException)
		{
			_logger.LogWarning("[silo] the open play sessions' stops took more than {Seconds} s; going on without them (Silo ends what it never took)", bound.TotalSeconds);
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] stopping the open play sessions failed ({Error})", ex.GetType().Name);
		}
	}

	/// <summary>A movie's or an episode's content id: from the catalog's id map (the server's), else a packed id decoded alone.</summary>
	private string? PlayContentIdOf(Guid id) =>
		_catalog?.Map.Ids.ToNative(id, SiloIdKind.Item) ?? (SiloIds.Decode(id) is { Kind: SiloIdKind.Item } packed ? packed.NativeId : null);
}
