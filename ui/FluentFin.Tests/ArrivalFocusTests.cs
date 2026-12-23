using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.4.0 (bug hunt M1: a slow Collection page took the keyboard out of the search box, and the next letter, R, refreshed
/// the page; m4: the Libraries page and a library's first poster the same; m6: the wheel was not the user moving): one rule
/// for every page's arrival focus (<see cref="ArrivalFocus"/>), the same as R's place restore, and every page that sets its
/// focus on arrival asks it.
/// </summary>
public sealed class ArrivalFocusTests
{
	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	[Fact]
	public void TheArrival_YieldsToTheUser_AsRsRestoreDoes()
	{
		Assert.Null(ArrivalFocus.YieldReason(userMoved: null, focusInTextInput: false, openPopups: 0, pageShown: true));
		Assert.Contains("the user moved first", ArrivalFocus.YieldReason("a key, a click or the wheel", false, 0, true));
		// the search box: never pulled out of it, however the keyboard got there
		Assert.Contains("text box", ArrivalFocus.YieldReason(null, focusInTextInput: true, 0, true));
		Assert.Contains("menu", ArrivalFocus.YieldReason(null, false, openPopups: 1, true));
		Assert.Contains("left", ArrivalFocus.YieldReason(null, false, 0, pageShown: false));
		// the same words as R's restore for what they share
		Assert.Equal(PageRefresh.YieldReason("a key", true, true), ArrivalFocus.YieldReason("a key", true, 0, true));
	}

	[Theory]
	[InlineData(ArrivalKind.Opened, 10_000, 9_000, false, false)]       // the key that opened the page
	[InlineData(ArrivalKind.Opened, 10_000, 10_300, false, false)]      // its repeat, within the grace
	[InlineData(ArrivalKind.Opened, 10_000, 10_401, false, true)]       // Ctrl+F while the page loads
	[InlineData(ArrivalKind.Returned, 10_000, 12_000, false, true)]
	[InlineData(ArrivalKind.Refreshed, 10_000, 12_000, false, false)]   // after R: what R's restore counts
	[InlineData(ArrivalKind.Refreshed, 10_000, 9_000, true, true)]
	public void TheUserMoved_AfterTheGrace(ArrivalKind kind, long arrivedAt, long actedAt, bool movedSinceRefresh, bool moved) =>
		Assert.Equal(moved, ArrivalFocus.MovedSince(kind, arrivedAt, actedAt, movedSinceRefresh) is not null);

	/// <summary>A key, a click and the wheel are the user moving, for the arrival as for R's restore (m6: the wheel was not).</summary>
	[Fact]
	public void AKeyAClickAndTheWheel_AreTheUserMoving()
	{
		var keys = Source("Services", "WindowShortcuts.cs");
		Assert.Equal(3, keys.Split("ArrivalFocus.UserActed();").Length - 1);
		Assert.DoesNotContain("ItemPagePlace.UserActedAt", keys);
		var wheel = keys[keys.IndexOf("PointerWheelChangedEvent", StringComparison.Ordinal)..];
		Assert.True(wheel.IndexOf("ArrivalFocus.UserActed();", StringComparison.Ordinal) < wheel.IndexOf("private static void OnPreviewKeyDown", StringComparison.Ordinal));

		var before = ArrivalFocus.UserActedAt;
		ArrivalFocus.UserActed();
		Assert.True(ArrivalFocus.UserActedAt >= before && ArrivalFocus.UserActedAt > 0);
	}

	/// <summary>The navigation says when and how each page came, before its view model loads.</summary>
	[Fact]
	public void EachArrival_IsRecorded_BeforeTheViewModelLoads()
	{
		var nav = Source("Services", "NavigationService.cs");
		var recorded = nav.IndexOf("ArrivalFocus.Arrived(frame.Content as Page, refresh ? ArrivalKind.Refreshed", StringComparison.Ordinal);
		Assert.True(recorded > 0 && recorded < nav.IndexOf("await navigationAware.OnNavigatedTo(e.Parameter);", StringComparison.Ordinal));
		Assert.Contains("ArrivalFocus.Arrived(frame.Content as Page, ArrivalKind.ThemeSwitched, frame.XamlRoot);", nav);
	}

	/// <summary>Every page that focuses on arrival asks the one rule.</summary>
	[Fact]
	public void EveryArrivalFocus_AsksTheOneRule()
	{
		var collection = Source("Views", "CollectionPage.xaml.cs");
		var arrival = collection[collection.IndexOf("private void FocusOnArrival()", StringComparison.Ordinal)..];
		arrival = arrival[..arrival.IndexOf("private int IndexOf(", StringComparison.Ordinal)];
		Assert.Equal(3, arrival.Split("ArrivalFocus.TryTake(this, ").Length - 1);
		Assert.DoesNotContain("\t\t\tFocusCard(back);", arrival);

		var libraries = Source("Views", "LibrariesLandingPage.xaml.cs");
		Assert.Contains("ArrivalFocus.TryTake(this, \"the first tile\", FocusFirstTile)", libraries);

		var item = Source("Views", "ItemPagePlace.cs");
		Assert.Contains("var why = Services.ArrivalFocus.WhyNot(_page);", item);
		Assert.Contains("switch (ArrivalFocus(_loaded(), ready, inPage || why is not null, popups))", item);
		// its "Play again" watch never takes the keyboard out of a text box either
		Assert.Contains("FocusAgain(inPage || Services.TextInput.IsTextInput(current), popups,", item);
		// a tooltip is not a menu: a poster's "Play ..." tooltip still up kept Play from taking the keyboard (Editorial)
		Assert.DoesNotContain("GetOpenPopupsForXamlRoot(root).Count", item);
		Assert.Equal(2, item.Split("Services.ArrivalFocus.OpenPopups(root)").Length - 1);
		Assert.Contains("isOpen && child is not ToolTip", Source("Services", "ArrivalFocus.cs"));

		// the libraries: every theme's page through the view model (Editorial's page included, which sets its own rule too)
		Assert.Contains("Core.ViewModels.LibraryViewModel.LoadFocusYields = Services.ArrivalFocus.LibraryYields;", Source("App.xaml.cs"));
		Assert.DoesNotContain("vm.FocusYields =", Source("Controls", "LibraryGridHost.cs"));
		var library = Source("Services", "ArrivalFocus.cs");
		Assert.Contains("WhyNot(page, restore: true)", library);
	}

	/// <summary>
	/// Review of wip/140-fix2, 1: a search suggestion chosen with Enter opens its page with the keyboard still in the emptied
	/// box. That box is where the navigation left it, not where the user went: the arrival takes the keyboard (Play), as it
	/// did before the one rule. A box the user went to after the page came keeps it (the hunt's M1).
	/// </summary>
	[Fact]
	public void TheBoxASuggestionWasChosenIn_IsNotTheUsersPlace_ABoxTheyWentToIs()
	{
		Assert.False(ArrivalFocus.InTextInputByTheUser(focusInTextInput: true, whereTheNavigationLeftIt: true));
		Assert.True(ArrivalFocus.InTextInputByTheUser(focusInTextInput: true, whereTheNavigationLeftIt: false));
		Assert.False(ArrivalFocus.InTextInputByTheUser(focusInTextInput: false, whereTheNavigationLeftIt: false));

		var rule = Source("Services", "ArrivalFocus.cs");
		Assert.Contains("InTextInputByTheUser(TextInput.IsTextInput(focused), leftThere)", rule);
		Assert.Contains("_focusedAtArrival = (root ?? page.XamlRoot) is { } at && FocusManager.GetFocusedElement(at) is { } focused", rule);
		var nav = Source("Services", "NavigationService.cs");
		Assert.Contains("ArrivalKind.Returned : ArrivalKind.Opened, frame.XamlRoot);", nav);
		Assert.Contains("ArrivalFocus.Arrived(frame.Content as Page, ArrivalKind.ThemeSwitched, frame.XamlRoot);", nav);
	}

	/// <summary>
	/// Review of wip/140-fix2, 2 and 3: Back to an item page puts its place back (Play, a card) by the one rule too, and so do
	/// the Home pages' Back and Drive-in Home's arrival (it only looked for a text box: a key, a click, the wheel, R and a theme
	/// switch did not stop it).
	/// </summary>
	[Fact]
	public void BackToAnItemPage_AndHome_AskTheOneRule()
	{
		var item = Source("Views", "ItemPagePlace.cs");
		var restore = item[item.IndexOf("private void Restore(PagePlace place)", StringComparison.Ordinal)..];
		restore = restore[..restore.IndexOf("private DependencyObject? Target(", StringComparison.Ordinal)];
		Assert.Contains("FocusRestore(userThere || Services.ArrivalFocus.WhyNot(_page) is not null, Services.ArrivalFocus.OpenPopups(root))", restore);

		var driveIn = Source("Themes", "DriveIn", "Views", "DriveInHomePage.xaml.cs");
		var arrival = driveIn[driveIn.IndexOf("private void TryArrivalFocus()", StringComparison.Ordinal)..];
		arrival = arrival[..arrival.IndexOf("protected override void OnNavigatedFrom", StringComparison.Ordinal)];
		Assert.Contains("if (FluentFin.Services.ArrivalFocus.WhyNot(this) is not null)", arrival);
		Assert.DoesNotContain("TextInput.IsTextInput", arrival);

		foreach (var home in new[] { Source("Views", "HomePage.xaml.cs"), driveIn, Source("Themes", "Cinematic", "Views", "CinematicHomePage.xaml.cs"), Source("Themes", "Editorial", "Views", "EditorialHomePage.xaml.cs") })
		{
			Assert.Contains("if (place.Row is { } header && place.ItemId is { } id && FluentFin.Services.ArrivalFocus.WhyNot(this) is null)", home);
		}
	}

	/// <summary>
	/// Nixie 1.23.1 (the gate's play-start-back in Drive-in): Back pressed in the first third of a second of a Play from Home's
	/// screen left the keyboard in the top bar's search box (still shown: the bar hides it on a queued pass), and nothing put it
	/// back on Play: the app relied on XAML giving a page the keyboard when the window has no focused element. Home's control
	/// (not a row's card: the rows have their place) is noted as Home is left and takes the keyboard back as Home returns, unless
	/// the user is somewhere by choice.
	/// </summary>
	[Fact]
	public void BackToHome_PutsTheKeyboardBackOnThePlayItWasLeftFrom_WhereverTheNavigationLeftIt()
	{
		// what is noted as Home is left
		Assert.True(ReturnFocus.Remembers(homeKeptWhole: true, focusInPage: true, inARowOrList: false));
		Assert.False(ReturnFocus.Remembers(homeKeptWhole: true, focusInPage: true, inARowOrList: true));   // a card: its row puts it back
		Assert.False(ReturnFocus.Remembers(homeKeptWhole: true, focusInPage: false, inARowOrList: false)); // left from the top bar
		Assert.False(ReturnFocus.Remembers(homeKeptWhole: false, focusInPage: true, inARowOrList: false));

		// the fault's own case: the keyboard in the search box the navigation left it in (not in the page, nobody typing)
		Assert.True(ReturnFocus.Takes(remembered: true, stillInPage: true, focusInPageNow: false, typingBeforeBack: false, userMoved: null, openPopups: 0, pageShown: true));
		// and every way it stays where it is
		Assert.False(ReturnFocus.Takes(remembered: false, stillInPage: true, focusInPageNow: false, typingBeforeBack: false, userMoved: null, openPopups: 0, pageShown: true));
		Assert.False(ReturnFocus.Takes(remembered: true, stillInPage: false, focusInPageNow: false, typingBeforeBack: false, userMoved: null, openPopups: 0, pageShown: true));
		Assert.False(ReturnFocus.Takes(remembered: true, stillInPage: true, focusInPageNow: true, typingBeforeBack: false, userMoved: null, openPopups: 0, pageShown: true));
		Assert.False(ReturnFocus.Takes(remembered: true, stillInPage: true, focusInPageNow: false, typingBeforeBack: true, userMoved: null, openPopups: 0, pageShown: true)); // a search being typed
		Assert.False(ReturnFocus.Takes(remembered: true, stillInPage: true, focusInPageNow: false, typingBeforeBack: false, userMoved: "a key, a click or the wheel", openPopups: 0, pageShown: true));
		Assert.False(ReturnFocus.Takes(remembered: true, stillInPage: true, focusInPageNow: false, typingBeforeBack: false, userMoved: null, openPopups: 1, pageShown: true));
		Assert.False(ReturnFocus.Takes(remembered: true, stillInPage: true, focusInPageNow: false, typingBeforeBack: false, userMoved: null, openPopups: 0, pageShown: false));

		// the navigation notes it before the frame moves (the keyboard is still on Play then), and gives it back to the page kept whole
		var nav = Source("Services", "NavigationService.cs").Replace("\r\n", "\n");
		var leaving = nav[nav.IndexOf("private void NoteLeaving(Frame frame)", StringComparison.Ordinal)..];
		leaving = leaving[..leaving.IndexOf("private bool IsHome(", StringComparison.Ordinal)];
		Assert.Contains("ReturnFocus.Left(page);", leaving);
		Assert.Contains("ReturnFocus.Returned(whole, _typingBeforeReturn);", nav);
		var back = nav[nav.IndexOf("public bool GoBack()", StringComparison.Ordinal)..];
		Assert.True(back.IndexOf("_typingBeforeReturn = Typing();", StringComparison.Ordinal) < back.IndexOf("_frame.GoBack();", StringComparison.Ordinal));
		var rule = Source("Services", "ReturnFocus.cs");
		Assert.Contains("if (!Takes(true, IsInside(control, page), focused is DependencyObject at && IsInside(at, page), typingBeforeBack, moved, ArrivalFocus.OpenPopups(root), ArrivalFocus.Shown(page)))", rule);

		// and the box that took the keyboard is gone the moment a player page shows, not on the bar's queued pass: for that moment the
		// tabs going gave it the keyboard, and Back pressed then (before the player page took it) found the keyboard "in a text box"
		var bar = Source("Views", "TitleBarControl.xaml.cs").Replace("\r\n", "\n");
		var searchShown = bar[bar.IndexOf("if (e.PropertyName is nameof(TitleBarViewModel.IsSearchShown))", StringComparison.Ordinal)..];
		searchShown = searchShown[..searchShown.IndexOf("else if (e.PropertyName is", StringComparison.Ordinal)];
		var hidden = searchShown.IndexOf("if (!ViewModel.IsSearchShown)", StringComparison.Ordinal);
		var atOnce = searchShown.IndexOf("ShowSearch();", StringComparison.Ordinal);
		Assert.True(hidden > 0 && atOnce > hidden && atOnce < searchShown.IndexOf("QueueRelayout();", StringComparison.Ordinal), "the search box is hidden at once when the player page shows");

		// a row used earlier is not where Home was left from: its card leaves the keyboard on Play
		foreach (var home in new[] { Source("Views", "HomePage.xaml.cs"), Source("Themes", "DriveIn", "Views", "DriveInHomePage.xaml.cs"), Source("Themes", "Cinematic", "Views", "CinematicHomePage.xaml.cs"), Source("Themes", "Editorial", "Views", "EditorialHomePage.xaml.cs") })
		{
			var text = home.Replace("\r\n", "\n");
			var owns = text.IndexOf("if (FluentFin.Services.ReturnFocus.Owns(this))\n\t\t{\n\t\t\tplace = place with { Row = null };", StringComparison.Ordinal);
			Assert.True(owns > 0 && owns < text.IndexOf("if (place.Row is { } header && place.ItemId is { } id", StringComparison.Ordinal));
		}
	}

	/// <summary>
	/// Nixie 1.23.1 (the same case in Classic and Cinematic, where Home's Play is a card): Home, kept whole, came back within a
	/// moment, and the Unloaded of its rows' leaving arrived after the Loaded of their return. Every row went out of the rows on
	/// screen while it was on it: Back's card was not found (the keyboard went to the first See all), and Up and Down found no row.
	/// An Unloaded that finds the row loaded is one left behind, and changes nothing.
	/// </summary>
	[Fact]
	public void ARowThatCameBackBeforeItsUnloadedArrived_StaysAmongTheRowsOnScreen()
	{
		// the rows on screen, as the row's own handlers keep them: gone and back, then the Unloaded of the leaving arrives
		var home = new object();
		var other = new object();
		var shown = new List<object> { home, other };
		Assert.False(FluentFin.Controls.ShelfRow.Leaves(shown, home, loadedNow: true)); // the late one: the row is on screen
		Assert.Equal(new[] { home, other }, shown);
		// a row that did leave is taken out, and only that row
		Assert.True(FluentFin.Controls.ShelfRow.Leaves(shown, home, loadedNow: false));
		Assert.Equal(new[] { other }, shown);
		Assert.True(FluentFin.Controls.ShelfRow.Leaves(shown, home, loadedNow: false)); // (already out: nothing else goes)
		Assert.Equal(new[] { other }, shown);

		// and the row's Unloaded goes through it, its timers left running when the event was a late one
		var row = Source("Controls", "ShelfRow.xaml.cs").Replace("\r\n", "\n");
		var unloaded = row[row.IndexOf("\t\tUnloaded += (_, _) =>", StringComparison.Ordinal)..];
		unloaded = unloaded[..unloaded.IndexOf("};", StringComparison.Ordinal)];
		var guard = unloaded.IndexOf("if (!Leaves(s_rows, this, IsLoaded))\n\t\t\t{\n\t\t\t\treturn;\n\t\t\t}", StringComparison.Ordinal);
		Assert.True(guard > 0 && guard < unloaded.IndexOf("StopTimers();", StringComparison.Ordinal));
		Assert.DoesNotContain("s_rows.Remove(this);", unloaded);
	}

	/// <summary>
	/// Nixie 1.23.2 (the second review's leftovers). The window noted a press only from a mouse, while a row notes any pointer's
	/// press on its cards: a finger moved a row by one of its posters, then tapped Play; Back from the player gave that poster the
	/// keyboard, since no press after the poster's was known. And the wheel turned more than 50 ms after a card's press (the
	/// button still down, or the click not yet landed) counted as the user doing something else, so Play was remembered again
	/// and Back jumped to it. The card's press is measured against the last press of any pointer and the last key; the wheel is
	/// neither.
	/// </summary>
	[Fact]
	public void ATouchElsewhereAfterACardsPress_IsAnotherPress_AndTheWheelIsNot()
	{
		// what the app does with each input, in the order the user makes them (ms); what Home's leaving then decides
		static bool LeftByTheCard(params (string What, long At)[] inputs)
		{
			long card = 0, press = 0, key = 0, acted = 0;
			foreach (var (what, at) in inputs)
			{
				switch (what)
				{
					case "mouse on a card": card = at; press = at + 3; acted = at + 3; break; // the row's note, then the window's
					case "touch on a card": card = at; press = at + 3; break;                 // the window notes its press, not "acted"
					case "mouse elsewhere": press = at; acted = at; break;
					case "touch elsewhere": press = at; break;
					case "wheel": acted = at; break;
					case "key": key = at; acted = at; break;
				}
			}

			_ = acted; // what 1.23.1 compared the card's press with: the wheel moved it, a finger's press did not
			return ReturnFocus.LeftByACardPress(card, press, key);
		}

		// a finger moves a row by a poster, then taps Play (the page is left from Play, where the keyboard is)
		Assert.False(LeftByTheCard(("key", 1_000), ("touch on a card", 5_000), ("touch elsewhere", 7_000)));
		// the same with a pen or a mouse
		Assert.False(LeftByTheCard(("mouse on a card", 5_000), ("mouse elsewhere", 7_000)));
		// a poster tapped: it opens, and Back is that card's
		Assert.True(LeftByTheCard(("key", 1_000), ("touch on a card", 5_000)));
		Assert.True(LeftByTheCard(("touch elsewhere", 2_000), ("touch on a card", 5_000)));
		// a poster pressed with the mouse, the wheel turned before the click lands: still that card's
		Assert.True(LeftByTheCard(("mouse on a card", 5_000), ("wheel", 5_051)));
		Assert.True(LeftByTheCard(("mouse on a card", 5_000), ("wheel", 5_400), ("wheel", 5_600)));
		// wheeled down, a poster clicked: that card's (1.23.1's case)
		Assert.True(LeftByTheCard(("key", 1_000), ("wheel", 3_000), ("mouse on a card", 5_000)));
		// a card pressed, then the keyboard used (Up to Play, Enter): from where the keyboard is
		Assert.False(LeftByTheCard(("mouse on a card", 5_000), ("key", 6_000), ("key", 6_300)));

		var keys = Source("Services", "WindowShortcuts.cs").Replace("\r\n", "\n");
		// every kind of pointer is noted, before the mouse-only part of the handler
		var pressed = keys[keys.IndexOf("private static void OnPointerPressed", StringComparison.Ordinal)..];
		Assert.True(pressed.IndexOf("ReturnFocus.Pressed();", StringComparison.Ordinal) is > 0 and var note
			&& note < pressed.IndexOf("PointerDeviceType.Mouse", StringComparison.Ordinal), "the press is noted before the handler leaves a touch or a pen out");
		// the wheel's handler notes no press
		var wheel = keys[keys.IndexOf("PointerWheelChangedEvent", StringComparison.Ordinal)..];
		wheel = wheel[..wheel.IndexOf("}), true);", StringComparison.Ordinal)];
		Assert.DoesNotContain("ReturnFocus", wheel);
		// a key is noted with every key that is not a modifier alone
		Assert.Contains("TitleBarControl.KeyPressed();\n\t\t\tReturnFocus.KeyPressed();", keys);
		// and a dev build's hook notes its press as the window does a real one
		var hook = Source("Services", "HarnessPointer.cs").Replace("\r\n", "\n");
		var click = hook[hook.IndexOf("private static async Task Click(", StringComparison.Ordinal)..];
		Assert.True(click.IndexOf("ReturnFocus.Pressed();", StringComparison.Ordinal) < click.IndexOf("await Task.Delay(40);", StringComparison.Ordinal));
	}

	/// <summary>
	/// Nixie 1.23.1 (the review's M1 and m2). M1: a pointer's press on a row's card does not move the keyboard. Home arrived with
	/// the keyboard on Play, the user wheeled down and clicked a poster: the control noted as Home was left was Play, so Back from
	/// the film's page gave Play the keyboard (the page jumping to it) and the clicked card none. When the last thing the user did
	/// was press a card, nothing is noted: the row puts its card back. m2: when XAML had already put the keyboard on the control
	/// Home was left from, a card used earlier took it away.
	/// </summary>
	[Fact]
	public void HomeLeftByAPressOnACard_GoesBackToThatCard_AndACardUsedEarlierLeavesPlayTheKeyboard()
	{
		// the card pressed, and the window's own note of the same press a moment after it (or, the hook's, a moment before)
		Assert.True(ReturnFocus.LeftByACardPress(cardPressedAt: 10_000, pressedAt: 10_000, keyAt: 0));
		Assert.True(ReturnFocus.LeftByACardPress(cardPressedAt: 10_000, pressedAt: 10_000 + ReturnFocus.PressSlackMs, keyAt: 4_000));
		Assert.True(ReturnFocus.LeftByACardPress(cardPressedAt: 10_000, pressedAt: 9_960, keyAt: 4_000));
		// a card pressed a while ago, then a key (Up to Play, Enter) or a press elsewhere: Home is left from where the keyboard is
		Assert.False(ReturnFocus.LeftByACardPress(cardPressedAt: 10_000, pressedAt: 10_000, keyAt: 10_000 + ReturnFocus.PressSlackMs + 1));
		Assert.False(ReturnFocus.LeftByACardPress(cardPressedAt: 10_000, pressedAt: 10_000 + ReturnFocus.PressSlackMs + 1, keyAt: 0));
		Assert.False(ReturnFocus.LeftByACardPress(cardPressedAt: 10_000, pressedAt: 25_000, keyAt: 0));
		Assert.False(ReturnFocus.LeftByACardPress(cardPressedAt: 0, pressedAt: 0, keyAt: 0)); // no card pressed yet
		Assert.False(ReturnFocus.LeftByACardPress(cardPressedAt: 0, pressedAt: 25_000, keyAt: 25_000));

		var rule = Source("Services", "ReturnFocus.cs").Replace("\r\n", "\n");
		var left = rule[rule.IndexOf("public static void Left(Page page)", StringComparison.Ordinal)..];
		left = left[..left.IndexOf("_page = new WeakReference<Page>(page);", StringComparison.Ordinal)];
		Assert.Contains("|| LeftByACardPress(Controls.ShelfRow.CardPressedAt, PressedAt, KeyAt))\n\t\t{\n\t\t\treturn;", left);
		// the row notes the time in its one press handler, which a real press and the harness's both go through
		var row = Source("Controls", "ShelfRow.xaml.cs").Replace("\r\n", "\n");
		var pressed = row[row.IndexOf("private void CardPressed(DependencyObject? source)", StringComparison.Ordinal)..];
		pressed = pressed[..pressed.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("LastUsed = this;\n\t\t\tCardPressedAt = Environment.TickCount64;", pressed);
		Assert.Contains("List.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => CardPressed(e.OriginalSource as DependencyObject)), true);", row);
		var hook = Source("Services", "HarnessPointer.cs").Replace("\r\n", "\n");
		Assert.Contains("ShelfRow.HarnessPressed(hit);\n\t\t\tReturnFocus.Pressed();\n\t\t\tPageRefresh.UserActed(\"a click\");\n\t\t\tArrivalFocus.UserActed();\n", hook);
		// 1.23.2: an Editorial poster takes the keyboard on its tap (EditorialPoster.OnTapped) before it opens; the shared card does not
		Assert.Contains("if (card is Themes.Editorial.Controls.EditorialPoster poster)\n\t\t\t{\n\t\t\t\tposter.Focus(FocusState.Pointer);\n\t\t\t}\n\n\t\t\tcardInvoke.Invoke();", hook);

		// m2: the rows' cards stay out when the control took the keyboard, and when it was on it already
		Assert.True(ReturnFocus.KeepsCardsOut(tookIt: true, alreadyOnIt: false));
		Assert.True(ReturnFocus.KeepsCardsOut(tookIt: false, alreadyOnIt: true));
		Assert.False(ReturnFocus.KeepsCardsOut(tookIt: false, alreadyOnIt: false)); // the user is elsewhere: the page's own place stands
		Assert.Contains("_took = KeepsCardsOut(false, ReferenceEquals(focused, control)) ? new WeakReference<Page>(page) : null;", rule);
	}

	/// <summary>Review of wip/140-fix2, 4: the 10 s undo notice is not a menu; a page opened while it shows still takes the keyboard.</summary>
	[Fact]
	public void TheUndoNotice_IsNotAMenu()
	{
		Assert.True(ArrivalFocus.CountsAsMenu(isOpen: true, child: null, tag: null));
		Assert.False(ArrivalFocus.CountsAsMenu(isOpen: true, child: null, tag: FluentFin.Controls.UndoToast.NoticeTag));
		Assert.False(ArrivalFocus.CountsAsMenu(isOpen: false, child: null, tag: null));
		Assert.Contains("new Popup { Child = card, XamlRoot = root.XamlRoot, Tag = NoticeTag }", Source("Controls", "UndoToast.cs"));
		Assert.Contains("Count(p => CountsAsMenu(p.IsOpen, p.Child, p.Tag))", Source("Services", "ArrivalFocus.cs"));
	}

	/// <summary>After R or a theme switch the page's own arrival never takes the keyboard: their restore puts it back.</summary>
	[Fact]
	public void AfterROrATheme_TheRestoreOwnsTheKeyboard()
	{
		var rule = Source("Services", "ArrivalFocus.cs");
		Assert.Contains("if (!restore && kind is ArrivalKind.Refreshed or ArrivalKind.ThemeSwitched)", rule);
		Assert.Contains("kind == ArrivalKind.Refreshed ? (movedSinceRefresh ?", rule);
	}
}
