using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.WinUI;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.13 (D2): For you's rows (see LibraryForYouView.xaml), one shared row per <see cref="ForYouRow"/>, in the order the view
/// model keeps them. It shows itself only under For you (and not over a library that failed: the page's message says why); the
/// page gives it the theme's poster card (<see cref="CardTemplate"/>) and its sides (<see cref="ContentPadding"/>).
/// </summary>
public sealed partial class LibraryForYouView : UserControl
{
	[GeneratedDependencyProperty]
	public partial LibraryViewModel? ViewModel { get; set; }

	/// <summary>The theme's card for a title of a row (its root a control: the row gives it the keyboard).</summary>
	[GeneratedDependencyProperty]
	public partial DataTemplate? CardTemplate { get; set; }

	/// <summary>The rows' sides (the theme's page gutter).</summary>
	[GeneratedDependencyProperty]
	public partial Thickness ContentPadding { get; set; }

	/// <summary>The title the keyboard (else the pointer) is on in the rows, else the first of the first row of titles: Cinematic's stage.</summary>
	public BaseItemDto? Current { get; private set; }

	/// <summary><see cref="Current"/> changed.</summary>
	public event EventHandler? CurrentChanged;

	private readonly Dictionary<ForYouRow, ShelfRow> _rows = [];
	private LibraryViewModel? _watched;
	private bool _arrivalOwed;
	private Page? _keysPage;
	private readonly KeyEventHandler _pageKeyDown;

	public LibraryForYouView()
	{
		InitializeComponent();
		Visibility = Visibility.Collapsed;
		_pageKeyDown = Page_KeyDown;
		Loaded += (_, _) =>
		{
			Watch(ViewModel);
			_arrivalOwed = true;
			if (PageOf() is { } page && !ReferenceEquals(page, _keysPage))
			{
				_keysPage?.RemoveHandler(KeyDownEvent, _pageKeyDown);
				_keysPage = page;
				page.AddHandler(KeyDownEvent, _pageKeyDown, false);
			}

			Show();
		};
		Unloaded += (_, _) =>
		{
			KeepPlace();
			Watch(null);
			_keysPage?.RemoveHandler(KeyDownEvent, _pageKeyDown);
			_keysPage = null;
		};
		RowStack.GotFocus += (_, e) => Follow(e.OriginalSource as DependencyObject);
		RowStack.PointerEntered += (_, e) => Follow(e.OriginalSource as DependencyObject);
	}

	/// <summary>Whether the grid and its bar show (not under For you): for the pages' grid, placeholders and A to Z.</summary>
	public static Visibility GridVisibility(bool forYou) => forYou ? Visibility.Collapsed : Visibility.Visible;

	/// <summary>The grid's placeholders: while the titles load, and not under For you.</summary>
	public static Visibility SkeletonVisibility(bool loading, bool forYou) => loading && !forYou ? Visibility.Visible : Visibility.Collapsed;

	partial void OnViewModelChanged(LibraryViewModel? newValue)
	{
		if (IsLoaded)
		{
			Watch(newValue);
			Show();
		}
	}

	partial void OnCardTemplateChanged(DataTemplate? newValue)
	{
		foreach (var (row, shelf) in _rows)
		{
			if (!row.IsTiles && newValue is not null)
			{
				shelf.SwapTemplate(newValue);
			}
		}
	}

	private void Watch(LibraryViewModel? vm)
	{
		if (ReferenceEquals(_watched, vm))
		{
			return;
		}

		if (_watched is { } old)
		{
			old.PropertyChanged -= ViewModel_PropertyChanged;
			old.State.PropertyChanged -= State_PropertyChanged;
			old.ForYouRows.CollectionChanged -= Rows_CollectionChanged;
		}

		_watched = vm;
		if (vm is not null)
		{
			vm.PropertyChanged += ViewModel_PropertyChanged;
			vm.State.PropertyChanged += State_PropertyChanged;
			vm.ForYouRows.CollectionChanged += Rows_CollectionChanged;
			var commands = App.GetService<GlobalCommands>();
			vm.OpenGenre = commands.OpenLibraryGenre;
			vm.OpenCollection = commands.OpenSmartCollection;
		}

		SyncRows();
	}

