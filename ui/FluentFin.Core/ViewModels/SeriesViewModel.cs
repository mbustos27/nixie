using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Reactive.Concurrency;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <param name="seriesEpisodes">1.2.0: the app's kept episodes for Play's label (SeriesEpisodes); a page of its own when
/// none is given.</param>
public partial class SeriesViewModel(IJellyfinClient jellyfinClient, SeriesEpisodes? seriesEpisodes = null) : PageObject, INavigationAware, IKeptOnBack
{
	private readonly SeriesEpisodes _seriesEpisodes = seriesEpisodes ?? SeriesEpisodes.ForOnePage(jellyfinClient);

	// 1.2.0 (items review, item 3): only the newest of overlapping refreshes applies (Latest)
	private readonly Latest _item = new();
	private readonly Latest _list = new();
	private readonly Latest _play = new();

	// 1.2.0 (items review, item 1): the season the page showed when the user left it, for Back (ReturnTo)
	private Guid? _returnSeasonId;

	// the season of the episode Play starts (ItemPlay), which the list opens on
	private Guid? _startSeasonId;

	// Nixie 1.26: opened by an episode's "Go to series" (ItemTrail): on the first season, whatever Play starts
	private bool _fromItsStart;

	/// <summary>fluentfin-mpv: this series could not be loaded: said on the page, with Retry (docs/research/ux-review.md §3.11).</summary>
	public LoadState State { get; } = new("this series");

	// Nixie 1.5 (season stream, review m3): the page was left: a season answering late asks nothing ahead (it took over the
	// shown page's asking ahead)
	private bool _left;

	// Nixie 1.26: what Play goes on with came after the episodes: they say it now, nothing is asked
	private void OnPlayLate(Guid series) => ReactiveUI.RxSchedulers.MainThreadScheduler.Schedule(() => _ = FollowPlay(series));

	private async Task FollowPlay(Guid series)
	{
		if (!_left && !WindowLife.IsGone && Dto?.Id == series && Dto?.Id is { } id)
		{
			await UpdatePlayTarget(id, reset: false);
		}
	}

	private void ListenToPlayLate()
	{
		HomeReads.PlayLate -= OnPlayLate;
		HomeReads.PlayLate += OnPlayLate;
	}

	public Task OnNavigatedFrom()
	{
		_left = true;
		HomeReads.PlayLate -= OnPlayLate;
		ItemUserData.Changed -= OnUserDataChanged;
		return Task.CompletedTask;
	}

	// ---- Nixie 1.7.4: Back shows the series' page as it was (IKeptOnBack) ----------------------------------------------------

	// Nixie 1.23.12: a watch state told while a refresh behind is on its way (a play's place, a moment after Back) was missed, or shown and
	// then written over by the refresh's older answer: the page listened only once the refresh was done. Now the refresh is asked again
	// (RefreshAgain); the refresh's own words are not a change to answer.
	private int _refreshingBehind;
	private bool _tellingOwn;
	private bool _toldMeanwhile;
	private bool _toldAgain;

	private bool TellOwn(Func<bool> refresh)
	{
		_tellingOwn = true;
		try
		{
			return refresh();
		}
		finally
		{
			_tellingOwn = false;
		}
	}

	/// <summary>Runs <paramref name="refresh"/>, and again (at most twice more) when a watch state was told while it was on its way.</summary>
	private async Task RefreshAgain(Guid id, Func<Task> refresh)
	{
		_refreshingBehind++;
		_toldAgain = false;
		var told = false;
		for (var runs = 1; ; runs++)
		{
			_toldMeanwhile = false;
			await refresh();
			told |= _toldMeanwhile;
			if (!_toldMeanwhile || _left || runs == 3)
			{
				break;
			}
		}

		_refreshingBehind--;
		if ((told || _toldAgain) && !_left)
		{
			await UpdatePlayTarget(id, reset: false); // from the kept episodes, as the words told left them
		}
	}

	public bool CanKeep => State.IsLoaded && Dto is not null;

