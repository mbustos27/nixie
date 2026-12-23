using FluentFin.Controls;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace FluentFin.Themes.Cinematic.Controls;

/// <summary>
/// Cinematic's library preview stage (see CinematicPreviewStage.xaml). <see cref="Show"/> is called as the grid's focus moves.
/// Nixie 1.13 (cine, the Cinematic hunt's Feel #2): the words (the title, its facts, Play and More info) follow the keyboard at
/// once; the picture waits for the focus to rest (<see cref="Settle"/>) and then cross-fades in <see cref="StagePace.ArtFade"/>,
/// so arrowing along a row does not load every backdrop on the way. It waited 200 ms for the words too, then faded both, the
/// backdrop for about a second after its load: every step in a library kept the top of the page moving for a second, and held
/// keys showed nothing of the titles passed.
/// </summary>
public sealed partial class CinematicPreviewStage : UserControl
{
	/// <summary>How long the focus rests on a title before the stage's picture follows it (the concept's 150 to 250 ms).</summary>
	public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(200);

	private const int BackdropWidth = 1920;
	private readonly DispatcherTimer _settle = new() { Interval = Settle };
	private readonly DispatcherTimer _wordsLater = new();
	private BaseItemDto? _pendingArt;
	private BaseItemDto? _pendingWords;
	private BaseItemDto? _shown;
	private BaseItemDto? _artShown;
	private long _lastStep;
	private long _wordsAt;
	private Storyboard? _wordsFade;
	private Storyboard? _artFade;

	public CinematicPreviewStage()
	{
		CinematicResources.Ensure();
		InitializeComponent();
		FluentFin.Controls.PlayAhead.SetPlays(PlayButton, true); // play start (124): the backend starts ahead when the pointer or the keyboard comes here
		_settle.Tick += (_, _) =>
		{
			if (App.IsClosing)
			{
				return; // 1.7.3 fix round (the close crash's class): nothing in the window's teardown
			}

			_settle.Stop();
			if (_artFade is null)
			{
				ApplyArt(_pendingArt, animate: true);
			}
		};
		_wordsLater.Tick += (_, _) =>
		{
			_wordsLater.Stop();
			if (!App.IsClosing && _pendingWords is { } words)
			{
				_pendingWords = null;
				ApplyWords(words, fade: false);
			}
		};
		Loaded += (_, _) =>
		{
			ItemUserData.Changed += OnUserDataChanged;
			if (_pendingArt is not null)
			{
				_settle.Start(); // the title the keyboard rested on as the page was left: its picture now
			}
		};
		Unloaded += (_, _) =>
		{
			_settle.Stop();
			_wordsLater.Stop();
			EndFades();
			ItemUserData.Changed -= OnUserDataChanged;
		};
		StageKeys.Attach(this, down: false); // Nixie 1.13 (cine, the hunt's Feel #1): Left and Right along its buttons, Up within it (Down is the page's)
		FavoriteButton.Checked += (_, _) => UpdateNames();
		FavoriteButton.Unchecked += (_, _) => UpdateNames();
		Visibility = Visibility.Collapsed;
	}

	/// <summary>The words' height (kicker to buttons): the page keeps the grid under them.</summary>
	public double WordsHeight => Words.ActualHeight;

	/// <summary>The words changed height (another title, a narrower window).</summary>
	public event SizeChangedEventHandler? WordsSizeChanged
	{
		add => Words.SizeChanged += value;
		remove => Words.SizeChanged -= value;
	}

	/// <summary>The title shown (null before the library has any).</summary>
	public BaseItemDto? Current => _shown;

	/// <summary>The stage's picture height (the page sets it from the window's height); the words sit at its top.</summary>
	public double ArtHeight
	{
		get => Art.Height;
		set => Art.Height = value;
	}

