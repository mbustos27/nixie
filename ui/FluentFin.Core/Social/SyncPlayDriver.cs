namespace FluentFin.Core.Social;

public enum SyncPlayKind { Pause, Unpause, Seek, Stop }

/// <summary>What the server's group sent: a command, the server time to do it at, and where the group is (ticks, 100 ns).</summary>
public sealed record SyncPlayCommand(SyncPlayKind Kind, DateTimeOffset When, long PositionTicks, DateTimeOffset EmittedAt);

public enum PlayerStepKind { Pause, Play, SeekTo, Stop }

/// <summary>One thing for the player to do: after <see cref="Delay"/> on this PC's clock, do <see cref="Kind"/> (a seek goes to <see cref="Position"/>).</summary>
public sealed record PlayerStep(PlayerStepKind Kind, TimeSpan Delay, TimeSpan? Position = null);

/// <summary>What to tell the server once the steps are done: "ready", with whether the player is playing and where it is.</summary>
public sealed record SyncPlayReady(bool IsPlaying, TimeSpan Position);

/// <summary>The steps for one command, and the Ready the server waits for (null when it waits for none).</summary>
public sealed record SyncPlayPlan(IReadOnlyList<PlayerStep> Steps, SyncPlayReady? Ready);

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): turns a Jellyfin SyncPlay group's commands into steps for the mpv player, whatever the
/// player's transport (the bridge's pause, unpause, seek). The server stamps each command with the time to act (<c>When</c>, its clock):
/// the offset from <see cref="ClockOffset"/> (its <c>GetUtcTime</c> answers) turns that into a wait on this PC's clock. A command that
/// arrives late is caught up with, not ignored: a play that is 400 ms late starts 400 ms further on. Pure and clock-free, so it is
/// tested with a fake clock. Not the bridge's business: only position, pause state and the title go to the group, as the server asks.
/// </summary>
public sealed class SyncPlayDriver(ClockOffset clock)
{
	/// <summary>A command older than this when it arrives is dropped as stale (a socket that stalled).</summary>
	public static readonly TimeSpan Stale = TimeSpan.FromSeconds(30);

	private DateTimeOffset? _lastWhen;

	/// <param name="serverNow">The server's time now, by this PC's clock plus the offset.</param>
	public SyncPlayPlan? Plan(SyncPlayCommand command, DateTimeOffset serverNow)
	{
		// the same command twice (the socket and a poll): once
		if (_lastWhen == command.When)
		{
			return null;
		}

		_lastWhen = command.When;
		var wait = command.When - serverNow; // positive: in the future
		if (-wait > Stale)
		{
			return null;
		}

		var delay = wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
		var late = wait < TimeSpan.Zero ? -wait : TimeSpan.Zero;
		var position = TimeSpan.FromTicks(command.PositionTicks);
		return command.Kind switch
		{
			SyncPlayKind.Stop => new SyncPlayPlan([new PlayerStep(PlayerStepKind.Stop, TimeSpan.Zero)], null),
			// pause at the stamped time, then rest on the group's position
			SyncPlayKind.Pause => new SyncPlayPlan([new PlayerStep(PlayerStepKind.Pause, delay), new PlayerStep(PlayerStepKind.SeekTo, TimeSpan.Zero, position)], new SyncPlayReady(false, position)),
			// a seek is a pause on the new position; the server waits for everyone's Ready before it unpauses
			SyncPlayKind.Seek => new SyncPlayPlan([new PlayerStep(PlayerStepKind.Pause, TimeSpan.Zero), new PlayerStep(PlayerStepKind.SeekTo, TimeSpan.Zero, position)], new SyncPlayReady(false, position)),
			// play at the stamped time; when late, from where the group is by now. 1.20.1: held until then: whoever pressed Play is
			// already playing, and ran ahead of the group by the wait
			SyncPlayKind.Unpause when delay > TimeSpan.Zero => new SyncPlayPlan([new PlayerStep(PlayerStepKind.Pause, TimeSpan.Zero), new PlayerStep(PlayerStepKind.SeekTo, TimeSpan.Zero, position), new PlayerStep(PlayerStepKind.Play, delay)], new SyncPlayReady(true, position)),
			SyncPlayKind.Unpause => new SyncPlayPlan([new PlayerStep(PlayerStepKind.SeekTo, TimeSpan.Zero, position + late), new PlayerStep(PlayerStepKind.Play, delay)], new SyncPlayReady(true, position + late)),
			_ => null,
		};
	}

	/// <summary>The server's time now for a local clock reading (the offset's server side is "remote").</summary>
	public DateTimeOffset ServerNow(DateTimeOffset localNow) => localNow + clock.Offset;

	/// <summary>Forget the last command (a new group, a new item).</summary>
	public void Reset() => _lastWhen = null;
}
