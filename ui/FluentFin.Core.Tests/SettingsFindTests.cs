using System.Xml.Linq;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.13 (qol #14, the QOL pass of 2026-12-07): Settings' "Find a setting" box: its words, and what matches them.</summary>
public sealed class SettingsFindTests
{
	[Fact]
	public void EveryWordTyped_MustBeInTheSetting_InAnyCase_AndAnyOrder()
	{
		var words = SettingsFind.Words("  countdown NEXT ");
		Assert.Equal(["countdown", "NEXT"], words);
		Assert.True(SettingsFind.Matches(words, "Next episode countdown · At the end of an episode…"));
		Assert.False(SettingsFind.Matches(words, "Next episode · plays after 10 seconds"));
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData(null)]
	[InlineData("\"\"")]
	public void AnEmptyBox_MatchesEverything(string? query)
	{
		Assert.Empty(SettingsFind.Words(query));
		Assert.True(SettingsFind.Matches(SettingsFind.Words(query), null));
	}

	[Fact]
	public void QuotesAndCommas_AreNotPartOfTheWords()
	{
		Assert.Equal(["subtitles", "size"], SettingsFind.Words("\"subtitles\", size."));
	}

	[Fact]
	public void TheCountSaid_AndNothingFound_ArePlainWords()
	{
		Assert.Equal("No settings match “zzz”.", SettingsFind.Found(0, " zzz "));
		Assert.Equal("1 setting matches", SettingsFind.Found(1, "glass"));
		Assert.Equal("4 settings match", SettingsFind.Found(4, "sub"));
	}

	[Fact]
	public void ThePage_HasTheBox_OverItsGroups_AndClearsItOnLeaving()
	{
		var root = Find();
		var xaml = XDocument.Load(Path.Combine(root, "FluentFin", "Views", "SettingsPage.xaml"));
		XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation", x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var box = Assert.Single(xaml.Descendants(p + "TextBox"), b => (string?)b.Attribute(x + "Name") == "FindBox");
		Assert.Equal(("Find a setting", "Find a setting"), ((string?)box.Attribute("PlaceholderText"), (string?)box.Attribute(XName.Get("AutomationProperties.Name"))));
		Assert.Single(xaml.Descendants(p + "StackPanel"), s => (string?)s.Attribute(x + "Name") == "SettingsGroups");
		var code = File.ReadAllText(Path.Combine(root, "FluentFin", "Views", "SettingsPage.xaml.cs"));
		Assert.Contains("_find = new Controls.SettingsFindFilter(SettingsGroups);", code, StringComparison.Ordinal);
		Assert.Contains("Unloaded += (_, _) => FindBox.Text = \"\";", code, StringComparison.Ordinal);
		// only what the filter hid is shown again (a card a switch keeps hidden stays hidden); since the review of the qol stream (Minor 2)
		// by a hold over the page's own value (FluentFin.Tests SettingsFindHoldTests)
		var filter = File.ReadAllText(Path.Combine(root, "FluentFin", "Controls", "SettingsFindFilter.cs"));
		Assert.Contains("if (_hidden.Add(element))", filter, StringComparison.Ordinal);
		Assert.Contains("return 0; // kept hidden by the page", filter, StringComparison.Ordinal);
	}

	[Fact]
	public void EverySetting_IsUnderTheGroupsTheFindNarrows()
	{
		// the 1.13 integration: what the other 1.13 streams put in Settings (the accent's Accent color, the habits' In the player panel),
		// qol's renamed countdown and the Silo card all sit under SettingsGroups, the panel Find a setting narrows; nothing outside it
		var xaml = XDocument.Load(Path.Combine(Find(), "FluentFin", "Views", "SettingsPage.xaml"));
		XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation", x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var groups = Assert.Single(xaml.Descendants(p + "StackPanel"), s => (string?)s.Attribute(x + "Name") == "SettingsGroups");
		var settings = xaml.Descendants().Where(e => e.Name.LocalName is "SettingsCard" or "SettingsExpander" || e.Name.LocalName.EndsWith("SettingsPanel", StringComparison.Ordinal)).ToList();
		Assert.NotEmpty(settings);
		Assert.Empty(settings.Where(e => !e.Ancestors().Contains(groups)).Select(e => (string?)e.Attribute("Header") ?? (string?)e.Attribute(x + "Name") ?? e.Name.LocalName));
		// 1.14: and the Palette chips (Find a setting finds "Palette")
		foreach (var name in new[] { "AccentSection", "PlayerHabitsGroup", "SiloCard", "PaletteSection" })
		{
			Assert.Single(groups.Descendants(), e => (string?)e.Attribute(x + "Name") == name);
		}

		Assert.Single(groups.Descendants(), e => (string?)e.Attribute("Header") == "Next episode countdown");
	}

	private static string Find()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new InvalidOperationException("ui folder not found");
	}
}