	/// <summary>
	/// Back or Forward shows the page as it was: the season it showed, its episodes, Play's label. When something may have changed
	/// since (an episode watched or marked, a play), the series, its seasons and the shown season's episodes are asked again
	/// behind it: the same seasons and episodes keep their cards and rows (a watch state shows on its row), Play's label follows.
	/// It listens to watch states from the start (1.23.12), its own refresh's aside.
	/// </summary>
	public async Task Returned(object parameter, bool stale)
	{
		_left = false;
		ItemUserData.Changed -= OnUserDataChanged;
		ItemUserData.Changed += OnUserDataChanged;
		ListenToPlayLate();
		if (!stale && Dto?.Id is { } series && _seriesEpisodes.Kept(series) is { } kept)
		{
			PlayTarget = ItemPlay.For(Dto, kept); // 1.26: they may say another one since (OnPlayLate)
		}

		if (stale && Dto?.Id is { } id)
		{
			var shown = Dto;
			// 1.8.1 (BH-175-q2): the seasons and episodes written only while this refresh is the newest (the series and Play's label
			// have their own tickets): an older one whose answers came last overwrote a newer one's
			await RefreshAgain(id, () => State.RefreshBehindAsync(async newest =>
			{
				var seasons = JellyfinClient.GetItems(shown);
				var episodes = SelectedSeason is { } season ? _seriesEpisodes.GetList(season, fresh: true) : null;
				var play = UpdatePlayTarget(id, reset: false);
				await UpdateSeries(id);
				if (await seasons is { Items: { } list } && newest() && !(Seasons is { } cards && TellOwn(() => KeptCards.Refresh([.. cards], list))))
				{
					await UpdateSeasons(Dto, seasons);
					if (SelectedSeason is null)
					{
						await play;
						await ShowSeason(ReturnSeason() ?? FirstSeason()); // 1.23.12: they couldn't be loaded before
					}
				}

				if (episodes is not null && await episodes is { Items: { } rows } && newest() && !TellOwn(() => KeptCards.RefreshRecords(Episodes, rows)))
				{
					Episodes = [.. rows];
				}

				await play;
				return LoadOutcome.Loaded;
			}));
		}
	}

	/// <summary>
	/// 1.2.0: the series, one of its seasons or one of its episodes was marked watched (or not), here or elsewhere. The page
	/// shows the server's state again: the series itself (its Watched toggle: unmarking one episode unmarks the series; items
	/// review, item 2), the seasons and the shown list when a whole season or the series changed, and Play's label, from the
	/// kept episodes changed in place (no new download; item 6).
	/// </summary>
	internal async void OnUserDataChanged(object? sender, ItemUserDataChangedEventArgs e)
	{
		try
		{
			if (e.Failed || Dto?.Id is not { } id)
			{
				return;
			}

			// one episode of an Undo: the kept episodes follow; the page refreshes once, at the Undo's end (Mixed)
			if (e.Partial)
			{
				_seriesEpisodes.Apply(e);
				return;
			}
			var series = e.ItemId == id;
			var season = Seasons?.Any(x => x.Dto.Id == e.ItemId) == true;
			var episode = Episodes.Any(x => x.Id == e.ItemId) || NextUp?.Dto.Id == e.ItemId || _seriesEpisodes.Contains(id, e.ItemId);
			if (!series && !season && !episode)
			{
				return;
			}

			_seriesEpisodes.Apply(e);
			if (_refreshingBehind > 0)
			{
				// a mark from before Back, told again (NavigationService.Replay), is no reason to ask once more: this refresh began after it
				_toldMeanwhile |= !_tellingOwn && !e.ToldAgain;
				_toldAgain |= e.ToldAgain;
				return;
			}

			if (e.ToldAgain)
			{
				await UpdatePlayTarget(id, reset: false); // the refresh is done already: Play's label from the kept episodes, nothing asked
				return;
			}

			await Task.Yield();
			var play = UpdatePlayTarget(id, reset: false);
			await UpdateSeries(id);
			if (series || season)
			{
				await UpdateSeasons(Dto);
				if (SelectedSeason is null && Seasons is not null)
				{
					await ShowSeason(FirstSeason()); // 1.23.12: they couldn't be loaded before
				}
			}

			// the series or the season shown: all of its episodes changed
			if ((series || e.ItemId == SelectedSeason?.Id) && SelectedSeason is { } shown)
			{
				await ShowSeason(series ? SeasonAfter(e, shown) : shown, fresh: true); // as the server has it now (not the season's kept list)
			}

			await play;
		}
		catch (Exception)
		{
			// a refresh that fails leaves the page as it was
		}
	}

