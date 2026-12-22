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

	private static bool Pressable(XElement e) => e.Name.LocalName is "Button" or "HyperlinkButton" or "ToggleSwitch";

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
		// a profile with an age limit: the Share with menu says in one line that no title is sent, as a line that can't be pressed
		Assert.Contains("if (ViewModel.ShareNote is { } note)", Code);
		Assert.Contains("new MenuFlyoutItem { Text = note, IsEnabled = false }", Code);
		Assert.Equal(("OnUndo", "{x:Bind ViewModel.UndoName, Mode=OneWay}"), (At(Named("UndoButton"), "Click"), At(Named("UndoButton"), "AutomationProperties.Name")));
		Assert.Contains("AddFriendButton.Focus(state == FocusState.Keyboard", Code); // Undo goes when taken: the keyboard doesn't go with it

		var card = template.Elements().Single();
		Assert.Equal("{x:Bind FullName, Mode=OneWay}", At(card, "AutomationProperties.Name")); // Narrator: the name, the status and what they see, as one
		foreach (var shown in new[] { "{x:Bind Initial}", "{x:Bind Name}", "{x:Bind Line, Mode=OneWay}", "{x:Bind Sharing, Mode=OneWay}" })
		{
			Assert.Contains(card.Descendants(), e => At(e, "Text") == shown);
		}

		Assert.Equal(["{x:Bind IsOnline, Mode=OneWay}", "{x:Bind IsAway, Mode=OneWay}"], card.Descendants().Where(e => e.Name.LocalName == "Ellipse" && At(e, "Visibility") is not null).Select(e => At(e, "Visibility")));
	}

	[Fact]
	public void Adding_is_one_button_and_one_panel_with_the_link_the_key_and_the_box()
	{
		var first = Page.Descendants().First(Pressable);
		Assert.Equal(("AddFriendButton", "Add a friend", "OnToggleAdd"), ((string?)first.Attribute(X + "Name"), At(first, "Content"), At(first, "Click")));
		Assert.Contains("Control target = AddFriendButton;", Code); // where the keyboard goes when a row leaves and nothing is beside it

		var panel = Named("AddPanel");
		Assert.Equal(("{x:Bind ViewModel.IsAdding, Mode=OneWay}", "OnAddPanelKeyDown"), (At(panel, "Visibility"), At(panel, "KeyDown")));
		var inside = panel.Descendants().Select(e => (string?)e.Attribute(X + "Name")).Where(n => n is not null).ToList();
		Assert.Equal(["LinkPanel", "LinkBox", "CopyLinkButton", "MyKeyText", "NameHintPanel", "NameHintText", "SetNameButton", "PasteBox", "AddButton", "PasteClipboardButton", "CloseAddButton"], inside);
		Assert.Contains("VirtualKey.Escape or Windows.System.VirtualKey.GamepadB && ViewModel.IsAdding", Code);

		// requests stand above the friends, each with its two answers and the key
		var asking = Named("AskingPanel");
		Assert.True(asking.IsBefore(Named("FriendsList")));
		Assert.Equal(["OnAnswer", "OnDecline"], asking.Descendants().Where(Pressable).Select(e => At(e, "Click")));
		Assert.Contains(asking.Descendants(), e => At(e, "Text") == "{x:Bind Detail}");
	}

	[Fact]
	public void The_inbox_switch_stands_beside_what_its_server_sees_and_the_old_ways_are_under_more_options()
	{
		var off = Named("InboxOffPanel");
		Assert.Equal("{x:Bind ViewModel.InboxIsOff, Mode=OneWay}", At(off, "Visibility"));
		Assert.Equal("{x:Bind ViewModel.InboxOn, Mode=TwoWay}", At(off.Descendants().Single(e => e.Name.LocalName == "ToggleSwitch"), "IsOn"));
		Assert.Contains(off.Descendants(), e => e.Name.LocalName == "TextBlock" && At(e, "Text") == "{x:Bind ViewModel.InboxPrivacyLine}");

		var more = Named("MoreOptions");
		Assert.Equal("Expander", more.Name.LocalName);
		Assert.Null(At(more, "IsExpanded")); // closed until asked for
		var inside = more.Descendants().Select(e => (string?)e.Attribute(X + "Name")).Where(n => n is not null).ToList();
		Assert.Equal(["NameBox", "SaveNameButton", "CodeBox", "CopyCodeButton", "InboxSwitchMore", "StatusPanel", "StatusSwitch"], inside);
		Assert.All(more.Descendants().Where(e => e.Name.LocalName == "ToggleSwitch"), s => Assert.Contains(s.ElementsAfterSelf(), e => At(e, "Text") == At(s, "AutomationProperties.HelpText")));
		Assert.Contains(Named("StatusPanel").Descendants(), e => At(e, "Text") == "{x:Bind ViewModel.SharingLine}"); // what the relay sees, beside the switch
		// above the cards: what sharing does while friend status is on, and that it is off (with where its switch is) while it is
		Assert.Equal(("{x:Bind ViewModel.StatusHint, Mode=OneWay}", "{x:Bind ViewModel.ShowsSharingLine, Mode=OneWay}"), (At(Named("SharingText"), "Text"), At(Named("SharingText"), "Visibility")));
		Assert.True(Named("SharingText").IsBefore(Named("FriendsList")));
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
		Assert.DoesNotContain(Page.Descendants(), e => At(e, "CornerRadius") is { } r && r != "{StaticResource ControlCornerRadius}"); // no pills
	}
}
