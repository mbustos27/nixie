using System.ComponentModel;
using Microsoft.UI.Xaml;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.7.4: a page hears its view model only while it is the page shown. Back and Forward hand a kept view model to a new
/// page (NavigationService, PageKeep), as a theme switch does: a handler the page left had added in its constructor kept that
/// page (and its pictures) alive as long as the view model, one more for every Back, and had it answer changes it no longer
/// showed. The page listens from its constructor (what its view model says while it arrives counts) to its Unloaded, and again
/// from each Loaded.
/// </summary>
public static class WhileLoaded
{
	/// <summary><paramref name="attach"/> now and on each Loaded (after <paramref name="detach"/>, so never twice); <paramref name="detach"/> on Unloaded.</summary>
	public static void Hold(FrameworkElement page, Action attach, Action detach, Action? onLoaded = null)
	{
		var (loaded, unloaded) = Handlers(() => page.IsLoaded, attach, detach, onLoaded);
		page.Loaded += (_, _) => loaded();
		page.Unloaded += (_, _) => unloaded();
		attach();
	}

	/// <summary>
	/// What <see cref="Hold"/> does on Loaded and on Unloaded. Nixie 1.23.2: an Unloaded that finds the element loaded changes
	/// nothing. WinUI raises the two late, and not always in the order things happened: when a page kept whole comes back within a
	/// moment (Back pressed as a page opens), the Loaded of its return comes first and the Unloaded of its leaving after it, and
	/// that Unloaded detached the page or row that was on screen: it heard nothing of its view model until it was loaded again
	/// (the rows of Home had the same in 1.23.1: ShelfRow.Leaves). An element that really left is not loaded when its Unloaded
	/// comes, and is detached as before. A Loaded that finds the element not loaded changes nothing either.
	/// </summary>
	internal static (Action Loaded, Action Unloaded) Handlers(Func<bool> isLoaded, Action attach, Action detach, Action? onLoaded = null) =>
		(() =>
		{
			// (and the other way round: a Loaded that comes after the element has really left attaches nothing to what is gone)
			if (isLoaded())
			{
				detach();
				attach();
				onLoaded?.Invoke();
			}
		},
		() =>
		{
			if (!isLoaded())
			{
				detach();
			}
		});

	/// <summary>
	/// <paramref name="handler"/> hears <paramref name="source"/> until the page's Unloaded, and again from each Loaded;
	/// <paramref name="onLoaded"/> (what the handler would show, as it is now) runs on each Loaded, for what changed meanwhile.
	/// </summary>
	public static void Listen(FrameworkElement page, INotifyPropertyChanged source, PropertyChangedEventHandler handler, Action? onLoaded = null) =>
		Hold(page, () => source.PropertyChanged += handler, () => source.PropertyChanged -= handler, onLoaded);
}
