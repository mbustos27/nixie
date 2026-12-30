using FluentFin.Controls;
using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.Themes.Cinematic.Controls;
using FluentFin.Views;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Themes.Cinematic.Views;

/// <summary>Cinematic's series page (see CinematicSeriesPage.xaml), over the shared <see cref="SeriesViewModel"/>.</summary>
public sealed partial class CinematicSeriesPage : Page
{
	public SeriesViewModel ViewModel { get; } = App.GetService<SeriesViewModel>();

	private ItemPagePlace? _place;
	private readonly CinematicItemPageLayout _layout;

	// Nixie 1.5: the episode stills' decoded width in the template shown, which the seasons either side are asked ahead at
	private int _stillWidth;

	public CinematicSeriesPage()
	{
		CinematicResources.Ensure();
		InitializeComponent();
		_layout = new CinematicItemPageLayout(this, PageContent, Stage, narrow =>
		{
			var side = narrow ? 48 : 96;
			TabsRow.Margin = new Thickness(side - 8, 0, 48, 6);
			EpisodeShelf.Margin = new Thickness(side - (narrow ? 12 : 16), 0, 0, 0);
			EpisodeShelf.SwapTemplate((DataTemplate)Resources[narrow ? "EpisodeSmall" : "EpisodeLarge"]); // Nixie 1.13 (cine, F1): the keyboard kept on its card
			_stillWidth = narrow ? CinematicSeriesSupport.SmallStillWidth : CinematicSeriesSupport.LargeStillWidth;
			CinematicShelf.HideHeader(EpisodeShelf);
			Body.Margin = new Thickness(side, 24, 48, 56);
		});
		// Nixie 1.7.4: only while the page is in the window (Back hands a kept view model to a new page: WhileLoaded)
		FluentFin.Services.WhileLoaded.Listen(this, ViewModel, (_, e) =>
		{
			if (e.PropertyName is nameof(SeriesViewModel.SeasonPills) or nameof(SeriesViewModel.SelectedSeason))
			{
				ShowTabs();
			}
		}, ShowTabs);
		ShowTabs();
		// Nixie 1.23.12: Try again goes once the seasons are in: the keyboard on it goes to the first episode (RetryFocus)
		RetryFocus.Keep(this, ViewModel, EpisodesRetryButton, state => EpisodeShelf.FocusItem(_ => true, state), SeasonTabs);
		// Nixie 1.5: the seasons either side get their stills asked ahead, as the stills ask them (the template's width)
		FluentFin.Services.StillsAhead.Follow(this, episode => _stillWidth > 0 ? CinematicArtwork.StillPath(episode, _stillWidth, episodeOwnFirst: true) : null);
	}

	public static string KickerFor(BaseItemDto? dto, List<BaseItemViewModel>? seasons) =>
		CinematicLabels.ItemKicker(dto, seasons?.Count(s => s.Dto.IndexNumber is not 0) ?? 0);

	/// <summary>
	/// "44 min left" of the episode Play resumes, else nothing. Nixie 1.23.1: Play's own episode (<see cref="FluentFin.Core.PlayTarget.Episode"/>):
	/// it was the first episode in progress on the season shown, whatever Play said beside it ("Play S1 E1 · 9 min left" with episode 3 half watched).
	/// </summary>
	public static string LeftFor(FluentFin.Core.PlayTarget? play) =>
		play?.Episode is { } episode ? CinematicLabels.TimeLeft(episode) ?? "" : "";

	/// <summary>The seasons as tabs (a show of one season has none: the summary says what there is).</summary>
	private void ShowTabs()
	{
		var pills = ViewModel.SeasonPills ?? [];
		// Nixie 1.13 (qol #8, #27): each season's tab says how much of it is watched, and has its own menu (Mark as watched)
		SeasonTabs.SetTabs([.. pills.Select(p => new CinematicTab(p.Name, p.AutomationName, p.IsCurrent, p.Dto, p.ToolTip, FluentFin.Converters.JellyfinFlyoutConverter.SeasonMenu(p.Dto)))]);
		SeasonTabs.Visibility = pills.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	private void SeasonTabs_TabInvoked(object? sender, CinematicTab tab)
	{
		if (tab.Payload is BaseItemDto season && !tab.IsSelected)
		{
			ViewModel.SelectSeasonCommand.Execute(season);
		}
	}

	private void EpisodeShelf_Loaded(object sender, RoutedEventArgs e) => CinematicShelf.HideHeader(EpisodeShelf);

	private void SimilarShelf_Loaded(object sender, RoutedEventArgs e) => CinematicShelf.Fit(SimilarShelf, 12, null);

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		_place ??= new ItemPagePlace(this, PageContent, () => ViewModel.State.Status is not (LoadStatus.Idle or LoadStatus.Loading) && !ViewModel.IsLoadingEpisodes, primary: () => PlayButton); // 1.5 huntfix (BH-150-M3): Play takes the keyboard on arrival, as on a film's page
		ViewModel.ReturnTo(_place.Arrived(e)?.SelectedSeasonId);
	}

	protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
	{
		_place?.Left(ViewModel.SelectedSeason?.Id);
		base.OnNavigatingFrom(e);
	}

	private void SimilarSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.SimilarSeeAllRequest()); // Nixie 1.13 (F5): past the row's titles, from the library index
}
