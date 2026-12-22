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
		foreach (var shown in new[] { "ViewModel.Fingerprint,", "ViewModel.FingerprintHelp", "ViewModel.PrivacyLineText", "ViewModel.Problem," })
		{
			Assert.Contains(shown, dialog);
		}
	}

	[Fact]
	public void Settings_has_the_switch_beside_what_the_relay_sees()
	{
		var page = Ui("FluentFin/Views/SettingsPage.xaml");
		Assert.Contains("Description=\"{x:Bind FriendInbox.PrivacyLineText}\"", page);
		Assert.Contains("IsOn=\"{x:Bind FriendInbox.Enabled, Mode=TwoWay}\"", page);
		Assert.False(Core.Settings.SettingKeys.FriendInbox.Default.Value);
	}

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
