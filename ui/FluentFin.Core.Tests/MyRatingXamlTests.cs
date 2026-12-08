using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B4): what the pages draw for Silo's ratings. The Collection page's Order menu has "My rating" in its one radio group,
/// shown only while it is offered (checked again as the menu opens); the Library's Sort menu is made of the view model's keys; the Diary's
/// settings show, on Silo, a note in place of the switch that sends ratings to Jellyfin, which names neither Jellyfin nor "your server".
/// </summary>
public sealed class MyRatingXamlTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	[Fact]
	public void TheCollectionsOrderMenu_HasMyRating_InItsGroup_ShownOnlyWhileOffered()
	{
		var doc = Load("FluentFin/Views/CollectionPage.xaml");
		var menu = ByName(doc, "OrderMenu");
		var item = ByName(doc, "OrderMyRating");

		Assert.Same(menu, item.Parent);
		Assert.Equal("OrderMenu_Opening", (string?)menu.Attribute("Opening"));
		Assert.Equal(("My rating", "MyRating", "Order_Click"), ((string?)item.Attribute("Text"), (string?)item.Attribute("Tag"), (string?)item.Attribute("Click")));
		Assert.Equal("{x:Bind ViewModel.OffersMyRating, Mode=OneWay}", (string?)item.Attribute("Visibility"));
		Assert.Equal("{x:Bind local:CollectionPage.Is(ViewModel.Order, vm:CollectionOrder.MyRating), Mode=OneWay}", (string?)item.Attribute("IsChecked"));
		var groups = menu.Elements().Where(e => e.Name.LocalName == "RadioMenuFlyoutItem").Select(e => (string?)e.Attribute("GroupName")).Distinct().ToList();
		Assert.Equal(["Collection_Order"], groups);
		Assert.True(Enum.TryParse<ViewModels.CollectionOrder>((string?)item.Attribute("Tag"), out var order) && order == ViewModels.CollectionOrder.MyRating);
		Assert.Contains("ViewModel.OrderMenuOpening()", Code("FluentFin/Views/CollectionPage.xaml.cs"), StringComparison.Ordinal);
	}

	[Fact]
	public void TheLibrarysSortMenu_IsMadeOfTheViewModelsKeys()
	{
		var code = Code("FluentFin/Controls/LibraryToolbar.xaml.cs");

		Assert.Contains("foreach (var key in vm.SortKeys)", code, StringComparison.Ordinal);
		Assert.DoesNotContain("LibraryBrowse.SortKeys", code, StringComparison.Ordinal); // not the fixed list: it has no "My rating"
	}

	[Fact]
	public void TheDiarysSettings_OnSilo_ShowANote_InPlaceOfTheJellyfinSwitch()
	{
		var doc = Load("FluentFin.Plugins/Journal/Views/DiaryPage.xaml");
		var toggle = doc.Descendants().Single(e => e.Name.LocalName == "ToggleSwitch" && ((string?)e.Attribute("Header"))?.Contains("star ratings", StringComparison.Ordinal) == true);
		var note = ByName(doc, "RatingsOnServerNote");

		Assert.Equal("{x:Bind ViewModel.OffersMirrorRating, Mode=OneWay}", (string?)toggle.Parent!.Attribute("Visibility"));
		Assert.Equal("{x:Bind ViewModel.RatingsOnServer, Mode=OneWay}", (string?)note.Attribute("Visibility"));
		Assert.Same(toggle.Parent!.Parent, note.Parent);
		var text = (string?)note.Attribute("Text") ?? "";
		Assert.Contains("Silo", text, StringComparison.Ordinal);
		// 1.12.3: Silo's operations say it passes a profile's ratings on to a connected watch service with rating export on
		// (WatchProviderSettings.export_ratings_enabled), so the note says so
		Assert.Contains("sends them to a watch service when this profile connected one in Silo", text, StringComparison.Ordinal);
		Assert.Contains("Ratings of seasons and episodes stay on this PC.", text, StringComparison.Ordinal);
		Assert.DoesNotContain("Jellyfin", text, StringComparison.Ordinal);
		Assert.DoesNotContain("your server", text, StringComparison.OrdinalIgnoreCase);
	}

	private static XElement ByName(XDocument doc, string name) => doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == name);

	private static XDocument Load(string path) => XDocument.Load(Path.Combine(RepoRoot, path));

	private static string Code(string path) => File.ReadAllText(Path.Combine(RepoRoot, path));

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}
}
