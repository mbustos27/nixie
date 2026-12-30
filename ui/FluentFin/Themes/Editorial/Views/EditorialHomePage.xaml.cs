using FluentFin.Controls;
using FluentFin.Converters;
using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.Themes.Editorial.Controls;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Themes.Editorial.Views;

/// <summary>The Editorial theme's Home (see EditorialHomePage.xaml), over the shared <see cref="HomeViewModel"/>.</summary>
public sealed partial class EditorialHomePage : Page
{
	public HomeViewModel ViewModel { get; } = App.GetService<HomeViewModel>();

	public static readonly DependencyProperty IsNarrowProperty =
		DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(EditorialHomePage), new PropertyMetadata(false));

	/// <summary>Under 1400 px: the narrow layout (the concept's 1100 px Home).</summary>
	public bool IsNarrow
	{
		get => (bool)GetValue(IsNarrowProperty);
		set => SetValue(IsNarrowProperty, value);
	}

	private BaseItemViewModel? _hero;
	private bool _heroIsResume;
	private bool _heroInContinue; // 1.12.3: the hero is Continue watching's first card (under way, or a next episode in Silo's row)
	private IReadOnlyList<EditorialUpNextEntry> _upNext = [];
	private bool _genresAsked;

	private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _noticeTimer;
	private bool _noticePointer;
	private bool _noticeFocus;
	private long _noticeShownAt;

	// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): the notice in the window's one stack (keys, the gamepad's way in, its place)
	private readonly HomeNoticeSlot _noticeSlot;

	public EditorialHomePage()
	{
		InitializeComponent();
		WordsScrimFollow.Follow(HeroSideScrim, HeroWords, HeroTile, FluentFin.Core.WordsScrim.EditorialHeroReach); // Nixie 1.23.6 (the overlap hunt's ED-1)
		FluentFin.Themes.Editorial.Controls.EditorialHeroFade.Follow(HeroSideScrim, HeroSideFade, HeroWords, HeroTile); // 1.23.7: past the words the picture is not shaded
		PlayAhead.SetPlays(HeroPlayButton, true); PlayAhead.Watch(this); // play start (124): the backend starts ahead when the pointer or the keyboard comes to a Play control
		_noticeSlot = new HomeNoticeSlot(NoticePanel, UndoButton, NoticeCloseButton, Undo, HideNoticesButton, () => ViewModel.HideRemovedNotices()); // 1.13 (clear): its kind off
		// Nixie 1.7.5: kept whole by the frame for Back (its rows, its scroll, the card left from, at once); a new visit makes it anew
		// (NavigationService.KeptWhole)
		NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
		// Nixie 1.7.4 (the rows stream): the genre tabs are fitted to the strip's width whenever it changes (a window made
		// narrower, or genres that came before the strip had a width, left every tab there, the last ones cut off at the
		// strip's edge where the keyboard still went)
		GenreTabs.SizeChanged += (_, e) =>
		{
			if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) >= 1)
			{
				FitGenres();
			}
		};
		ShowNotice(ViewModel.Notice);
		_noticeTimer = DispatcherQueue.CreateTimer();
		_noticeTimer.IsRepeating = false;
		// 1.14.1 (BH-1141-M2): the tick holds the page weakly (UiDispatch.WeakTick): a handler holding it kept every Home page alive
		_noticeTimer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, "Editorial Home's notice timer", static (page, _) => page.OnNoticeTick());

		UpNextRepeater.ElementPrepared += (_, e) =>
		{
			AutomationProperties.SetPositionInSet(e.Element, e.Index + 1);
			AutomationProperties.SetSizeOfSet(e.Element, UpNextRepeater.ItemsSourceView?.Count ?? 0);
		};
		GotFocus += OnPageGotFocus; // 1.23.12
		HeroDetails.CloseRequested += (_, _) => CloseHeroDetails(returnFocus: true);
		HeroDetails.UpRequested += (_, _) => HeroDetailsButton.Focus(FocusState.Keyboard);
		HeroTile.SizeChanged += (_, _) => FitHeroWords(); // (its width wraps the words; a narrow window makes it lower)
		// Nixie 1.12.3 (rows, step 5): the hero tile is Home's hero (HeroKeys): whole when the keyboard reaches it, Down to the genres
		HeroKeys.Attach(HeroTile, HeroDown.Nearest);
		// Nixie 1.14 (integration): Up next beside it too, as Drive-in's sign: whole when the keyboard reaches it (Up from the lead
		// row, 1.13 D1, can land on its lines, which WinUI's animated scroll, cut short by the next key, left off screen), and Down
		// goes line by line, then from the last to the nearest card of the row below
		HeroKeys.Attach(UpNextPanel, HeroDown.WithinFirst);
		SizeChanged += (_, e) => Layout(e.NewSize.Width);
		// Nixie 1.4.0 (bug hunt m6): the view model outlives the page ("Choose a look" hands it to the new theme's Home): listen
		// only while shown. Subscribed in the constructor, the old page kept listening, and its notice timer closed the new
		// page's "Removed from Continue Watching · Undo" under the user's pointer.
		Loaded += (_, _) =>
		{
			Listen(false);
			Listen(true);
			ResumeNotice();
			AmbientBackdrop.Set(null);
			Layout(ActualWidth);
			Refresh();
			if (ViewModel.EditorialGenres.Genres.Count > 0)
			{
				UpdateGenres();
			}

			RestorePlace();
		};
		Unloaded += (_, _) =>
		{
			_noticeTimer.Stop();
			Listen(false);
		};
	}

	private void Listen(bool on)
	{
		if (on)
		{
			ViewModel.PropertyChanged += OnViewModelChanged;
			ViewModel.ContinueItems.CollectionChanged += OnSectionChanged;
			ViewModel.NextUpItems.CollectionChanged += OnSectionChanged;
			ViewModel.EditorialGenres.PropertyChanged += OnGenresChanged;
			ViewModel.CardReturned += OnCardReturned; // 1.12 (m2)
			_noticeSlot.Attach();
		}
		else
		{
			ViewModel.PropertyChanged -= OnViewModelChanged;
			ViewModel.ContinueItems.CollectionChanged -= OnSectionChanged;
			ViewModel.NextUpItems.CollectionChanged -= OnSectionChanged;
			ViewModel.EditorialGenres.PropertyChanged -= OnGenresChanged;
			ViewModel.CardReturned -= OnCardReturned;
			_noticeSlot.Detach();
		}
	}

	private void OnGenresChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(EditorialGenreStrip.Genres) or nameof(EditorialGenreStrip.Selected))
		{
			UpdateGenres();
		}
	}

	/// <summary>
	/// Nixie 1.4.0 (bug hunt m6): shown (again, or first after "Choose a look" handed the view model over): the notice as it is
	/// now, timed by this page, the one the pointer and the keyboard are on.
	/// </summary>
	private void ResumeNotice()
	{
		ShowNotice(ViewModel.Notice);
		if (ViewModel.Notice is not null && !_noticeTimer.IsRunning)
		{
			_noticeShownAt = System.Diagnostics.Stopwatch.GetTimestamp();
			StartNoticeTimer(_noticePointer || _noticeFocus, afterHold: false);
		}
	}

	private TimeSpan NoticeShownFor => System.Diagnostics.Stopwatch.GetElapsedTime(_noticeShownAt);

	// ---- the view model's sections -------------------------------------------------------------------------------------

	// the notice's time is up, unless it's held (the pointer or the keyboard on it)
	private void OnNoticeTick()
	{
		if (ViewModel.Notice is not { } notice)
		{
			return;
		}

		var held = _noticePointer || _noticeFocus;
		if (NoticeTiming.Closes(NoticeShownFor, held))
		{
			ViewModel.DismissNotice(notice);
		}
		else
		{
			StartNoticeTimer(held, afterHold: false);
		}
	}

	private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		switch (e.PropertyName)
		{
			case nameof(HomeViewModel.ContinueItems):
				ViewModel.ContinueItems.CollectionChanged -= OnSectionChanged;
				ViewModel.ContinueItems.CollectionChanged += OnSectionChanged;
				Refresh();
				break;
			case nameof(HomeViewModel.NextUpItems):
				ViewModel.NextUpItems.CollectionChanged -= OnSectionChanged;
				ViewModel.NextUpItems.CollectionChanged += OnSectionChanged;
				Refresh();
				break;
			case nameof(HomeViewModel.Hero):
			case nameof(HomeViewModel.IsContinueLoading):
			case nameof(HomeViewModel.IsNextUpLoading):
				Refresh();
				break;
			case nameof(HomeViewModel.IsLoading) when !ViewModel.IsLoading:
				Refresh();
				LoadGenres();
				break;
			case nameof(HomeViewModel.Notice):
				OnNoticeChanged();
				break;
		}
	}

	private void OnSectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Refresh();

	/// <summary>The hero tile and Up next, from Continue Watching, the shared hero's slides and Next Up.</summary>
	private void Refresh()
	{
		if (!IsLoaded)
		{
			return;
		}

		var hero = EditorialHome.HeroItem([.. ViewModel.ContinueItems], ViewModel.Hero, [.. ViewModel.NextUpItems]);
		// 1.12.3: Silo's Continue Watching row holds next episodes too: the hero resumes only what has a resume point
		_heroInContinue = hero is not null && ViewModel.ContinueItems.Contains(hero);
		_heroIsResume = _heroInContinue && ContinueWatchingRules.IsUnderWay(hero!.Dto);
		if (!ReferenceEquals(hero?.Dto, _hero?.Dto) || hero?.Dto.Id != _hero?.Dto.Id)
		{
			_hero = hero;
			ShowHero();
		}

		_upNext = EditorialHome.UpNext(ViewModel.ContinueItems, ViewModel.NextUpItems, _heroInContinue ? hero : null, IsNarrow ? 3 : EditorialHome.UpNextLines);
		var shown = _upNext.Take(IsNarrow ? 3 : EditorialHome.UpNextLines).ToList();
		HoldUpNextKeyboard(); // 1.23.12
		UpNextRepeater.ItemsSource = shown;
		UpNextCount.Text = $"Continue watching · {_upNext.Count + (_heroInContinue ? 1 : 0)}";
		UpNextPanel.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		UpNextSeeAll.Visibility = _upNext.Count > shown.Count ? Visibility.Visible : Visibility.Collapsed;
		Layout(ActualWidth);
		if (!ViewModel.IsLoading)
		{
			LoadGenres();
		}
	}

	// Nixie 1.23.12: the Up next line the keyboard was on when its lines were made again: its title, its place, how it had the focus
	private (Guid? Id, int Index, FocusState State)? _upNextKeyboard;

	/// <summary>
	/// Nixie 1.23.12: every refresh of Home makes Up next's lines again (several times over one answer: each change of a row), and the
	/// keyboard on one of them was dropped, even when nothing had changed. The line's title is noted before the first of them, and the
	/// keyboard goes back to it once the change is over, wherever its line is then (<see cref="EditorialHome.UpNextKeyboard"/>).
	/// </summary>
	private void HoldUpNextKeyboard()
	{
		if (_upNextKeyboard is not null || XamlRoot is null || UpNextRepeater.ItemsSource is not IReadOnlyList<EditorialUpNextEntry> lines
			|| FocusManager.GetFocusedElement(XamlRoot) is not Control line || UpNextRepeater.GetElementIndex(line) is not (>= 0 and var at) || at >= lines.Count)
		{
			return;
		}

		_upNextKeyboard = (lines[at].Item.Dto.Id, at, line.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic);
		if (!FluentFin.Services.UiDispatch.Enqueue(DispatcherQueue, "Up next's keyboard after its lines changed", PutUpNextKeyboard))
		{
			_upNextKeyboard = null;
		}
	}

	private void PutUpNextKeyboard()
	{
		var held = _upNextKeyboard;
		_upNextKeyboard = null;
		if (held is { } was && IsLoaded && XamlRoot is not null)
		{
			FocusUpNextTitle(was.Id, was.Index, was.State);
		}
	}

	private void FocusUpNextTitle(Guid? id, int index, FocusState state)
	{
		if (UpNextRepeater.ItemsSource is not IReadOnlyList<EditorialUpNextEntry> lines)
		{
			return;
		}

		UpNextRepeater.UpdateLayout();
		if (EditorialHome.UpNextKeyboard(lines, id, index, _hero?.Dto.Id) is not { } to)
		{
			HeroPlayButton.Focus(state);
		}
		else if (UpNextRepeater.GetOrCreateElement(to) is Control line)
		{
			line.Focus(state);
		}
	}

	// Nixie 1.23.12: the title of the Up next line the keyboard was on last, for Back (HomePlace); null once it went to anything else of Home.
	// The lines are no row of cards, so Back put the keyboard on none of them: it went to the top bar, or to a row used earlier.
	private Guid? _upNextUsed;

	private void OnPageGotFocus(object sender, RoutedEventArgs e) =>
		_upNextUsed = e.OriginalSource is UIElement at && UpNextRepeater.GetElementIndex(at) is >= 0 and var i
			&& UpNextRepeater.ItemsSource is IReadOnlyList<EditorialUpNextEntry> lines && i < lines.Count ? lines[i].Item.Dto.Id : null;

	private void ShowHero()
	{
		var dto = _hero?.Dto;
		HeroTile.Visibility = dto is null ? Visibility.Collapsed : Visibility.Visible;
		if (dto is null)
		{
			CloseHeroDetails(returnFocus: false);
			return;
		}

		var nextUp = !_heroIsResume && (_heroInContinue || ViewModel.NextUpItems.Any(x => x.Dto.Id == dto.Id));
		// 1.13 (D1): Home's top pick (the hero tile when nothing is to resume) says why: "FOR YOU", "MADE BY NIXIE · MORE LIKE HEAT"
		var pick = _heroInContinue ? null : ViewModel.Hero.FirstOrDefault(x => x.IsPick && x.Dto.Id == dto.Id);
		TonightText.Text = _heroIsResume ? "TONIGHT" : nextUp ? "UP NEXT" : pick is not null ? "FOR YOU" : "NEW";
		HeroKicker.Text = (pick is not null ? HeroSlides.PickLine(pick.Reason!) : EditorialHome.Kicker(dto, _heroIsResume, nextUp)).ToUpperInvariant();
		Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(HeroKicker, pick is not null ? HeroSlides.PickLine(pick.Reason!) : "");
		HeroTitle.Text = EditorialCards.Title(dto);
		HeroMetaRun.Text = dto.Type == BaseItemDto_Type.Episode
			? string.Join(" · ", new[] { ItemLabels.EpisodeTitle(dto), EditorialHome.HeroMeta(new BaseItemDto { OfficialRating = dto.OfficialRating, RunTimeTicks = dto.RunTimeTicks }) }.Where(x => x.Length > 0))
			: EditorialHome.HeroMeta(dto);
		var left = _heroIsResume ? EditorialHome.TimeLeft(dto) : "";
		HeroLeftDot.Text = left.Length > 0 && HeroMetaRun.Text.Length > 0 ? "·" : "";
		HeroLeftDot.Visibility = HeroLeftDot.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		HeroLeftRun.Text = left;
		HeroOverview.Text = dto.Overview?.Trim() ?? "";
		HeroOverview.Visibility = HeroOverview.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		FitHeroWords();
		HeroImage.Source = ItemArtworkConverters.Backdrop(dto, 1280);
		var resume = ItemLabels.ResumePosition(dto) is not null && dto.Type is not (BaseItemDto_Type.Series or BaseItemDto_Type.Season);
		HeroPlayText.Text = resume ? "Resume" : "Play";
		AutomationProperties.SetName(HeroPlayButton, ItemLabels.PlayAction(dto));
		ToolTipService.SetToolTip(HeroPlayButton, ItemLabels.PlayAction(dto));
		AutomationProperties.SetName(HeroDetailsButton, $"Details of {ItemLabels.ActionTarget(dto)}");
		HeroFavoriteButton.IsChecked = dto.UserData?.IsFavorite == true;
		UpdateHeroFavorite();
		if (HeroDetails.Visibility == Visibility.Visible)
		{
			HeroDetails.Item = _hero;
		}
	}

	/// <summary>
	/// Nixie 1.12.3 (rows, step 5): the hero's words in as few lines as its tile needs (<see cref="EditorialHome.HeroFit"/>), so
	/// its buttons always show: a long title on two lines over a two-line overview left them below the tile's edge.
	/// </summary>
	private void FitHeroWords()
	{
		if (HeroTile.Visibility != Visibility.Visible || HeroTile.ActualWidth <= 0)
		{
			return; // (fitted when the tile gets its size)
		}

		var overview = HeroOverview.Text.Length > 0;
		var width = HeroTile.ActualWidth;
		var step = EditorialHome.HeroFit(
			at =>
			{
				FitHeroLines(at, overview);
				HeroWords.Measure(new Windows.Foundation.Size(width, double.PositiveInfinity));
				return HeroWords.DesiredSize.Height; // (its margins included)
			},
			HeroTile.Height);
		FitHeroLines(step, overview);
	}

	private void FitHeroLines(int step, bool overview)
	{
		var (title, lines) = EditorialHome.HeroFitLines(step);
		HeroTitle.MaxLines = title;
		HeroOverview.MaxLines = Math.Max(1, lines);
		HeroOverview.Visibility = overview && lines > 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	private void UpdateHeroFavorite()
	{
		var name = ItemLabels.FavoriteAction(_hero?.Dto, HeroFavoriteButton.IsChecked);
		AutomationProperties.SetName(HeroFavoriteButton, name);
		ToolTipService.SetToolTip(HeroFavoriteButton, name);
		HeroFavoriteGlyph.Glyph = ItemRowConverters.FavoriteGlyph(HeroFavoriteButton.IsChecked);
	}

	private void HeroPlayButton_Click(object sender, RoutedEventArgs e)
	{
		if (_hero?.Dto is { } dto)
		{
			App.Commands.PlayDtoCommand.Execute(dto);
		}
	}

	private async void HeroFavoriteButton_Click(object sender, RoutedEventArgs e)
	{
		UpdateHeroFavorite();
		if (_hero?.Dto is { } dto)
		{
			await App.Commands.SetFavorite(dto, HeroFavoriteButton.IsChecked == true);
		}
	}

	private void HeroDetailsButton_Click(object sender, RoutedEventArgs e)
	{
		if (HeroDetails.Visibility == Visibility.Visible)
		{
			CloseHeroDetails(returnFocus: false);
			return;
		}

		HeroDetails.Item = _hero;
		HeroDetails.Visibility = Visibility.Visible;
		HeroDetailsChevron.Glyph = "";
		AutomationProperties.SetName(HeroDetailsButton, $"Hide the details of {ItemLabels.ActionTarget(_hero?.Dto)}");
		HeroDetails.UpdateLayout();
		HeroDetails.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = SafeMotion.Allowed, VerticalAlignmentRatio = 0.85 });
	}

	private void CloseHeroDetails(bool returnFocus)
	{
		HeroDetails.Visibility = Visibility.Collapsed;
		HeroDetails.Item = null;
		HeroDetailsChevron.Glyph = "";
		AutomationProperties.SetName(HeroDetailsButton, $"Details of {ItemLabels.ActionTarget(_hero?.Dto)}");
		if (returnFocus)
		{
			HeroDetailsButton.Focus(FocusState.Keyboard);
		}
	}

	// ---- the genre strip -----------------------------------------------------------------------------------------------

	private async void LoadGenres()
	{
		if (_genresAsked || ViewModel.RecentItems.Count == 0)
		{
			return;
		}

		_genresAsked = true;
		try
		{
			await ViewModel.EditorialLoadGenres();
		}
		catch (Exception)
		{
			// no strip: the shelves below are still there
		}
	}

	private readonly List<EditorialTabButton> _genreButtons = [];

	/// <summary>The strip's tabs: as many genres as fit, most titles first, the picked one always among them; every genre in "All genres".</summary>
	private void UpdateGenres()
	{
		var genres = ViewModel.EditorialGenres.Genres;
		GenreBar.Visibility = genres.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		if (_genreButtons.Count != genres.Count || _genreButtons.Zip(genres).Any(x => (string)x.First.Tag != x.Second.Name))
		{
			GenreStack.Children.Clear();
			_genreButtons.Clear();
			AllGenresMenu.Items.Clear();
			foreach (var genre in genres)
			{
				var button = new EditorialTabButton
				{
					Content = genre.Name,
					Tag = genre.Name,
					Style = (Style)Application.Current.Resources["EditorialGenreTabStyle"],
				};
				AutomationProperties.SetName(button, genre.AutomationName);
				button.Click += (_, _) => PickGenre(genre.Name);
				_genreButtons.Add(button);
				GenreStack.Children.Add(button);

				var item = new RadioMenuFlyoutItem { Text = $"{genre.Name}  ({genre.Count})", GroupName = "EditorialGenres", Tag = genre.Name };
				AutomationProperties.SetName(item, genre.AutomationName);
				item.Click += (_, _) => PickGenre(genre.Name);
				AllGenresMenu.Items.Add(item);
			}
		}

		foreach (var button in _genreButtons)
		{
			button.IsSelected = (string)button.Tag == ViewModel.EditorialGenres.Selected;
		}

		foreach (var item in AllGenresMenu.Items.OfType<RadioMenuFlyoutItem>())
		{
			item.IsChecked = (string)item.Tag == ViewModel.EditorialGenres.Selected;
		}

		FitGenres();
	}

	private void AllGenresButton_Click(object sender, RoutedEventArgs e) => FlyoutBase.ShowAttachedFlyout(AllGenresButton);

	private void PickGenre(string genre)
	{
		ViewModel.EditorialPickGenre(genre);
		FitGenres();
	}

	/// <summary>Shows the tabs that fit the strip's width (the picked one replaces the last that fits when it would not).</summary>
	private void FitGenres()
	{
		var width = GenreTabs.ActualWidth;
		if (width <= 0 || _genreButtons.Count == 0)
		{
			return;
		}

		var spacing = GenreStack.Spacing;
		var widths = _genreButtons.Select(b =>
		{
			b.Visibility = Visibility.Visible;
			b.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
			return b.DesiredSize.Width;
		}).ToList();
		var selected = _genreButtons.FindIndex(b => b.IsSelected);
		var shown = EditorialGenreFit.Fit(widths, spacing, width, selected);
		for (var i = 0; i < _genreButtons.Count; i++)
		{
			_genreButtons[i].Visibility = shown.Contains(i) ? Visibility.Visible : Visibility.Collapsed;
		}

		var count = shown.Count;
		var at = 0;
		foreach (var i in shown)
		{
			AutomationProperties.SetPositionInSet(_genreButtons[i], ++at);
			AutomationProperties.SetSizeOfSet(_genreButtons[i], count);
		}
	}

	// ---- layout: 1920 and 1100 -----------------------------------------------------------------------------------------

	private void Layout(double width)
	{
		if (width <= 0)
		{
			return;
		}

		var narrow = width < 1400;
		var margin = narrow ? 40 : 56;
		Body.Padding = new Thickness(margin, narrow ? 20 : 24, margin, 56);
		if (narrow != IsNarrow || UpNextRepeater.ItemTemplate is null)
		{
			IsNarrow = narrow;
			UpNextRepeater.ItemTemplate = (DataTemplate)Resources[narrow ? "NarrowUpNextTemplate" : "WideUpNextTemplate"];
			UpNextRepeater.Layout = narrow
				? new UniformGridLayout { MaximumRowsOrColumns = 3, ItemsStretch = UniformGridLayoutItemsStretch.Fill, MinColumnSpacing = 8, MinItemWidth = 200, MinItemHeight = 62 }
				: new StackLayout();
			Grid.SetColumn(UpNextPanel, narrow ? 0 : 1);
			Grid.SetRow(UpNextPanel, narrow ? 1 : 0);
			UpNextHeader.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
			HeroTile.Height = narrow ? 300 : 330;
			HeroTitle.FontSize = narrow ? 44 : 58;
			HeroTitle.LineHeight = narrow ? 48 : 60;
			TonightText.FontSize = narrow ? 26 : 30;
			HeroWords.Margin = narrow ? new Thickness(28, 24, 28, 24) : new Thickness(40, 30, 40, 28);
			HeroButtons.Margin = new Thickness(0, narrow ? 14 : 20, 0, 0);
			GenreStack.Spacing = narrow ? 22 : 30;
			foreach (var button in _genreButtons)
			{
				button.FontSize = narrow ? 21 : 25;
			}

			if (UpNextRepeater.ItemsSource is not null)
			{
				Refresh();
				return;
			}
		}

		// Up next beside the tile: about a third of the width (670 at 1920)
		UpNextColumn.Width = narrow ? new GridLength(0) : new GridLength(Math.Clamp((width - 2 * margin) * 0.37, 520, 700));
		TopGrid.ColumnSpacing = narrow || UpNextPanel.Visibility != Visibility.Visible ? 0 : 28;
		if (!narrow && UpNextPanel.Visibility != Visibility.Visible)
		{
			UpNextColumn.Width = new GridLength(0);
		}

		DispatcherQueue.TryEnqueue(FitGenres);
	}

	// ---- keys ----------------------------------------------------------------------------------------------------------

	/// <summary>N: the keyboard to Up next's first next episode (never playing: a single letter must not start a video).</summary>
	private void NextUpInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		if (FluentFin.Services.HomeLetterKeys.Ignore(XamlRoot)) // 1.5 (L1, L2): the switch, then typing
		{
			return;
		}

		args.Handled = FocusUpNext(e => !e.IsResume);
	}

	/// <summary>C: the keyboard to what is in progress: the hero's Resume, else Up next's first.</summary>
	private void ContinueInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		if (FluentFin.Services.HomeLetterKeys.Ignore(XamlRoot)) // 1.5 (L1, L2): the switch, then typing
		{
			return;
		}

		args.Handled = _heroIsResume && HeroTile.Visibility == Visibility.Visible
			? HeroPlayButton.Focus(FocusState.Keyboard)
			: FocusUpNext(e => e.IsResume);
	}

	private bool FocusUpNext(Func<EditorialUpNextEntry, bool> which)
	{
		if (UpNextRepeater.ItemsSource is not IReadOnlyList<EditorialUpNextEntry> shown || shown.Select((e, i) => (e, i)).FirstOrDefault(x => which(x.e)) is not { e: not null } found)
		{
			return false;
		}

		_upNextKeyboard = null; // 1.23.12: a key's own place for the keyboard, over the one held for a refresh
		return UpNextRepeater.GetOrCreateElement(found.i) is Control line && line.Focus(FocusState.Keyboard);
	}

	// ---- see all -------------------------------------------------------------------------------------------------------

	private void UpNextSeeAll_Click(object sender, RoutedEventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.UpNextSeeAllRequest()); // Nixie 1.13 (F5): past the rows' 12 and 24 (each title once)

	private void RecentSeeAll(object sender, EventArgs e) => FluentFin.Views.HomePage.OpenRecentSeeAll(ViewModel, sender); // 1.13 (D1): New films and New shows too

	// 1.12 (Silo extras, B6): the watchlist row's See all: every title of it read, as a grid
	// 1.13 (silo2, #2/#7): a Silo row's See all: every card of Silo's list, as a grid
	private void SiloSeeAll(object sender, EventArgs e)
	{
		if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: Core.ViewModels.SiloHomeRowViewModel row })
		{
			App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.SiloRowSeeAllRequest(row));
		}
	}

	// 1.21 (what's new): the shared row under Editorial's own title, as EditorialShelf has it: the row's own header is hidden
	private void OtherDevicesRow_Loaded(object sender, RoutedEventArgs e)
	{
		if (sender is ShelfRow { Content: Grid { Children.Count: > 1 } root })
		{
			root.RowSpacing = 0;
			root.Children[0].Visibility = Visibility.Collapsed;
		}
	}

	// 1.19 (social): the Friends page holds every suggestion, with Dismiss and Undo
	private void SuggestedSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<Core.Social.FriendsViewModel>();

	private void WatchlistSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.WatchlistSeeAllRequest()); // 1.12 review (Minor): the rest read when it opens

	// 1.6 collections: a Made by Nixie row's "See all" opens its collection
	private void NixieSeeAll(object sender, EventArgs e)
	{
		if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: Core.ViewModels.NixieHomeRowViewModel row })
		{
			ViewModel.OpenNixieRow(row);
		}
	}

	// ---- Back to Home: where the user was ------------------------------------------------------------------------------

	private HomePlace? _restore;

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		_restore = e.NavigationMode is NavigationMode.Back or NavigationMode.Forward ? HomePlace.Recall(ViewModel.JellyfinClient.UserId) : null;
		base.OnNavigatedTo(e);
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		var row = ShelfRow.LastUsed is { } used && IsMine(used) ? used : null;
		var item = HomePlace.IdOf(row?.LastItem);
		var place = new HomePlace(PageScroller.VerticalOffset, item is null ? null : row!.Header, item);
		if (_upNextUsed is { } line && !FluentFin.Services.ReturnFocus.LeftByACardPress(ShelfRow.CardPressedAt, FluentFin.Services.ReturnFocus.PressedAt, FluentFin.Services.ReturnFocus.KeyAt))
		{
			place = place with { Row = EditorialHome.UpNextRow, ItemId = line }; // 1.23.12
		}

		HomePlace.Remember(ViewModel.JellyfinClient.UserId, place);
		base.OnNavigatedFrom(e);
	}

	private bool IsMine(DependencyObject element)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, this))
			{
				return true;
			}
		}

		return false;
	}

	// Nixie 1.7.5: Back's restore, held while it waits for the rows
	private Microsoft.UI.Dispatching.DispatcherQueueTimer? _restoreTimer;

	private void RestorePlace()
	{
		if (_restore is not { } place)
		{
			return;
		}

		_restore = null;
		var started = System.Diagnostics.Stopwatch.GetTimestamp();
		// Nixie 1.7.5: held by the page while it waits (a timer only a local holds can be collected before it ticks)
		_restoreTimer?.Stop();
		var timer = _restoreTimer = DispatcherQueue.CreateTimer();
		timer.Interval = TimeSpan.FromMilliseconds(50);
		// 1.14.1 (BH-1141-M2): the tick holds the page weakly (UiDispatch.WeakTick), as the notice timer's
		timer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, (place, started), "Editorial Home's place for Back", static (page, s, t) => page.RestoreTick(t, s.place, s.started));
		timer.Start();
	}

	// Back's place: put back once the rows are there (RestorePlace)
	private void RestoreTick(Microsoft.UI.Dispatching.DispatcherQueueTimer t, HomePlace place, long started)
	{
		if (XamlRoot is null)
		{
			t.Stop();
			return;
		}

		if (HomePlace.Waits(PageScroller.ScrollableHeight, place.Offset, ViewModel.IsLoading, System.Diagnostics.Stopwatch.GetElapsedTime(started))) // Nixie 1.7.4: laid out too
		{
			return;
		}

		t.Stop();
		FluentFin.Services.NavigationService.PlaceStep(this, PageScroller.ScrollableHeight >= place.Offset - 1 ? "rows tall enough" : "rows short"); // 1.7.5
		PageScroller.ChangeView(null, Math.Min(place.Offset, PageScroller.ScrollableHeight), null, disableAnimation: true);
		PageScroller.UpdateLayout();
		if (FluentFin.Services.ReturnFocus.Owns(this))
		{
			place = place with { Row = null }; // 1.23.1: Home was left from its Play, not from the row used last: no card takes the keyboard
		}

		// Nixie 1.4.0 (review of wip/140-fix2): Back's card takes the keyboard by the app's one arrival rule (not once the user
		// moved while Home came back, nor out of a text box they went to)
		if (place.Row is { } header && place.ItemId is { } id && FluentFin.Services.ArrivalFocus.WhyNot(this) is null)
		{
			if (header == EditorialHome.UpNextRow)
			{
				FocusUpNextTitle(id, 0, FocusState.Programmatic); // 1.23.12
			}
			else
			{
				ShelfRow.Shown.FirstOrDefault(r => r.Header == header && IsMine(r))?
					.FocusItem(x => HomePlace.IdOf(x) == id, FocusState.Programmatic);
			}
		}

		FluentFin.Services.NavigationService.PlacePutBack(this, "place"); // Nixie 1.7.5 (rule 10): Back's place, its time
	}

	// ---- the notice after a removal, with Undo (the shared Home's) ------------------------------------------------------

	private void OnNoticeChanged()
	{
		_noticeTimer.Stop();
		ShowNotice(ViewModel.Notice);
		if (ViewModel.Notice is null)
		{
			return;
		}

		_noticeShownAt = System.Diagnostics.Stopwatch.GetTimestamp();
		StartNoticeTimer(_noticePointer || _noticeFocus, afterHold: false);
		DispatcherQueue.TryEnqueue(() =>
		{
			if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is null && ViewModel.Notice?.CanUndo == true)
			{
				_ = FocusUpNext(_ => true) || HeroPlayButton.Focus(FocusState.Keyboard);
			}
		});
	}

	private void StartNoticeTimer(bool held, bool afterHold)
	{
		_noticeTimer.Stop();
		_noticeTimer.Interval = NoticeTiming.Remaining(NoticeShownFor, held, afterHold);
		_noticeTimer.Start();
	}

	private void ShowNotice(HomeNotice? notice)
	{
		NoticeText.Text = HomeNoticeSlot.TextOf(notice); // 1.14.1 (BH-1141-m1): a silent one is neither drawn nor said
		UndoButton.Visibility = notice?.CanUndo == true ? Visibility.Visible : Visibility.Collapsed;
		NoticePanel.Visibility = HomeNoticeSlot.VisibilityOf(notice);
		_noticeSlot.Show(notice); // 1.12
	}

	private void HoldNotice(bool pointer, bool focus)
	{
		_noticePointer = pointer;
		_noticeFocus = focus;
		if (ViewModel.Notice is not null)
		{
			StartNoticeTimer(pointer || focus, afterHold: !(pointer || focus));
		}
	}

	private void Notice_PointerEntered(object sender, PointerRoutedEventArgs e) => HoldNotice(true, _noticeFocus);

	private void Notice_PointerExited(object sender, PointerRoutedEventArgs e) => HoldNotice(false, _noticeFocus);

	private void Notice_GotFocus(object sender, RoutedEventArgs e) => HoldNotice(_noticePointer, true);

	private void Notice_LostFocus(object sender, RoutedEventArgs e) => HoldNotice(_noticePointer, false);

	private async void UndoButton_Click(object sender, RoutedEventArgs e) => await Undo();

	/// <summary>
	/// Undo: the item back (at once, before the server answers), and the keyboard with it when it was on the notice, which goes: it would be
	/// left nowhere (Nixie 1.12, silo, B8: the review's Minor 4; it went to the top bar's Home). The item is back on an Up next line, or it is
	/// the hero's again (Resume).
	/// </summary>
	private async Task Undo()
	{
		var item = ViewModel.Notice?.Card;
		var keeps = KeepsKeyboard(); // 1.12 (m2): from the notice, or from Up next and the hero (Ctrl+Z, X)
		var undo = ViewModel.UndoRemoval();
		if (item is not null && keeps)
		{
			FocusCard(item);
		}

		await undo;
	}

	// 1.12 (m2): the keyboard on the notice, nowhere, or where the item comes back (an Up next line, the hero): it goes to it
	private bool KeepsKeyboard()
	{
		var focused = XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
		return focused is null || IsInside(focused, NoticePanel) || IsInside(focused, UpNextRepeater) || IsInside(focused, HeroTile);
	}

	private bool FocusCard(BaseItemViewModel item)
	{
		Refresh();
		_upNextKeyboard = null; // 1.23.12: the keyboard goes to this title, not back to the line it was on
		UpNextRepeater.UpdateLayout();
		return (_hero?.Dto.Id == item.Id && HeroTile.Visibility == Visibility.Visible && HeroPlayButton.Focus(FocusState.Keyboard))
			|| FocusUpNext(e => ReferenceEquals(e.Item, item) || e.Item.Id == item.Id);
	}

	// 1.12 (m2): a hide or removal the server refused put its item back: the keyboard on Up next or the hero goes to it
	private void OnCardReturned(object? sender, BaseItemViewModel card)
	{
		if (KeepsKeyboard())
		{
			FocusCard(card);
		}
	}

	private static bool IsInside(DependencyObject element, DependencyObject ancestor)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, ancestor))
			{
				return true;
			}
		}

		return false;
	}

	private void NoticeCloseButton_Click(object sender, RoutedEventArgs e)
	{
		if (ViewModel.Notice is { } notice)
		{
			ViewModel.DismissNotice(notice);
		}
	}

	// ---- x:Bind helpers ------------------------------------------------------------------------------------------------

	public static string Text(string? value) => value ?? "";

	public static Visibility Shown(int count) => count > 0 ? Visibility.Visible : Visibility.Collapsed;

	public static Visibility Hidden(bool loading) => loading ? Visibility.Collapsed : Visibility.Visible;

	public static double ProgressWidth(double percent, double width) => Math.Max(3, width * Math.Clamp(percent, 0, 100) / 100);

	/// <summary>Nixie 1.4.0: an Up next line's tooltip, what it opens ("Iron Lighthouses S3 E4 The Lamp Room").</summary>
	public static string OpenName(BaseItemViewModel item) => ItemLabels.ActionTarget(item.Dto);

	/// <summary>
	/// Nixie 1.12.2 (F1): what pressing an Up next line does: a Continue watching title's plays from the saved spot, as the item page's Play
	/// (<see cref="CardPresses"/>); a Next up episode's opens its page.
	/// </summary>
	public static System.Windows.Input.ICommand PressCommand(BaseItemViewModel item) =>
		CardPresses.Of(item.Dto) == CardPress.Play ? App.Commands.PlayDtoCommand : App.Commands.DisplayDtoCommand;

	/// <summary>Nixie 1.12.2 (F1): the line's tooltip, what a press does: "Resume Iron Lighthouses S3 E4 The Lamp Room", or what it opens.</summary>
	public static string PressName(BaseItemViewModel item) =>
		CardPresses.Of(item.Dto) == CardPress.Play ? ItemLabels.PlayAction(item.Dto) : OpenName(item);

	/// <summary>Nixie 1.12.2 (F1): what Narrator says a Continue watching line's press does ("Resume Inception"), as a card and a still say
	/// it (their peers' help text); nothing on an Up next line, which opens its page as every line did.</summary>
	public static string PressHelp(BaseItemViewModel item) =>
		CardPresses.Of(item.Dto) == CardPress.Play ? ItemLabels.PlayAction(item.Dto) : "";

	/// <summary>The narrow tiles' one line: what is left, or "Next episode".</summary>
	public static string ShortDetail(BaseItemViewModel item, bool resume) =>
		resume ? EditorialHome.TimeLeft(item.Dto) is { Length: > 0 } left ? left : "In progress" : "Next episode";

	public static string RecentCaption(IReadOnlyList<BaseItemViewModel>? items) =>
		items is { Count: > 0 } ? EditorialGenreStrip.CaptionFor([.. items.Select(i => i.Dto)]) : "";

	/// <summary>An Up next line's picture: an episode's still, a film's backdrop (its poster would be cropped to a sliver).</summary>
	public static BitmapImage? ThumbFor(BaseItemViewModel item, int width) =>
		item.Dto.Type == BaseItemDto_Type.Movie && ItemArtworkConverters.Backdrop(item.Dto, width) is { } backdrop ? backdrop : ItemArtworkConverters.Thumb(item.Dto, width);
}
