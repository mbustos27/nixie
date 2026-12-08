using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (QOL pass 2, section 5 #8): "Learn skips from my seeks" says what it does, both ways it learns: a skip of an
/// episode's start is offered on the next ones (one seek, per season), and the same part skipped in two episodes asks to skip
/// it every time (the backend's skip_rules: both under OPTIONS.learn, the switch's setting).
/// </summary>
public sealed class LearnSkipsWordsTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	[Fact]
	public void LearnSkips_SaysItOffersASkippedStart_OnTheNextEpisodes_AndAsksAfterTwo()
	{
		var doc = XDocument.Load(Path.Combine(RepoRoot, "FluentFin/Views/SettingsPage.xaml"));
		var card = doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "LearnSkipsCard");

		Assert.Equal("Learn skips from my seeks", (string?)card.Attribute("Header"));
		Assert.Equal("When you skip the start of an episode, offers it on the next ones. Skip the same part in two episodes and Nixie asks to skip it every time.",
			(string?)card.Attribute("Description"));
		Assert.Equal("{x:Bind ViewModel.LearnIntros, Mode=TwoWay}", (string?)card.Descendants().Single(e => e.Name.LocalName == "ToggleSwitch").Attribute("IsOn"));
	}

	private static string RepoRoot { get; } = FindRepoRoot();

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
