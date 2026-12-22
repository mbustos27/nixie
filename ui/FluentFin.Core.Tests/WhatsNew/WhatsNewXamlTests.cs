using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests.WhatsNew;

/// <summary>Nixie 1.21: the screens are there in every theme, by name (the WinUI side can't be compiled on every PC these tests run on).</summary>
public sealed class WhatsNewXamlTests
{
	private static string Text(params string[] path) => ClearPaths.Text([.. path]);

	[Theory]
	[InlineData("Views", "HomePage.xaml")]
	[InlineData("Themes", "Cinematic", "Views", "CinematicHomePage.xaml")]
	[InlineData("Themes", "DriveIn", "Views", "DriveInHomePage.xaml")]
	[InlineData("Themes", "Editorial", "Views", "EditorialHomePage.xaml")]
	public void Every_home_has_the_row_with_its_timer_and_the_shared_card(params string[] path)
	{
		var home = Text(["FluentFin", .. path]);
		Assert.Contains("x:Name=\"OtherDevicesRow\"", home, StringComparison.Ordinal);
		Assert.Contains($"Header=\"{HomeViewModel.OtherDevicesTitle}\"", home, StringComparison.Ordinal);
		Assert.Contains("lc:OtherDevicesPulse.Home=\"{x:Bind ViewModel}\"", home, StringComparison.Ordinal);
		Assert.Contains("<lc:OtherDeviceButton Card=\"{x:Bind}\" />", home, StringComparison.Ordinal);
	}

	[Fact]
	public void The_shared_toolbar_has_a_named_shuffle_only_where_it_does_something()
	{
		var toolbar = Text("FluentFin", "Controls", "LibraryToolbar.xaml");
		var button = toolbar[toolbar.IndexOf("x:Name=\"ShuffleButton\"", StringComparison.Ordinal)..];
		button = button[..button.IndexOf("</Button>", StringComparison.Ordinal)];
		Assert.Contains("AutomationProperties.Name=\"Shuffle\"", button, StringComparison.Ordinal);
		Assert.Contains("ViewModel.CanShuffle", button, StringComparison.Ordinal);
	}

	[Fact]
	public void The_calendar_is_skinned_as_collections_is_and_has_its_page_and_entry()
	{
		var page = Text("FluentFin", "Views", "CalendarPage.xaml");
		foreach (var shared in new[] { "PageGroundBrush", "PageHeaderStyle", "lc:PageGrid.Apply=\"True\"", "GlassInsetFillBrush", "GlassCardCornerRadius", "lc:LoadStateView" })
		{
			Assert.Contains(shared, page, StringComparison.Ordinal);
			Assert.Contains(shared, Text("FluentFin", "Views", "CollectionsPage.xaml"), StringComparison.Ordinal);
		}

		Assert.Contains("Configure<CalendarViewModel, CalendarPage>()", Text("FluentFin", "Services", "PageService.cs"), StringComparison.Ordinal);
		Assert.Contains("Name = \"Calendar\"", Text("FluentFin.Plugins", "WhatsNew", "WhatsNewPlugin.cs"), StringComparison.Ordinal);
	}
}