	/// <summary>
	/// Nixie 1.4.0 (the UX review's C-M1, C-m12, item 12): the words under the library's name, sized for a stage a third of the
	/// window high: no kicker (at 1100 it read as the name's subtitle), the title at 56 (48 narrow), the facts and the buttons
	/// (the overview is More info's).
	/// </summary>
	public void SetLayout(bool narrow, double top)
	{
		_compact = true;
		Words.Margin = new Thickness(narrow ? 48 : 96, top, 48, 0);
		KickerText.Visibility = Visibility.Collapsed;
		TitleArt.Margin = new Thickness(0);
		TitleArt.Size = narrow ? 48 : 56;
		TitleArt.LogoMaxHeight = narrow ? 64 : 76;
		TitleArt.MaxWidth = narrow ? 560 : 900;
		// Nixie 1.13 (cine, the hunt's F7 and Feel #2): the title is held to one line (a long one shrinks, then ends in "...") in a
		// room as tall as the logo's (it stands at the room's foot), so the words are one height in each layout: the grid under them
		// never moves as the title changes. A title on one line or two, a logo, a quality badge or none each gave the words another
		// height, and the grid jumped 11 to 32 px as a library loaded (its placeholders stood at the last library's height) and
		// again with each title the stage showed.
		TitleArt.Lines = 1;
		TitleArt.Height = StagePace.TitleRoom(TitleArt.Size, TitleArt.LogoMaxHeight);
		OverviewText.MaxWidth = narrow ? 520 : 640;
		OverviewText.FontSize = narrow ? 15 : 16;
		OverviewText.LineHeight = narrow ? 22 : 24;
		// the overview is More info's: the stage keeps the room for three rows of stills at 1080
		OverviewText.Visibility = Visibility.Collapsed;
	}

	// Nixie 1.13 (cine): the library's layout (SetLayout) has no kicker and no overview; a title shown no longer brings them back
	// for a moment (the words grew, the page laid out again, and SetLayout took them away: the grid moved twice per title)
	private bool _compact;

	/// <summary>Nixie 1.4.0: the stage folded to a band (the grid scrolled): the art's strip only, its words and Play gone.</summary>
	public void SetBand(bool band) => Words.Visibility = band ? Visibility.Collapsed : Visibility.Visible;

	/// <summary>
	/// Show <paramref name="dto"/>: its words now (at most every <see cref="StagePace.WordsEvery"/> while a key repeats, faded only
	/// when the steps are slow), its picture once the focus has rested on it; the first title is shown whole at once.
	/// </summary>
	public void Show(BaseItemDto? dto)
	{
		if (dto is null)
		{
			_settle.Stop();
			_wordsLater.Stop();
			_pendingArt = _pendingWords = null;
			return;
		}

		if (_shown is null)
		{
			ApplyWords(dto, fade: false);
			ApplyArt(dto, animate: false);
			return;
		}

		var now = Environment.TickCount64;
		var fast = StagePace.Fast(now, _lastStep);
		_lastStep = now;
		if (dto.Id != _shown.Id)
		{
			var wait = StagePace.WordsWait(now, _wordsAt);
			if (wait <= TimeSpan.Zero)
			{
				_wordsLater.Stop();
				_pendingWords = null;
				ApplyWords(dto, fade: !fast);
			}
			else
			{
				_pendingWords = dto;
				_wordsLater.Interval = wait;
				_wordsLater.Start();
			}
		}
		else
		{
			_wordsLater.Stop();
			_pendingWords = null;
		}

		// the picture: once the focus rests (a step back to the title it shows needs none)
		_settle.Stop();
		_pendingArt = dto.Id == _artShown?.Id ? null : dto;
		if (_pendingArt is not null)
		{
			_settle.Start();
		}
	}

	/// <summary>
	/// Nixie 1.3.1 (the UX review's C-B1): nothing to preview (no title matches the filter): the stage goes, with its Play, so it
	/// never offers a title the grid does not show.
	/// </summary>
	public void ShowNothing()
	{
		_settle.Stop();
		_wordsLater.Stop();
		_pendingArt = _pendingWords = null;
		_shown = null;
		_artShown = null;
		Visibility = Visibility.Collapsed;
	}

	/// <summary>The keyboard to the stage's Play.</summary>
	public bool FocusPrimary(FocusState state) => Visibility == Visibility.Visible && PlayButton.Focus(state);