	// Nixie 1.26: the season the whole show was on when it started over, for its Undo
	private Guid? _seasonBefore;

	// the whole show started over: on its first season; put back: on the one it was on, unless another was chosen meanwhile
	private BaseItemDto SeasonAfter(ItemUserDataChangedEventArgs e, BaseItemDto shown)
	{
		var seasons = Seasons?.Select(x => x.Dto).ToList() ?? [];
		if (e is { StartOver: StartOverStep.Done, Mixed: false } && EarliestSeason(seasons) is { } first)
		{
			_seasonBefore = shown.Id;
			return first;
		}

		if (e.StartOver == StartOverStep.Undone && _seasonBefore is { } before)
		{
			_seasonBefore = null;
			return (shown.Id == EarliestSeason(seasons)?.Id ? seasons.FirstOrDefault(x => x.Id == before) : null) ?? shown;
		}

		return shown;
	}

	public async Task OnNavigatedTo(object parameter)
	{
		if (parameter is not BaseItemDto dto)
		{
			return;
		}

		if (dto.Id is not { } id)
		{
			return;
		}

		if (dto.Type is not BaseItemDto_Type.Series)
		{
			return;
		}

		ItemUserData.Changed -= OnUserDataChanged;
		ItemUserData.Changed += OnUserDataChanged;
		ListenToPlayLate();
		_left = false;
		_fromItsStart = ItemTrail.OpensFromItsStart(dto);
		if (Dto?.Id != id)
		{
			_counted = null; // 1.13 (qol #27): another series' episodes count nothing here
		}

		await State.RunAsync(async () =>
		{
			// Nixie 1.4.1: the seasons, the series' episodes (Play's label) and More like this need only the series' id: asked
			// with the series itself (each waited for the one before; More like this, often the slowest, came last of all).
			// Shown in the same order.
			var seasons = JellyfinClient.GetItems(dto);
			var similar = JellyfinClient.GetSimilarItems(dto);
			_ = _seriesEpisodes.Get(id); // shared with UpdatePlayTarget's (SeriesEpisodes keeps one request per series)

			await UpdateSeries(id);
			if (Dto?.Id != id)
			{
				return LoadMessages.CouldNotLoadTitle("this series"); // 1.9: or that the server no longer has it
			}

			// 1.2.0: asked alongside the seasons; the list opens on the season Play starts in, so Play's label and the list agree
			// (the server's Next Up, the episode after the last one watched, only when the episodes cannot be read)
			var play = UpdatePlayTarget(id);
			await UpdateSeasons(dto, seasons);
			await play;
			if (_startSeasonId is null)
			{
				await UpdateNextUp(dto);
			}

			await ShowSeason(ReturnSeason() ?? FirstSeason());
			await UpdateSimilar(dto, similar);
			return LoadOutcome.Loaded;
		});
	}

	/// <summary>
	/// 1.2.0 (items review, item 1): the page is shown again by Back or Forward, and showed this season when the user left it:
	/// the list opens on it again, not on Next Up's season. The page says so as it arrives; when the seasons are in already,
	/// the list switches to it at once.
	/// </summary>
	public void ReturnTo(Guid? seasonId)
	{
		_returnSeasonId = seasonId;
		if (ReturnSeason() is { } season && SelectedSeason?.Id != season.Id)
		{
			_ = ShowSeason(season);
		}
	}

	private BaseItemDto? ReturnSeason() =>
		_returnSeasonId is { } id ? Seasons?.Select(x => x.Dto).FirstOrDefault(s => s.Id == id) : null;

	[ObservableProperty]
	public partial BaseItemDto Dto { get; set; }

	[ObservableProperty]
	public partial List<BaseItemViewModel> Similar { get; set; }

	[ObservableProperty]
	public partial List<BaseItemViewModel> Seasons { get; set; }

	[ObservableProperty]
	public partial BaseItemViewModel NextUp { get; set; }

	/// <summary>1.2.0: what Play starts, on the button ("Resume S1 E4", "Play S2 E1", "Play from the start"; <see cref="ItemPlay"/>).</summary>
	[ObservableProperty]
	public partial PlayTarget PlayTarget { get; set; } = PlayTarget.Plain;

	public IJellyfinClient JellyfinClient { get; } = jellyfinClient;

