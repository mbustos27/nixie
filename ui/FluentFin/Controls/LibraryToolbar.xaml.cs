using CommunityToolkit.WinUI;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.4.0: the library's toolbar, the same parts in every theme (see LibraryToolbar.xaml): Unwatched in one click (1.6:
/// only without the presets strip), Sort with its direction in words, the direction in one click, Filter, and View.
/// </summary>
public sealed partial class LibraryToolbar : UserControl
{
	[GeneratedDependencyProperty]
	public partial LibraryViewModel? ViewModel { get; set; }

	/// <summary>The theme's style for Sort and Filter (its compact Secondary role).</summary>
	[GeneratedDependencyProperty]
	public partial Style? ButtonStyle { get; set; }

	/// <summary>The theme's style for the Unwatched and Favorites switches.</summary>
	[GeneratedDependencyProperty]
	public partial Style? ToggleStyle { get; set; }

	/// <summary>The theme's style for the direction and View icon buttons.</summary>
	[GeneratedDependencyProperty]
	public partial Style? IconButtonStyle { get; set; }

	/// <summary>Favorites is a switch beside Unwatched too (with <see cref="ShowSwitches"/>).</summary>
	[GeneratedDependencyProperty]
	public partial bool ShowFavorites { get; set; }

	/// <summary>
	/// 1.6 colpage (LB2): the Unwatched (and Favorites) switches show only on a page without the presets strip, whose
	/// Unwatched and Favorites are the same filters (two controls for one filter on one screen was LB2).
	/// </summary>
	[GeneratedDependencyProperty]
	public partial bool ShowSwitches { get; set; }

	/// <summary>Cinematic: View also offers stills or posters.</summary>
	[GeneratedDependencyProperty]
	public partial bool ShowArtChoice { get; set; }

	/// <summary>View offers the list (the themes whose grid has a list form).</summary>
	[GeneratedDependencyProperty(DefaultValue = true)]
	public partial bool ShowListChoice { get; set; }

	public LibraryToolbar()
	{
		InitializeComponent();
		ApplyStyles();
		// Nixie 1.12.3 (the window hunt's W-m2): compact in a narrow window (LibraryBrowse.CompactToolbar)
		Loaded += (_, _) =>
		{
			if (_root is null && XamlRoot is { } root)
			{
				_root = root;
				root.Changed += OnRootChanged;
			}

			FitToWindow();
		};
		Unloaded += (_, _) =>
		{
			if (_root is { } root)
			{
				root.Changed -= OnRootChanged;
				_root = null;
			}
		};
	}

	private XamlRoot? _root;

	private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => FitToWindow();

	/// <summary>Sort's words and Filter's least width only where the window has room for them (LibraryBrowse.CompactToolbar).</summary>
	private void FitToWindow()
	{
		if (App.IsClosing)
		{
			return;
		}

		var compact = LibraryBrowse.CompactToolbar(_root?.Size.Width ?? 0);
		SortText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
		LoadRestText.Visibility = SortText.Visibility; // 1.23.10: its icon only in a narrow window (its name and tooltip say it)
		FilterButton.MinWidth = compact ? 0 : 116;
	}

	partial void OnViewModelChanged(LibraryViewModel? newValue) => Bindings.Update();

	partial void OnButtonStyleChanged(Style? newValue) => ApplyStyles();

	partial void OnToggleStyleChanged(Style? newValue) => ApplyStyles();

	partial void OnIconButtonStyleChanged(Style? newValue) => ApplyStyles();

	partial void OnShowFavoritesChanged(bool newValue) => ShowSwitchesNow();

	partial void OnShowSwitchesChanged(bool newValue) => ShowSwitchesNow();

	private void ShowSwitchesNow()
	{
		UnwatchedToggle.Visibility = ShowSwitches ? Visibility.Visible : Visibility.Collapsed;
		FavoritesToggle.Visibility = ShowSwitches && ShowFavorites ? Visibility.Visible : Visibility.Collapsed;
	}

	private void ApplyStyles()
	{
		// 1.4.0 style keys: the toolbar role (Compact 32 in every theme), the chip switch (a check and a neutral plate when on)
		var button = ButtonStyle ?? (Style)Application.Current.Resources["NixieToolbarButtonStyle"];
		SortButton.Style = button;
		FilterButton.Style = button;
		LoadRestButton.Style = button; // 1.23.10
		if (ToggleStyle is { } toggle)
		{
			UnwatchedToggle.Style = toggle;
			FavoritesToggle.Style = toggle;
		}

		if (IconButtonStyle is { } icon)
		{
			DirectionButton.Style = icon;
			ViewButton.Style = icon;
			ShuffleButton.Style = icon;
		}
	}

	// 1.21: one Shuffle at a time: a second press while the first reads its shows does nothing
	private async void ShuffleButton_Click(object sender, RoutedEventArgs e)
	{
		if (ViewModel is not { Shuffles: { } library } page)
		{
			return;
		}

		ShuffleButton.IsEnabled = false;
		try
		{
			await App.Commands.ShuffleLibrary(library, page.UntilLeft);
		}
		catch (Exception ex)
		{
			App.GetService<Microsoft.Extensions.Logging.ILogger<LibraryToolbar>>().LogWarning(ex, "Shuffle failed");
		}
		finally
		{
			ShuffleButton.IsEnabled = true;
		}
	}

