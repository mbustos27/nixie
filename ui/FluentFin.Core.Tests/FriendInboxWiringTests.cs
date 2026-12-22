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