	/// <summary>The picture of <paramref name="dto"/>, cross-faded over the one shown (at once the first time).</summary>
	private void ApplyArt(BaseItemDto? dto, bool animate)
	{
		_pendingArt = null;
		if (dto is null)
		{
			return;
		}

		_artShown = dto;
		var picture = CinematicArt.Backdrop(dto, BackdropWidth) ?? CinematicArt.Still(dto, BackdropWidth);
		var fade = animate ? StagePace.ArtFade(SafeMotion.Allowed) : TimeSpan.Zero;
		BackdropTop.Opacity = 0;
		BackdropTop.Source = picture;
		if (picture is Microsoft.UI.Xaml.Media.Imaging.BitmapImage bitmap)
		{
			// 1.7.5 (fx3): nothing once the app is closing (a picture that arrives in the window's teardown)
			bitmap.ImageOpened += UiDispatch.Routed("Cinematic's preview stage's backdrop", () =>
			{
				if (ReferenceEquals(BackdropTop.Source, bitmap))
				{
					// (a picture that opens after the page was left: in at once, no fade that could never end)
					_artFade = Fade(BackdropTop, IsLoaded ? fade : TimeSpan.Zero, () =>
					{
						_artFade = null;
						BackdropBottom.Source = bitmap;
						BackdropTop.Opacity = 0;
						// a title the keyboard rested on while this one faded in: its turn now (never two fades over each other)
						if (_pendingArt is { } next && !_settle.IsEnabled)
						{
							ApplyArt(next, animate: true);
						}
					});
				}
			});
		}
		else
		{
			BackdropBottom.Source = null;
		}
	}

	/// <summary>
	/// Nixie 1.13 (cine, the review's Minor): the fades end at once, at their end, as the stage leaves the window. The library page is
	/// cached: left mid-fade, its picture's fade never completed, so <see cref="_artFade"/> stayed set and the stage's picture never
	/// changed again (the settle waits for no fade to run).
	/// </summary>
	private void EndFades()
	{
		if (_artFade is { } art)
		{
			_artFade = null;
			art.Stop();
			BackdropBottom.Source = BackdropTop.Source;
			BackdropTop.Opacity = 0;
		}

		if (_wordsFade is { } words)
		{
			_wordsFade = null;
			words.Stop();
			Words.Opacity = 1;
		}
	}

	/// <summary>The words of <paramref name="dto"/>: its title, facts and buttons (Play and More info act on it from now).</summary>
	private void ApplyWords(BaseItemDto dto, bool fade)
	{
		_shown = dto;
		_wordsAt = Environment.TickCount64;
		Visibility = Visibility.Visible;
		KickerText.Text = CinematicLabels.ItemKicker(dto).ToUpper(System.Globalization.CultureInfo.CurrentCulture);
		KickerText.Visibility = !_compact && KickerText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		TitleArt.Title = CinematicLabels.TitleArtText(dto);
		TitleArt.Dto = dto;
		MetaText.Text = CinematicLabels.MetaFacts(dto);
		AutomationProperties.SetName(MetaText, ItemChips.MetaName(dto));
		Badges.Children.Clear();
		foreach (var badge in CinematicLabels.MetaBadges(dto))
		{
			Badges.Children.Add(new Border
			{
				MinHeight = 21, // the review's Minor: at least the line's height, taller with Windows' text size (its text grows)
				Padding = new Thickness(6, 0, 6, 0),
				CornerRadius = new CornerRadius(4),
				BorderThickness = new Thickness(1),
				BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(0x73, 0xFF, 0xFF, 0xFF)),
				Child = new TextBlock { Text = badge.ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 40, VerticalAlignment = VerticalAlignment.Center },
			});
		}

