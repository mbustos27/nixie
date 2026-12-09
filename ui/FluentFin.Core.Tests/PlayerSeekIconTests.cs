using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the owner, with a shot of the bar: "make these consistent make it the first one"): Back 10 and Forward 10 had
/// heavier, bigger icons and digits than Previous (the font's ED3C, and E72C with an 8 px SemiBold "10" over it). Both are one
/// outline now (tools\icons\player-seek-icons.ps1): Previous's 20 box, its ink's size, one thin line, Back's arrow Forward's
/// mirrored and the same "10" in both. The gate's player-buttons check measures them on the screen in each theme.
/// </summary>
public sealed partial class PlayerSeekIconTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

	private static string FindUp(params string[] parts)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine([dir.FullName, .. parts]);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(Path.Combine(parts));
	}

	private static XDocument Controls() => XDocument.Load(FindUp("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml"));

	private static XElement Named(XDocument doc, string name) =>
		doc.Descendants().SingleOrDefault(e => (string?)e.Attribute(Xaml + "Name") == name) ?? throw new InvalidOperationException(name);

	private static string Data(string icon) => (string?)Named(Controls(), icon).Attribute("Data") ?? "";

	[GeneratedRegex(@"-?\d+(?:\.\d+)?")]
	private static partial Regex Number();

	/// <summary>The path's points (its numbers in pairs: it has only M, L, C and z, which all take x,y pairs), after its fill rule.</summary>
	private static List<(double X, double Y)> Points(string figure)
	{
		var numbers = Number().Matches(figure.StartsWith("F1", StringComparison.Ordinal) ? figure[2..] : figure)
			.Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
		Assert.True(numbers.Count % 2 == 0, "pairs");
		return [.. Enumerable.Range(0, numbers.Count / 2).Select(i => (numbers[2 * i], numbers[2 * i + 1]))];
	}

	private static (double Left, double Top, double Right, double Bottom) Bounds(IReadOnlyCollection<(double X, double Y)> points) =>
		(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));

	/// <summary>The figures of a path: its first is the arrow, the rest the "10" (the 1, the 0's outside and inside).</summary>
	private static List<string> Figures(string data) => [.. Regex.Split(data[2..], "(?=M)").Where(f => f.Length > 0)];

	[Theory]
	[InlineData("SkipBackButton", "SkipBackIcon")]
	[InlineData("SkipForwardButton", "SkipForwardIcon")]
	public void Each_seek_button_draws_one_outline_in_Previouss_20_box(string button, string icon)
	{
		var doc = Controls();
		var element = Named(doc, button);
		// no font glyph and no text: the font's ED3C, and E72C with a SemiBold "10", were the heavier, bigger ones
		Assert.Empty(element.Descendants(Presentation + "FontIcon"));
		Assert.Empty(element.Descendants(Presentation + "TextBlock"));
		var path = Assert.Single(element.Descendants(Presentation + "PathIcon"));
		Assert.Equal(icon, (string?)path.Attribute(Xaml + "Name"));
		// Previous's box (its FontIcon is 20), and the ink of the button's foreground, as Previous's glyph
		Assert.Equal("20", (string?)path.Attribute("Width"));
		Assert.Equal("20", (string?)path.Attribute("Height"));
		Assert.Null(path.Attribute("Foreground"));
		Assert.Equal("20", (string?)Named(doc, "PreviousButton").Descendants(Presentation + "FontIcon").Single().Attribute("FontSize"));

		var data = (string?)path.Attribute("Data") ?? "";
		Assert.StartsWith("F1M", data, StringComparison.Ordinal);
		var (left, top, right, bottom) = Bounds(Points(data));
		Assert.InRange(left, 0, 20);
		Assert.InRange(top, 0, 20);
		Assert.InRange(right, 0, 20);
		Assert.InRange(bottom, 0, 20);
		// Previous's ink is 18 x 18 on the gate's shot, at 20: these are within a pixel and a half of it, centred
		Assert.InRange(Math.Max(right - left, bottom - top), 16.5, 18.5);
		Assert.InRange((left + right) / 2, 9.0, 11.0);
		Assert.InRange((top + bottom) / 2, 9.0, 11.0);
	}

	[Fact]
	public void Back_is_Forward_with_its_arrow_mirrored_and_the_same_10()
	{
		var back = Figures(Data("SkipBackIcon"));
		var forward = Figures(Data("SkipForwardIcon"));

		// the "10": the same figures, not mirrored (a mirrored 1 reads as a flag the wrong way)
		Assert.Equal(4, back.Count);
		Assert.Equal(back.Skip(1), forward.Skip(1));

		// the arrow: Forward's turned over the box's middle
		var (bl, bt, br, bb) = Bounds(Points(back[0]));
		var (fl, ft, fr, fb) = Bounds(Points(forward[0]));
		Assert.Equal(20 - fr, bl, 0.02);
		Assert.Equal(20 - fl, br, 0.02);
		Assert.Equal(ft, bt, 0.02);
		Assert.Equal(fb, bb, 0.02);
		Assert.NotEqual(back[0], forward[0]);
	}

	/// <summary>
	/// The line: the generator's stroke is 1.5, Previous's line as drawn (the font's 1.25 at 20 shows about 1.55 wide on the gate's
	/// shot; a geometry shows at its own width), so Back 10 and Forward 10 are neither heavier nor lighter than Previous. The
	/// outlines in the XAML are the generator's; a hand edit of one would leave the other.
	/// </summary>
	[Fact]
	public void The_outlines_come_from_the_generator_at_Previouss_line()
	{
		var script = File.ReadAllText(FindUp("tools", "icons", "player-seek-icons.ps1"));
		Assert.Matches(@"\[double\]\$Stroke = 1\.5\b", script);
		Assert.Contains("SkipBackIcon", script, StringComparison.Ordinal);
		Assert.Contains("SkipForwardIcon", script, StringComparison.Ordinal);
	}
}
