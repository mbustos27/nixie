using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.21, read from the XAML: Settings &gt; Playback's connection-speed check and the Silo profile's settings: bound to what they show, in
/// Nixie's own button style (themed, no pills, no accent), named for Narrator, and the check stopped when its page is left.
/// </summary>
public sealed class Settings121XamlTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
	private static readonly XDocument Page = XDocument.Load(File("FluentFin/Views/SettingsPage.xaml"));
	private static readonly XDocument Panel = XDocument.Load(File("FluentFin/Controls/PlayerQualitySettingsPanel.xaml"));

	private static string File(string path)
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (!System.IO.File.Exists(Path.Combine(dir!.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return Path.Combine(dir.FullName, path);
	}

	private static XElement Named(XDocument page, string name) => page.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == name);

	[Theory]
	[InlineData("SpeedCheckButton", "Speed.CheckCommand")]
	[InlineData("SpeedUseAtHomeButton", "Speed.UseAtHomeCommand")]
	[InlineData("SpeedUseAwayButton", "Speed.UseAwayCommand")]
	public void TheSpeedChecksButtons_DoWhatTheySay_InNixiesStyle(string name, string command)
	{
		var button = Named(Panel, name);
		Assert.Equal($"{{x:Bind {command}}}", (string?)button.Attribute("Command"));
		Assert.Equal("{StaticResource NixieCompactButtonStyle}", (string?)button.Attribute("Style"));
	}

	[Fact]
	public void TheResult_ShowsOnlyWhenThereIsOne_AndItsButtonsOnlyWithASuggestion()
	{
		Assert.Equal("{x:Bind Speed.HasResult, Mode=OneWay}", (string?)Named(Panel, "SpeedResultCard").Attribute("Visibility"));
		Assert.Equal("{x:Bind Speed.HasSuggestion, Mode=OneWay}", (string?)Named(Panel, "SpeedUseAtHomeButton").Parent!.Attribute("Visibility"));
		var code = System.IO.File.ReadAllText(File("FluentFin/Controls/PlayerQualitySettingsPanel.xaml.cs"));
		Assert.Contains("Speed.Stop();", code[code.IndexOf("Unloaded +=", StringComparison.Ordinal)..], StringComparison.Ordinal);
		Assert.Contains("new ConnectionSpeedViewModel(Settings,", code, StringComparison.Ordinal); // the cards above it show what was applied
	}

	[Theory]
	[InlineData("AudioUseProfile", "audio", "AudioLanguageIsThisPc")]
	[InlineData("SubtitlesUseProfile", "subtitles", "SubtitleLanguageIsThisPc")]
	[InlineData("ModeUseProfile", "mode", "SubtitleModeIsThisPc")]
	[InlineData("NextUseProfile", "next", "NextEpisodeIsThisPc")]
	public void UseProfiles_IsBesideThisPcsOwnChoicesOnly(string name, string setting, string shown)
	{
		var button = Named(Page, name);
		Assert.Equal((setting, $"{{x:Bind ViewModel.{shown}, Mode=OneWay}}", "{x:Bind ViewModel.UseSiloProfileCommand}", "{StaticResource NixieCompactButtonStyle}"),
			((string?)button.Attribute("CommandParameter"), (string?)button.Attribute("Visibility"), (string?)button.Attribute("Command"), (string?)button.Attribute("Style")));
		Assert.StartsWith("Use the Silo profile's ", (string?)button.Attribute("AutomationProperties.Name"), StringComparison.Ordinal);
		Assert.Contains(button.Parent!.Elements(), e => e.Name == Presentation + "ComboBox" || e.Name == Presentation + "ToggleSwitch");
	}

	[Theory]
	[InlineData("AudioLanguageCard", "ViewModel.AudioLanguageSource")]
	[InlineData("SubtitleLanguageCard", "ViewModel.SubtitleLanguageSource")]
	[InlineData("SubtitleModeCard", "ViewModel.SubtitleModeSource")]
	[InlineData("AutoPlayCard", "ViewModel.NextEpisodeSource")]
	public void EachCard_SaysWhereItsValueComesFrom(string card, string source)
	{
		var description = (string?)Named(Page, card).Attribute("Description");
		Assert.Contains(source, description, StringComparison.Ordinal);
		Assert.EndsWith("Mode=OneWay}", description, StringComparison.Ordinal);
	}

	[Fact]
	public void TheSiloProfileCard_IsForASiloSignInOnly()
	{
		Assert.Equal("{x:Bind ViewModel.ShowsSiloProfile, Mode=OneWay}", (string?)Named(Page, "SiloProfileCard").Attribute("Visibility"));
		Assert.Equal("{x:Bind ViewModel.SaveToSiloProfileCommand}", (string?)Named(Page, "SaveToSiloProfileButton").Attribute("Command"));
	}
}
