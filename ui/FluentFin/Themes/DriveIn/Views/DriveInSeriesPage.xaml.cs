using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.Themes.DriveIn.Controls;
using FluentFin.Views;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Themes.DriveIn.Views;

/// <summary>Drive-in: a series (see DriveInSeriesPage.xaml), over the shared <see cref="SeriesViewModel"/>.</summary>
public sealed partial class DriveInSeriesPage : Page
{
	public SeriesViewModel ViewModel { get; } = App.GetService<SeriesViewModel>();

	private ItemPagePlace? _place;

	public DriveInSeriesPage()
	{
		InitializeComponent();
		// Nixie 1.7.4: the season tubes scroll as a row does (arrows at their ends on hover, the wheel, a drag)
		_ = new FluentFin.Controls.EdgeScroller(SeasonTubesHost, SeasonTubesScroller, SeasonTubes, SeasonTubesBack, SeasonTubesNext, () => 0);
		FluentFin.Controls.EdgeScroller.HomeEndKeys(SeasonTubes);
		SizeChanged += (_, e) => Body.Padding = new Thickness(ItemStage.MarginFor(e.NewSize.Width), 8, ItemStage.MarginFor(e.NewSize.Width), 56);
		// Nixie 1.4.1: the season tubes are made anew for each season shown: the current one gets the keyboard back (it fell
		// to "Season N details")
		FluentFin.Controls.SeasonPillFocus.Keep(this, ViewModel, SeasonTubes);
		// Nixie 1.23.12: Try again goes once the seasons are in: the keyboard on it goes to the first episode (RetryFocus)
		FluentFin.Controls.RetryFocus.Keep(this, ViewModel, EpisodesRetryButton, state => Showtimes.FocusEpisode(null, state), SeasonTubes);
		// Nixie 1.23.6 (the overlap hunt's SEASON-1): the season shown is on screen in the tubes (a long show in a narrow window)
		FluentFin.Controls.CurrentInView.Keep(this, ViewModel, SeasonTubesScroller, SeasonTubes, SeasonTubesHost);
		// Nixie 1.5: the seasons either side get their stills asked ahead, as the showtimes ask them
		FluentFin.Services.StillsAhead.Follow(this, episode => FluentFin.Core.ItemArtwork.ThumbPath(episode, Showtime.ThumbWidth));
	}

	// Nixie 1.23.1: the board's UP NEXT row and the time left beside Play are the episode Play names (ViewModel.PlayTarget.Episode,
	// FluentFin.Core.ItemPlay): they had a rule of their own (NextOf), so Play said "Play S1 E1" beside episode 3's "9 min left"

	protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		_place ??= new ItemPagePlace(this, PageContent, () => ViewModel.State.Status is not (LoadStatus.Idle or LoadStatus.Loading) && !ViewModel.IsLoadingEpisodes, primary: () => PlayButton); // 1.5 huntfix (BH-150-M3): Play takes the keyboard on arrival, as on a film's page
		ViewModel.ReturnTo(_place.Arrived(e)?.SelectedSeasonId);
	}

	protected override void OnNavigatingFrom(Microsoft.UI.Xaml.Navigation.NavigatingCancelEventArgs e)
	{
		_place?.Left(ViewModel.SelectedSeason?.Id);
		base.OnNavigatingFrom(e);
	}

	private void SimilarSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.SimilarSeeAllRequest()); // Nixie 1.13 (F5): past the row's titles, from the library index
}
