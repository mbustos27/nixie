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