	private async Task UpdateSeries(Guid id)
	{
		var ticket = _item.Next();
		var series = await AnswerTrace.Own(() => JellyfinClient.GetItem(id)); // 1.23.12: "gone" is judged by this answer alone (the seasons are asked beside it)
		if (series is null || !_item.Is(ticket))
		{
			return;
		}

		Dto = series;
	}

	// the series' episodes as Play reads them (MpvQueue), kept (SeriesEpisodes); "Play" alone when they cannot be loaded
	private async Task UpdatePlayTarget(Guid seriesId, bool reset = true)
	{
		var ticket = _play.Next();
		if (reset)
		{
			PlayTarget = PlayTarget.Plain;
		}

		var episodes = await _seriesEpisodes.Get(seriesId);
		if (_play.Is(ticket) && Dto?.Id == seriesId)
		{
			PlayTarget = ItemPlay.For(Dto, episodes);
			_startSeasonId = episodes is { Count: > 0 } ? episodes[ItemPlay.StartIndex(episodes)].SeasonId : null;
			CountSeasons(episodes);
		}
	}

	// ---- Nixie 1.13 (qol #27): "2 of 8 watched" on each season's pill, from the episodes Play's label reads ----------------------------

	/// <summary>The series' episodes the pills count from (the kept list: a watched change patches it in place); null until in.</summary>
	private IReadOnlyList<BaseItemDto>? _counted;

	/// <summary>The pills of the seasons with the season shown lit, counted from the kept episodes.</summary>
	private List<SeasonPill> PillsFor(Guid shown) => ItemSiblings.SeasonPills(Seasons?.Select(x => x.Dto), shown, _counted);

	/// <summary>The episodes came (or changed): the pills say how much of each season is watched; made again only when that differs.</summary>
	private void CountSeasons(IReadOnlyList<BaseItemDto>? episodes)
	{
		if (episodes is null)
		{
			return;
		}

		_counted = episodes;
		if (SelectedSeason?.Id is { } shown && PillsFor(shown) is { } fresh && !ItemSiblings.SameShown(SeasonPills, fresh))
		{
			SeasonPills = fresh;
		}
	}

