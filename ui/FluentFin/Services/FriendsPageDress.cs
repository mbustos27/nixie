using FluentFin.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Services;

/// <summary>
/// The Friends page is in FluentFin.Plugins, which can't use the app's page grid: the app lays it on the layout theme's margins here, with its
/// title's place and capitals, and runs its top under the bar where the theme draws something there (Drive-in's sky, Cinematic's picture).
/// </summary>
internal static class FriendsPageDress
{
	public const string StageUnderBarKey = "FriendsStageUnderBar";

	public static void Apply(Page page, FrameworkElement content, TextBlock title)
	{
		TopBar.SetExtendsUnder(page, ThemeResources.Find(StageUnderBarKey) is true); // before the shell reads it
		PageGrid.SetApply(content, true);
		title.Text = PageGrid.Title(AutomationProperties.GetName(title));
	}
}
