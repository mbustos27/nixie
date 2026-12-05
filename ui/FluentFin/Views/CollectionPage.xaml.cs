using System.ComponentModel;
using System.Globalization;
using FluentFin.Converters;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Views;

/// <summary>Nixie 1.4.0: the shared Collection page (CollectionViewModel; the XAML says what is where).</summary>
public sealed partial class CollectionPage : Page
{
	public CollectionViewModel ViewModel { get; } = App.GetService<CollectionViewModel>();

	private bool _focusedOnArrival;

	// the card the user left the page from, per collection: Back (or Forward) puts the keyboard on it again, as the library does.
	// Nixie 1.7.4: keyed by KeyOf, so a Made by Nixie collection (no server id) gets its card back too (it gave Play the keyboard)
	private static readonly Dictionary<string, (Guid Item, double Offset)> LeftFrom = [];
	private double? _returnOffset;

	/// <summary>Nixie 1.7.4: a collection's key for <see cref="LeftFrom"/>: a server's set or playlist by its id, a Nixie collection by its own.</summary>
	internal static string? KeyOf(object? collection) => collection switch
	{
		BaseItemDto { Id: { } id } => id.ToString(),
		Guid id => id.ToString(),
		NixieCollection nixie => "nixie:" + nixie.Collection.Id,
		_ => null,
	};
	private Guid? _returnTo;
	private Guid? _lastEntry;

