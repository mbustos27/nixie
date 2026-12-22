using FluentFin.Core.Settings;

namespace FluentFin.Core.Services;

public interface INavigationServiceCore
{
	bool CanGoBack { get; }
	bool NavigateTo(string pageKey, object? parameter = null, bool clearNavigation = false);
	bool GoBack();

	/// <summary>1.21.1: another page is up, the player's too, or the shell went. Not for a theme switch or a refresh, which keep the page.</summary>
	event EventHandler? PageChanged;
}

public interface INavigationViewServiceCore
{
	object? Key { get; }
	void AddNavigationItem(CustomNavigationViewItem item);
	void RemoveNavigationItem(CustomNavigationViewItem item);
	void SaveCustomViews();
}

public static class NavigationServiceExtensions
{
	public static bool NavigateTo<T>(this INavigationServiceCore navigationService, object? parameter = null, bool clearNavigation = false)
	{
		return navigationService.NavigateTo(typeof(T).FullName!, parameter, clearNavigation);
	}
}
