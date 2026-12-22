using System.Globalization;
using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// The player's menus never hide choices without a sign. An on-screen run showed five of seven subtitle choices in Classic, cut at a
/// row's edge with no scroll bar in sight: the list's place was 200 high, five rows of 40 exactly, and its scroll bar hides itself.
/// A list longer than its place is now cut mid-row, and the track lists say "More below" until their end is in view.
/// </summary>
public sealed class TrackListCutTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	/// <summary>A row of RadioButtons, and of a ListView, at 100 % text size.</summary>
	private const int Row = 40;

	private static string Root()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			if (File.Exists(Path.Combine(dir.FullName, "ui", "FluentFin", "Controls", "MpvPlayerControls.xaml")))
			{
				return dir.FullName;
			}
		}

		throw new DirectoryNotFoundException("the repository's root");
	}

	private static readonly XDocument s_menu = XDocument.Load(Path.Combine(Root(), "ui", "FluentFin", "Controls", "MpvPlayerControls.xaml"));

	private static readonly string s_code = File.ReadAllText(Path.Combine(Root(), "ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs"));

	private static XElement Named(string name) => s_menu.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == name);

	[Theory]
	[InlineData("AudioTracksScroller", "AudioTracks", "AudioMoreNote", 340)]
	[InlineData("SubtitleTracksScroller", "SubtitleTracks", "SubtitleMoreNote", 300)]
	public void A_track_list_longer_than_its_place_is_cut_mid_row_and_says_more_are_below(string scroller, string list, string note, int cap)
	{
		var view = Named(scroller);
		Assert.Equal(cap.ToString(CultureInfo.InvariantCulture), (string?)view.Attribute("MaxHeight"));
		Assert.Equal(Row / 2, cap % Row); // half a row shows at the cut
		Assert.True(cap >= 7 * Row, "Off and six tracks show whole");
		Assert.Equal("Auto", (string?)view.Attribute("VerticalScrollBarVisibility"));
		Assert.Equal("OnTrackListViewChanged", (string?)view.Attribute("ViewChanged"));
		Assert.Same(view, Named(list).Parent);
		Assert.Equal("OnTrackListSizeChanged", (string?)Named(list).Attribute("SizeChanged"));

		var line = Named(note);
		Assert.Equal("More below: scroll, or press Down", (string?)line.Attribute("Text"));
		Assert.Equal("Collapsed", (string?)line.Attribute("Visibility"));
		Assert.Same(view, line.ElementsBeforeSelf().Last()); // right under its list

		Assert.Contains($"{note}.Visibility = VisibleIf(MoreBelow({scroller}.VerticalOffset, {scroller}.ScrollableHeight));", s_code, StringComparison.Ordinal);
		Assert.Contains("public static bool MoreBelow(double offset, double scrollable) => scrollable - offset > 0.5;", s_code, StringComparison.Ordinal);
		Assert.Matches(@"OnTracksMenuOpened\(object\? sender, object e\)\s*\{\s*OnMenuOpened\(sender, e\);\s*ShowMoreBelow\(\);", s_code);
	}

	[Fact]
	public void The_quality_list_is_cut_mid_row_too()
	{
		var cap = int.Parse((string?)Named("QualityList").Attribute("MaxHeight") ?? "", CultureInfo.InvariantCulture);
		Assert.Equal(Row / 2, cap % Row);
	}

	/// <summary>No list in the player's menus is capped on a row's edge: a new one with a MaxHeight has to pick a mid-row height.</summary>
	[Fact]
	public void No_list_of_the_players_menus_is_capped_on_a_rows_edge()
	{
		string[] lists = ["ScrollViewer", "ListView", "RadioButtons", "ItemsRepeater", "ItemsControl"];
		var capped = s_menu.Descendants().Where(e => lists.Contains(e.Name.LocalName) && e.Attribute("MaxHeight") is not null)
			.Select(e => (Name: (string?)e.Attribute(Xaml + "Name") ?? e.Name.LocalName, Cap: int.Parse((string)e.Attribute("MaxHeight")!, CultureInfo.InvariantCulture))).ToList();
		Assert.True(capped.Count >= 3, $"{capped.Count} capped lists read");
		Assert.All(capped, c => Assert.True(c.Cap % Row != 0, $"{c.Name} is capped at {c.Cap}, a whole number of rows"));
	}
}