		OverviewText.Text = dto.Overview?.Trim() ?? "";
		OverviewText.Visibility = !_compact && OverviewText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		var resume = ItemLabels.ResumePosition(dto) is not null;
		PlayText.Text = resume ? "Resume" : "Play";
		FavoriteButton.IsChecked = dto.UserData?.IsFavorite;
		UpdateNames();
		_wordsFade?.Stop(); // a fade still running from the step before ends at once, at full
		_wordsFade = null;
		var duration = fade ? StagePace.WordsFade(SafeMotion.Allowed) : TimeSpan.Zero;
		if (duration > TimeSpan.Zero)
		{
			_wordsFade = Fade(Words, duration, () => _wordsFade = null);
		}
		else
		{
			Words.Opacity = 1;
		}
	}

	private void UpdateNames()
	{
		var dto = _shown;
		var title = CinematicLabels.TitleArtText(dto);
		var play = ItemLabels.PlayAction(dto);
		AutomationProperties.SetName(PlayButton, play.Length > 4 ? play : $"Play {title}");
		ToolTipService.SetToolTip(PlayButton, ItemLabels.PlayLabel(dto));
		AutomationProperties.SetName(MoreInfoButton, $"More info about {title}");
		var favorite = ItemLabels.FavoriteAction(dto, FavoriteButton.IsChecked);
		AutomationProperties.SetName(FavoriteButton, favorite);
		ToolTipService.SetToolTip(FavoriteButton, favorite);
		FavoriteGlyph.Glyph = FluentFin.Converters.ItemRowConverters.FavoriteGlyph(FavoriteButton.IsChecked);
	}

	private void OnUserDataChanged(object? sender, ItemUserDataChangedEventArgs e)
	{
		if (_shown is not { Id: { } id } dto || id != e.ItemId)
		{
			return;
		}

		dto.UserData = e.UserData;
		FavoriteButton.IsChecked = e.UserData?.IsFavorite;
		PlayText.Text = ItemLabels.ResumePosition(dto) is not null ? "Resume" : "Play";
		UpdateNames();
	}

	private static Storyboard? Fade(UIElement target, TimeSpan duration, Action? done)
	{
		if (duration == TimeSpan.Zero)
		{
			target.Opacity = 1;
			done?.Invoke();
			return null;
		}

		var animation = new DoubleAnimation { From = 0, To = 1, Duration = duration, EnableDependentAnimation = true };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Opacity");
		var board = new Storyboard();
		board.Children.Add(animation);
		board.Completed += UiDispatch.Frame("Cinematic's preview stage's fade", () => { target.Opacity = 1; done?.Invoke(); }); // 1.7.5 (fx3)
		board.Begin();
		return board;
	}

	private void Play_Click(object sender, RoutedEventArgs e)
	{
		if (_shown is { } dto)
		{
			_ = App.Commands.PlayDto(dto);
		}
	}

	private void MoreInfo_Click(object sender, RoutedEventArgs e)
	{
		if (_shown is { } dto)
		{
			App.Commands.DisplayDto(dto);
		}
	}

	private async void FavoriteButton_Click(object sender, RoutedEventArgs e)
	{
		if (_shown is { } dto)
		{
			await App.Commands.SetFavorite(dto, FavoriteButton.IsChecked == true);
		}
	}
}

/// <summary>
/// Nixie 1.13 (cine, the Cinematic hunt's Feel #2): the library stage's pace. Its words follow the keyboard at once (at most every
/// <see cref="WordsEvery"/> while a key repeats, faded only when the steps are slow); its picture waits for the focus to rest
/// (<see cref="CinematicPreviewStage.Settle"/>) and cross-fades in <see cref="ArtFade"/>.
/// </summary>
internal static class StagePace
{
	/// <summary>Steps closer than this are a held key or a quick walk: the words swap without a fade.</summary>
	public static readonly TimeSpan FastBelow = TimeSpan.FromMilliseconds(250);

	/// <summary>The words swap at most this often (a held key repeats about every 33 ms).</summary>
	public static readonly TimeSpan WordsEvery = TimeSpan.FromMilliseconds(90);

	/// <summary>Whether a step at <paramref name="now"/> comes fast after the one at <paramref name="lastStep"/> (Environment.TickCount64; 0: none).</summary>
	public static bool Fast(long now, long lastStep) => lastStep > 0 && now - lastStep < FastBelow.TotalMilliseconds;

	/// <summary>How long the words wait before they swap: nothing when they last changed <see cref="WordsEvery"/> ago or more.</summary>
	public static TimeSpan WordsWait(long now, long wordsAt) =>
		wordsAt <= 0 || now - wordsAt >= WordsEvery.TotalMilliseconds ? TimeSpan.Zero : WordsEvery - TimeSpan.FromMilliseconds(now - wordsAt);

	/// <summary>The words' fade after a slow step: FocusZoom's 180 ms while motion is allowed, else none.</summary>
	public static TimeSpan WordsFade(bool motion) => motion ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero;

	/// <summary>The picture's cross-fade once the focus rests: 300 ms (120 ms without motion). It was 320 ms after the words' own.</summary>
	public static TimeSpan ArtFade(bool motion) => TimeSpan.FromMilliseconds(motion ? 300 : 120);

	/// <summary>The title's room on the stage: one line of its largest face (CinematicTitleArt's Condensed, 1.04 x the size), or the
	/// logo's height when that is taller (the room the stage's words were designed around).</summary>
	public static double TitleRoom(double size, double logo) => Math.Max(Math.Round(size * 1.04 * 0.98), logo);
}
