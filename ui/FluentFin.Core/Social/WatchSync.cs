namespace FluentFin.Core.Social;

/// <summary>One ping answer: when we sent it and got the reply (our clock), and what the other side's clock said in between (theirs).</summary>
public readonly record struct PingSample(TimeSpan Sent, TimeSpan Received, TimeSpan Remote)
{
	/// <summary>The longest round trip worth believing; a reply that took longer (or a made-up one) says nothing about the clock.</summary>
	public static readonly TimeSpan MaxRoundTrip = TimeSpan.FromMinutes(1);

	/// <summary>Every reading is a time the clock can hold (0 to <see cref="DateTime.MaxValue"/>): ticks from a stranger are checked before any sum is made of them.</summary>
	public bool IsSane => Ok(Sent) && Ok(Received) && Ok(Remote) && Received >= Sent && Received - Sent <= MaxRoundTrip;

	private static bool Ok(TimeSpan t) => t.Ticks is >= 0 and <= LinkWire.MaxClockTicks;

	public TimeSpan RoundTrip => Received - Sent;

	/// <summary>Their clock minus ours, assuming the reply took half the round trip.</summary>
	public TimeSpan Offset => Remote - (Sent + RoundTrip / 2);
}

/// <summary>Nixie 1.19 (social, Watch together, Beta): the clock offset from the best of the last few pings: the lowest round trip is the least wrong.</summary>
public sealed class ClockOffset
{
	public const int Keep = 8;
	private readonly Queue<PingSample> _samples = new();

	public void Add(PingSample sample)
	{
		if (!sample.IsSane)
		{
			return;
		}

		lock (_samples) // 1.20.1: added on the socket's thread, read on the timer's
		{
			_samples.Enqueue(sample);
			while (_samples.Count > Keep)
			{
				_samples.Dequeue();
			}
		}
	}

	public bool HasOffset
	{
		get
		{
			lock (_samples)
			{
				return _samples.Count > 0;
			}
		}
	}

	public TimeSpan Offset
	{
		get
		{
			lock (_samples)
			{
				return _samples.Count == 0 ? TimeSpan.Zero : _samples.MinBy(s => s.RoundTrip).Offset;
			}
		}
	}

	/// <summary>Their time as we read it now.</summary>
	public TimeSpan ToRemote(TimeSpan local) => local + Offset;

	public TimeSpan ToLocal(TimeSpan remote) => remote - Offset;
}

/// <summary>What the host said: the position at their clock time, whether it is playing, and the speed.</summary>
public sealed record HostState(TimeSpan Position, TimeSpan At, bool Paused, double Speed = 1.0);

public enum SyncKind { None, Nudge, Seek, Pause, Resume }

/// <summary>What the player should do: nothing, set the speed (a small nudge, or back to 1), jump to a position, pause or play.</summary>
public readonly record struct SyncAction(SyncKind Kind, double Speed = 1.0, TimeSpan? Position = null);

/// <summary>
/// Keeps a friend's player with the host's with no server in between. Small drift is nudged away with a speed change of up to 5 %
/// (nobody hears it), a big one is fixed with one jump, and after a jump it waits <see cref="HoldOff"/> so the player can settle
/// and the jump isn't repeated. Pure: the caller passes the times, so it is tested with a fake clock.
/// </summary>
public sealed class WatchSync
{
	public static readonly TimeSpan Dead = TimeSpan.FromMilliseconds(120);
	public static readonly TimeSpan NudgeUpTo = TimeSpan.FromMilliseconds(1500);
	public static readonly TimeSpan HoldOff = TimeSpan.FromSeconds(3);
	public const double MaxNudge = 0.05;

	private TimeSpan? _holdUntil;
	private bool _paused;
	private double _speed = 1.0; // what the player was last told: a jump or a pause tells it no speed, so neither changes this (1.20.1)

	/// <summary>Where the host is now (their position plus the time since, at their speed), in the host's clock.</summary>
	public static TimeSpan HostPositionAt(HostState host, TimeSpan hostNow) =>
		host.Paused ? host.Position : host.Position + Clamp(hostNow - host.At) * (double.IsFinite(host.Speed) ? Math.Clamp(host.Speed, 0.25, 4) : 1.0);

	/// <summary>A state older (or newer) than ten minutes is not a state to extrapolate from; the clamp also keeps the sum from overflowing on a made-up time.</summary>
	private static TimeSpan Clamp(TimeSpan elapsed) => elapsed < -Stale ? -Stale : elapsed > Stale ? Stale : elapsed;

	private static readonly TimeSpan Stale = TimeSpan.FromMinutes(10);

	/// <summary>"Play at T": how long to wait on our own clock before starting, never negative.</summary>
	public static TimeSpan WaitUntilStart(TimeSpan startAtHostClock, ClockOffset clock, TimeSpan localNow) =>
		TimeSpan.Zero > clock.ToLocal(startAtHostClock) - localNow ? TimeSpan.Zero : clock.ToLocal(startAtHostClock) - localNow;

	/// <param name="localPosition">Our player's position now.</param>
	/// <param name="localPaused">Whether our player is paused now.</param>
	/// <param name="localNow">Our clock now.</param>
	public SyncAction Next(HostState host, ClockOffset clock, TimeSpan localPosition, bool localPaused, TimeSpan localNow)
	{
		if (host.Paused != localPaused || host.Paused != _paused)
		{
			_paused = host.Paused;
			if (host.Paused != localPaused)
			{
				return host.Paused ? new SyncAction(SyncKind.Pause, 1.0, host.Position) : new SyncAction(SyncKind.Resume, 1.0, HostPositionAt(host, clock.ToRemote(localNow)));
			}
		}

		if (host.Paused)
		{
			// paused together: only a different position is fixed
			return Math.Abs((localPosition - host.Position).TotalSeconds) > Dead.TotalSeconds && !Held(localNow)
				? Jump(host.Position, localNow)
				: new SyncAction(SyncKind.None);
		}

		if (Held(localNow))
		{
			return new SyncAction(SyncKind.None);
		}

		var target = HostPositionAt(host, clock.ToRemote(localNow));
		var drift = localPosition - target; // positive: we are ahead
		var abs = drift.Duration();
		if (abs > NudgeUpTo)
		{
			return Jump(target, localNow);
		}

		if (abs <= Dead)
		{
			return SetSpeed(host.Speed);
		}

		// ahead: slower; behind: faster; the bigger the drift the bigger the nudge, up to 5 %
		var nudge = Math.Min(MaxNudge, 0.02 + abs.TotalSeconds / NudgeUpTo.TotalSeconds * 0.03);
		return SetSpeed(host.Speed * (drift > TimeSpan.Zero ? 1 - nudge : 1 + nudge));
	}

	private bool Held(TimeSpan localNow) => _holdUntil is { } until && localNow < until;

	private SyncAction Jump(TimeSpan to, TimeSpan localNow)
	{
		_holdUntil = localNow + HoldOff;
		return new SyncAction(SyncKind.Seek, 1.0, to);
	}

	private SyncAction SetSpeed(double speed)
	{
		if (Math.Abs(speed - _speed) < 0.0001)
		{
			return new SyncAction(SyncKind.None);
		}

		_speed = speed;
		return new SyncAction(SyncKind.Nudge, speed);
	}
}