	/// <summary>The Unwatched switch for Narrator, its word first: "Unwatched, 223 titles" (what the other filters leave unwatched).</summary>
	public static string UnwatchedName(int count) => count == 1 ? "Unwatched, 1 title" : $"Unwatched, {count:N0} titles";

	/// <summary>The direction button's tooltip: "Switch to newest first".</summary>
	public static string SwitchTo(string? words) => string.IsNullOrEmpty(words) ? "Switch the direction" : $"Switch to {words}";

	/// <summary>The View button's glyph: the grid or the list in use.</summary>
	public static string ViewGlyph(LibraryLayout layout) => layout == LibraryLayout.List ? "" : "";

	/// <summary>The View button for Narrator: "View: medium posters, grid".</summary>
	public static string ViewName(LibraryDensity density, LibraryLayout layout, LibraryArt art, bool artChoice)
	{
		var what = artChoice && art == LibraryArt.Stills ? "stills" : "posters";
		return layout == LibraryLayout.List ? "View: list" : $"View: {DensityWords(density)} {what}, grid";
	}

	public static string DensityWords(LibraryDensity density) => density switch
	{
		LibraryDensity.Small => "small",
		LibraryDensity.Large => "large",
		_ => "medium",
	};

	private void DirectionButton_Click(object sender, RoutedEventArgs e) => ViewModel?.ToggleSortOrder();

	// Nixie 1.23.10: "Load the rest" goes once it is pressed (the read goes on): the keyboard moves to Sort first, the next button,
	// so it isn't left on a button that is gone
	private void LoadRestButton_Click(object sender, RoutedEventArgs e)
	{
		if (LoadRestButton.FocusState is var state && state != FocusState.Unfocused)
		{
			SortButton.Focus(state);
		}

		ViewModel?.LoadRest();
	}

	/// <summary>
	/// Nixie 1.13 (qol, the short way up): the keyboard on Sort (the toolbar's first button a library shows), else the first that can take
	/// it. False when the toolbar isn't shown (an empty or failed library).
	/// </summary>
	public bool FocusSort() =>
		Visibility == Visibility.Visible
		&& ((SortButton.Visibility == Visibility.Visible && SortButton.Focus(FocusState.Keyboard))
			|| (Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(Bar) is Control first && first.Focus(FocusState.Keyboard)));

	/// <summary>Opens the Filter panel (Editorial's "More filters" at the end of its genre chips), the keyboard in it.</summary>
	public void OpenFilter() => FilterFlyout.ShowAt(FilterButton);

	/// <summary>The keys (the one in use checked; picked again it turns the direction), then both directions in the key's words.</summary>
	private void SortMenu_Opening(object? sender, object e)
	{
		SortMenu.Items.Clear();
		if (ViewModel is not { } vm)
		{
			return;
		}

		// 1.12: the view model's keys: "Added to watchlist" on a Silo sign-in (B6), "My rating" last where the server keeps ratings (B4)
		foreach (var key in vm.SortKeys)
		{
			var item = new RadioMenuFlyoutItem { Text = LibraryBrowse.SortName(key), GroupName = "LibrarySortKey", IsChecked = !vm.InPlaylistOrder && vm.SortBy == key };
			item.Click += (_, _) => vm.UpdateSortBy(key);
			SortMenu.Items.Add(item);
		}

		SortMenu.Items.Add(new MenuFlyoutSeparator());
		foreach (var order in new[] { SortOrder.Ascending, SortOrder.Descending })
		{
			var words = LibraryBrowse.DirectionWords(vm.SortBy, order);
			var item = new RadioMenuFlyoutItem
			{
				Text = char.ToUpperInvariant(words[0]) + words[1..],
				GroupName = "LibrarySortOrder",
				IsChecked = !vm.InPlaylistOrder && vm.Order == order,
			};
			item.Click += (_, _) => vm.UpdateSortOrder(order);
			SortMenu.Items.Add(item);
		}
	}

	private void ViewMenu_Opening(object? sender, object e)
	{
		ViewMenu.Items.Clear();
		if (ViewModel is not { } vm)
		{
			return;
		}

		foreach (var density in new[] { LibraryDensity.Small, LibraryDensity.Medium, LibraryDensity.Large })
		{
			var words = DensityWords(density);
			var item = new RadioMenuFlyoutItem
			{
				Text = $"{char.ToUpperInvariant(words[0])}{words[1..]} posters",
				GroupName = "LibraryDensity",
				IsChecked = vm.Layout == LibraryLayout.Grid && vm.Density == density,
			};
			item.Click += (_, _) =>
			{
				vm.SetDensity(density);
				vm.SetLayout(LibraryLayout.Grid);
			};
			ViewMenu.Items.Add(item);
		}

		if (ShowListChoice)
		{
			var list = new RadioMenuFlyoutItem { Text = "List", GroupName = "LibraryDensity", IsChecked = vm.Layout == LibraryLayout.List };
			list.Click += (_, _) => vm.SetLayout(LibraryLayout.List);
			ViewMenu.Items.Add(list);
		}

		if (ShowArtChoice)
		{
			ViewMenu.Items.Add(new MenuFlyoutSeparator());
			foreach (var art in new[] { LibraryArt.Stills, LibraryArt.Posters })
			{
				var item = new RadioMenuFlyoutItem { Text = art == LibraryArt.Stills ? "Stills" : "Posters", GroupName = "LibraryArt", IsChecked = vm.Art == art };
				item.Click += (_, _) => vm.SetArt(art);
				ViewMenu.Items.Add(item);
			}
		}
	}
}
