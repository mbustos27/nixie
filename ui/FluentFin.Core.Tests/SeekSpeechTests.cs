using System.Xml.Linq;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.21.1 (accessibility audit, PL-1): the seek bar's value for Narrator is a time in words, not a count of seconds.
/// The words are tested here; that both seek bars are the slider that says them is read from the XAML. What Narrator really
/// says is the owner's hand check.
/// </summary>
public class SeekSpeechTests
{
	[Theory]
	[InlineData(3725, 7800, "1 hour 2 minutes 5 seconds of 2 hours 10 minutes")] // the audit's "Seek, slider, 3725"
	[InlineData(0, 7800, "0 seconds of 2 hours 10 minutes")]
	[InlineData(59, 60, "59 seconds of 1 minute")]
	[InlineData(61, 3600, "1 minute 1 second of 1 hour")]
	[InlineData(3601, 3661, "1 hour 1 second of 1 hour 1 minute 1 second")]
	[InlineData(45, 45, "45 seconds of 45 seconds")]
	[InlineData(3725.9, 7800.4, "1 hour 2 minutes 5 seconds of 2 hours 10 minutes")] // whole seconds, as the bar steps
	[InlineData(9000, 7800, "2 hours 10 minutes 0 seconds of 2 hours 10 minutes")] // never past the end
	[InlineData(36000, 90000, "10 hours 0 seconds of 25 hours")] // a day-long recording: hours, not days
	public void APosition_IsSaidAsATime_WithTheLength(double position, double length, string expected) =>
		Assert.Equal(expected, SeekSpeech.Value(position, length));

	[Theory]
	[InlineData(125, 0, "2 minutes 5 seconds")] // the length isn't known yet (a live stream, the first moment)
	[InlineData(125, -1, "2 minutes 5 seconds")]
	[InlineData(125, double.NaN, "2 minutes 5 seconds")]
	[InlineData(0, 0, "0 seconds")]
	[InlineData(-5, 100, "0 seconds of 1 minute 40 seconds")]
	[InlineData(double.NaN, 100, "0 seconds of 1 minute 40 seconds")]
	[InlineData(double.PositiveInfinity, double.PositiveInfinity, "0 seconds")]
	public void WithoutALength_OrWithNoTime_ItStillSaysSomethingTrue(double position, double length, string expected) =>
		Assert.Equal(expected, SeekSpeech.Value(position, length));

	[Fact]
	public void NoSpokenValue_IsABareNumber()
	{
		foreach (var position in new double[] { 0, 1, 59, 60, 3599, 3600, 3725, 86399 })
		{
			var said = SeekSpeech.Value(position, 86400);
			Assert.False(double.TryParse(said, out _), said);
			Assert.Contains(" of ", said);
		}
	}

	[Fact]
	public void BothSeekBars_AreTheSliderThatSaysTheTime()
	{
		var root = FindRepoRoot();
		var controls = XDocument.Load(Path.Combine(root, "FluentFin", "Controls", "MpvPlayerControls.xaml"));
		XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
		foreach (var name in new[] { "SeekBar", "MiniSeek" })
		{
			var bar = controls.Descendants().Single(e => (string?)e.Attribute(x + "Name") == name);
			Assert.Equal("SpokenTimeSlider", bar.Name.LocalName);
			Assert.Equal("using:FluentFin.Controls", bar.Name.NamespaceName);
			Assert.Equal("Seek", (string?)bar.Attribute("AutomationProperties.Name"));
		}

		// and that slider's peer answers with the words (a text value beside the number, WinUI's color slider's way)
		var slider = File.ReadAllText(Path.Combine(root, "FluentFin", "Controls", "SpokenTimeSlider.cs"));
		Assert.Contains("IValueProvider", slider);
		Assert.Contains("patternInterface == PatternInterface.Value ? this", slider);
		Assert.Contains("string IValueProvider.Value => SeekSpeech.Value(Element.Value, Element.Maximum);", slider);
		Assert.Contains("OnCreateAutomationPeer() => new Peer(this)", slider);
	}

