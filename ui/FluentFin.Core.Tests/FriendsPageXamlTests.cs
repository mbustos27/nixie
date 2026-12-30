using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.23 (friends, modern): what the Friends page must keep having, read from its files.</summary>
public sealed class FriendsPageXamlTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
	private static readonly string Path = "FluentFin.Plugins/Social/Views/FriendsPage.xaml";
	private static readonly XDocument Page = XDocument.Parse(File.ReadAllText(System.IO.Path.Combine(HomeAndLibraryXamlTests.RepoRoot, Path)));
	private static readonly string Code = File.ReadAllText(System.IO.Path.Combine(HomeAndLibraryXamlTests.RepoRoot, Path + ".cs"));

	private static XElement Named(string name) => Page.Descendants().Single(e => (string?)e.Attribute(X + "Name") == name);

	private static string? At(XElement e, string attribute) => (string?)e.Attribute(attribute);

	private static bool Pressable(XElement e) => e.Name.LocalName is "Button" or "FriendChoice" or "HyperlinkButton" or "ToggleSwitch";

	/// <summary>The row's actions sit in one panel with one name: another stream adds its button to it.</summary>
	[Fact]
	public void A_friends_card_has_one_actions_panel_and_remove_is_in_its_menu()
	{
		var actions = Named("FriendActions");
		Assert.Equal("StackPanel", actions.Name.LocalName);
		var template = actions.Ancestors().First(a => a.Name.LocalName == "DataTemplate");
		Assert.Equal("social:FriendRow", (string?)template.Attribute(X + "DataType"));

		var menu = actions.Elements().Last(); // the "..." stays last: new actions go in front of it
		Assert.Equal(("OnFriendMenu", "{x:Bind MenuName}", "{x:Bind}"), (At(menu, "Click"), At(menu, "AutomationProperties.Name"), At(menu, "Tag")));
		Assert.DoesNotContain(template.Descendants(), e => At(e, "Click") == "OnRemove" || At(e, "Content") == "Remove");
		Assert.Contains("new MenuFlyoutItem { Text = row.RemoveName }", Code);
		Assert.Contains("ShouldConstrainToRootBounds = true", Code); // a menu in its own window is not themed, and not in the off-screen pictures
		Assert.Contains("menu.Items.Add(OnePress(remove))", Code); // a held Enter that opened the menu removes nobody
		Assert.DoesNotContain("FriendShare.Choices", Code); // what a friend sees is chosen on the card, in one place
		Assert.Equal(("OnUndo", "{x:Bind ViewModel.UndoName, Mode=OneWay}"), (At(Named("UndoButton"), "Click"), At(Named("UndoButton"), "AutomationProperties.Name")));
		Assert.Contains("AddFriendButton.Focus(state == FocusState.Keyboard", Code); // Undo goes when taken: the keyboard doesn't go with it

		var card = template.Elements().Single();
		Assert.Equal("{x:Bind FullName, Mode=OneWay}", At(card, "AutomationProperties.Name")); // Narrator: the name, the status and what they see, as one
		foreach (var shown in new[] { "{x:Bind Initial}", "{x:Bind Name}", "{x:Bind State, Mode=OneWay}", "{x:Bind Now.NameAndYear, Mode=OneWay}", "{x:Bind Episode, Mode=OneWay}", "{x:Bind SharingLine, Mode=OneWay}" })
		{
			Assert.Contains(card.Descendants(), e => At(e, "Text") == shown || e.Attributes().Any(a => a.Name.LocalName == "FriendText.Text" && a.Value == shown));
		}

		// the choices are plain buttons: arrow keys on radio buttons would pick, and so share, on the way past
		var choices = card.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "ChoicesPanel");
		Assert.Equal("{x:Bind CanShare, Mode=OneWay}", At(choices, "Visibility"));
		Assert.Equal(["OnChooseNothing", "OnChooseOnline", "OnChooseWatching"], choices.Descendants().Where(Pressable).Select(e => At(e, "Click")));
		Assert.Equal(["{x:Bind PicksNothing, Mode=OneWay}", "{x:Bind PicksOnline, Mode=OneWay}", "{x:Bind PicksWatching, Mode=OneWay}"], choices.Descendants().Where(Pressable).Select(e => At(e, "IsChosen")));
		Assert.Equal("{x:Bind SharingLine, Mode=OneWay}", At(choices.Elements().Last(), "Text")); // one sentence under the three
		Assert.DoesNotContain(Page.Descendants(), e => e.Name.LocalName is "RadioButton" or "RadioButtons");

		Assert.Equal(["{x:Bind IsOnline, Mode=OneWay}", "{x:Bind IsAway, Mode=OneWay}"], card.Descendants().Where(e => e.Name.LocalName == "Ellipse" && At(e, "Visibility") is not null).Select(e => At(e, "Visibility")));
	}

	[Fact]
	public void Adding_is_one_button_and_one_panel_with_the_link_the_key_and_the_box()
	{
		var first = Page.Descendants().First(Pressable);
		Assert.Equal(("AddFriendButton", "Add a friend", "OnToggleAdd"), ((string?)first.Attribute(X + "Name"), At(first, "Content"), At(first, "Click")));
		// one accent button on the page: adding while there is nobody, else the lead friend's Watch together; the top one goes with the first friend
		Assert.Equal(["{x:Bind local:FriendLook.Button(ViewModel.AddIsAccent), Mode=OneWay}", "{x:Bind local:FriendLook.Button(IsLead), Mode=OneWay}"],
			Page.Descendants().Where(Pressable).Select(e => At(e, "Style")).Where(s => s?.Contains("FriendLook.Button", StringComparison.Ordinal) == true || s?.Contains("Primary", StringComparison.Ordinal) == true || s?.Contains("Accent", StringComparison.Ordinal) == true));
		Assert.Equal("{x:Bind ViewModel.ShowsWatchTogether, Mode=OneWay}", At(Named("WatchTogetherButton"), "Visibility"));
		Assert.Null(At(Named("WatchTogetherButton"), "IsEnabled")); // during a party it opens the party's screen
		Assert.Contains("Control target = AddFriendButton;", Code); // where the keyboard goes when a row leaves and nothing is beside it

		var panel = Named("AddPanel");
		Assert.Equal(("{x:Bind ViewModel.IsAdding, Mode=OneWay}", "OnAddPanelKeyDown"), (At(panel, "Visibility"), At(panel, "KeyDown")));
		var inside = panel.Descendants().Select(e => (string?)e.Attribute(X + "Name")).Where(n => n is not null).ToList();
		Assert.Equal(["NamePanel", "NameHintText", "NameBox", "SaveNameButton", "LinkPanel", "LinkBox", "CopyLinkButton", "PasteBox", "AddButton", "PasteClipboardButton", "MyKeyText", "CloseAddButton"], inside); // the key is still there to be compared
		Assert.Contains("VirtualKey.Escape or Windows.System.VirtualKey.GamepadB && ViewModel.IsAdding", Code);
		Assert.Equal(2, Code.Split("if (e.KeyStatus.WasKeyDown)").Length - 1); // a held Enter that opened the panel saves no name and adds nothing

		// requests stand above the friends, each with its two answers and the key
		var asking = Named("AskingPanel");
		Assert.True(asking.IsBefore(Named("FriendsList")));
		Assert.Equal(["OnAnswer", "OnDecline"], asking.Descendants().Where(Pressable).Select(e => At(e, "Click")));
		Assert.Contains(asking.Descendants(), e => At(e, "Text") == "{x:Bind Detail}");
	}

	[Fact]
	public void The_one_switch_stands_beside_what_its_server_sees_and_the_old_ways_are_under_more_options()
	{
		var off = Named("InboxOffPanel");
		Assert.Equal("{x:Bind ViewModel.InboxIsOff, Mode=OneWay}", At(off, "Visibility"));
		Assert.Equal("{x:Bind ViewModel.FriendsOn, Mode=TwoWay}", At(off.Descendants().Single(e => e.Name.LocalName == "ToggleSwitch"), "IsOn"));
		Assert.Contains(off.Descendants(), e => e.Name.LocalName == "TextBlock" && At(e, "Text") == "{x:Bind ViewModel.SwitchLine}");
		// one Details for the page, with all of it: the server, what sharing sends, and which titles can go
		var details = Assert.Single(Page.Descendants(), e => At(e, "Header") == "Details");
		Assert.Equal(["{x:Bind ViewModel.SwitchDetails, Mode=OneWay}", "{x:Bind social:FriendsViewModel.SharingText}", "{x:Bind social:FriendsViewModel.TitleIdsText}"], details.Descendants().Select(e => At(e, "Text")).OfType<string>().Take(3));
		Assert.DoesNotContain("TMDb", FluentFin.Core.Social.FriendShare.Choices.Select(c => c.Detail).Aggregate((a, b) => a + b), StringComparison.Ordinal);
		Assert.All(Page.Descendants().Where(e => e.Name.LocalName == "ToggleSwitch"), s => Assert.Equal(("Friends", "{x:Bind ViewModel.FriendsOn, Mode=TwoWay}"), (At(s, "AutomationProperties.Name"), At(s, "IsOn")))); // one switch, wherever it shows

		var more = Named("MoreOptions");
		Assert.Equal("Expander", more.Name.LocalName);
		Assert.Null(At(more, "IsExpanded")); // closed until asked for
		var inside = more.Descendants().Select(e => (string?)e.Attribute(X + "Name")).Where(n => n is not null).ToList();
		Assert.Equal(["CodeBox", "CopyCodeButton", "InboxSwitchMore"], inside);
		Assert.All(more.Descendants().Where(e => e.Name.LocalName == "ToggleSwitch"), s => Assert.Contains(s.ElementsAfterSelf(), e => At(e, "Text") == At(s, "AutomationProperties.HelpText")));
		// above the cards, for someone who had friend status off: that it is off, what turning it on sends, and the button
		var status = Named("StatusOffPanel");
		Assert.Equal("{x:Bind ViewModel.StatusIsOff, Mode=OneWay}", At(status, "Visibility"));
		Assert.Contains(status.Descendants(), e => At(e, "Text") == "{x:Bind ViewModel.StatusOffLine}");
		Assert.True(status.IsBefore(Named("FriendsList")));
	}

	[Fact]
	public void Everything_that_can_be_pressed_has_a_name_and_is_forty_high()
	{
		var pressed = Page.Descendants().Where(Pressable).ToList();
		Assert.True(pressed.Count >= 17, $"{pressed.Count}");
		Assert.All(pressed, e =>
		{
			Assert.False(string.IsNullOrWhiteSpace(At(e, "AutomationProperties.Name")), e.ToString());
			Assert.Equal("40", At(e, "MinHeight"));
		});
		Assert.All(Page.Descendants().Where(e => e.Name.LocalName == "TextBox"), e => Assert.False(string.IsNullOrWhiteSpace(At(e, "AutomationProperties.Name"))));
		Assert.DoesNotContain(Page.Descendants(), e => At(e, "CornerRadius") is { } r && r is not ("{StaticResource ControlCornerRadius}" or "{StaticResource GlassCardCornerRadius}" or "{StaticResource GlassPanelCornerRadius}")); // no pills
	}

	/// <summary>
	/// After a row has gone the keyboard goes to the button of that name on the next one. Without a name it went by place, and rows don't have the
	/// same buttons: after Dismiss it was on the next suggestion's Details, and Enter opened that title.
	/// </summary>
	[Fact]
	public void Each_button_that_takes_its_row_away_has_a_name_for_the_keyboard_to_find()
	{
		foreach (var click in new[] { "OnAnswer", "OnDecline", "OnDismiss", "OnFriendMenu" })
		{
			Assert.NotNull(Page.Descendants().Single(e => At(e, "Click") == click).Attribute(X + "Name"));
		}
	}

	/// <summary>A poster's actions are hidden to the eye until the pointer or the keyboard is on it: Tab stops all the same, and in its menu for touch.</summary>
	[Fact]
	public void A_posters_actions_show_on_focus_and_hover_and_are_in_its_menu()
	{
		var posters = Page.Descendants().Where(e => (string?)e.Attribute(X + "Name") == "PosterActions").ToList();
		Assert.Equal(2, posters.Count); // a suggestion's, and our list's
		Assert.All(posters, actions =>
		{
			Assert.Equal(("0", "False", null), (At(actions, "Opacity"), At(actions, "IsHitTestVisible"), At(actions, "Visibility")));
			var card = actions.Ancestors().First(a => At(a, "ContextRequested") is not null);
			Assert.Equal(("OnPosterMenu", "OnPosterFocus", "OnPosterLeft", "OnPosterPointer", "OnPosterPointerLeft", "OnPosterPointerLeft"),
				(At(card, "ContextRequested"), At(card, "GotFocus"), At(card, "LostFocus"), At(card, "PointerEntered"), At(card, "PointerExited"), At(card, "PointerCanceled")));
		});
		Assert.Contains("Add(card.From.DismissName, () => afterClose", Code);
		Assert.Contains("!= Microsoft.UI.Input.PointerDeviceType.Touch", Code); // a tap opens the title, and never a button that wasn't seen
	}

	/// <summary>Each part of the page has the shared look, and the styles a theme may give of its own are the ones a theme switch swaps.</summary>
	[Fact]
	public void Every_style_of_the_page_has_a_shared_look_and_is_swapped_on_a_theme_switch()
	{
		string Ui(string path) => File.ReadAllText(System.IO.Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", path));
		var used = System.Text.RegularExpressions.Regex.Matches(Page.ToString(), @"\{ThemeResource (Friends\w+Style)\}").Select(m => m.Groups[1].Value).Distinct().Order().ToList();
		var shared = Ui("Styles/Friends.xaml");
		var made = System.Text.RegularExpressions.Regex.Matches(shared, @"x:Key=""(Friends\w+Style)""").Select(m => m.Groups[1].Value).Order().ToList();
		Assert.Equal(used, made);
		var dress = Ui("Services/SharedPageDress.cs");
		var contract = Ui("Themes/ThemeContract.cs");
		Assert.All(used, key => Assert.True(dress.Contains($"\"{key}\"", StringComparison.Ordinal) && contract.Contains($"(\"{key}\", \"Style\")", StringComparison.Ordinal), key));
		foreach (var theme in new[] { "DriveIn", "Editorial", "Cinematic" }) // each in its own voice
		{
			var own = Ui($"Themes/{theme}/{theme}.xaml");
			Assert.All(new[] { "FriendsHeroStyle", "FriendsBoardStyle", "FriendsNameStyle", "FriendsTitleStyle", "FriendsKickerStyle" }, key => Assert.Contains($"x:Key=\"{key}\"", own, StringComparison.Ordinal));
		}
	}

	/// <summary>1.24 (our list): beside what friends sent, asked with a yes and a no, each poster with who added it, Watch together and Remove; leaving takes two presses.</summary>
	[Fact]
	public void Our_list_has_its_question_its_posters_and_a_way_out()
	{
		var lists = Page.Descendants().Single(e => At(e, "ItemsSource") == "{x:Bind ViewModel.Lists}");
		Assert.Equal(["ListMenu", "AcceptList", "DeclineList", "PosterButton", "WatchListed", "RemoveListed", "ShowAllListed"], lists.Descendants().Where(Pressable).Select(e => (string?)e.Attribute(X + "Name")));
		foreach (var shown in new[] { "{x:Bind Line, Mode=OneWay}", "{x:Bind AddedBy}", "Not in this library", "{x:Bind SomeHiddenText}" })
		{
			Assert.Contains(lists.Descendants(), e => At(e, "Text") == shown);
		}

		Assert.Equal("{x:Bind local:FriendLook.When(Title.CanPlay, CanWatch), Mode=OneWay}", At(lists.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "WatchListed"), "Visibility")); // not during a party
		Assert.Equal("{x:Bind AddedBy}", At(lists.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "PosterButton"), "AutomationProperties.HelpText")); // Narrator says it on the poster
		Assert.Contains("WatchTogetherViewModel.ShowFor?.Invoke(title.List.FriendId, title.Title.Item)", Code);
		Assert.Contains("new MenuFlyoutSubItem { Text = \"Leave this list\" }", Code);
		Assert.Equal("{x:Bind From.CanList}", At(Named("AddPoster"), "Visibility"));
	}

	/// <summary>x:Bind doesn't call a function while its argument is null: bound that way, the last title's picture stayed on the card of a friend who stopped watching.</summary>
	[Fact]
	public void A_picture_goes_with_its_title()
	{
		var bound = Page.Descendants().SelectMany(e => e.Attributes()).ToList();
		Assert.DoesNotContain(bound, a => a.Value.Contains("FriendPictures."));
		Assert.Equal(["{x:Bind ViewModel.StageItem, Mode=OneWay}", "{x:Bind Wide, Mode=OneWay}"], bound.Where(a => a.Name.LocalName == "ArtOf").Select(a => a.Value));
		Assert.NotEmpty(bound.Where(a => a.Name.LocalName == "FriendPictures.PosterOf"));
	}

	/// <summary>Drive-in and Editorial write the name style in capitals through FriendText: a line of that style gives its words the same way.</summary>
	[Fact]
	public void Every_line_a_theme_may_capitalize_gives_its_words_through_FriendText()
	{
		var lines = Page.Descendants().Where(e => At(e, "Style") is "{ThemeResource FriendsNameStyle}" or "{ThemeResource FriendsKickerStyle}" or "{ThemeResource FriendsTitleStyle}").ToList();
		Assert.NotEmpty(lines);
		Assert.All(lines, l => Assert.True(l.Attributes().Any(a => a.Name.LocalName == "FriendText.Text"), l.ToString()));
	}

	/// <summary>The keyboard and a gamepad stop at buttons, never at the lists around them (an ItemsControl takes the focus unless it is told not to); and down reaches what is drawn on a poster.</summary>
	[Fact]
	public void Focus_stops_at_buttons_and_reaches_a_posters_actions()
	{
		var lists = Page.Descendants().Where(e => e.Name.LocalName == "ItemsControl").ToList();
		Assert.Equal(6, lists.Count);
		Assert.All(lists, l => Assert.Equal("False", At(l, "IsTabStop")));
		Assert.Contains("open.XYFocusDown = shown.FirstOrDefault();", Code);
		Assert.Contains("b.XYFocusUp = open", Code);
	}

	/// <summary>Protocol words don't reach the person on this page; the key has its one place, in the Add a friend panel.</summary>
	[Fact]
	public void The_page_speaks_plainly()
	{
		var said = Page.Descendants().SelectMany(e => new[] { "Text", "Content", "Header", "AutomationProperties.Name", "PlaceholderText", "ToolTipService.ToolTip" }.Select(a => At(e, a))).Where(t => t is not null && !t.StartsWith('{')).ToList();
		foreach (var word in new[] { "sealed", "slot", "relay", "STUN", "inbox", "presence", "your server" })
		{
			Assert.DoesNotContain(said, t => t!.Contains(word, StringComparison.OrdinalIgnoreCase));
		}
	}
}