	/// <summary>
	/// 1.2.0 (1.1.3 UX audit, layout item 9): the series page lists episodes, as Netflix and Apple TV do: one season's,
	/// with the season picker above them (<see cref="SeasonPills"/>, empty for a series of one season), opened on the season
	/// Play starts in (<see cref="FirstSeason"/>). A pill switches the list in place (no page, no history entry).
	/// </summary>
	[ObservableProperty]
	public partial List<SeasonPill> SeasonPills { get; set; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SeasonDetailsText), nameof(HasEpisodeSection), nameof(HasSelectedSeason))]
	public partial BaseItemDto? SelectedSeason { get; set; }

	/// <summary>Nixie 1.23.12: a season is shown, so the link to its own page is (not while the seasons couldn't be loaded).</summary>
	public bool HasSelectedSeason => SelectedSeason is not null;

	/// <summary>
	/// Nixie 1.23.12: the list of seasons couldn't be loaded (a busy server refused it): the Episodes section says so, with Try again. The page
	/// had no Episodes section and no word of it, as a show with no seasons.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasEpisodeSection))]
	public partial bool SeasonsFailed { get; set; }

	/// <summary>
	/// 1.2.0: the link to the shown season's own page (its overview, marking the whole season watched), next to the picker:
	/// "Season 2 details". The pills switch the list in place, so this is the series page's way to a season page.
	/// </summary>
	public string SeasonDetailsText => SelectedSeason?.Name is { Length: > 0 } name ? $"{name.Trim()} details" : "Season details";

	[ObservableProperty]
	public partial List<BaseItemDto> Episodes { get; set; } = [];

	/// <summary>
	/// 1.2.0 (items review, item 4): the Episodes section shows while there is a season to show, its picker too, even when
	/// that season's episodes could not be loaded or it has none (<see cref="EpisodesMessage"/> says which); 1.23.12: and when the
	/// seasons themselves could not be loaded (<see cref="SeasonsFailed"/>).
	/// </summary>
	public bool HasEpisodeSection => SelectedSeason is not null || SeasonsFailed;

	/// <summary>The list area's words instead of the episodes: the shown season's could not be loaded, or it has none; else "".</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasEpisodesMessage))]
	public partial string EpisodesMessage { get; set; } = "";

	public bool HasEpisodesMessage => EpisodesMessage.Length > 0;

	/// <summary>
	/// 1.6.1 (BH-151-m1): the list's button under a failed season: "Try again", or "Sign in again" once the server no longer
	/// takes this sign-in (Try again could never work then).
	/// </summary>
	[ObservableProperty]
	public partial string EpisodesRetryText { get; set; } = "Try again";

	private bool _episodesSignInNeeded;

	/// <summary>The shown season's episodes could not be loaded: the list area offers Try again.</summary>
	[ObservableProperty]
	public partial bool EpisodesFailed { get; set; }

	/// <summary>A season's episodes are on their way (the page keeps its place until they are in).</summary>
	[ObservableProperty]
	public partial bool IsLoadingEpisodes { get; set; }

	/// <summary>
	/// The season the list opens on: the one Play starts in (the series' first episode not watched, as Play's label says),
	/// else, when the episodes could not be read, the server's Next Up's, else the first. Nixie 1.26: the first at once when an
	/// episode's "Go to series" opened the page (<see cref="ItemTrail.OpensFromItsStart"/>).
	/// </summary>
	internal BaseItemDto? FirstSeason()
	{
		var seasons = Seasons?.Select(x => x.Dto).ToList() ?? [];
		if (_fromItsStart)
		{
			return EarliestSeason(seasons);
		}

		return seasons.FirstOrDefault(s => s.Id is not null && s.Id == _startSeasonId)
			?? seasons.FirstOrDefault(s => s.Id is not null && s.Id == NextUp?.Dto.SeasonId)
			?? seasons.FirstOrDefault(s => s.IndexNumber == NextUp?.Dto.ParentIndexNumber && NextUp?.Dto.ParentIndexNumber is not null)
			?? EarliestSeason(seasons);
	}

	// the lowest season number; Specials (0) and a season without a number come after them
	private static BaseItemDto? EarliestSeason(List<BaseItemDto> seasons) =>
		seasons.OrderBy(s => s.IndexNumber is 0 ? int.MaxValue : s.IndexNumber ?? int.MaxValue).FirstOrDefault();

	// Nixie 1.4.1: concurrent, so the pills stay enabled while a season loads: a quick second click was dropped (the buttons
	// bound to the command were disabled until the first answer came), and the latest click wins (ShowSeason's ticket)
	[RelayCommand(AllowConcurrentExecutions = true)]
	private Task SelectSeason(BaseItemDto? season) => season is null ? Task.CompletedTask : ShowSeason(season);

	private bool _retrying;

	// Nixie 1.23.12: concurrent, so the button isn't disabled while it works (the keyboard on it fell to the top bar's Back); a second press
	// while the first is on its way, or while a season loads, does nothing
	[RelayCommand(AllowConcurrentExecutions = true)]
	private async Task RetrySeason()
	{
		if (_retrying || IsLoadingEpisodes)
		{
			return;
		}

		_retrying = true;
		try
		{
			await RetrySeasonOnce();
		}
		catch
		{
			IsLoadingEpisodes = false; // (it can be pressed again)
			throw;
		}
		finally
		{
			_retrying = false;
		}
	}

	private async Task RetrySeasonOnce()
	{
		// 1.6.1 (BH-151-m1): Sign in again is the app's sign-in, as every page's (LoadState): signed in again in place (a saved
		// sign-in), or by another page meanwhile, the season loads again; on the sign-in page, this page is gone
		if (_episodesSignInNeeded && SignInState.Ended && SignInState.SignInAgain is { } signIn)
		{
			await signIn();
			if (SignInState.Ended)
			{
				return;
			}
		}

		if (SeasonsFailed && Dto is { Id: { } id })
		{
			// Nixie 1.23.12: the seasons themselves, then as the page opens: on the season Play starts in (its episodes asked again too,
			// when they failed with them)
			IsLoadingEpisodes = true;
			var play = UpdatePlayTarget(id, reset: false);
			await UpdateSeasons(Dto);
			await play;
			if (_startSeasonId is null && Seasons is not null)
			{
				await UpdateNextUp(Dto);
			}

			await ShowSeason(ReturnSeason() ?? FirstSeason());
			return;
		}

		await ShowSeason(SelectedSeason);
	}

	private async Task ShowSeason(BaseItemDto? season, bool fresh = false)
	{
		var ticket = _list.Next();
		if (season?.Id is not { } id)
		{
			SeasonsFailed = SeasonsFailed && Seasons is null; // (they came, and there are none)
			SelectedSeason = null;
			SeasonPills = [];
			Episodes = [];
			EpisodesFailed = SeasonsFailed;
			SetEpisodesSignInNeeded(SeasonsFailed && SignInState.Ended);
			EpisodesMessage = _episodesSignInNeeded ? $"{SignInState.Title()}. Select Sign in again." : SeasonsFailed ? "Couldn't load the seasons." : "";
			IsLoadingEpisodes = false;
			return;
		}

		SelectedSeason = season;
		SeasonsFailed = false; // 1.23.12: only now: cleared as the seasons came, the section went away until a season was chosen
		SeasonPills = PillsFor(id); // 1.13 (qol #27): with their counts
		IsLoadingEpisodes = true;
		// Nixie 1.4.1: kept per season (SeriesEpisodes.GetList): a season seen or asked ahead shows at once; a page's refresh
		// after a change asks again (fresh). The seasons either side are asked now, so the next click shows at once too.
		var response = await _seriesEpisodes.GetList(season, fresh);
		if (!_list.Is(ticket))
		{
			return; // a later click: its own neighbours are asked ahead, not these
		}

		var name = season.Name?.Trim() is { Length: > 0 } n ? n : "This season";
		Episodes = response?.Items ?? [];
		EpisodesFailed = response?.Items is null;
		// 1.6.1 (BH-151-m1): the server refused this sign-in (SignInWatch marks it before the list's answer comes back)
		SetEpisodesSignInNeeded(EpisodesFailed && SignInState.Ended);
		EpisodesMessage = _episodesSignInNeeded ? $"{SignInState.Title()}. Select Sign in again."
			: EpisodesFailed ? $"Couldn't load the episodes of {name}." : Episodes.Count == 0 ? $"{name} has no episodes yet." : "";
		IsLoadingEpisodes = false;
		// shown first, then the seasons either side asked ahead (Nixie 1.5: then a small show's others, in turn), unless the page
		// was left meanwhile
		if (!_left)
		{
			_seriesEpisodes.PrefetchSeasons(Seasons?.Select(x => x.Dto), id);
		}
	}

	private void SetEpisodesSignInNeeded(bool needed)
	{
		_episodesSignInNeeded = needed;
		EpisodesRetryText = needed ? SignInState.ButtonText : "Try again";
	}

	private async Task UpdateNextUp(BaseItemDto dto)
	{
		var response = await JellyfinClient.GetNextUp(dto);

		if (response is null or { Items: null } or { Items.Count: 0 })
		{
			return;
		}

		NextUp = BaseItemViewModel.FromDto(response.Items[0]);
	}

	/// <summary>Nixie 1.13 (F5): "More like this"'s See all: the row's titles, then more alike from the library index (<see cref="MoreLikeThis"/>).</summary>
	public ItemGridRequest SimilarSeeAllRequest() => MoreLikeThis.SeeAllRequest(JellyfinClient, Dto, Similar);

	private async Task UpdateSimilar(BaseItemDto dto, Task<BaseItemDtoQueryResult?>? asked = null)
	{
		var response = await (asked ?? JellyfinClient.GetSimilarItems(dto));

		if (response is null or { Items: null })
		{
			return;
		}

		Similar = [.. response.Items.Select(BaseItemViewModel.FromDto)];
	}

	private async Task UpdateSeasons(BaseItemDto dto, Task<BaseItemDtoQueryResult?>? asked = null)
	{
		var response = await (asked ?? JellyfinClient.GetItems(dto));

		if (response is null or { Items: null })
		{
			SeasonsFailed = Seasons is null; // 1.23.12: said in the list's place (ShowSeason); a refresh that fails keeps the seasons shown
			return;
		}

		Seasons = [.. response.Items.Select(BaseItemViewModel.FromDto)];
		if (SelectedSeason?.Id is { } shown)
		{
			SeasonPills = PillsFor(shown); // 1.13 (qol #27): with their counts
		}
	}
}
