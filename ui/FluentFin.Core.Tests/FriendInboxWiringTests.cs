using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (friend inbox): what the app's screens and the installer must keep saying and doing, read from their files.</summary>
public sealed class FriendInboxWiringTests
{
	private static string Ui(string path) => File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, path));

	[Fact]
	public void The_question_shows_the_key_and_what_turning_on_means_and_enter_is_the_no()
	{
		var dialog = Ui("FluentFin/Dialogs/Views/AddFriendDialog.xaml");
		Assert.Equal("Close", XDocument.Parse(dialog).Root!.Attribute("DefaultButton")!.Value);
		foreach (var shown in new[] { "ViewModel.Fingerprint,", "ViewModel.FingerprintHelp", "ViewModel.TurnsOnDetails", "ViewModel.Problem," })
		{
			Assert.Contains(shown, dialog);
		}

		// the yes turns on both, so the text by it says what the server sees of both
		foreach (var said in new[] { "your IP address", "is connected", "30 days", "(16 at most)", "may leave their status" })
		{
			Assert.Contains(said, Core.Social.FriendsSwitch.DetailsText);
		}
	}

	[Fact]
	public void Settings_has_the_switch_beside_what_the_relay_sees()
	{
		var page = Ui("FluentFin/Views/SettingsPage.xaml");
		var friends = Named(page, "FriendInboxExpander");
		Assert.Equal("{x:Bind FriendsSwitch.ShortLine}", (string?)friends.Attribute("Description"));
		Assert.Contains(friends.Descendants(), e => (string?)e.Attribute("Description") == "{x:Bind FriendsSwitch.DetailsLine, Mode=OneWay}");
		var again = Named(page, "FriendsSharedAgain"); // sharing that starts again is said here too, and read out
		Assert.Equal(("{x:Bind FriendsSwitch.Notice, Mode=OneWay}", "Polite"), ((string?)again.Attribute("Text"), (string?)again.Attribute("AutomationProperties.LiveSetting")));
		Assert.Equal("{x:Bind FriendsSwitch.IsOn, Mode=TwoWay}", (string?)Assert.Single(friends.Descendants(), e => e.Name.LocalName == "ToggleSwitch").Attribute("IsOn"));
		Assert.False(Core.Settings.SettingKeys.FriendInbox.Default.Value);
		Assert.False(Core.Settings.SettingKeys.FriendStatus.Default.Value);
	}

	/// <summary>One Friends group: what only some people need is in its own part, which is shut until it is opened or a new key is needed.</summary>
	[Fact]
	public void Settings_keeps_the_technical_parts_under_friends_advanced()
	{
		var advanced = Named(Ui("FluentFin/Views/SettingsPage.xaml"), "FriendsAdvancedExpander");
		Assert.Null(advanced.Attribute("IsExpanded")); // a binding here would shut what the person opened at each word from the connection
		foreach (var card in new[] { "FriendInboxNewKeyCard", "DirectLinkCard", "StunServersCard", "TestConnectionCard", "OpenRouterPortCard" })
		{
			Assert.Contains(advanced.Descendants(), e => (string?)e.Attribute(X + "Name") == card);
		}

		Assert.Contains("FriendsAdvancedExpander.IsExpanded = true;", Ui("FluentFin/Views/SettingsPage.xaml.cs"));
	}

	/// <summary>
	/// Find a setting: the name of 1.21 to 1.23 still finds the Friends card, and a setting under "Friends, advanced" opens that list. It opens only for
	/// words inside it: the list's own sentence named them, so "direct link" showed a shut list.
	/// </summary>
	[Fact]
	public void Find_a_setting_finds_the_old_name_and_opens_the_advanced_list()
	{
		var page = Ui("FluentFin/Views/SettingsPage.xaml");
		static string Said(XElement e) => $"{(string?)e.Attribute("Header")} · {(string?)e.Attribute("Description")}";
		Assert.Contains(Named(page, "FriendInboxExpander").Descendants(), e => Core.ViewModels.SettingsFind.Matches(["friend", "inbox"], Said(e)));

		var advanced = Named(page, "FriendsAdvancedExpander");
		var all = string.Join(" · ", advanced.DescendantsAndSelf().Select(Said));
		foreach (var typed in new[] { "direct link", "STUN", "router port", "new key", "test my connection" })
		{
			Assert.True(Core.ViewModels.SettingsFind.FoundInside(Core.ViewModels.SettingsFind.Words(typed), Said(advanced), all), typed);
		}
	}

	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static XElement Named(string page, string name) => XDocument.Parse(page).Descendants().Single(e => (string?)e.Attribute(X + "Name") == name);

	/// <summary>1.21.1: a link that comes between the two would be lost.</summary>
	[Fact]
	public void The_window_listens_for_links_in_the_step_that_registers_it()
	{
		var links = Ui("FluentFin/Services/FriendLinks.cs").ReplaceLineEndings("\n");
		Assert.Contains("if (instance.IsCurrent)\n\t\t\t{\n\t\t\t\tListen(instance);", links);
		Assert.Equal(1, links.Split("Activated +=").Length - 1);
	}

	/// <summary>1.21.1: a one-line box keeps the first line of what is pasted. Every box a code goes into takes it whole.</summary>
	[Theory]
	[InlineData("FluentFin.Plugins/Social/Views/FriendsPage.xaml", 1)]
	[InlineData("FluentFin/Dialogs/Views/WatchTogetherDialog.xaml", 2)]
	public void Boxes_for_codes_take_a_broken_one_whole(string path, int boxes)
	{
		var made = XDocument.Parse(Ui(path)).Descendants().Where(e => e.Name.LocalName == "TextBox" && ((string?)e.Attribute("PlaceholderText"))?.StartsWith("Paste", StringComparison.Ordinal) == true).ToList();
		Assert.Equal(boxes, made.Count);
		Assert.All(made, box => Assert.Equal("OnPasteCode", (string?)box.Attribute("Paste")));
		Assert.Contains("CodePaste.OnPaste(sender, e)", Ui(path + ".cs"));
	}

	/// <summary>There is one switch, and its name is Friends: no line a person reads sends them looking for a "friend inbox". (The Settings card names it once, for who knows the old name.)</summary>
	[Fact]
	public void What_a_person_reads_calls_the_switch_Friends()
	{
		var code = Directory.EnumerateFiles(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin.Core/Social"), "*.cs", SearchOption.AllDirectories)
			.SelectMany(File.ReadLines).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && !l.Contains("Log", StringComparison.Ordinal))
			.SelectMany(l => System.Text.RegularExpressions.Regex.Matches(l.Split("; //")[0], "\"[^\"]*\"").Select(m => m.Value)).ToList();
		Assert.Contains(code, t => t.Contains("you turned Friends off", StringComparison.Ordinal)); // the lines are read
		var screens = new[] { "FluentFin/Dialogs/Views/WatchTogetherDialog.xaml", "FluentFin/Dialogs/Views/AddFriendDialog.xaml", "FluentFin.Plugins/Social/Views/FriendsPage.xaml" }
			.SelectMany(p => XDocument.Parse(Ui(p)).Descendants().Attributes().Select(a => a.Value));
		Assert.DoesNotContain(code.Concat(screens), t => t.Contains("friend inbox", StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>The scheme goes to the real Nixie alone, and the link stands after the switch that ends Nixie's own arguments, in quotes.</summary>
	[Fact]
	public void The_installer_hands_links_over_behind_the_link_switch()
	{
		var wxs = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "..", "tools/release/installer/Nixie.wxs"));
		XNamespace w = "http://wixtoolset.org/schemas/v4/wxs";
		var links = XDocument.Parse(wxs).Descendants(w + "Component").Single(c => (string?)c.Attribute("Id") == "FriendLinks");
		var key = links.Element(w + "RegistryKey")!;
		Assert.Equal(("HKCU", @"Software\Classes\nixie"), ((string?)key.Attribute("Root"), (string?)key.Attribute("Key")));
		Assert.Equal($"\"[INSTALLFOLDER]app\\Nixie.exe\" {StartArguments.LinkSwitch} \"%1\"",
			key.Elements(w + "RegistryValue").Single(v => (string?)v.Attribute("Key") == @"shell\open\command").Attribute("Value")!.Value);
		Assert.Contains(key.Elements(w + "RegistryValue"), v => (string?)v.Attribute("Name") == "URL Protocol");
		Assert.Equal("if $(AppName) = \"Nixie\"", ((XProcessingInstruction)links.PreviousNode!) is var pi ? $"{pi.Target} {pi.Data}".Trim() : "");
	}
}