	private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(LibraryViewModel.IsForYou) or nameof(LibraryViewModel.ForYouState))
		{
			Show();
		}
	}

	private void State_PropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(LoadState.Status))
		{
			Show();
		}
	}

	private void Rows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		SyncRows();
		Show();
	}

	// what shows: the rows, their placeholders, or the line; nothing at all under the grid, or over a library that failed
	private void Show()
	{
		var vm = _watched;
		var shown = vm is { IsForYou: true } && vm.State.Status is not (LoadStatus.Failed or LoadStatus.Empty);
		Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
		if (vm is null || !shown)
		{
			return;
		}

		var hasRows = vm.ForYouRows.Count > 0;
		Placeholders.Visibility = !hasRows && vm.ForYouState is ForYouState.Making or ForYouState.Idle ? Visibility.Visible : Visibility.Collapsed;
		Scroller.Visibility = hasRows ? Visibility.Visible : Visibility.Collapsed;
		Message.Visibility = !hasRows && vm.HasForYouText ? Visibility.Visible : Visibility.Collapsed;
		TryAgainButton.Visibility = vm.CanRetryForYou ? Visibility.Visible : Visibility.Collapsed; // 1.14 (the review's Minor 5)
		if (MessageText.Text != vm.ForYouText)
		{
			MessageText.Text = vm.ForYouText;
		}

		if (hasRows && _arrivalOwed)
		{
			_arrivalOwed = false;
			_ = UiDispatch.Enqueue(DispatcherQueue, "For you's keyboard on arrival", Arrive, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
		}

		UpdateCurrent(null);
	}

	// the shared rows, one per row of the view model, in its order (a row kept keeps its cards and the keyboard)
	private void SyncRows()
	{
		var rows = _watched?.ForYouRows ?? [];
		foreach (var gone in _rows.Keys.Where(x => !rows.Contains(x)).ToList())
		{
			gone.PropertyChanged -= Row_PropertyChanged;
			RowStack.Children.Remove(_rows[gone]);
			_rows.Remove(gone);
		}

		for (var i = 0; i < rows.Count; i++)
		{
			var row = rows[i];
			if (!_rows.TryGetValue(row, out var shelf))
			{
				shelf = Make(row);
				_rows[row] = shelf;
				row.PropertyChanged += Row_PropertyChanged;
			}

			var at = RowStack.Children.IndexOf(shelf);
			if (at == i)
			{
				continue;
			}

			if (at >= 0)
			{
				RowStack.Children.RemoveAt(at);
			}

			RowStack.Children.Insert(Math.Min(i, RowStack.Children.Count), shelf);
		}
	}

	private ShelfRow Make(ForYouRow row)
	{
		var shelf = new ShelfRow
		{
			Header = row.Title,
			ItemsSource = row.IsTiles ? row.Tiles : row.Items,
			ItemTemplate = row.IsTiles ? (DataTemplate)Resources["TileTemplate"] : CardTemplate,
			HasSeeAll = row.HasSeeAll,
			Tag = row,
		};
		AutomationProperties.SetAutomationId(shelf, $"ForYouRow-{row.Kind}");
		AutomationProperties.SetName(shelf, row.Title);
		shelf.SeeAll += (_, _) => _watched?.SeeAll(row);
		return shelf;
	}

	private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (sender is not ForYouRow row || !_rows.TryGetValue(row, out var shelf))
		{
			return;
		}

		shelf.Header = row.Title;
		shelf.HasSeeAll = row.HasSeeAll;
		AutomationProperties.SetName(shelf, row.Title);
	}

	private void Tile_Click(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement { Tag: ForYouTile tile })
		{
			ArrivalFocus.UserActed();
			_watched?.OpenTile(tile);
		}
	}

	private void ShowAllButton_Click(object sender, RoutedEventArgs e) => _watched?.ShowForYou(false);

	// 1.14 (the review's Minor 5): the read of the library for these rows again (the placeholders, then the rows or the reason)
	private void TryAgainButton_Click(object sender, RoutedEventArgs e)
	{
		ArrivalFocus.UserActed();
		_watched?.RetryForYou();
	}

	// ---- the keyboard: on arrival, and back where it was --------------------------------------------------------------------

	private Page? PageOf()
	{
		for (DependencyObject? node = this; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is Page page)
			{
				return page;
			}
		}

		return null;
	}

	// the first row's first tile on arrival (Back: the card left), unless the user has the keyboard elsewhere (ArrivalFocus)
	private void Arrive()
	{
		if (App.IsClosing || !IsLoaded || PageOf() is not { } page || _watched is not { IsForYou: true } vm)
		{
			return;
		}

		if (vm.ForYouLeftAt is { } left)
		{
			vm.ForYouLeftAt = null;
			Scroller.UpdateLayout();
			Scroller.ChangeView(null, Math.Min(left.Offset, Scroller.ScrollableHeight), null, disableAnimation: true);
			if (_rows.FirstOrDefault(x => x.Key.Key == left.Row).Value is { } back)
			{
				ArrivalFocus.TryTake(page, "the For you card Back returns to", () => back.FocusIndex(Math.Max(0, left.Index), FocusState.Programmatic), restore: true);
				return;
			}
		}

		if (RowStack.Children.OfType<ShelfRow>().FirstOrDefault() is { } first)
		{
			ArrivalFocus.TryTake(page, "For you's first tile", () => first.FocusIndex(0, FocusState.Programmatic));
		}
	}

	// leaving: the row and card the keyboard was last on, and how far down, for Back
	private void KeepPlace()
	{
		if (_watched is not { IsForYou: true } vm || ShelfRow.LastUsed is not { Tag: ForYouRow row } shelf || !_rows.ContainsValue(shelf))
		{
			return;
		}

		var index = shelf.ItemsSource switch
		{
			System.Collections.IList list when shelf.LastItem is { } item => list.IndexOf(item),
			_ => 0,
		};
		vm.ForYouLeftAt = (row.Key, index, Scroller.VerticalOffset);
	}

	/// <summary>
	/// Keyboard Down from the library's strip (For you lit on it) goes into For you's rows, to the card nearest below: the strip keeps
	/// the arrows along it to itself, and nothing else took Down. 1.14 (the review): a gamepad's D-pad and left stick Down the same (XY
	/// focus picked whatever was nearest, theme by theme). With no rows yet, to the line's first button (Try again, else Show every
	/// title). Up from the first row comes back (the shared row's way up, to what is above it).
	/// </summary>
	private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Handled || e.Key is not (VirtualKey.Down or VirtualKey.GamepadDPadDown or VirtualKey.GamepadLeftThumbstickDown)
			|| _watched is not { IsForYou: true } || Visibility != Visibility.Visible
			|| e.OriginalSource is not FrameworkElement from || !FromStrip(from) || XamlRoot?.Content is not UIElement root)
		{
			return;
		}

		if (Scroller.Visibility == Visibility.Visible && RowStack.Children.OfType<ShelfRow>().FirstOrDefault() is { } first)
		{
			var centerX = from.TransformToVisual(root).TransformPoint(new Point(from.ActualWidth / 2, 0)).X;
			e.Handled = first.FocusNearest(centerX, root);
		}
		else if (Message.Visibility == Visibility.Visible)
		{
			e.Handled = (TryAgainButton.Visibility == Visibility.Visible ? TryAgainButton : ShowAllButton).Focus(FocusState.Keyboard);
		}
	}

	/// <summary>Whether <paramref name="node"/> is in a library's strip: the presets strip, or Cinematic's sections.</summary>
	internal static bool FromStrip(DependencyObject? node)
	{
		for (; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is LibraryPresetStrip or Themes.Cinematic.Controls.CinematicTabStrip)
			{
				return true;
			}
		}

		return false;
	}

	// ---- the title shown (Cinematic's stage) --------------------------------------------------------------------------------

	private void Follow(DependencyObject? from)
	{
		for (var node = from; node is not null && !ReferenceEquals(node, RowStack); node = VisualTreeHelper.GetParent(node))
		{
			if (node is FrameworkElement { DataContext: BaseItemViewModel { Dto: { } dto } })
			{
				UpdateCurrent(dto);
				return;
			}
		}
	}

	private void UpdateCurrent(BaseItemDto? on)
	{
		on ??= Current is { } kept && _watched?.ForYouRows.Any(r => r.Items.Any(x => x.Dto?.Id == kept.Id)) == true ? kept
			: _watched?.ForYouRows.FirstOrDefault(r => !r.IsTiles && r.Items.Count > 0)?.Items[0].Dto;
		if (ReferenceEquals(on, Current))
		{
			return;
		}

		Current = on;
		CurrentChanged?.Invoke(this, EventArgs.Empty);
	}
}