	/// <summary>
	/// A style with TargetType="Slider" does not reach a derived type by itself in WinUI. The seek bars are dressed without one:
	/// by the Slider* resources that Slider's own template reads (the player's and each accent's), and by code that finds them by
	/// name. So the derived slider gets what the plain one got, as long as it keeps Slider's default style and nobody adds a
	/// style by type. A new one must target the derived type as well, and this test says so.
	/// </summary>
	[Fact]
	public void TheSpokenSlider_GetsExactlyWhatAPlainSliderGot()
	{
		var root = FindRepoRoot();
		var slider = File.ReadAllText(Path.Combine(root, "FluentFin", "Controls", "SpokenTimeSlider.cs"));
		Assert.Contains("DefaultStyleKey = typeof(Slider);", slider);

		// and both bars also ask for WinUI's own slider style by its key, so the look does not rest on the default style key alone.
		// The key is WinUI's (XamlControlsResources, merged in App.xaml), the same in every layout theme: the app must not define another
		var player = System.Xml.Linq.XDocument.Load(Path.Combine(root, "FluentFin", "Controls", "MpvPlayerControls.xaml"));
		var bars = player.Descendants().Where(e => e.Name.LocalName == "SpokenTimeSlider").ToList();
		Assert.Equal(2, bars.Count);
		Assert.All(bars, bar => Assert.Equal("{StaticResource DefaultSliderStyle}", (string?)bar.Attribute("Style")));
		Assert.Contains("<XamlControlsResources", File.ReadAllText(Path.Combine(root, "FluentFin", "App.xaml")));
		var redefined = new List<string>();

		var byType = new List<string>();
		var resources = new HashSet<string>(StringComparer.Ordinal);
		foreach (var project in new[] { "FluentFin", "FluentFin.Plugins", "FluentFin.UI.Core" })
		{
			foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project), "*.*", SearchOption.AllDirectories)
				.Where(f => f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
				.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
			{
				var text = File.ReadAllText(file);
				var name = Path.GetRelativePath(root, file);
				if (file.EndsWith(".xaml", StringComparison.Ordinal))
				{
					// a style or a template for the type, by any prefix: TargetType="Slider", TargetType="controls:SpokenTimeSlider"
					foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "TargetType=\"(\\w+:)?(Slider|SpokenTimeSlider)\""))
					{
						byType.Add($"{name}: {m.Value}");
					}

					if (text.Contains("x:Key=\"DefaultSliderStyle\"", StringComparison.Ordinal))
					{
						redefined.Add(name);
					}

					foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "x:Key=\"(Slider\\w+)\""))
					{
						resources.Add(m.Groups[1].Value);
					}
				}
				else if (!name.EndsWith("SpokenTimeSlider.cs", StringComparison.Ordinal)
					&& System.Text.RegularExpressions.Regex.IsMatch(text, @"new Style\s*\(\s*typeof\((Slider|SpokenTimeSlider)\)|TargetType\s*=\s*typeof\((Slider|SpokenTimeSlider)\)"))
				{
					byType.Add($"{name}: a Style for the type, built in code");
				}
			}
		}

		Assert.True(redefined.Count == 0, "DefaultSliderStyle is WinUI's key and the seek bars use it by name; a copy here would restyle them: " + string.Join(", ", redefined));
		Assert.True(byType.Count == 0, "A style by type does not reach the seek bars' derived slider. Give it a key, or target SpokenTimeSlider too and update this test:\n" + string.Join("\n", byType));

		// what does dress them: resources of Slider's own template, by its own keys (WinUI's lightweight styling), in the player and in the accents
		Assert.Superset(new HashSet<string> { "SliderTrackFill", "SliderTrackValueFill", "SliderThumbBackground", "SliderTrackThemeHeight" }, resources);
		Assert.All(resources, key => Assert.Matches("^Slider(Track|Thumb|Container|Outer|Inner|Header|Tick)", key));

		// and the code that finds a seek bar asks for a Slider by name, which a derived slider is
		Assert.Contains("Find<Slider>(bar, \"SeekBar\")", File.ReadAllText(Path.Combine(root, "FluentFin", "Themes", "DriveIn", "Controls", "DriveInPlayer.cs")));
		Assert.Contains("element is Slider { Name: SeekBarName }", File.ReadAllText(Path.Combine(root, "FluentFin", "Controls", "MpvPlayerKeys.cs")));
	}

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}
}
