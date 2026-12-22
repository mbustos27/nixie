using FluentFin.Core.Mpv;
using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// The player's menus never hide choices without a sign. An on-screen run showed five of seven subtitle choices in Classic, cut at a
/// row's edge with no scroll bar in sight: the list's place was 200 high, five rows of 40 exactly, and its scroll bar hides itself.
/// A list now takes the room the window has; one longer than that is cut mid-row, with a mark that stays while rows are hidden,
/// and it opens on the track that plays. No words teach scrolling.
/// </summary>
public sealed class TrackListCutTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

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

	// -- the rule (TrackListLayout): the window's room, a mid-row cut, a least and a most ------------------------------------

	[Theory]
	[InlineData(7, 1000, 420, false)] // a tall window: Off and six tracks whole, nothing cut
	[InlineData(7, 300, 300, false)] // 280 of rows in 300 of room
	[InlineData(7, 279, 260, true)] // one row short: six and a half
	[InlineData(7, 200, 180, true)] // 1.21.1's 200: four and a half, not five exactly
	[InlineData(7, 100, 140, true)] // the smallest window: three and a half rows, never less
	[InlineData(7, -50, 140, true)]
	[InlineData(7, double.NaN, 140, true)] // the room not known
	[InlineData(30, 5000, 420, true)] // never a wall over the video: ten and a half
	[InlineData(3, 100, 140, false)]
	[InlineData(0, 400, 400, false)]
	public void A_list_takes_the_windows_room_and_is_cut_mid_row_when_that_is_short(int rows, double room, double cap, bool cut)
	{
		var got = TrackListLayout.Cap(room, rows);
		Assert.Equal(cap, got);
		Assert.Equal(cut, rows * TrackListLayout.Row > got);
		if (cut)
		{
			Assert.Equal(TrackListLayout.Row / 2, got % TrackListLayout.Row); // half a row shows at the cut
		}
	}

	[Fact]
	public void Every_room_and_every_length_gives_all_rows_or_a_mid_row_cut_within_the_bounds()
	{
		for (var rows = 0; rows <= 60; rows++)
		{
			for (var room = -100.0; room <= 1500; room += 7)
			{
				var cap = TrackListLayout.Cap(room, rows);
				Assert.InRange(cap, TrackListLayout.Least, TrackListLayout.Most);
				Assert.True(cap <= Math.Max(room, TrackListLayout.Least), $"{rows} rows in {room}: {cap}");
				Assert.True(rows * TrackListLayout.Row <= cap || cap % TrackListLayout.Row == TrackListLayout.Row / 2, $"{rows} rows in {room}: {cap}");
			}
		}
	}

	[Fact]
	public void The_room_is_what_is_above_the_button_less_the_menus_edges_and_its_other_content()
	{
		Assert.Equal(1000 - 42 - 250, TrackListLayout.Room(1000, 250));
		Assert.Equal(3.5 * 40, TrackListLayout.Least);
		Assert.Equal(10.5 * 40, TrackListLayout.Most);
	}

	[Theory]
	[InlineData(0, 280, 280, false, 0, 0)] // every row shows: no mark
	[InlineData(0, 280, 280.4, false, 0, 0)] // a fraction of a pixel at 150 % is not a hidden row
	[InlineData(0, 180, 280, true, 0, 115.71)]
	[InlineData(100, 180, 280, true, 64.29, 115.71)] // at the end the mark ends at the list's end
	[InlineData(500, 180, 280, true, 64.29, 115.71)]
	[InlineData(0, 140, 4000, true, 0, 24)] // never too short to see
	[InlineData(0, 0, 280, false, 0, 0)] // not laid out yet
	public void The_mark_stays_while_rows_are_hidden_and_goes_when_all_show(double offset, double viewport, double extent, bool shown, double top, double length)
	{
		var mark = TrackListLayout.Mark(offset, viewport, extent);
		Assert.Equal(shown, mark is not null);
		if (mark is { } at)
		{
			Assert.Equal(top, at.Top, 2);
			Assert.Equal(length, at.Length, 2);
			Assert.True(at.Top >= 0 && at.Top + at.Length <= viewport + 0.01);
		}
	}

	[Theory]
	[InlineData(-1, 180, 480, 0)] // nothing chosen
	[InlineData(0, 180, 480, 0)]
	[InlineData(3, 180, 480, 0)] // the fourth row is whole in four and a half
	[InlineData(4, 180, 480, 90)] // the fifth was the half row: now mid-list
	[InlineData(11, 180, 480, 300)] // the last: the list's end
	[InlineData(6, 420, 280, 0)] // every row shows
	public void The_list_opens_on_the_chosen_track(int index, double viewport, double extent, double offset)
	{
		var at = TrackListLayout.OffsetToShow(index, viewport, extent);
		Assert.Equal(offset, at);
		if (index >= 0 && extent > viewport)
		{
			Assert.True(index * TrackListLayout.Row >= at && ((index + 1) * TrackListLayout.Row) - at <= viewport, "the chosen row is whole in view");
		}
	}

	// -- rows taller than 40 (a label that wraps makes every row of its list taller), and the keyboard's row ------------------

	[Theory]
	[InlineData(12, 1000, 52, 390)] // seen on screen: 420 was eight rows of 52 and 4 px, a row's edge; now seven and a half
	[InlineData(12, 300, 52, 286)] // five and a half
	[InlineData(12, 100, 52, 130)] // the smallest window: two and a half of these
	[InlineData(8, 1000, 52, 420)] // all eight fit: nothing cut
	[InlineData(12, 1000, 42, 399)] // Cinematic's rows, 40 and 2 between
	[InlineData(12, 1000, 0, 420)] // a height not known counts as 40
	public void Taller_rows_are_cut_mid_row_too(int rows, double room, double row, double cap)
	{
		var got = TrackListLayout.Cap(room, rows, row);
		Assert.Equal(cap, got);
		if (row > 0 && rows * row > got)
		{
			Assert.Equal(row / 2, got % row);
			Assert.True(got <= TrackListLayout.Most);
		}
	}

	[Fact]
	public void The_rows_height_is_read_from_the_list_as_laid_out()
	{
		Assert.Equal(52, TrackListLayout.RowOf(624, 12));
		Assert.Equal(42, TrackListLayout.RowOf(502, 12, spacing: 2));
		Assert.Equal(TrackListLayout.Row, TrackListLayout.RowOf(0, 12)); // not laid out yet
		Assert.Equal(TrackListLayout.Row, TrackListLayout.RowOf(300, 0));
	}

	[Theory]
	[InlineData(160, 40, 0, 180, 480, 20)] // Down onto the half row at the cut: it comes whole into view
	[InlineData(200, 40, 20, 180, 480, 60)] // and the next
	[InlineData(440, 40, 260, 180, 480, 300)] // the last row: the list's end
	[InlineData(40, 40, 60, 180, 480, 40)] // Up onto a row cut at the top
	[InlineData(0, 40, 60, 180, 480, 0)]
	[InlineData(80, 40, 60, 180, 480, 60)] // whole in view already: nothing moves
	[InlineData(0, 300, 100, 180, 480, 0)] // a row taller than the list shows from its top
	[InlineData(40, 40, 0, 0, 0, 0)] // not laid out
	public void The_list_scrolls_the_least_that_shows_the_row_the_keyboard_lands_on(double top, double height, double offset, double viewport, double extent, double want)
	{
		Assert.Equal(want, TrackListLayout.OffsetToReveal(top, height, offset, viewport, extent));
	}

	[Fact]
	public void Walking_down_and_back_up_a_long_list_keeps_every_row_whole_in_view()
	{
		foreach (var (row, viewport, rows) in new[] { (40.0, 180.0, 12), (52.0, 390.0, 12), (42.0, 105.0, 30), (40.0, 140.0, 7) })
		{
			var extent = rows * row;
			var offset = 0.0;
			foreach (var i in Enumerable.Range(0, rows).Concat(Enumerable.Range(0, rows).Reverse()))
			{
				offset = TrackListLayout.OffsetToReveal(i * row, row, offset, viewport, extent);
				Assert.True(i * row >= offset - 0.001 && ((i + 1) * row) <= offset + viewport + 0.001, $"row {i} of {rows} at {offset}");
			}
		}
	}

	[Theory]
	[InlineData("AudioTracks", "Margin")]
	[InlineData("SubtitleTracks", "Margin")]
	[InlineData("QualityList", "Padding")]
	public void A_lists_rows_scroll_into_view_under_the_keyboard_and_end_short_of_the_mark(string list, string inset)
	{
		Assert.Equal("OnTrackRowGotFocus", (string?)Named(list).Attribute("GotFocus"));
		Assert.Equal("0,0,8,0", (string?)Named(list).Attribute(inset)); // the keyboard's frame and the mark (3 wide, 1 in) both whole
		Assert.Contains("Reveal(list, e.OriginalSource);", s_code, StringComparison.Ordinal);
		Assert.Contains("TrackListLayout.OffsetToReveal(top, row.ActualHeight, list.VerticalOffset, list.ViewportHeight, list.ExtentHeight)", s_code, StringComparison.Ordinal);
		Assert.Contains("row.StartBringIntoView(", s_code, StringComparison.Ordinal);
		Assert.Contains("_audioRow = TrackListLayout.RowOf(AudioTracksScroller.ExtentHeight, _audioChoices.Count);", s_code, StringComparison.Ordinal);
		Assert.Contains("_subtitleRow = TrackListLayout.RowOf(SubtitleTracksScroller.ExtentHeight, _subtitleChoices.Count);", s_code, StringComparison.Ordinal);
	}

	// -- Cinematic's panel: its Audio and Subtitles lists were not scrolled at all ---------------------------------------------

	private static readonly string s_cinematicPath = Path.Combine(Root(), "ui", "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml");

	private static readonly XDocument s_cinematic = XDocument.Load(s_cinematicPath);

	private static readonly string s_cinematicCode = File.ReadAllText(s_cinematicPath + ".cs");

	private static XElement InCinematic(string name) => s_cinematic.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == name);

	[Theory]
	[InlineData("Audio")]
	[InlineData("Subtitle")]
	public void Cinematics_track_lists_scroll_with_the_mark_and_bring_the_keyboards_row_into_view(string kind)
	{
		var list = InCinematic(kind + "List");
		var view = InCinematic(kind + "Scroller");
		Assert.Same(view, list.Parent);
		Assert.Equal("ScrollViewer", view.Name.LocalName);
		Assert.Null(view.Attribute("MaxHeight")); // the window's room, set as the part fills
		Assert.Equal("TrackList_ViewChanged", (string?)view.Attribute("ViewChanged"));
		Assert.Equal("TrackList_GotFocus", (string?)list.Attribute("GotFocus"));
		Assert.Equal("0,0,8,0", (string?)list.Attribute("Margin")); // the keyboard's frame whole beside the mark

		var mark = InCinematic(kind + "ScrollMark");
		Assert.Same(view, mark.ElementsBeforeSelf().Single());
		Assert.Equal("Collapsed", (string?)mark.Attribute("Visibility"));
		Assert.Equal("False", (string?)mark.Attribute("IsHitTestVisible"));
		Assert.Equal("Raw", (string?)mark.Attribute("AutomationProperties.AccessibilityView"));

		Assert.Contains($"MpvPlayerControls.ShowScrollMark({kind}ScrollMark, {kind}Scroller);", s_cinematicCode, StringComparison.Ordinal);
		Assert.Contains($"Fit({kind}Scroller, root, controls.{kind}Choices.Count);", s_cinematicCode, StringComparison.Ordinal);
		Assert.Contains($"Place({kind}Scroller, ", s_cinematicCode, StringComparison.Ordinal);
	}

	[Fact]
	public void Cinematics_lists_take_the_room_under_them_and_keep_their_place_when_a_pick_fills_them_again()
	{
		Assert.Equal(400 - 250 - 29, TrackListLayout.RoomUnder(400, 250));
		Assert.Equal(105, TrackListLayout.Cap(TrackListLayout.RoomUnder(400, 250), 7, 42)); // the smallest window: two and a half rows, the rest by scrolling
		Assert.Equal(420, TrackListLayout.Cap(TrackListLayout.RoomUnder(1392, 250), 7, 42)); // a normal window: all seven
		Assert.Contains("TrackListLayout.Cap(TrackListLayout.RoomUnder(root.Size.Height, top), rows, TrackRow)", s_cinematicCode, StringComparison.Ordinal);
		Assert.Contains("FitTrackLists(controls, fresh ? null : audioAt, fresh ? null : subtitlesAt);", s_cinematicCode, StringComparison.Ordinal);
		Assert.Contains("_tracksFresh = part == Part.Tracks;", s_cinematicCode, StringComparison.Ordinal);
		Assert.Contains("root.Changed += OnRootChanged;", s_cinematicCode, StringComparison.Ordinal);
		Assert.Contains("root.Changed -= OnRootChanged;", s_cinematicCode, StringComparison.Ordinal);
	}

	/// <summary>
	/// The part scrolls sideways in a window narrower than its columns, a keyboard's arrows move between its choices (only Tab and
	/// a gamepad did), and the wheel over the panel never reaches the player's volume.
	/// </summary>
	[Fact]
	public void Cinematics_tracks_part_is_reachable_in_a_narrow_window_by_arrows_and_by_the_wheel()
	{
		var part = InCinematic("TracksPart");
		Assert.Equal("ScrollViewer", part.Name.LocalName);
		Assert.Equal("Auto", (string?)part.Attribute("HorizontalScrollBarVisibility"));
		Assert.Equal("Disabled", (string?)part.Attribute("VerticalScrollMode"));
		var columns = InCinematic("TracksColumns");
		Assert.Same(part, columns.Parent);
		Assert.Equal("Enabled", (string?)columns.Attribute("XYFocusKeyboardNavigation"));
		Assert.Equal("Panel_PointerWheelChanged", (string?)InCinematic("Panel").Attribute("PointerWheelChanged"));
		Assert.Contains("Panel_PointerWheelChanged(object sender, PointerRoutedEventArgs e) => e.Handled = true;", s_cinematicCode, StringComparison.Ordinal);
	}

	// -- the menu no wider than the window -------------------------------------------------------------------------------------

	[Theory]
	[InlineData(2560, 200)]
	[InlineData(570, 200)] // the whole menu still fits
	[InlineData(500, 130)] // the app's smallest window
	[InlineData(400, 120)] // never narrower than a radio button and a few words
	[InlineData(double.NaN, 200)]
	public void The_audio_column_gives_way_in_a_window_narrower_than_the_menu(double window, double width)
	{
		var got = TrackListLayout.AudioWidth(window);
		Assert.Equal(width, got);
		if (window >= 500)
		{
			Assert.True(got + TrackListLayout.BesideAudio <= window, "the menu and a margin each side fit the window");
		}
	}

	[Fact]
	public void The_menu_reads_the_windows_width_as_it_opens_and_the_markup_agrees_with_the_rule()
	{
		Assert.Contains("AudioColumn.Width = TrackListLayout.AudioWidth(XamlRoot?.Size.Width ?? double.NaN);", s_code, StringComparison.Ordinal);
		Assert.Equal("200", (string?)Named("AudioColumn").Attribute("Width"));
		var grid = Named("AudioColumn").Parent!;
		Assert.Equal("24", (string?)grid.Attribute("ColumnSpacing"));
		Assert.Equal("300", (string?)grid.Descendants().Where(e => e.Name.LocalName == "ColumnDefinition").ElementAt(1).Attribute("Width"));
		Assert.Equal(24 + 300 + 26 + 20, TrackListLayout.BesideAudio);
	}

	// -- Cinematic: an arrow steps the keyboard one choice; the list's scroller never takes the key ---------------------------

	[Theory]
	[InlineData(38, PanelMove.Up)] // a keyboard's arrows
	[InlineData(40, PanelMove.Down)]
	[InlineData(37, PanelMove.Left)]
	[InlineData(39, PanelMove.Right)]
	[InlineData(203, PanelMove.Up)] // the D-pad
	[InlineData(204, PanelMove.Down)]
	[InlineData(205, PanelMove.Left)]
	[InlineData(206, PanelMove.Right)]
	[InlineData(211, PanelMove.Up)] // the left stick
	[InlineData(212, PanelMove.Down)]
	[InlineData(214, PanelMove.Left)]
	[InlineData(213, PanelMove.Right)]
	public void An_arrow_and_the_dpad_ask_for_the_same_step(int key, PanelMove move) => Assert.Equal(move, PanelArrows.Of(key));

	[Theory]
	[InlineData(13)] // Enter picks
	[InlineData(32)] // Space
	[InlineData(9)] // Tab
	[InlineData(27)] // Esc closes
	[InlineData(33)] // Page Up
	[InlineData(34)]
	[InlineData(36)] // Home
	[InlineData(35)]
	[InlineData(195)] // the gamepad's A
	[InlineData(0)]
	public void No_other_key_is_a_step(int key) => Assert.Null(PanelArrows.Of(key));

	/// <summary>
	/// The key is taken on each list itself, inside its scroller, so the scroller's own Up and Down (a third of the list a press,
	/// the keyboard left behind out of view) never run; the step is always handled, moved or not.
	/// </summary>
	[Fact]
	public void Cinematics_lists_take_the_arrows_before_their_scrollers_do()
	{
		foreach (var name in new[] { "AudioList", "SubtitleList", "TracksColumns" })
		{
			Assert.Equal("Tracks_KeyDown", (string?)InCinematic(name).Attribute("KeyDown"));
		}

		Assert.Null(InCinematic("AudioScroller").Attribute("KeyDown"));
		Assert.Matches(@"PanelArrows\.Of\(\(int\)e\.Key\) is not \{ \} move\)\s*\{\s*return;\s*\}\s*e\.Handled = true;", s_cinematicCode);
		Assert.Contains("FocusManager.TryMoveFocus(way, new FindNextElementOptions { SearchRoot = this });", s_cinematicCode, StringComparison.Ordinal);
	}

	// -- the menus use the rule ---------------------------------------------------------------------------------------------

	[Theory]
	[InlineData("AudioTracksScroller", "AudioTracks", "AudioScrollMark")]
	[InlineData("SubtitleTracksScroller", "SubtitleTracks", "SubtitleScrollMark")]
	public void A_track_list_has_no_fixed_height_and_a_mark_that_takes_no_room_and_no_input(string scroller, string list, string mark)
	{
		var view = Named(scroller);
		Assert.Null(view.Attribute("MaxHeight")); // the window's room, set as the menu opens
		Assert.Equal("Auto", (string?)view.Attribute("VerticalScrollBarVisibility"));
		Assert.Equal("OnTrackListViewChanged", (string?)view.Attribute("ViewChanged"));
		Assert.Equal("OnTrackListSizeChanged", (string?)view.Attribute("SizeChanged"));
		Assert.Same(view, Named(list).Parent);
		Assert.Equal("OnTrackListSizeChanged", (string?)Named(list).Attribute("SizeChanged"));
		AssertMark(mark, view);

		Assert.Contains($"{scroller}.MaxHeight = ListCap(TracksButton, {scroller}, ", s_code, StringComparison.Ordinal);
		Assert.Contains($"ShowScrollMark({mark}, {scroller});", s_code, StringComparison.Ordinal);
		Assert.Contains($"ShowChosen({scroller}, ", s_code, StringComparison.Ordinal);
	}

	[Fact]
	public void The_quality_list_follows_the_same_rule()
	{
		var list = Named("QualityList");
		Assert.Null(list.Attribute("MaxHeight"));
		AssertMark("QualityScrollMark", list);
		Assert.Contains("QualityList.MaxHeight = ListCap(QualityButton, QualityList, items.Count, ", s_code, StringComparison.Ordinal);
		Assert.Contains("ShowScrollMark(QualityScrollMark, _qualityScroller);", s_code, StringComparison.Ordinal);
	}

	/// <summary>The mark lies over its list's right edge in the same cell: it takes no row, no click and no place in the screen reader's tree.</summary>
	private static void AssertMark(string name, XElement list)
	{
		var mark = Named(name);
		Assert.Equal("Border", mark.Name.LocalName);
		Assert.Equal("Grid", mark.Parent!.Name.LocalName);
		Assert.Same(list, mark.ElementsBeforeSelf().Single());
		Assert.Equal("Collapsed", (string?)mark.Attribute("Visibility"));
		Assert.Equal("False", (string?)mark.Attribute("IsHitTestVisible"));
		Assert.Equal("Right", (string?)mark.Attribute("HorizontalAlignment"));
		Assert.Equal("Top", (string?)mark.Attribute("VerticalAlignment"));
		Assert.Equal("Raw", (string?)mark.Attribute("AutomationProperties.AccessibilityView"));
	}

	[Fact]
	public void The_cap_and_the_mark_come_from_the_rule_and_the_window()
	{
		Assert.Contains("TrackListLayout.Cap(TrackListLayout.Room(top, OtherContent(list, otherwise)), rows, row)", s_code, StringComparison.Ordinal);
		Assert.Contains("button.TransformToVisual(null)", s_code, StringComparison.Ordinal);
		Assert.Contains("TrackListLayout.Mark(list.VerticalOffset, list.ViewportHeight, list.ExtentHeight)", s_code, StringComparison.Ordinal);
		Assert.Contains("TrackListLayout.OffsetToShow(", s_code, StringComparison.Ordinal);
		// once open, a list is only ever brought down: nothing grows under the pointer
		Assert.Contains("AudioTracksScroller.MaxHeight = Math.Min(AudioTracksScroller.MaxHeight, ", s_code, StringComparison.Ordinal);
		Assert.Contains("SubtitleTracksScroller.MaxHeight = Math.Min(SubtitleTracksScroller.MaxHeight, ", s_code, StringComparison.Ordinal);
	}

	/// <summary>No list in the player's menus has a height written in the markup, and none teaches scrolling in words.</summary>
	[Fact]
	public void No_list_of_the_players_menus_has_a_fixed_height_or_words_about_scrolling()
	{
		string[] lists = ["ScrollViewer", "ListView", "RadioButtons", "ItemsRepeater", "ItemsControl"];
		var seen = s_menu.Descendants().Where(e => lists.Contains(e.Name.LocalName)).ToList();
		Assert.True(seen.Count >= 5, $"{seen.Count} lists read");
		Assert.All(seen, e => Assert.True(e.Attribute("MaxHeight") is null && e.Attribute("Height") is null, $"{(string?)e.Attribute(Xaml + "Name") ?? e.Name.LocalName} has a fixed height"));
		Assert.DoesNotContain(s_menu.Descendants().Attributes("Text"), a => a.Value.Contains("More below", StringComparison.OrdinalIgnoreCase) || a.Value.Contains("scroll", StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// "Item 5 of 7" for a screen reader: the track lists hold plain labels in the platform's RadioButtons, which numbers its own
	/// rows (position and size of set). Rows wrapped in something else would lose that.
	/// </summary>
	[Fact]
	public void The_track_lists_stay_the_platforms_radio_buttons_which_number_their_rows()
	{
		Assert.Equal("RadioButtons", Named("AudioTracks").Name.LocalName);
		Assert.Equal("RadioButtons", Named("SubtitleTracks").Name.LocalName);
		Assert.Contains("list.Items.Add(choice.Label);", s_code, StringComparison.Ordinal);
		Assert.Equal("ListView", Named("QualityList").Name.LocalName);
	}
}
