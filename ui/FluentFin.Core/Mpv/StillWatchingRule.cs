using System.Globalization;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15 ("Still watching?"): how many episodes in a row, or how long without a press, before the player asks. The rule is
/// pure (no clock of its own, no player, no settings) so the TV app uses the same one:
/// <list type="bullet">
/// <item>The owner's rule (2026-12-15): ask after <see cref="Limits.Episodes"/> (3) episodes in a row <b>or</b>
/// <see cref="Limits.Quiet"/> (2.5 hours) without a press, with a <see cref="Limits.Prompt"/> (30 s) prompt.</item>
/// <item>An episode counts when it plays. The first one played counts as 1; each one that starts by itself adds 1.</item>
/// <item>Any input resets it: a key, a click, a gamepad press, a media key, any control (volume too). The episode on the
/// screen then counts as 1 again and the quiet time starts over. The pointer only moving is not input.</item>
/// <item>It asks only at an episode's end (the player holds the next one off). Never for a film, never mid-episode, never with
/// the switch off (Settings &gt; Playback, "Ask if I'm still watching").</item>
/// </list>
/// </summary>
public sealed class StillWatchingRule(StillWatchingRule.Limits? limits = null)
{
	/// <summary>The three numbers of the rule.</summary>
	public readonly record struct Limits(int Episodes, TimeSpan Quiet, TimeSpan Prompt)
	{
		/// <summary>The owner's decision, 2026-12-15, for desktop and TV alike.</summary>
		public static Limits Default { get; } = new(3, TimeSpan.FromHours(2.5), TimeSpan.FromSeconds(30));
	}

	/// <summary>The environment variable of the dev harness ("episodes,quietSeconds,promptSeconds"); a release package never reads it.</summary>
	public const string TestVariable = "NIXIE_STILL_LIMITS";

	/// <summary>The harness's lowered limits; the defaults for anything else, a bad value or a release package.</summary>
	public static Limits ParseTest(string? text, bool releasePackage)
	{
		if (releasePackage || string.IsNullOrWhiteSpace(text))
		{
			return Limits.Default;
		}

		var parts = text.Split(',', StringSplitOptions.TrimEntries);
		return parts.Length == 3
			&& int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var episodes) && episodes > 0
			&& double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var quiet) && quiet > 0
			&& double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var prompt) && prompt > 0
			? new Limits(episodes, TimeSpan.FromSeconds(quiet), TimeSpan.FromSeconds(prompt))
			: Limits.Default;
	}

	private readonly Limits _limits = limits ?? Limits.Default;
	private int _episodes;
	private DateTimeOffset? _quietSince;

	/// <summary>The limits in force.</summary>
	public Limits Current => _limits;

	/// <summary>Episodes counted since the last press (the one on the screen included).</summary>
	public int Episodes => _episodes;

	/// <summary>An episode began. <paramref name="byItself"/>: the player started it (auto-play); false: the viewer chose it.</summary>
	public void EpisodeStarted(bool byItself, DateTimeOffset now)
	{
		if (byItself && _quietSince is not null)
		{
			_episodes++;
			return;
		}

		// the first one played, or one the viewer picked (a press): the count starts at this one
		_episodes = 1;
		_quietSince = now;
	}

	/// <summary>Any input but the pointer moving.</summary>
	public void Input(DateTimeOffset now)
	{
		if (_quietSince is null)
		{
			return; // nothing played yet
		}

		_episodes = Math.Min(_episodes, 1);
		_quietSince = now;
	}

	/// <summary>A film or anything else that is no episode, or the page's playback ending: nothing is counted any more.</summary>
	public void Reset()
	{
		_episodes = 0;
		_quietSince = null;
	}

	/// <summary>The viewer answered "Continue": the count starts again with the episode that plays now.</summary>
	public void Continued(DateTimeOffset now)
	{
		_episodes = 0;
		_quietSince = now;
	}

	/// <summary>How long since the last press (or the first episode played): for the log. Zero when nothing played.</summary>
	public TimeSpan QuietFor(DateTimeOffset now) => _quietSince is { } since ? now - since : TimeSpan.Zero;

	/// <summary>Whether to ask at this episode's end.</summary>
	public bool Due(bool enabled, bool isEpisode, DateTimeOffset now) =>
		enabled && isEpisode && _quietSince is { } since && _episodes > 0 && (_episodes >= _limits.Episodes || now - since >= _limits.Quiet);
}
