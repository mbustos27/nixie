using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace FluentFin.Core.Mpv;

/// <summary>One line of a text subtitle: when the file shows it (seconds, before any delay) and its words, without markup.</summary>
public sealed record SubtitleCue(double Start, double End, string Text);

/// <summary>
/// Nixie 1.16.x (Silo, "subtitle tools"): the lines of a SubRip, WebVTT or (1.21) SubStation subtitle, so the viewer can pick the line they just heard
/// (<see cref="SubtitleSync.FromLine"/>). Text in, lines out: no file and no server here. Anything that isn't a timed line is passed over.
/// </summary>
public static partial class SubtitleCues
{
	/// <summary>The timed lines of <paramref name="text"/>, in time order; empty when there are none (a picture subtitle, an error page).</summary>
	public static IReadOnlyList<SubtitleCue> Parse(string? text)
	{
		var cues = new List<SubtitleCue>();
		var lines = (text ?? "").ReplaceLineEndings("\n").Split('\n');
		for (var i = 0; i < lines.Length; i++)
		{
			if (Timing().Match(lines[i]) is not { Success: true } timing)
			{
				// 1.21: SubStation Alpha, a line to a cue: "Dialogue: 0,0:01:02.34,0:01:04.00,Default,,0,0,0,,Hello\Nthere"
				if (Dialogue().Match(lines[i]) is { Success: true } ass)
				{
					Add(Seconds(ass, 1), Seconds(ass, 5), ass.Groups[9].Value.Replace("\\N", " ").Replace("\\n", " ").Replace("\\h", " "));
				}

				continue;
			}

			var words = new List<string>();
			while (i + 1 < lines.Length && !string.IsNullOrWhiteSpace(lines[i + 1]))
			{
				if (Timing().IsMatch(lines[i + 1]))
				{
					// no blank line before the next cue: its number is not this one's words
					if (words.Count > 0 && words[^1].All(char.IsAsciiDigit))
					{
						words.RemoveAt(words.Count - 1);
					}

					break;
				}

				words.Add(lines[++i].Trim());
			}

			Add(Seconds(timing, 1), Seconds(timing, 5), string.Join(' ', words));
		}

		return [.. cues.OrderBy(c => c.Start)];

		void Add(double start, double end, string words)
		{
			var said = WebUtility.HtmlDecode(Markup().Replace(words, "")).Trim();
			if (said.Length > 0 && end >= start)
			{
				cues.Add(new SubtitleCue(start, end, said));
			}
		}
	}

	/// <summary>
	/// Up to <paramref name="count"/> lines around <paramref name="position"/> as the player shows them now (with
	/// <paramref name="delay"/>), nearest first picked, in time order: the list the viewer picks the line they heard from.
	/// </summary>
	public static IReadOnlyList<SubtitleCue> Near(IReadOnlyList<SubtitleCue> cues, double position, double delay = 0, int count = 9)
	{
		ArgumentNullException.ThrowIfNull(cues);
		return [.. cues.OrderBy(c => Math.Abs(c.Start + delay - position)).Take(Math.Max(0, count)).OrderBy(c => c.Start)];
	}

	private static double Seconds(Match match, int group)
	{
		int Number(int g) => match.Groups[g].Success ? int.Parse(match.Groups[g].ValueSpan, CultureInfo.InvariantCulture) : 0;
		var thousandths = int.Parse(match.Groups[group + 3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
		return Number(group) * 3600 + Number(group + 1) * 60 + Number(group + 2) + thousandths / 1000d;
	}

	// SubRip "00:01:02,345 --> 00:01:04,000"; WebVTT "01:02.345 --> 01:04.000 line:90%"
	[GeneratedRegex(@"^\s*(?:([0-9]{1,3}):)?([0-9]{1,2}):([0-9]{2})[,.]([0-9]{1,3})\s*-->\s*(?:([0-9]{1,3}):)?([0-9]{1,2}):([0-9]{2})[,.]([0-9]{1,3})(?:\s|$)")]
	private static partial Regex Timing();

	// the first field is a layer (or "Marked=0"), then start and end, then six fields before the words, which may hold commas
	[GeneratedRegex(@"^Dialogue:[^,]*,\s*([0-9]{1,3}):([0-9]{1,2}):([0-9]{2})\.([0-9]{1,3})\s*,\s*([0-9]{1,3}):([0-9]{1,2}):([0-9]{2})\.([0-9]{1,3})\s*,(?:[^,]*,){6}(.*)$")]
	private static partial Regex Dialogue();

	// <i>, </font>, <c.yellow>, <00:01:02.000>, and SubRip's borrowed {\an8}
	[GeneratedRegex(@"<(?:/?[A-Za-z]|[0-9])[^<>]*>|\{\\[^{}]*\}")]
	private static partial Regex Markup();
}
