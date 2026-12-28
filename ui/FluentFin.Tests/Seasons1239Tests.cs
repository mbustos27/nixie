using FluentFin.Controls;
using Windows.System;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.9: the queue 1.23.8's reviews left for the season strip (Drive-in) and the season list (Editorial).
/// The arithmetic: FluentFin.Core.Tests\Strip1239Tests. The running app: tools\ui-harness\offscreen\then-1236-overlap.ps1,
/// parts seasonpad (the gate's overlap1236), seasonbrowse and seasonglide (overlap1238).
/// What is asserted from the source's text here is the wiring no off-screen run can drive: nothing can raise a real wheel or
/// pointer event on a desktop nobody sees, so the gate proves what the entry points do, and these prove that each real event
/// goes to its entry point and that the harness's pointer calls the same ones.
/// </summary>
public sealed class Seasons1239Tests
{
	private static string Root => Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin");

	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts])).Replace("\r\n", "\n");

	// ---- item 5: Down from the top bar comes back to where Up left from

	[Theory]
	[InlineData(VirtualKey.Down, true)]
	[InlineData(VirtualKey.GamepadDPadDown, true)]
	[InlineData(VirtualKey.GamepadLeftThumbstickDown, true)]
	[InlineData(VirtualKey.Up, false)]
	[InlineData(VirtualKey.Left, false)]
	[InlineData(VirtualKey.Right, false)]
	[InlineData(VirtualKey.Tab, false)]
	[InlineData(VirtualKey.Enter, false)]
	[InlineData(VirtualKey.Space, false)]
	[InlineData(VirtualKey.PageDown, false)]
	[InlineData(VirtualKey.GamepadRightThumbstickDown, false)]
	public void OnlyDown_ComesBackFromTheTopBar(VirtualKey key, bool returns) => Assert.Equal(returns, WayBack.Returns(key));

	// the review's m1: the search box keeps its own Down (into its suggestions and recent searches): no way back is set there
	[Theory]
	[InlineData(true, true, false, true)]    // Up went on to the top bar and landed on one of its buttons
	[InlineData(true, true, true, false)]    // it landed in the search box
	[InlineData(true, false, false, false)]  // it stayed on the page
	[InlineData(false, true, false, false)]  // a move within the page's search (every other caller)
	[InlineData(false, true, true, false)]
	[InlineData(false, false, false, false)]
	public void AWayBack_IsSetOnlyBeyondThePage_AndNeverInTheSearchBox(bool beyondPage, bool leftThePage, bool inSearch, bool arms) =>
		Assert.Equal(arms, WayBack.Arms(beyondPage, leftThePage, inSearch));

	[Fact]
	public void TheWayBack_IsSetOnlyByAMoveBeyondThePage_AndEndsWhenTheKeyboardMovesOn()
	{
		var grid = Source("Controls", "CardGrid.cs");
		var move = grid[grid.IndexOf("internal static bool MoveFocusOut(", StringComparison.Ordinal)..grid.IndexOf("private static Page? PageOf(", StringComparison.Ordinal)];
		// only a move that left the page (the season list's Up, after the page had nothing above), and only when it landed outside it
		// (the review's m1: and not in the search box, whose Down is its suggestions'; the rule is WayBack.Arms)
		Assert.Contains("if (from is Control left && FocusManager.GetFocusedElement(from.XamlRoot) is UIElement landed", move);
		Assert.Contains("&& WayBack.Arms(beyondPage, !ReferenceEquals(landed, from) && !ReferenceEquals(PageOf(landed), PageOf(from)), FluentFin.Views.TitleBarControl.IsInSearch(landed)))", move);
		Assert.Equal(1, move.Split("WayBack.Arm(").Length - 1);
		Assert.Contains("WayBack.Arm(landed, left);", move);
		// nothing else sets it: no other page, theme or control's Down changes
		foreach (var file in Directory.EnumerateFiles(Root, "*.cs", SearchOption.AllDirectories))
		{
			if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
			{
				continue;
			}

			var name = Path.GetFileName(file);
			var text = File.ReadAllText(file);
			if (name is not ("CardGrid.cs" or "WayBack.cs"))
			{
				Assert.DoesNotContain("WayBack.Arm(", text);
			}

			if (name != "EditorialSeasonsPanel.xaml.cs")
			{
				Assert.DoesNotContain("beyondPage: true", text);
			}
		}

		var back = Source("Controls", "WayBack.cs");
		// a control that uses Down itself keeps it, Ctrl+Down is left alone (as the tabs' Down), and one Down is one way back
		Assert.Contains("if (e.Handled || !Returns(e.Key) || InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))", back);
		Assert.Contains("landed.KeyDown += _key;", back);
		Assert.DoesNotContain("AddHandler(", back); // not handled keys
		// the keyboard goes back as the keyboard's (its box shows), only to a control still on screen in this window
		Assert.Contains("e.Handled = from.Focus(FocusState.Keyboard);", back);
		Assert.Contains("from.IsLoaded && from.XamlRoot is not null", back);
		// to the line it left from: Editorial's tabs send a keyboard that comes in from outside to the selected one, but for this
		Assert.Contains("s_returning = from;", back);
		Assert.Contains("finally\n\t\t\t{\n\t\t\t\ts_returning = null;", back);
		var tab = Source("Themes", "Editorial", "Controls", "EditorialTabButton.cs");
		var getting = tab[tab.IndexOf("private void OnGettingFocus(", StringComparison.Ordinal)..tab.IndexOf("private bool IsInside(", StringComparison.Ordinal)];
		Assert.Contains("if (FluentFin.Controls.WayBack.IsReturningTo(args.NewFocusedElement))\n\t\t{\n\t\t\treturn;", getting);
		// moved on along the bar, into a menu or into the page: Down is what it was
		var losing = back[back.IndexOf("private void OnLosingFocus(", StringComparison.Ordinal)..];
		Assert.Contains("if (e.NewFocusedElement is not null && !ReferenceEquals(e.NewFocusedElement, _landed))", losing);
		Assert.Contains("Disarm();", losing);
		// and one armed at a time: a new one takes the old one's handlers off
		Assert.Contains("s_armed?.Disarm();", back);
		Assert.Contains("_landed.KeyDown -= _key;", back);
		Assert.Contains("_landed.LosingFocus -= _losing;", back);
	}

	// ---- items 2 and 4: the user's own scroll, known by its input

	[Fact]
	public void TheRowsOwnHandlers_SayTheUserScrolled_AndTheStripNotesItAtAnyTime()
	{
		var edge = Source("Controls", "EdgeScroller.cs");
		// the arrow's click, the wheel's step along the row and a drag's step: each says so, and nothing else does
		Assert.Contains("_back.Click += (_, _) => PageByArrow(forward: false);", edge);
		Assert.Contains("_next.Click += (_, _) => PageByArrow(forward: true);", edge);
		var arrow = edge[edge.IndexOf("private void PageByArrow(", StringComparison.Ordinal)..edge.IndexOf("private void WheelRow(", StringComparison.Ordinal)];
		// (the review's M1: each only when it moves the row; StripReveal.ScrollMoves, from where the row is going)
		Assert.Contains("var moves = FluentFin.Core.StripReveal.ScrollMoves(from, RowPaging.Page(from, _scroller.ViewportWidth, _scroller.ExtentWidth, _stride(), forward), _scroller.ScrollableWidth);", arrow);
		Assert.Contains("Page(forward);\n\t\tif (moves)\n\t\t{\n\t\t\tUserScrolled?.Invoke();", arrow);
		var wheelRow = edge[edge.IndexOf("private void WheelRow(", StringComparison.Ordinal)..edge.IndexOf("private void Content_PointerWheelChanged(", StringComparison.Ordinal)];
		Assert.Contains("var from = SmoothScroll.Current(_scroller, horizontal: true);\n\t\t\tvar moves = FluentFin.Core.StripReveal.ScrollMoves(from, from + pixels, _scroller.ScrollableWidth);", wheelRow);
		Assert.Contains("SmoothScroll.By(_scroller, horizontal: true, pixels);\n\t\t\tif (moves)\n\t\t\t{\n\t\t\t\tUserScrolled?.Invoke();", wheelRow);
		var wheel = edge[edge.IndexOf("private void Content_PointerWheelChanged(", StringComparison.Ordinal)..edge.IndexOf("internal static ScrollViewer? PageScroller(", StringComparison.Ordinal)];
		// the real wheel goes through the same step the harness's wheel does, and only for a notch that is the row's
		Assert.Contains("if (RowPaging.TargetOf(properties.IsHorizontalMouseWheel, shift, pageKeeps) == WheelTarget.Row)\n\t\t{\n\t\t\tWheelRow(RowPaging.RowPixels(delta, properties.IsHorizontalMouseWheel));", wheel);
		Assert.DoesNotContain("UserScrolled", wheel); // a notch that went to the page is no scroll of the row
		Assert.Contains("internal void HarnessWheel(double pixels) => WheelRow(pixels);", edge);
		var drag = edge[edge.IndexOf("private bool DragTo(", StringComparison.Ordinal)..edge.IndexOf("internal static void HarnessHover(", StringComparison.Ordinal)];
		Assert.Contains("var moves = FluentFin.Core.StripReveal.ScrollMoves(_scroller.HorizontalOffset, offset, _scroller.ScrollableWidth);", drag);
		Assert.Contains("_scroller.ChangeView(offset, null, null, disableAnimation: true);\n\t\tif (moves)\n\t\t{\n\t\t\tUserScrolled?.Invoke();", drag);
		Assert.Equal(3, edge.Split("UserScrolled?.Invoke();").Length - 1);
		// Page itself (a row's keys call it) says nothing
		var page = edge[edge.IndexOf("public void Page(bool forward)", StringComparison.Ordinal)..edge.IndexOf("internal event Action? UserScrolled;", StringComparison.Ordinal)];
		Assert.DoesNotContain("Invoke", page);

		var strip = Source("Controls", "CurrentInView.cs");
		// the strip hears it while its page is shown: a waiting pick is over with no settle, no place is put back, and where the
		// user browsed to is noted, pick waiting or not
		var scrolled = strip[strip.IndexOf("Action scrolled = () =>", StringComparison.Ordinal)..strip.IndexOf("void Later(bool always)", StringComparison.Ordinal)];
		Assert.Contains("rest.UserScrolled();", scrolled);
		Assert.Contains("pressedAt = null;", scrolled);
		Assert.Contains("browsed = shown is null ? null : new StripReveal.Browse(shown, page.ActualWidth);", scrolled);
		// a season whose pick is taken in after such a scroll: nothing waits, and the strip stays, noted with that season's key
		var show = strip[strip.IndexOf("void Show(bool always)", StringComparison.Ordinal)..strip.IndexOf("rest = new PointerRest(", StringComparison.Ordinal)];
		Assert.Contains("if (!rest.Waiting)\n\t\t\t\t{", show);
		Assert.Contains("browsed = new StripReveal.Browse(key, page.ActualWidth);\n\t\t\t\t\tTidyAtRest();\n\t\t\t\t\treturn;", show);
		Assert.Contains("row = EdgeScroller.Of(area ?? scroller);", strip);
		Assert.Contains("row.UserScrolled += scrolled;", strip);
		Assert.Contains("row.UserScrolled -= scrolled;", strip);
		// both of Drive-in's pages make the row's behavior on the area before the strip looks for it
		foreach (var file in new[] { "DriveInSeriesPage.xaml.cs", "DriveInSeasonPage.xaml.cs" })
		{
			var code = Source("Themes", "DriveIn", "Views", file);
			var made = code.IndexOf("new FluentFin.Controls.EdgeScroller(SeasonTubesHost, SeasonTubesScroller, SeasonTubes, SeasonTubesBack, SeasonTubesNext,", StringComparison.Ordinal);
			Assert.True(made >= 0 && made < code.IndexOf("FluentFin.Controls.CurrentInView.Keep(this, ViewModel, SeasonTubesScroller, SeasonTubes, SeasonTubesHost);", StringComparison.Ordinal), file);
		}
	}

	[Fact]
	public void AListsWheelAndItsScrollBar_AreTheUsersScroll_ThroughOneEntryPointEach()
	{
		var rest = Source("Controls", "PointerRest.cs");
		// the real wheel event and the harness's wheel go to the same entry point
		Assert.Contains("area.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, e) => Wheeled(NotchOf(e))), true);", rest);
		var harness = rest[rest.IndexOf("internal static void HarnessWheeled(", StringComparison.Ordinal)..rest.IndexOf("private static bool IsInside(", StringComparison.Ordinal)];
		Assert.Contains("rest.Wheeled(delta);", harness);
		Assert.DoesNotContain("UserScrolled(", harness); // not the step behind the entry point
		Assert.Contains("PointerRest.HarnessWheeled(hit, -pixels);", Source("Services", "HarnessPointer.cs"));
		// only on a list that takes the wheel itself, and only a notch that moves it
		var wheeled = rest[rest.IndexOf("internal void Wheeled(int delta)", StringComparison.Ordinal)..rest.IndexOf("public void UserScrolled()", StringComparison.Ordinal)];
		Assert.Contains("if (_wheel && _scroller is not null && StripReveal.WheelMoves(delta, _vertical ? _scroller.VerticalOffset : _scroller.HorizontalOffset, _vertical ? _scroller.ScrollableHeight : _scroller.ScrollableWidth))", wheeled);
		// the tilt wheel, Shift and Ctrl do not scroll a list up or down
		var notch = rest[rest.IndexOf("private int NotchOf(", StringComparison.Ordinal)..rest.IndexOf("internal void Entered(", StringComparison.Ordinal)];
		Assert.Contains("return properties.IsHorizontalMouseWheel || held != 0 ? 0 : properties.MouseWheelDelta;", notch);
		// a press on the seasons' scroll bar
		var pressed = rest[rest.IndexOf("internal void Pressed(bool touch, DependencyObject? on)", StringComparison.Ordinal)..rest.IndexOf("internal void Wheeled(int delta)", StringComparison.Ordinal)];
		// (the review's M1: once it moves them; a press on the bar that moves nothing is no scroll)
		// (1.23.10: the press is StripReveal.BarPress's, down until the button is let go; its rule is held in FluentFin.Core.Tests)
		Assert.Contains("_bar.Pressed(OnAScrollBar(on), View().Offset);\n\t\tif (!_bar.Down)\n\t\t{\n\t\t\t_scrolledSincePress = false;", pressed);
		Assert.DoesNotContain("UserScrolled();", pressed[..pressed.IndexOf("internal void Released()", StringComparison.Ordinal)]);
		var changed = rest[rest.IndexOf("private void Scrolled(bool intermediate)", StringComparison.Ordinal)..rest.IndexOf("private DispatcherQueueTimer? NewMoment()", StringComparison.Ordinal)];
		Assert.Contains("if (_bar.Scrolled(now.Offset, Math.Max(0, now.Extent - now.Viewport)))\n\t\t{\n\t\t\tUserScrolled();", changed);
		// 1.23.10 (the review's R2-m2): the press ends when the button is let go, the pointer is taken from what held it, or the
		// page is left: the real release (handled ones too: the bar's thumb handles its own), a lost capture and a cancel all go to
		// one entry point, which the harness's pointer calls too
		Assert.Contains("area.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Released()), true);", rest);
		Assert.Contains("area.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Released()), true);", rest);
		var released = rest[rest.IndexOf("internal void Released()", StringComparison.Ordinal)..rest.IndexOf("internal void Wheeled(int delta)", StringComparison.Ordinal)];
		Assert.Contains("if (_bar.Released(now.Offset, Math.Max(0, now.Extent - now.Viewport)))\n\t\t{\n\t\t\tUserScrolled();", released);
		Assert.Contains("internal void Canceled()\n\t{\n\t\tReleased();\n\t\tOver(false);", rest);
		Assert.Contains("_bar.Left();", rest[rest.IndexOf("area.Unloaded += (_, _) =>", StringComparison.Ordinal)..rest.IndexOf("private static bool IsTouch(", StringComparison.Ordinal)]);
		Assert.Contains("rest.Released();", rest[rest.IndexOf("internal static void HarnessReleased()", StringComparison.Ordinal)..rest.IndexOf("private static bool IsInside(", StringComparison.Ordinal)]);
		Assert.Contains("await Task.Delay(40);\n\t\tPointerRest.HarnessReleased();", Source("Services", "HarnessPointer.cs"));
		// the user's scroll ends a wait with no settle, and is remembered until the next press on the seasons
		var browse = rest[rest.IndexOf("public void UserScrolled()", StringComparison.Ordinal)..rest.IndexOf("private bool OnAScrollBar(", StringComparison.Ordinal)];
		Assert.Contains("_scrolledSincePress = true;\n\t\tif (_held)\n\t\t{\n\t\t\tRelease();\n\t\t\t_browsed?.Invoke();", browse);
		Assert.DoesNotContain("_settle", browse);
		// a pick made by the press before such a scroll does not wait and is not settled: the caller is told to move nothing
		var hold = rest[rest.IndexOf("public bool Hold(bool pickedByPointer)", StringComparison.Ordinal)..rest.IndexOf("public bool Waiting", StringComparison.Ordinal)];
		Assert.Contains("switch (StripReveal.AfterAPick(pickedByPointer, _over, _scrolledSincePress))", hold);
		Assert.Contains("case StripReveal.AfterPick.Browsed:\n\t\t\t\treturn true;", hold);
		// Editorial's list takes the wheel itself; Drive-in's strip does not (EdgeScroller decides where a notch goes)
		Assert.Contains("vertical: true, wheel: true);", Source("Themes", "Editorial", "Controls", "EditorialSeasonsPanel.xaml.cs"));
		Assert.DoesNotContain("wheel: true", Source("Controls", "CurrentInView.cs"));
		// a page that left mid-glide: the next pick is not taken for one made in that glide
		var unloaded = rest[rest.IndexOf("area.Unloaded += (_, _) =>", StringComparison.Ordinal)..rest.IndexOf("private static bool IsTouch(", StringComparison.Ordinal)];
		Assert.Contains("_moving = false;", unloaded);
	}

	// ---- item 3: a strip left where it was browsed is still tidied

	[Fact]
	public void AStripLeftWhereItWasBrowsed_IsTidiedWithoutMoving()
	{
		var strip = Source("Controls", "CurrentInView.cs");
		var show = strip[strip.IndexOf("void Show(bool always)", StringComparison.Ordinal)..strip.IndexOf("rest = new PointerRest(", StringComparison.Ordinal)];
		var stays = show[show.IndexOf("if (StripReveal.StaysBrowsed(browsed, key, page.ActualWidth))", StringComparison.Ordinal)..];
		Assert.True(stays.IndexOf("TidyAtRest();", StringComparison.Ordinal) is int tidy and >= 0 && tidy < stays.IndexOf("return;", StringComparison.Ordinal));
		// the review's m2: only while the strip rests (no glide of the user's under way or just asked, no drag); else owed until
		// its last change or the button let go, for as long as it stays browsed, and never past the page's leaving
		var keep = strip[..strip.IndexOf("void Show(bool always)", StringComparison.Ordinal)];
		Assert.Contains("if (!StripReveal.TidiesNow((rest?.Moving ?? false) || (row?.Gliding ?? false), row?.Dragging ?? false))\n\t\t\t{\n\t\t\t\ttidyOwed = true;\n\t\t\t\treturn;", keep);
		Assert.Contains("tidyOwed = false;\n\t\t\tTidy(scroller);", keep);
		Assert.Contains("tidyOwed = false;\n\t\t\t\tif (browsed is not null)\n\t\t\t\t{\n\t\t\t\t\tTidyAtRest();", keep);
		Assert.Equal(1, strip.Split("Tidy(scroller);").Length - 1); // nothing tidies past the rule
		Assert.Contains("if (tidyOwed && !e.IsIntermediate)", strip);
		Assert.Contains("scroller.ViewChanged += stilled;", strip);
		Assert.Contains("scroller.ViewChanged -= stilled;", strip);
		Assert.Contains("scroller.AddHandler(UIElement.PointerReleasedEvent, letGo, true);", strip);
		Assert.Contains("scroller.RemoveHandler(UIElement.PointerReleasedEvent, letGo);", strip);
		var edge = Source("Controls", "EdgeScroller.cs");
		Assert.Contains("internal bool Dragging => _drag.Dragging;", edge);
		Assert.Contains("internal bool Gliding => Math.Abs(SmoothScroll.Current(_scroller, horizontal: true) - _scroller.HorizontalOffset) > 0.5;", edge);
		var code = strip[strip.IndexOf("private static void Tidy(", StringComparison.Ordinal)..strip.IndexOf("private static bool HasPointerFocus(", StringComparison.Ordinal)];
		// the first season's place is read before anything changes, then held: all of the strip shows, only the room that shows stays
		var place = code.IndexOf("var place = had.Left - scroller.HorizontalOffset;", StringComparison.Ordinal);
		var trim = code.IndexOf("Trim(scroller, 0);", StringComparison.Ordinal);
		var kept = code.IndexOf("var kept = StripReveal.Kept(place, scroller.ExtentWidth - had.Left - had.Right, scroller.ViewportWidth);", StringComparison.Ordinal);
		var room = code.IndexOf("Room(scroller, strip, kept.Lead, kept.Trail);", StringComparison.Ordinal);
		Assert.True(place >= 0 && place < trim && trim < kept && kept < room, $"{place} {trim} {kept} {room}");
		Assert.Contains("scroller.ChangeView(kept.Offset, null, null, disableAnimation: true);", code);
		// the strip only: no focus call, no bring into view (the rule of the whole file, held in FluentFin.Core.Tests)
		Assert.DoesNotContain(".Focus(", strip);
	}
}