	public CollectionPage()
	{
		// 1.6 colpage (C5): a theme whose stage runs under the top bar (Cinematic's) says so before the shell reads it
		Controls.TopBar.SetExtendsUnder(this, ThemeResources.Find(StageUnderBarKey) is true);
		InitializeComponent();
		ApplyThemeParts();
		Header.SizeChanged += (_, _) => QueueStage();
		Words.SizeChanged += (_, _) => QueueStage();
		ScrollContent.SizeChanged += (_, _) => QueueStage();
		Loaded += (_, _) =>
		{
			QueueStage();
			ShowAmbient();
		};
		Unloaded += (_, _) =>
		{
			// a page that opens before this one is closed has already set its own; only take down what is ours
			if (_ambient is not null && AmbientBackdrop.Current == _ambient)
			{
				AmbientBackdrop.Set(null);
			}
		};

		// 1.6.1: Save as playlist turns itself off while it saves and once saved; the keyboard left on it would sit on a disabled
		// button, where no key reaches a handler (Back did nothing after a save)
		SaveAsPlaylistButton.IsEnabledChanged += (_, e) => OnSaveEnabledChanged((bool)e.NewValue);

		GridList.GotFocus += (_, e) => Remember(e.OriginalSource as DependencyObject);
		// review Major 2: a card scrolled into view (the keyboard, Back) keeps room above it: the bar's height and 16 where the
		// page runs under the top bar (Cinematic), 16 otherwise, as CardGrid keeps its reveal margin
		GridList.BringIntoViewRequested += (_, args) =>
		{
			var top = RevealTop(Controls.TopBar.GetExtendsUnder(this));
			var rect = args.TargetRect;
			args.TargetRect = new Windows.Foundation.Rect(rect.X, rect.Y - top, rect.Width, rect.Height + top + RevealMargin);
		};
		GridList.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => Remember(e.OriginalSource as DependencyObject)), true);

		// each card's place for Narrator ("3 of 6"): the card (the theme's poster) is the element it reads
		GridRepeater.ElementPrepared += (_, e) =>
		{
			SetPlace(e.Element, e.Index);
			if (_itemWidth <= 0 && !_widthQueued && e.Element is FrameworkElement)
			{
				// Nixie 1.4.0 (bug hunt M3): the poster's width is measured, and the grid's spacing set, after the repeater's
				// layout pass, not inside it (one of the crash's suspects; not its cause, but a layout changed inside its own
				// pass is how layout cycles start)
				_widthQueued = true;
				var card = e.Element;
				UiDispatch.Enqueue(DispatcherQueue, "the Collection grid's spacing", () =>
				{
					_widthQueued = false;
					if (_itemWidth > 0)
					{
						return;
					}

					card.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
					_itemWidth = card.DesiredSize.Width;
					LayoutGrid();
				}, Microsoft.UI.Dispatching.DispatcherQueuePriority.High);
			}
		};
		PageContent.SizeChanged += (_, _) =>
		{
			ArtFrame.Width = ArtWidth(PageContent.ActualWidth);
			ArtFrame.Height = ArtHeight(PageContent.ActualWidth);
			LayoutGrid();
		};
		GridRepeater.ElementIndexChanged += (_, e) => SetPlace(e.Element, e.NewIndex);
		LetterRepeater.ElementPrepared += (_, e) =>
		{
			AutomationProperties.SetPositionInSet(e.Element, e.Index + 1);
			AutomationProperties.SetSizeOfSet(e.Element, ViewModel.Letters.Count);
		};

		// Nixie 1.4.0 (bug hunt M2): Back, Forward and R keep the page's Order and Hide watched (CollectionPlaces)
		ViewModel.KeepsPlace = _keepsPlace = () => ArrivalFocus.KindOf(this) switch
		{
			ArrivalKind.Returned or ArrivalKind.ThemeSwitched => true,
			ArrivalKind.Refreshed => App.GetService<Contracts.Services.INavigationService>() is NavigationService { LastRefreshKeepsPlace: true },
			_ => false,
		};
	}

	// Nixie 1.7.4: the page's own question, let go when the page is left (the view model, kept for Back, would hold the page and its
	// pictures through it); the next page asks its own
	private readonly Func<bool> _keepsPlace;

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		_focusedOnArrival = false;
		var left = e.NavigationMode is NavigationMode.Back or NavigationMode.Forward && KeyOf(e.Parameter) is { } key && LeftFrom.TryGetValue(key, out var place) ? place : ((Guid Item, double Offset)?)null;
		_returnTo = left?.Item;
		_returnOffset = left?.Offset;
		// Nixie 1.4.0 (bug hunt m8): the page follows its view model while it is shown, and lets go when it is left (it was held
		// from the constructor on: a page left behind would still focus cards)
		ViewModel.State.PropertyChanged -= OnStateChanged;
		ViewModel.PropertyChanged -= OnViewModelChanged;
		ViewModel.State.PropertyChanged += OnStateChanged;
		ViewModel.PropertyChanged += OnViewModelChanged;
		base.OnNavigatedTo(e);
		if (ViewModel.State.IsLoaded)
		{
			// a view model handed over already loaded (a theme switch) has no Status change to wait for
			OnStateChanged(ViewModel.State, new PropertyChangedEventArgs(nameof(LoadState.Status)));
		}
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		ViewModel.State.PropertyChanged -= OnStateChanged;
		ViewModel.PropertyChanged -= OnViewModelChanged;
		if (KeyOf((object?)ViewModel.Nixie ?? ViewModel.Collection) is { } set && _lastEntry is { } item)
		{
			LeftFrom[set] = (item, _leftOffset);
		}

		if (ReferenceEquals(ViewModel.KeepsPlace, _keepsPlace))
		{
			ViewModel.KeepsPlace = null;
		}

		base.OnNavigatedFrom(e);
	}

	private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(LoadState.Status) && ViewModel.State.IsLoaded && !_focusedOnArrival)
		{
			// arriving, the focus is in the page (the UX review's item 4), once the page is drawn: back from a film, on its card;
			// else on the one Primary; with nothing to play (an album of songs), on the first card
			_focusedOnArrival = true;
			UiDispatch.Enqueue(DispatcherQueue, "the Collection page's arrival focus", FocusOnArrival, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
		}
	}

	private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(CollectionViewModel.FocusRequest) && ViewModel.FocusRequest >= 0)
		{
			FocusCard(ViewModel.FocusRequest);
		}
		else if (e.PropertyName == nameof(CollectionViewModel.Entries))
		{
			UiDispatch.Enqueue(DispatcherQueue, "the Collection cards' places", UpdatePlaces);
		}
		else if (e.PropertyName == nameof(CollectionViewModel.Header))
		{
			QueueStage();
			ShowAmbient();
		}
		else if (e.PropertyName == nameof(CollectionViewModel.SavedPlaylist) && ViewModel.SavedPlaylist is not null && _saveHadKeyboard is { } how)
		{
			// saved: the keyboard goes on to its Open link, once the link is drawn
			_saveHadKeyboard = null;
			UiDispatch.Enqueue(DispatcherQueue, "the saved playlist's Open link", () =>
			{
				if (KeyboardWaitsOnFavourite)
				{
					OpenPlaylistLink.Focus(how);
				}
			}, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
		}
	}

	/// <summary>1.6.1: the keyboard is still where Save left it while it saved (the user has not gone elsewhere since).</summary>
	private bool KeyboardWaitsOnFavourite => XamlRoot is { } root && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) == FavoriteToggle;

	/// <summary>1.6.1: how the keyboard was on Save as playlist when it turned itself off (null: it wasn't there).</summary>
	private FocusState? _saveHadKeyboard;

	/// <summary>
	/// 1.6.1: Save as playlist turned off with the keyboard on it (it saves, or it saved): the keyboard waits on Favourite beside
	/// it, then goes to the Open link once the playlist is made (<see cref="OnViewModelChanged"/>), or back to Save when the
	/// server said no and Save is on again.
	/// </summary>
	private void OnSaveEnabledChanged(bool enabled)
	{
		if (!enabled && SaveAsPlaylistButton.FocusState != FocusState.Unfocused)
		{
			_saveHadKeyboard = SaveAsPlaylistButton.FocusState;
			FavoriteToggle.Focus(_saveHadKeyboard.Value);
		}
		else if (enabled && _saveHadKeyboard is { } how && KeyboardWaitsOnFavourite)
		{
			_saveHadKeyboard = null;
			SaveAsPlaylistButton.Focus(how);
		}
	}

	// ---- 1.6 colpage (C1, C5): the theme's header stage, title frame and backdrop ----------------------------------------

	/// <summary>The theme keys the page asks for (each optional: without them, today's header).</summary>
	public const string StageTemplateKey = "CollectionStageTemplate", StageHeightKey = "CollectionStageHeight",
		StageUnderBarKey = "CollectionStageUnderBar", TitleFrameKey = "PageTitleFrameStyle", TitleFrameForegroundKey = "PageTitleFrameForeground", AmbientKey = "CollectionAmbientBackdrop",
		StandfirstKey = "CollectionStandfirstStyle";

	private bool _stageQueued;
	private Uri? _ambient;

	private void ApplyThemeParts()
	{
		var template = ThemeResources.Find(StageTemplateKey) as DataTemplate;
		Stage.ContentTemplate = template;
		Stage.Visibility = template is null ? Visibility.Collapsed : Visibility.Visible;
		if (ThemeResources.Find(TitleFrameKey) is Style { TargetType: var type } frame && (type is null || type.IsAssignableFrom(typeof(ContentControl))))
		{
			TitleFrame.Style = frame;
			// the frame's own title colour (Drive-in's lit board is dark in Light too: the theme's page title colour read 1:1
			// on it); high contrast keeps the system's colours
			if (ThemeResources.Find(TitleFrameForegroundKey) is Microsoft.UI.Xaml.Media.Brush ink && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
			{
				TitleText.Foreground = ink;
			}
		}

		// Editorial: the overview as a standfirst
		if (ThemeResources.Find(StandfirstKey) is Style { TargetType: var textType } standfirst && (textType is null || textType.IsAssignableFrom(typeof(TextBlock))))
		{
			OverviewText.Style = standfirst;
			OverviewText.ClearValue(TextBlock.LineHeightProperty); // the standfirst's own leading
		}
	}

	private void QueueStage()
	{
		if (_stageQueued)
		{
			return;
		}

		_stageQueued = true;
		// after the layout pass that moved the words: the stage is sized from them, never inside their own pass
		UiDispatch.Enqueue(DispatcherQueue, "the Collection page's header stage", () =>
		{
			_stageQueued = false;
			UpdateStage();
		}, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
	}

	private void UpdateStage()
	{
		if (!IsLoaded || ScrollContent.ActualWidth <= 0)
		{
			return;
		}

		var facts = ViewModel.Header;
		var wordsRight = 0.0;
		foreach (var element in new FrameworkElement[] { TitleFrame, SummaryBlock, OverviewText, Actions })
		{
			if (element.Visibility == Visibility.Visible && element.ActualWidth > 0 && element.IsLoaded)
			{
				var at = element.TransformToVisual(ScrollContent).TransformPoint(new Windows.Foundation.Point(element.ActualWidth, 0));
				wordsRight = Math.Max(wordsRight, at.X);
			}
		}

		var headerBottom = Header.TransformToVisual(ScrollContent).TransformPoint(new Windows.Foundation.Point(0, Header.ActualHeight)).Y;
		var themeHeight = ThemeResources.Find(StageHeightKey) is double h ? h : 0;
		var (artLeft, height) = CollectionStage.Measure(ScrollContent.ActualWidth, wordsRight, headerBottom, themeHeight);
		var stage = new CollectionStage
		{
			Facts = facts,
			Backdrop = CollectionStage.Picture(facts.BackdropFrom, ImageType.Backdrop, 720),
			Mosaic = [.. facts.Mosaic.Select(x => CollectionStage.Picture(x, ImageType.Primary, 360))],
			ArtLeft = artLeft,
			Height = height,
			Width = ScrollContent.ActualWidth,
			HeaderTop = PageContent.Padding.Top,
			HeaderHeight = Header.ActualHeight,
			Gutter = PageContent.Padding.Right,
		};
		TitleFrame.DataContext = stage;
		if (Stage.Visibility == Visibility.Visible)
		{
			Stage.Height = height;
			Stage.Content = stage;
		}
	}

	/// <summary>Classic: the set's backdrop soft behind the window (as its item pages do), else its first member's.</summary>
	private void ShowAmbient()
	{
		if (ThemeResources.Find(AmbientKey) is not true || !IsLoaded)
		{
			return;
		}

		var from = ViewModel.Header.BackdropFrom;
		_ambient = from is null ? null : ItemArtworkConverters.AmbientBackdrop(from);
		AmbientBackdrop.Set(_ambient, from is null ? null : ItemArtwork.BackdropBlurHash(from));
	}

	/// <summary>
	/// The arrival's focus, by the app's one rule (<see cref="ArrivalFocus"/>): never while the user has moved since the page
	/// came (Ctrl+F and a letter in the search box while a slow collection loaded: bug hunt M1), nor after R (its restore
	/// puts the keyboard back).
	/// </summary>
	private void FocusOnArrival()
	{
		if (!IsLoaded)
		{
			// loaded before it was drawn (a quick server): once it is
			void OnLoaded(object sender, RoutedEventArgs e)
			{
				Loaded -= OnLoaded;
				UiDispatch.Enqueue(DispatcherQueue, "the Collection page's arrival focus", FocusOnArrival, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
			}

			Loaded += OnLoaded;
			return;
		}

		var back = _returnTo is { } id ? IndexOf(id) : -1;
		if (back >= 0)
		{
			ArrivalFocus.TryTake(this, "the card Back returns to", () => FocusReturned(back));
		}
		else if (PlayButton.IsLoaded && PlayButton.IsEnabled)
		{
			ArrivalFocus.TryTake(this, "Play", () => PlayButton.Focus(FocusState.Programmatic));
		}
		else if (ViewModel.Entries.Count > 0)
		{
			ArrivalFocus.TryTake(this, "the first card", () => FocusCard(0));
		}
	}

	private int IndexOf(Guid item)
	{
		for (var i = 0; i < ViewModel.Entries.Count; i++)
		{
			if (ViewModel.Entries[i].Item.Id == item)
			{
				return i;
			}
		}

		return -1;
	}

	/// <summary>The entry a card (or anything in it) belongs to: the last one the keyboard or the pointer was on.</summary>
	private void Remember(DependencyObject? source)
	{
		for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is UIElement element && VisualTreeHelper.GetParent(node) == GridRepeater)
			{
				var index = GridRepeater.GetElementIndex(element);
				if (index >= 0 && index < ViewModel.Entries.Count)
				{
					_lastEntry = ViewModel.Entries[index].Item.Id;
				}

				return;
			}
		}
	}

	private double _itemWidth;
	private bool _widthQueued;

	/// <summary>
	/// The grid's columns fill its row: as many of the theme's posters as fit with at least 16 px between them, the space left
	/// shared between the gaps, so the last column ends at the toolbar's right edge and a short last row stays in its columns
	/// (UniformGridLayout's SpaceBetween spread a short row across the whole width).
	/// </summary>
	private void LayoutGrid()
	{
		var width = GridList.ActualWidth > 0 ? GridList.ActualWidth : PageContent.ActualWidth - PageContent.Padding.Left - PageContent.Padding.Right;
		GridLayout.MinColumnSpacing = Core.Theming.PageGridMetrics.ColumnSpacing(width, _itemWidth);
	}

	// ---- what the XAML shows ------------------------------------------------------------------------------------------

	/// <summary>The poster's width: 200 on a wide page, 152 on a narrow one (both on the 4 epx grid).</summary>
	public static double ArtWidth(double pageWidth) => pageWidth is > 0 and < 1100 ? 152 : 200;

	public static double ArtHeight(double pageWidth) => ArtWidth(pageWidth) * 3 / 2;

	public static ImageSource? Art(BaseItemDto? collection) => BaseItemDtoConverters.GetImage(collection, ImageType.Primary, 450);

	public static Visibility Shown(string? text) => string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;

	// 1.8 review (Minor 5, rule 7): Order and its direction as wide as their widest words in every theme ("Order: Release date",
	// "Newest first", "First to last"), so changing Order moves nothing in the toolbar (the harness measures it in each theme)
	/// <summary>The Order button's width: "Order: Release date" fits in every theme.</summary>
	public static double OrderWidth => 216;

	/// <summary>The direction button's width: the arrow and "Newest first", "First to last" fit in every theme.</summary>
	public static double DirectionWidth => 140;

	/// <summary>"Collection · 6 films · 1979–2016 · 1 of 6 watched".</summary>
	public static string KindAndSummary(string kind, string summary) => string.IsNullOrEmpty(summary) ? kind : $"{kind} · {summary}";

	public static string ProgressName(double percent) => $"{Math.Round(percent).ToString(CultureInfo.CurrentCulture)} percent watched";

	/// <summary>The actions and the toolbar: over a collection that has something to play or sort.</summary>
	public static Visibility ActionsVisibility(LoadStatus status) => status == LoadStatus.Loaded ? Visibility.Visible : Visibility.Collapsed;

	public static Visibility ToolbarVisibility(LoadStatus status) => ActionsVisibility(status);

	public static string ShuffleTip(string kind) => kind == "Collection" ? "Play a film of this collection not watched yet, at random" : $"Play an item of this {kind.ToLowerInvariant()} not watched yet, at random";

	public static string WatchedName(string kind) => kind == "Collection" ? "Watched: every film" : "Watched: every item";

	public static bool Is(CollectionOrder current, CollectionOrder item) => current == item;

	public static Visibility LettersVisibility(IReadOnlyList<LetterJump> letters) => letters.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

	/// <summary>The grid's name for Narrator: "Copper and Glass, collection".</summary>
	public static string ListName(string title, string kind) => string.IsNullOrEmpty(title) ? kind : $"{title}, {kind.ToLowerInvariant()}";

	// ---- the page's own handlers ------------------------------------------------------------------------------------

	private void OverviewText_IsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args)
	{
		if (OverviewText.MaxLines != 0)
		{
			MoreButton.Visibility = OverviewText.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;
		}
	}

	private void MoreButton_Click(object sender, RoutedEventArgs e)
	{
		var expand = OverviewText.MaxLines != 0;
		OverviewText.MaxLines = expand ? 0 : 3;
		MoreButton.Content = expand ? "Less" : "More";
	}

	private async void WatchedToggle_Click(object sender, RoutedEventArgs e) => await ViewModel.SetWatched(WatchedToggle.IsChecked == true);

	private async void FavoriteToggle_Click(object sender, RoutedEventArgs e) => await ViewModel.SetFavorite(FavoriteToggle.IsChecked == true);

	// 1.12 (silo, B4): "My rating" as offered now (a native session begun since the page was shown)
	private void OrderMenu_Opening(object? sender, object e) => ViewModel.OrderMenuOpening();

	private void Order_Click(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<CollectionOrder>(tag, out var order))
		{
			ViewModel.SetOrder(order);
		}
	}

	private void Letter_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Button { Tag: LetterJump jump })
		{
			ViewModel.JumpTo(jump);
		}
	}

	// Nixie 1.7.4: how far down the page was when it was left (OnNavigatingFrom: by OnNavigatedFrom it is unloaded)
	private double _leftOffset;

	protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
	{
		_leftOffset = PageScroller.VerticalOffset;
		base.OnNavigatingFrom(e);
	}

	/// <summary>
	/// Nixie 1.7.4: Back's card: the page as far down as it was left, then the card it was left from takes the keyboard where it is
	/// (Back showed the collection as it was: the card is in view there); one not in view is brought in as before.
	/// </summary>
	private bool FocusReturned(int index)
	{
		if (_returnOffset is { } offset && CanFocusCard(index, ViewModel.Entries.Count, GridRepeater.ItemsSourceView?.Count ?? -1, IsLoaded && GridRepeater.IsLoaded))
		{
			UpdateLayout();
			_placeScroll = PageScroller.ScrollTo(0, offset, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
			HoldPlace();
			UpdateLayout();
			if (GridRepeater.TryGetElement(index) is { } element && CardOf(element) is { } card && card.Focus(FocusState.Keyboard))
			{
				ViewModel.FocusRequest = -1;
				return true;
			}
		}

		return FocusCard(index);
	}

	/// <summary>How long at most Back's place holds back a bring-into-view while its scroll lands (<see cref="HoldPlace"/>).</summary>
	public const long HoldMs = 1500;

	// Nixie 1.7.5: Back's scroll (its correlation id) and until when its place is held
	private int _placeScroll = -1;
	private long _holdUntil;
	private long _holdArrived;

	/// <summary>
	/// Nixie 1.7.5: whether a bring-into-view the page asks for while Back's scroll lands is let go: the card's focus asks for one
	/// from where the page is before the scroll has landed (its top), and it won over the scroll: the card at the view's foot,
	/// 61 px higher than it was left in Classic, 58 in Cinematic (the gate). Back's place shows the card already. Never once the
	/// user has moved (theirs is theirs), the scroll has landed, or <see cref="HoldMs"/> has passed.
	/// </summary>
	public static bool HoldsBringIntoView(bool landed, bool userMoved, long now, long until) => !landed && !userMoved && now <= until;

	private void HoldPlace()
	{
		_holdUntil = Environment.TickCount64 + HoldMs;
		_holdArrived = ArrivalFocus.ArrivedAt;
		PageScroller.BringingIntoView -= OnBringingIntoView;
		PageScroller.BringingIntoView += OnBringingIntoView;
		PageScroller.ScrollCompleted -= OnPlaceLanded;
		PageScroller.ScrollCompleted += OnPlaceLanded;
	}

	private void OnBringingIntoView(ScrollView sender, ScrollingBringingIntoViewEventArgs args)
	{
		if (HoldsBringIntoView(_placeScroll < 0, ArrivalFocus.UserActedAt > _holdArrived + ArrivalFocus.GraceMs, Environment.TickCount64, _holdUntil))
		{
			args.Cancel = true;
			return;
		}

		sender.BringingIntoView -= OnBringingIntoView;
	}

	private void OnPlaceLanded(ScrollView sender, ScrollingScrollCompletedEventArgs args)
	{
		if (args.CorrelationId == _placeScroll)
		{
			_placeScroll = -1;
			sender.ScrollCompleted -= OnPlaceLanded;
		}
	}

	/// <summary>
	/// The card at <paramref name="index"/> gets the keyboard, brought into view; false when it cannot (the page not drawn, the
	/// grid not holding that many cards). Nixie 1.4.0 (bug hunt M3): never asks the repeater for a card it does not have, and a
	/// failure is logged, not thrown (thrown from a queued callback, it ended the app).
	/// </summary>
	private bool FocusCard(int index)
	{
		if (!CanFocusCard(index, ViewModel.Entries.Count, GridRepeater.ItemsSourceView?.Count ?? -1, IsLoaded && GridRepeater.IsLoaded))
		{
			return false;
		}

		ViewModel.FocusRequest = -1;
		try
		{
			// Nixie 1.4.0 (bug hunt M3, reproduced: Back to a collection, its card past the first, the page just loaded): the
			// grid lays its cards out first and the card is taken from those. Asked for before the grid had laid any out
			// (GetOrCreateElement making it an anchor outside what the repeater had realized), the next layout pass never
			// settled ("Layout cycle detected", 150 ms after the card took the keyboard) and the app ended (0xc000027b in
			// CoreMessagingXP). GetOrCreateElement only for a card the grid has not made (far down a long playlist), as CardGrid does.
			UpdateLayout();
			var element = GridRepeater.TryGetElement(index) ?? GridRepeater.GetOrCreateElement(index);
			if (element is not null)
			{
				GridRepeater.UpdateLayout();
				element.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
				return CardOf(element)?.Focus(FocusState.Keyboard) == true;
			}
		}
		catch (Exception ex)
		{
			UiDispatch.Failed($"the Collection page's card {index + 1} of {ViewModel.Entries.Count} taking the keyboard", ex);
		}

		return false;
	}

	/// <summary>Room kept below a card scrolled into view, and above it on a page below the bar.</summary>
	public const double RevealMargin = 16;

	/// <summary>Room kept above a card scrolled into view: the top bar's height and <see cref="RevealMargin"/> when the page runs under the bar.</summary>
	public static double RevealTop(bool underBar) => underBar ? Controls.TopBar.Height + RevealMargin : RevealMargin;

	/// <summary>Whether a card can be asked of the grid: a place among the entries, the grid holding them, both drawn.</summary>
	internal static bool CanFocusCard(int index, int entries, int inGrid, bool drawn) =>
		drawn && index >= 0 && index < entries && index < inGrid;

	/// <summary>
	/// The entry's place, for its card's peer to read (CardPlace). Nixie 1.8.1 (the mem review): set on the card itself it was
	/// lost, as the repeater prepares the entry before the theme's PosterTemplate has made the card in it (cards 2 to 24 said no
	/// place to Narrator).
	/// </summary>
	private void SetPlace(UIElement element, int index) => Controls.CardPlace.Set(element, index, ViewModel.Entries.Count);

	private void UpdatePlaces()
	{
		var n = VisualTreeHelper.GetChildrenCount(GridRepeater);
		for (var i = 0; i < n; i++)
		{
			if (VisualTreeHelper.GetChild(GridRepeater, i) is UIElement element && GridRepeater.GetElementIndex(element) is >= 0 and var index)
			{
				SetPlace(element, index);
			}
		}
	}

	/// <summary>The theme's poster in an entry (the first control under it, which takes the focus and is what Narrator reads).</summary>
	private static Control? CardOf(DependencyObject root)
	{
		var queue = new Queue<DependencyObject>([root]);
		while (queue.Count > 0)
		{
			var node = queue.Dequeue();
			if (node is Control control && !ReferenceEquals(node, root))
			{
				return control;
			}

			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
			{
				queue.Enqueue(VisualTreeHelper.GetChild(node, i));
			}
		}

		return null;
	}
}
