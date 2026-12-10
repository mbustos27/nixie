using System.Text.RegularExpressions;
using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.14 (the stale shared page): a theme switch leaves a shared page that is showing as it is (no reload: its scroll and
/// focus stay), so it takes the new theme's dress in place (SharedPageDress, on ThemeResources.Applied). Settings switched from
/// Drive-in to Classic kept Drive-in's maroon ground and spaced capitals, and a palette picked under Theme changed nothing on
/// it. The gate's palette114switch reads Settings drawn in place against Settings opened anew.
/// </summary>
public sealed partial class SharedPageDressTests
{
	private static string AppFile(params string[] parts) => AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts]));

	/// <summary>Theme keys a shared page reads that the refresh does not swap, and why that is right.</summary>
	private static readonly Dictionary<string, string> s_readWhenMade = new()
	{
		// the Collection page's cards take the template as each card is made; no switch happens on that page (a switch is made
		// in Settings, or in "Choose a look" over the first page after a sign-in)
		["PosterTemplate"] = "the Collection page's cards",
	};

	[GeneratedRegex(@"x:Key=""([^""]+)""")]
	private static partial Regex Key();

	[GeneratedRegex(@"\{(?:Theme|Static)Resource\s+(\w+)\}")]
	private static partial Regex Use();

	[Fact]
	public void A_shared_page_takes_every_key_it_reads_from_the_layout_theme_again_on_a_switch()
	{
		var root = Path.GetDirectoryName(AppFile("FluentFin.csproj"))!;
		// the layout themes' dictionaries (Themes\<theme>\*.xaml, not their views' own resources)
		var themeKeys = Directory.EnumerateDirectories(Path.Combine(root, "Themes"))
			.SelectMany(d => Directory.EnumerateFiles(d, "*.xaml", SearchOption.TopDirectoryOnly))
			.SelectMany(f => Key().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).ToHashSet();
		var swapped = SharedPageDress.BrushKeys.Concat(SharedPageDress.StyleKeys).ToHashSet();
		var missing = new List<string>();
		var pages = 0;
		foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "Views"), "*.xaml", SearchOption.AllDirectories))
		{
			// a shared page dressed by the theme: it wears the shared pages' ground or title (Classic's own pages in Views are
			// its views, shown again on a switch)
			var text = File.ReadAllText(path);
			if (!text.Contains("{ThemeResource PageGroundBrush}", StringComparison.Ordinal) && !text.Contains("{StaticResource PageHeaderStyle}", StringComparison.Ordinal))
			{
				continue;
			}

			pages++;
			foreach (var key in Use().Matches(text).Select(m => m.Groups[1].Value).Distinct())
			{
				if (themeKeys.Contains(key) && !swapped.Contains(key) && !s_readWhenMade.ContainsKey(key))
				{
					missing.Add($"{Path.GetFileName(path)}: {key}");
				}
			}
		}

		Assert.Empty(missing);
		Assert.True(pages >= 6, $"{pages} shared pages found (Settings, Collections, a collection, Libraries, a person, search)");
		// the two every shared page has
		Assert.Contains("PageGroundBrush", SharedPageDress.BrushKeys);
		Assert.Contains("PageHeaderStyle", SharedPageDress.StyleKeys);
	}

	[Fact]
	public void The_switch_dresses_the_page_shown_in_place_with_its_title_case_and_grid()
	{
		var resources = File.ReadAllText(AppFile("Services", "ThemeResources.cs"));
		// on every switch (Applied), with the dictionary the switch left
		Assert.Contains("Applied += SharedPageDress.OnApplied;", resources, StringComparison.Ordinal);
		Assert.Contains("Outgoing = outgoing;", resources, StringComparison.Ordinal);
		var dress = File.ReadAllText(AppFile("Services", "SharedPageDress.cs"));
		// the title cased by the new theme (Drive-in's capitals gone in Classic), the gutter and title y laid again
		Assert.Contains("title.Text = PageGrid.Title(name);", dress, StringComparison.Ordinal);
		Assert.Contains("PageGrid.Update(element);", dress, StringComparison.Ordinal);
		// never the dictionary kept behind the new one as a source of the new dress; a Light or Dark change reads the key again
		Assert.Contains("ThemeResources.IsBehind(dictionary)", dress, StringComparison.Ordinal);
		Assert.Contains("element.ActualThemeChanged += OnSideChanged;", dress, StringComparison.Ordinal);
		// in place: no navigation from here
		Assert.DoesNotContain("Navigate", dress, StringComparison.Ordinal);
	}
}
