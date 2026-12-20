using System.Xml.Linq;
using FluentFin.Themes.Editorial.Controls;

namespace FluentFin.Tests;

/// <summary>Nixie 1.18: the themes' chapter parts stay wired to the shared player (Drive-in's bulbs, Editorial's paused column).</summary>
public sealed class ChapterThemeTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string Find(params string[] parts)
	{
		var relative = Path.Combine(["ui", "FluentFin", .. parts]);
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, relative);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(relative);
	}

	private static XDocument Xaml(params string[] parts) => XDocument.Load(Find(parts));

	[Fact]
	public void EditorialsColumn_ReadsPartsThePlayerStillHas()
	{
		var names = Xaml("Controls", "MpvPlayerControls.xaml").Descendants().Select(e => (string?)e.Attribute(X + "Name")).OfType<string>().ToHashSet();
		Assert.All(EditorialPlayer.Parts, part => Assert.Contains(part, names));
	}

	[Fact]
	public void EditorialsTopBarStyle_TurnsTheColumnOn_ThroughTheStyleSoASwitchTakesItOff()
	{
		var style = Xaml("Themes", "Editorial", "Editorial.xaml").Descendants()
			.Single(e => e.Name.LocalName == "Style" && (string?)e.Attribute(X + "Key") == "PlayerTopBarStyle");

		Assert.Contains(style.Elements(), s => (string?)s.Attribute("Property") == "ec:EditorialPlayer.Column" && (string?)s.Attribute("Value") == "True");
	}

	[Fact]
	public void TheSharedPlayer_ExposesItsChapters_ToThemes()
	{
		var code = File.ReadAllText(Find("Controls", "MpvPlayerControls.xaml.cs"));
		Assert.Contains("public IReadOnlyList<PlayerChapter> Chapters", code);
		Assert.Contains("public event EventHandler? ChaptersChanged", code);
	}
}
