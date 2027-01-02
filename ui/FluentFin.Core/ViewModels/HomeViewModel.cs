using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace FluentFin.Core.ViewModels;

/// <param name="localSettings">Seaglass 1.1.4: where Continue Watching's "hide after N days" is kept (none: nothing hidden).</param>
/// <param name="time">Seaglass 1.1.4: the clock that says how long ago an item was played (the system's by default).</param>
/// <param name="recentPlays">sg-cw: the plays the mpv player just ended, shown at once (none: Home shows the server's answers only).</param>
public partial class HomeViewModel(IJellyfinClient jellyfinClient,
								   IObservable<IOutboundWebSocketMessage> webSocketMessages,
								   GlobalCommands commands,
								   HomeCache homeCache,
								   ILocalSettingsService? localSettings = null,
								   TimeProvider? time = null,
								   RecentPlays? recentPlays = null) : ObservableObject, INavigationAware, IContinueWatchingRow, IKeptOnBack
{
	// (Nixie 1.7.4: made again when the page comes back: Back shows a kept view model, OnNavigatedFrom disposed the last one)
	private CompositeDisposable _disposable = [];
	private readonly TimeProvider _time = time ?? TimeProvider.System;

	// Seaglass 1.1.4: the server's last answers for Continue Watching and Next Up, less what was taken out here: the rows
	// show them less what is hidden (Continue Watching: items not played for the chosen number of days; Next Up: what
	// Continue Watching shows), and the saved page keeps them whole, so a change of the setting shows at once
	private IReadOnlyList<BaseItemDto> _continueAnswer = [];
	private IReadOnlyList<BaseItemDto> _nextUpAnswer = [];

	// Seaglass 1.1.4: an item put back by an Undo before the server's message about its removal came: that message (position
	// 0), arriving after the Undo, is the state before and is not applied, so it cannot take the card out again. Only that
	// one message, and only for OwnResumePointFor (a server whose websocket is not connected never sends it); anything else
	// the server says about the item is applied at once, a "played" above all (the review, item 3: a merged "mark as
	// watched" was ignored for 30 s).
	private readonly Dictionary<Guid, (long Ticks, long SetAt, bool Played)> _ownResumePoints = [];
	internal static readonly TimeSpan OwnResumePointFor = TimeSpan.FromSeconds(30);

	private bool _shown;


	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> ContinueItems { get; set; } = [];

	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> NextUpItems { get; set; } = [];

	[ObservableProperty]
	public partial bool HasNextUpItems { get; set; }

	[ObservableProperty]
	public partial bool HasContinueItems { get; set; }

	/// <summary>True until every part of the page has its data.</summary>
	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	// fluentfin-mpv: progressive home. The page no longer waits for everything behind one shimmer: Continue Watching,
	// Next Up and each "Recently added" row (one per view, in the server's order, from the views sign-in already read)
	// show a placeholder until their own request answers, and all those requests go out together.
	[ObservableProperty]
	public partial bool IsContinueLoading { get; set; } = true;

	[ObservableProperty]
	public partial bool IsNextUpLoading { get; set; } = true;

	public ObservableCollection<NamedQueryResult> RecentItems { get; } = [];

	/// <summary>
	/// Seaglass: the hero's slides (<see cref="HeroSlides.Pick"/>): since 1.1.4 the latest items not yet watched, then Next
	/// Up, never what Continue Watching shows. Replaced as a whole, and only when what the hero would show has changed, so a
	/// refresh that changes nothing redraws nothing.
	/// </summary>
	[ObservableProperty]
	public partial IReadOnlyList<HeroSlide> Hero { get; set; } = [];

	/// <summary>
	/// 1.25.1: the hero's Play was pressed for <paramref name="slide"/>: it stays the hero's slide, in its place, while the title is under way. The
	/// hero leaves out what Continue watching holds, so Back from the player showed another title where Play had been. A Retry (R) or a new Home
	/// picks as before, and a title watched to its end goes.
	/// </summary>
	public void PlayedFromHero(HeroSlide slide)
	{
		var at = Hero.ToList().FindIndex(x => x.Key == slide.Key);
		var now = _time.GetUtcNow();
		_heroPlayed = at < 0 ? null : new HeroPlayed(slide, at, now) { Until = now + HeroPlayed.Wait };
	}

	private HeroPlayed? _heroPlayed;

	/// <summary>1.25.1: the slide the hero's Play was pressed on, and what is known of the play it began.</summary>
	private sealed class HeroPlayed(HeroSlide slide, int at, DateTimeOffset pressed)
	{
		/// <summary>How long a play nothing is heard of (it failed to start, or was closed at once) keeps its slide, from the first Back to Home.</summary>
		public static readonly TimeSpan Wait = TimeSpan.FromMinutes(1);

		public HeroSlide Slide => slide;

		public int At => at;

		public DateTimeOffset Pressed => pressed;

		public DateTimeOffset Until { get; set; }

		/// <summary>Home was shown again since.</summary>
		public bool IsBack { get; set; }

		/// <summary>A play that ended since was reported, or Continue watching had the title since: once it has it no more, it is over.</summary>
		public bool IsKnown { get; set; }
	}

	private List<RecentPlay> PlaysKnown() => recentPlays?.Recent(JellyfinClient.BaseUrl, JellyfinClient.UserId).ToList() ?? [];

	/// <summary>
	/// 1.25.1: both rows were read, all of it after the last play was reported (<paramref name="before"/>: the plays as the reads began): a played
	/// title that no row has is over, and its slide goes. Not told sooner: one row can lose the title before the other has it, and Back shows
	/// Home before the player is left, so these reads can answer before anything says that the play ended.
	/// </summary>
	private void LetPlayedSlideGo(List<RecentPlay> before)
	{
		if (_heroPlayed is not { } played || !before.All(x => x.Reported) || !before.SequenceEqual(PlaysKnown())
			|| recentPlays?.IsPlaying(JellyfinClient.BaseUrl, JellyfinClient.UserId) == true)
		{
			return;
		}

		if ((played.IsKnown || before.Any(x => x.At >= played.Pressed)) && RecordOfPlayed(played.Slide) is null)
		{
			_heroPlayed = null;
			RefreshHero();
		}
	}

	// its record in Continue watching (a show: the episode under way there)
	private BaseItemDto? RecordOfPlayed(HeroSlide slide) =>
		ContinueItems.Select(x => x.Dto).FirstOrDefault(x => x.Id == slide.Key || x.SeriesId == slide.Key || x.Id == slide.Dto.Id);

	private void KeepPlayedSlide(List<HeroSlide> slides)
	{
		if (_heroPlayed is not { } played)
		{
			return;
		}

		var record = RecordOfPlayed(played.Slide);
		played.IsKnown |= record is not null;
		if (record is null && _shown && _time.GetUtcNow() >= played.Until)
		{
			_heroPlayed = null; // nothing was heard of its play
			return;
		}

		if (slides.Any(x => x.Key == played.Slide.Key))
		{
			return;
		}

		var now = record is not null ? HeroSlides.Make(record) ?? played.Slide : played.Slide;
		slides.Insert(Math.Min(played.At, slides.Count), now with { Reason = played.Slide.Reason });
		if (slides.Count > HeroSlides.MaxSlides)
		{
			slides.RemoveAt(slides.Count - 1);
		}
	}

	private void RefreshHero()
	{
		var slides = HeroSlides.Pick(ContinueItems.Select(x => x.Dto), RecentItems.Where(r => !r.IsLoading).Select(r => (IReadOnlyList<BaseItemDto>)[.. r.Items.Select(i => i.Dto)]),
			NextUpItems.Select(x => x.Dto), TopPick()); // 1.13 (D1): Home's top pick first, with its reason
		KeepPlayedSlide(slides); // 1.25.1
		// 1.25.1: and where each stopped ("Resume at 12:34"): noted as shown, since a card's record changes in place
		var places = slides.Select(x => x.Dto.UserData?.PlaybackPositionTicks ?? 0).ToList();
		if (!HeroSlides.SameButPlaces(Hero, slides) || !places.SequenceEqual(_heroPlaces))
		{
			_heroPlaces = places;
			Hero = slides;
		}

		PlaceSiloRowsAgain(); // Nixie 1.15.1: Watch tonight leaves the shows the hero, Up next and Continue watching hold
	}

	private List<long> _heroPlaces = [];

	/// <summary>fluentfin-mpv: Home failed, is empty, or only partly loaded: said on the page, with Retry.</summary>
	public LoadState State { get; } = new("Home");

	// fluentfin-mpv: libraries whose last answer was "nothing recent": no placeholder row for them on the next refresh
	private readonly HashSet<Guid> _emptyLibraries = [];

	// fluentfin-mpv: loads run so far; the first may show the cached page and skip a fresh one, a Retry always asks
	private int _loads;

	// fluentfin-mpv: watch-state changes the server reported and this page applied to Continue Watching and Next Up (each
	// "Recently added" row counts its own): an answer asked for before the latest of them is older than what the section
	// shows, and is dropped instead of undoing the change
	private int _continueChanges;
	private int _nextUpChanges;

	// 1.23.11 (the Home rows hunt, M1): the last load left a part of the page unread (Continue watching, Up next or the libraries): kept
	// with the saved page (HomeCache.Save), whoever saves it, in the words that said why (null: all of it was read)
	private string? _unreadWhy;

	// 1.23.12 (the 1.23.11 Home review, H4): which parts those are
	private HomeParts _unreadParts;

	// 1.23.12 (the review's H-3): how the newest read of each of the two rows ended. A load and a stop's reads overlap (a play that ends as
	// Home opens): the load's end said its own older result, a warning over good rows or none over failed ones
	private readonly PartReads _continueReads = new(), _nextUpReads = new();

	/// <summary>A row's reads, on the page's thread: one begun earlier that ends later changes nothing.</summary>
	private sealed class PartReads
	{
		private int _begun, _ended;

		/// <summary>The newest read that has ended got an answer.</summary>
		public bool Read { get; private set; }

		public int Begin() => ++_begun;

		public bool End(int read, bool answered)
		{
			if (read > _ended)
			{
				_ended = read;
				Read = answered;
			}

			return answered;
		}
	}

	public IJellyfinClient JellyfinClient { get; } = jellyfinClient;

	public Task OnNavigatedFrom()
	{
		_shown = false;
		LeavePictures(); // 1.21.1
		_disposable.Dispose();
		return Task.CompletedTask;
	}

	public async Task OnNavigatedTo(object parameter)
	{
		_shown = true;
		// fluentfin-mpv: listen from the start, since rows can be used (mark watched...) while others still load
		ListenToUserDataChanges();
		ListenToPlays();
		ListenToWatchlist(); // 1.12 (B6)
		ListenToNotInterested(); // 1.13 (silo2, #1)
		ListenToSuggestions(); // 1.21 (friend inbox)

		await State.RunAsync(() => LoadSections());
		RefreshSuggestedFromIndex(); // 1.19: a suggestion added on Friends since the last visit
		CatchUpWatchlist(); // 1.12 (B6): a change made while Home wasn't shown, over a fresh saved page
		if (_shown)
		{
			PicturesAgain(); // 1.21.1: a saved page's rows shown as they were: no lineup asked for their posters
		}
	}

	// ---- Nixie 1.7.4: Back shows Home as it was (IKeptOnBack) ----------------------------------------------------------------

	public bool CanKeep => State.Status is LoadStatus.Loaded or LoadStatus.Empty && !IsLoading;

	/// <summary>
	/// Back or Forward shows Home as it was: its rows, its hero (the page puts the scroll and the card back). It listens again to
	/// the server's watch states and to the player's plays (one that ended meanwhile shows at once); when something may have
	/// changed since, its sections are refreshed behind, as the saved page is (the same cards stay where nothing changed).
	/// </summary>
	public async Task Returned(object parameter, bool stale)
	{
		// the last visit's notice ("Removed ... · Undo") was for that visit: it goes (the removal stays), as its time ran out
		if (Notice is { } notice)
		{
			DismissNotice(notice);
		}

		_shown = true;
		if (_heroPlayed is { IsBack: false } played)
		{
			(played.IsBack, played.Until) = (true, _time.GetUtcNow() + HeroPlayed.Wait); // 1.25.1
		}

		_disposable = [];
		ListenToUserDataChanges();
		ListenToPlays();
		ListenToWatchlist(); // 1.12 (B6)
		ListenToNotInterested(); // 1.13 (silo2, #1)
		ListenToSuggestions(); // 1.21 (friend inbox)
		var left = NixiePictures.Left; // (the three are left together)
		// 1.23.12 (the 1.23.11 Home review, H7): or this Home says a part of it couldn't be loaded, and its wait is over: Back asks again, as
		// opening Home does (the warning stayed until something else changed)
		if (stale || UnreadDue())
		{
			await State.RefreshBehindAsync(newest => LoadSections(behind: true, newest)); // 1.8.1 (BH-175-q2): an older refresh writes nothing
		}

		RefreshSuggestedFromIndex(); // 1.19: a suggestion added or dismissed on Friends while this Home was kept
		await RefreshNixieIfNewDay(); // 1.8 (P1-1): kept across a day change: the new day's Made by Nixie rows behind
		CatchUpWatchlist(); // 1.12 (B6): a change made while Home wasn't shown
		if (left == NixiePictures.Left)
		{
			PicturesAgain(); // 1.21.1: the posters still blank, once the refresh has read its own
		}
	}

	// 1.23.12 (H7): what this Home shows has a part unread that may be asked for again now
	private bool UnreadDue() => _unreadWhy is not null && homeCache.MayAskRowAgain(JellyfinClient.BaseUrl ?? "", JellyfinClient.UserId, HomeCache.WholePage);

	/// <summary>
	/// fluentfin-mpv: loads every section and says how it went: nothing could be loaded, the server has nothing to show, or
	/// some sections failed (docs/research/ux-review.md H6). The first load shows the last home page at once (HomeCache)
	/// and then, unless it is still fresh, the server's answers replace whatever changed, section by section. A Retry
	/// always asks the server: what it retries is what the last answers left out, whatever the cache's age. The client
	/// answers a failed request with null; a failed "Recently added" row keeps its cached cards, or (1.12.3) shows its own line
	/// with Try again in place of its placeholder, so the rows count as content, not as the page's failures.
	/// </summary>
	/// <param name="behind">Nixie 1.7.4: behind a kept Home Back showed: what it shows stays (no saved page shown over it, no
	/// placeholders), and the sections are asked again. 1.23.12: also when the saved page is fresh: that page is a later Home's, and this
	/// one's rows are older (Back to it showed them, and asked nothing until the saved page was five minutes old).</param>
	/// <param name="newest">1.8.1 (BH-175-q2, the review): behind Back, whether this refresh is still the newest: its sections and
	/// the saved page are written only while it is (an older refresh answering last overwrote a newer one's).</param>
	private async Task<LoadOutcome> LoadSections(bool behind = false, Func<bool>? newest = null)
	{
		var retry = !behind && _loads++ > 0;
		if (retry)
		{
			_heroPlayed = null; // 1.25.1: asked for afresh
		}

		// fluentfin-mpv: the session this load is for, read once: the page is saved under it, and only if it is still the
		// signed-in one when the answers are in (a load that ends after a sign-out and someone else's sign-in is nobody's)
		var serverUrl = JellyfinClient.BaseUrl;
		var userId = JellyfinClient.UserId;
		IsLoading = true;
		try
		{
			var load = homeCache.LoadBegins(); // 1.23.12 (H6)
			var cached = await homeCache.Get(serverUrl, userId);
			if (!retry && !behind && cached.Snapshot is { } snapshot)
			{
				Show(snapshot);
				_rowsLoad = cached.Load; // 1.25.1: its rows are the saved page's
				SayRowsIn(); // play start (124): the saved rows are Home's first
			}

			var failed = false;
			var unreachable = false; // 1.13 (clear): no answer at all, over the saved page
			// 1.23.11 (the Home rows hunt, M1): a page saved with a part unread is asked again by a visit, once its wait is over
			var unreadDue = cached.Unread && homeCache.MayAskRowAgain(serverUrl ?? "", userId, HomeCache.WholePage);
			if (retry || behind || !cached.IsFresh || unreadDue)
			{
				// a Retry shows an empty section's placeholders again while it asks for it again; a saved page's empty
				// section stays hidden while the page refreshes (placeholders that then go would move every row below)
				if (retry)
				{
					IsContinueLoading |= ContinueItems.Count == 0;
					IsNextUpLoading |= NextUpItems.Count == 0;
				}

				var plays = PlaysKnown(); // 1.25.1
				var continueLoaded = UpdateContinueItems(newest);
				var nextUpLoaded = UpdateNextUpItems(newest);
				var librariesRead = UpdateRecentItems(newest); // 1.23.11 (m4): false when the libraries couldn't be read
				await Task.WhenAll(continueLoaded, nextUpLoaded, librariesRead, UpdateNixieRows(), UpdateWatchlistRow(newest), UpdateSiloRows(newest)); // 1.6 collections: Nixie's rows; 1.12 (B6): the watchlist; 1.13 (silo2): Silo's rows
				await NewInShownAgain(newest); // 1.13 (silo2, #18)
				// 1.23.12 (H-3): by each row's newest read, which a stop reported meanwhile may have made
				var unread = Unread(_continueReads.Read, _nextUpReads.Read, librariesRead.Result);
				var ownFailed = !(continueLoaded.Result && nextUpLoaded.Result && librariesRead.Result);
				failed = unread != HomeParts.None;
				// 1.23.12 (H6): an older refresh behind Back writes nothing of its result (this Home's), nor does a load that ends after one
				// begun later has (the saved page's, whichever Home asked): only the rows and the page were guarded
				var isNewest = !Outdated(newest);
				var keeps = isNewest && homeCache.LoadEnded(serverUrl ?? "", userId, load);
				// 1.23.11 (M1): the page is saved as it is, with what it couldn't read: the next visit says so too, and asks again after a
				// wait that doubles (it was saved as fresh, and for five minutes Home said "Nothing to continue or up next" over a failed read)
				if (isNewest)
				{
					// why, while this load's answers are the ones known (only a stop's read failed: in its words)
					_unreadWhy = !failed ? null : ownFailed ? LoadMessages.CheckServer() : _unreadWhy ?? LoadMessages.CheckServer();
					_unreadParts = unread;
					if (!failed)
					{
						_rowsLoad = Math.Max(_rowsLoad, load); // 1.25.1: its rows are this load's (or a stop's reads', begun later)
						_takenOut.Clear();
						LetPlayedSlideGo(plays);
					}
				}

				if (keeps && failed)
				{
					if (ownFailed) // (a stop's own failed read has counted already: once, not twice the wait)
					{
						homeCache.RowFailed(serverUrl ?? "", userId, HomeCache.WholePage);
					}
				}
				else if (keeps)
				{
					homeCache.RowAnswered(serverUrl ?? "", userId, HomeCache.WholePage);
				}

				// 1.23.4 (the 1.23.3 review's m3): on a native Silo profile with no Next Up row of Silo's own, one read gives both rows
				// (1.23.3), so both are unread when only that read got no answer while Silo answered the rest of Home: that is "Some of Home
				// couldn't be loaded", as 1.23.2 said, not "Can't reach the server" (SawAnswerRead: Silo answered a read of this load)
				unreachable = !_continueReads.Read && !_nextUpReads.Read && !continueLoaded.Result && !nextUpLoaded.Result && AnswerTrace.Current is { SawNoAnswer: true, Withheld: null, SawAnswerRead: false };

				// 1.23.12 (the review's H-2): behind Back this Home's rows can be older than a later Home's saved page. One it couldn't read again
				// is not saved over that page (the next visit showed the older row again); 1.25.1 (N-1): nor once that page is over five minutes old
				var olderRows = failed && (await homeCache.Get(serverUrl, userId)).Load > _rowsLoad;
				if (keeps && !olderRows && Snapshot() is { } shown && JellyfinClient.BaseUrl == serverUrl && JellyfinClient.UserId == userId)
				{
					WatchlistSaved(); // 1.12 (B6)
					await homeCache.Save(serverUrl, userId, shown, cached.ChangesSeen, FailedRows(), _unreadWhy, _unreadParts, _rowsLoad); // 1.14.5 (BH-1123-m1); 1.23.11 (M1)
				}
			}
			else
			{
				_unreadWhy = cached.UnreadWhy; // 1.23.11 (M1): not asked again yet (its wait): still said, never shown as empty
				_unreadParts = cached.UnreadParts;
				await RefreshNixieIfNewDay(); // 1.8 (P1-1): a page saved under five minutes ago, before midnight: the new day's rows behind
				if (cached.FailedRows.Count > 0)
				{
					await ShowFailedRowsAgain(cached.FailedRows, serverUrl ?? "", userId); // 1.14.5 (BH-1123-m1; the review's Minor 5)
				}

				failed = _unreadWhy is not null; // 1.23.12 (H-3): as it is now: a stop's reads may have answered, or failed, meanwhile
			}

			// 1.12.3 (the review of wip/1122-small, Minor 1): a failed row shows its line, not content. Every read failed with the views read (the
			// client keeps them five minutes) said "Some of Home couldn't be loaded" over a line per row; every row failed with Continue watching
			// and Next up empty would have said "Nothing to watch yet": both are Home not loaded
			var nothing = ShowsNothing;
			failed |= nothing && RecentItems.Any(x => x.IsFailed);
			WatchingAnswered(!failed && !nothing); // 1.13 (clear): the line in place of the two rows when they're empty (HomeViewModel.Watching.cs)
			return (failed, nothing) switch
			{
				(true, true) => LoadMessages.CouldNotLoad("Home"),
				(true, false) when unreachable => LoadMessages.ShowingSaved(), // 1.13 (clear): "Can't reach the server" over what is saved
				(true, false) => LoadOutcome.Partly("Some of Home couldn't be loaded", _unreadWhy ?? LoadMessages.CheckServer()), // 1.23.11 (M1): the words of the load that failed
				(false, true) => NothingYet(),
				_ => LoadOutcome.Loaded,
			};
		}
		finally
		{
			IsLoading = false;
			SayRowsIn();
		}
	}

	private bool ShowsNothing =>
		ContinueItems.Count == 0 && NextUpItems.Count == 0 && RecentItems.All(x => x.IsFailed) && WatchlistItems.Count == 0 && SiloRows.Count == 0; // 1.12 (B6); 1.13 (silo2)

	private static LoadOutcome NothingYet() => LoadOutcome.Empty("Nothing to watch yet",
		$"Movies and shows on {LoadMessages.ServerName()} appear here once its libraries have some. Libraries shows what is there now.");

	private static HomeParts Unread(bool continueRead, bool nextUpRead, bool librariesRead = true) =>
		(continueRead ? HomeParts.None : HomeParts.ContinueWatching) | (nextUpRead ? HomeParts.None : HomeParts.NextUp) | (librariesRead ? HomeParts.None : HomeParts.Libraries);

	/// <summary>
	/// play start (124): Home's first rows are in (the saved page shown, or the first load answered, each time): work that only
	/// had to follow the first screen starts from here (the app: libmpv's probe off the UI thread, <c>MpvPrewarm.HomeShown</c>).
	/// Cheap and safe to hear often; never run before the rows.
	/// </summary>
	public static Action? RowsIn { get; set; }

	private static void SayRowsIn()
	{
		try
		{
			RowsIn?.Invoke();
		}
		catch (Exception)
		{
			// a listener's failure is never Home's
		}
	}

	private void Show(HomeSnapshot snapshot)
	{
		TakeContinueAnswer(snapshot.ContinueItems); // Nixie 1.13 (F5): an answer (its size says whether See all reads more)
		IsContinueLoading = false;
		TakeNextUpAnswer(snapshot.NextUpItems);
		IsNextUpLoading = false;
		foreach (var row in NewRowsOf(snapshot.Rows, NewInEachLibrary)) // 1.13 (D1): a 1.12 page's rows merged at once
		{
			RecentItems.Add(HomeNewRows.KindOf(row.Library) is null
				? new NamedQueryResult(row.Library) { Items = [.. row.Items.Select(BaseItemViewModel.FromDto)], IsLoading = false }
				: new NamedQueryResult(row.Library) { Items = [.. row.Items.Take(HomeNewRows.MergedLength).Select(BaseItemViewModel.FromDto)], AllItems = row.Items, IsLoading = false }); // 1.13 (D1): a merged row saved with every card it read (See all)
		}
		_emptyLibraries.UnionWith(snapshot.EmptyLibraries);
		// 1.14 (D1 with silo2): Silo's rows and the profile's layout before the Made by Nixie rows, which are placed by them (the lead row, the budget)
		ShowSiloRows(snapshot.SiloRows, snapshot.SiloHidden, snapshot.SiloSections); // 1.13 (silo2): Silo's rows and the profile's hidden rows, as saved
		ShowWatchlist(snapshot.WatchlistItems, whole: snapshot.WatchlistItems.Count < WatchlistRowLength); // 1.12 (B6): the saved row (a Silo sign-in's only); a full one may have more (See all reads them)
		ShowNixieRows(snapshot.NixieRows); // 1.6 collections
		RefreshHero();
	}

	/// <summary>
	/// 1.13 (D1): the cards a row's saved page keeps: a merged row's every card read (it shows its first <see cref="HomeNewRows.MergedLength"/>,
	/// and See all opens them all on a visit that doesn't read the row again), else the row's.
	/// </summary>
	internal static List<BaseItemDto> SavedCards(NamedQueryResult row) =>
		row.IsMerged && row.AllItems is { Count: > 0 } all && all.Count >= row.Items.Count ? [.. all] : [.. row.Items.Select(i => i.Dto)];

	/// <summary>What the page shows, or null when it shows nothing (a page that failed to load is not kept).</summary>
	private HomeSnapshot? Snapshot()
	{
		var rows = RecentItems.Where(x => !x.IsLoading && x.Items.Count > 0).Select(x => new HomeSnapshotRow(x.Library, SavedCards(x))).ToList();
		return _continueAnswer.Count + _nextUpAnswer.Count + rows.Count + SiloRows.Count == 0 ? null : SnapshotOf(rows);
	}

	// 1.23.11 (m6): what a loaded Home with none of those rows shows: the watchlist and Made by Nixie's rows, or nothing at all
	private HomeSnapshot EmptySnapshot() => SnapshotOf([]);

	private HomeSnapshot SnapshotOf(List<HomeSnapshotRow> rows) =>
		new([.. _continueAnswer], [.. _nextUpAnswer], rows, [.. _emptyLibraries])
		{
			NixieRows = NixieSnapshot(), WatchlistItems = [.. WatchlistItems.Select(x => x.Dto)], // 1.6 collections; 1.12 (B6)
			SiloRows = SiloSnapshot(), SiloHidden = [.. _siloHidden], // 1.13 (silo2)
			SiloSections = SiloLayout.Sections, // 1.14 (D1 with silo2)
		};

	// fluentfin-mpv: an answer that matches what the page shows (a cached page that has not changed) keeps its cards,
	// so a refresh does not redraw anything; they take the answer's item records all the same, so what changed without
	// changing the card (new artwork: a new image tag) reaches the saved page and the cards made from it. Otherwise the
	// section is replaced (false).
	private static bool KeepCards(IReadOnlyList<BaseItemViewModel> shown, IReadOnlyList<BaseItemDto> items)
	{
		if (!Same(shown, items))
		{
			return false;
		}

		for (var i = 0; i < items.Count; i++)
		{
			shown[i].Dto = items[i];
		}
		return true;
	}

	/// <summary>
	/// Nixie 1.23.11 (the Home rows hunt, M2): a row takes an answer that differs from what it shows. A title that stays as it is keeps its
	/// card (the same object, with the answer's record), and the list changes in place: what left is removed, what came is inserted, what
	/// moved is moved. A title whose watch state changed gets a new card in the old one's place (a Replace: a row keeps the keyboard on a
	/// card replaced where it is, and every theme's card draws a new card's progress; the themes' own cards read it once, when they are
	/// given their card). Every card used to be made again for any difference, so each theme's row lost the card the keyboard was on and
	/// put it on another title (Classic scrolled there by itself). A row keeping none of its titles is still replaced whole: changed in
	/// place it would be empty for a moment, and an emptied row hands the keyboard to the next one.
	/// </summary>
	/// <returns>The row's list: <paramref name="shown"/>, or a new one when none of its titles stays.</returns>
	internal static ObservableCollection<BaseItemViewModel> CardsOf(ObservableCollection<BaseItemViewModel> shown, IReadOnlyList<BaseItemDto> items)
	{
		if (KeepCards(shown, items))
		{
			return shown;
		}

		var kept = new Dictionary<Guid, BaseItemViewModel>();
		foreach (var card in shown)
		{
			if (card.Dto?.Id is { } id)
			{
				kept.TryAdd(id, card);
			}
		}

		var any = false;
		var target = new List<BaseItemViewModel>(items.Count);
		foreach (var dto in items)
		{
			// the same title: its id and its name (a card's name is drawn once; a renamed title gets a new card)
			if (dto.Id is { } id && kept.TryGetValue(id, out var card) && card.Dto.Name == dto.Name && kept.Remove(id))
			{
				any = true;
				if (SameUserData(card.Dto.UserData, dto.UserData))
				{
					card.Dto = dto;
					target.Add(card);
					continue;
				}
			}

			target.Add(BaseItemViewModel.FromDto(dto)); // a new title, or one whose watch state changed (Apply puts it in its old card's place)
		}

		if (!any)
		{
			return [.. target];
		}

		PutInPlace(shown, target);
		return shown;
	}

	/// <summary>
	/// 1.23.11 (M2): makes <paramref name="shown"/> hold <paramref name="target"/> in place. A title with a new card takes its old card's
	/// place (a Replace); what left is removed; what came is inserted; a card that moved is taken out and put straight back in its new
	/// place, never moved: a row's repeater doesn't follow a Move, and a card taken out with the keyboard that comes straight back gets
	/// it back (the row's memory: RowMemory, in the app), as "This week" moves its tiles.
	/// </summary>
	private static void PutInPlace(ObservableCollection<BaseItemViewModel> shown, List<BaseItemViewModel> target)
	{
		var wanted = new HashSet<BaseItemViewModel>(target, ReferenceEqualityComparer.Instance);
		var placed = new HashSet<BaseItemViewModel>(shown, ReferenceEqualityComparer.Instance);
		for (var i = shown.Count - 1; i >= 0; i--)
		{
			if (wanted.Contains(shown[i]))
			{
				continue;
			}

			var id = shown[i].Dto?.Id;
			if (id is not null && target.Find(x => x.Dto?.Id == id && !placed.Contains(x)) is { } fresh)
			{
				placed.Add(fresh);
				shown[i] = fresh;
			}
			else
			{
				shown.RemoveAt(i);
			}
		}

		for (var i = 0; i < target.Count; i++)
		{
			if (i < shown.Count && ReferenceEquals(shown[i], target[i]))
			{
				continue;
			}

			for (var j = i + 1; j < shown.Count; j++)
			{
				if (ReferenceEquals(shown[j], target[i]))
				{
					shown.RemoveAt(j);
					break;
				}
			}

			shown.Insert(i, target[i]);
		}
	}

	private static bool Same(IReadOnlyList<BaseItemViewModel> shown, IReadOnlyList<BaseItemDto> items) =>
		shown.Count == items.Count && shown.Zip(items).All(x => x.First.Dto.Id == x.Second.Id && x.First.Dto.Name == x.Second.Name && SameUserData(x.First.Dto.UserData, x.Second.UserData));

	private static bool SameUserData(UserItemDataDto? a, UserItemDataDto? b) =>
		a?.Played == b?.Played && a?.IsFavorite == b?.IsFavorite && a?.PlaybackPositionTicks == b?.PlaybackPositionTicks &&
		a?.PlayedPercentage == b?.PlayedPercentage && a?.UnplayedItemCount == b?.UnplayedItemCount;

	/// <summary>
	/// Seaglass 1.1.4: Continue Watching hides items not played for this many days (0: never, the default; 30, 60 or 90). On
	/// this PC only: nothing changes on the server. A change shows in the row at once. Settings' card is
	/// <see cref="ContinueWatchingSettingViewModel"/>, over the same setting.
	/// </summary>
	public int HideContinueWatchingAfterDays
	{
		get => ContinueWatchingRules.ReadHideAfterDays(localSettings);
		set
		{
			if (localSettings is null || ContinueWatchingRules.HideAfterDaysChoices.Contains(value) is false || value == HideContinueWatchingAfterDays)
			{
				return;
			}

			ContinueWatchingRules.SaveHideAfterDays(localSettings, value);
			OnPropertyChanged();
			SetContinueItems(_continueAnswer);
		}
	}

	// an answer for a page that is newer by now, or (1.26.1) for a window that is gone
	private static bool Outdated(Func<bool>? newest) => WindowLife.IsGone || newest?.Invoke() == false;

	// the section's flag follows its list through OnContinueItemsChanged / OnNextUpItemsChanged
	private void SetContinueItems(IReadOnlyList<BaseItemDto> items)
	{
		if (WindowLife.IsGone)
		{
			return; // 1.26.1
		}

		_continueAnswer = items;
		var visible = ContinueShownOf(items); // Nixie 1.13 (F5): shared with its See all's rest

		SetCards(() => ContinueItems = CardsOf(ContinueItems, visible)); // 1.23.11 (M2): in place
		HasContinueItems = ContinueItems.Count > 0;
		ShowNextUp();
		RefreshHero();
		UpdateWatchingNote(); // 1.23.11 (m5): its words follow the "hide after" setting and what it hides
	}

	/// <summary>
	/// What Continue watching shows of a resume list (the row's answer, or its See all's whole list: Nixie 1.13, F5), its records registered
	/// for their cards' menus and presses.
	/// </summary>
	private IReadOnlyList<BaseItemDto> ContinueShownOf(IReadOnlyList<BaseItemDto> items)
	{
		// sg-cw: with what the mpv player just played, until the server's answers have it
		var withPlays = _plays.Count == 0 ? items : ContinueWatchingRules.WithPlays(items, _plays.Values, RecordOf);
		var upNext = SilosNextEpisodes; // 1.12.3 (the review's Major): Silo's next episodes stay when marked watched (a show watched again)
		var visible = ContinueWatchingRules.Visible(withPlays, _time.GetUtcNow(), HideContinueWatchingAfterDays,
			includeRewatching: localSettings?.ReadSetting(Settings.SettingKeys.LeaveOutRewatching) is not true, upNext); // 1.5 fixes
		// Seaglass 1.1.4: the row's item records, before their cards are made: a card's menu asks whose row it is in
		foreach (var dto in visible)
		{
			// 1.12.3: Remove from Continue watching clears a resume point: not offered on a next episode in Silo's row (it has none), one
			// marked watched included
			if (ContinueWatchingRules.IsUnderWay(dto) || (dto.UserData?.Played == true && upNext?.Invoke(dto) != true))
			{
				ContinueWatchingRows.Register(dto, this);
			}

			HomeHides.Register(dto, this); // 1.12 (silo, B8)
		}

		return visible;
	}

	private void SetNextUpItems(IReadOnlyList<BaseItemDto> items)
	{
		if (WindowLife.IsGone)
		{
			return; // 1.26.1
		}

		_nextUpAnswer = items;
		ShowNextUp();
		RefreshHero();
	}

	// Seaglass 1.1.4: Next Up without what Continue Watching shows (a server before Jellyfin 10.9 lists an episode in
	// progress in both)
	private void ShowNextUp()
	{
		var items = NextUpOf(_nextUpAnswer, ContinueItems.Select(x => x.Dto));
		foreach (var dto in items)
		{
			HomeHides.Register(dto, this); // 1.12 (silo, B8): a Next up card's menu asks whose row it is on
		}

		SetCards(() => NextUpItems = CardsOf(NextUpItems, items)); // 1.23.11 (M2): in place
		HasNextUpItems = NextUpItems.Count > 0;
	}

	// 1.23.11 (M2): a row changing in place raises a change for each card that leaves, comes or moves: the hero is picked once, from
	// the row as it ends up (whoever set the cards picks it), never from the steps between
	private bool _settingCards;

	private void SetCards(Action set)
	{
		var was = _settingCards;
		_settingCards = true;
		try
		{
			set();
		}
		finally
		{
			_settingCards = was;
		}
	}

	/// <summary>
	/// What Next up shows of a Next Up answer (the row's, or its See all's whole list): without the episodes just played to the end, nor a
	/// show Continue watching has, one episode a show. 1.23.3: on a native Silo sign-in with Settings' "Include shows I'm rewatching" off,
	/// without the next episodes marked watched either (a Jellyfin server is asked without them; Silo's rows come as they are).
	/// </summary>
	private IReadOnlyList<BaseItemDto> NextUpOf(IReadOnlyList<BaseItemDto> answer, IEnumerable<BaseItemDto> continueWatching)
	{
		var items = ContinueWatchingRules.NextUpWithoutPlays(answer, _plays.Values);
		if (SilosNextEpisodes is not null)
		{
			items = ContinueWatchingRules.NextUpWithoutRewatches(items, includeRewatching: localSettings?.ReadSetting(Settings.SettingKeys.LeaveOutRewatching) is not true);
		}

		return ContinueWatchingRules.NextUpWithout(items, continueWatching);
	}

	// fluentfin-mpv: a section's flag follows its list, also when a refresh or a Retry replaces the list
	partial void OnContinueItemsChanged(ObservableCollection<BaseItemViewModel> oldValue, ObservableCollection<BaseItemViewModel> newValue)
	{
		if (oldValue is not null)
		{
			oldValue.CollectionChanged -= OnContinueItemsCollectionChanged;
		}
		newValue.CollectionChanged += OnContinueItemsCollectionChanged;
		HasContinueItems = newValue.Count > 0;
	}

	partial void OnNextUpItemsChanged(ObservableCollection<BaseItemViewModel> oldValue, ObservableCollection<BaseItemViewModel> newValue)
	{
		if (oldValue is not null)
		{
			oldValue.CollectionChanged -= OnNextUpItemsCollectionChanged;
		}
		newValue.CollectionChanged += OnNextUpItemsCollectionChanged;
		HasNextUpItems = newValue.Count > 0;
	}

	private void OnContinueItemsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
	{
		HasContinueItems = ContinueItems.Count > 0;
		if (!_settingCards)
		{
			RefreshHero();
		}
	}

	private void OnNextUpItemsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
	{
		HasNextUpItems = NextUpItems.Count > 0;
		if (!_settingCards)
		{
			RefreshHero();
		}
	}

	private void ListenToUserDataChanges()
	{
		// 1.25.3: where a show is watched again came after the rows: Next up is asked again, quietly
		System.Reactive.Linq.Observable.FromEvent<string>(x => HomeReads.Late += x, x => HomeReads.Late -= x)
			.Where(x => x == HomeCache.FileKey(JellyfinClient.BaseUrl, JellyfinClient.UserId))
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(async _ => await NextUpCameLate())
			.DisposeWith(_disposable);
		webSocketMessages
			.Select(x => x as UserDataChangedMessage)
			.WhereNotNull()
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(async msg =>
			{
				HomeReads.StartAfterNow(JellyfinClient); // 1.23.11 (M3): what is asked from here on isn't answered by a read begun before this
				foreach (var item in msg.Data?.UserDataList ?? [])
				{
					if (item.ItemId is not { } guid)
					{
						continue;
					}

					var nextWanted = ProcessContinueWatchingItemChanged(item, guid);
					await ProcessNextUpItemChanged(item, guid, nextWanted);
					ProcessRecentItemChanged(item, guid);
					ProcessNixieItemChanged(item, guid); // 1.14 (the review of D1, Major 2)
					ProcessSocialItemChanged(item, guid); // 1.20.1
				}
			})
			.DisposeWith(_disposable);
	}

	// fluentfin-mpv: a failed request leaves the section as it is (a placeholder goes, cached cards stay); false when the
	// server did not answer, so the page can say so. An answer asked for before a watch-state change this page applied
	// to the section is dropped: the section is newer.
	private async Task<bool> UpdateContinueItems(Func<bool>? newest = null)
	{
		var changes = _continueChanges;
		var read = _continueReads.Begin(); // 1.23.12 (H-3)
		try
		{
			if (await JellyfinClient.GetContinueWatching() is not { } response)
			{
				return _continueReads.End(read, false);
			}

			if (changes == _continueChanges && !Outdated(newest)) // 1.8.1 (BH-175-q2)
			{
				TakeContinueAnswer(response.Items ?? []); // Nixie 1.13 (F5)
			}
			return _continueReads.End(read, true);
		}
		finally
		{
			if (!WindowLife.IsGone)
			{
				IsContinueLoading = false;
			}
		}
	}

	internal async Task NextUpCameLate()
	{
		try
		{
			HomeReads.StartAfterNow(JellyfinClient);
			await Task.WhenAll(UpdateContinueItems(), UpdateNextUpItems()); // 1.26: both (an Undo finished after the start); one read on Silo
		}
		catch (Exception)
		{
			// the row stays as it is; the saved page is stale, so the next visit asks again
		}
	}

	private async Task<bool> UpdateNextUpItems(Func<bool>? newest = null)
	{
		var changes = _nextUpChanges;
		var read = _nextUpReads.Begin(); // 1.23.12 (H-3)
		try
		{
			if (await JellyfinClient.GetNextUp() is not { } response)
			{
				return _nextUpReads.End(read, false);
			}

			if (changes == _nextUpChanges && !Outdated(newest)) // 1.8.1 (BH-175-q2)
			{
				TakeNextUpAnswer(response.Items ?? []); // Nixie 1.13 (F5)
			}
			return _nextUpReads.End(read, true);
		}
		finally
		{
			if (!WindowLife.IsGone)
			{
				IsNextUpLoading = false;
			}
		}
	}

	/// <summary>Nixie 1.4.0: a library with a "New in" row on Home: not music, collections or playlists.</summary>
	public static bool HasLatestRow(BaseItemDto view) =>
		view.CollectionType is not (BaseItemDto_CollectionType.Music or BaseItemDto_CollectionType.Boxsets or BaseItemDto_CollectionType.Playlists);

	/// <returns>1.23.11 (the Home rows hunt, m4): false when the libraries couldn't be read (none is an answer).</returns>
	private async Task<bool> UpdateRecentItems(Func<bool>? newest = null)
	{
		// fluentfin-mpv: a row per view at once, in the server's order: the cached row of that library, a placeholder, or
		// (a library that had nothing recent last time) none until it has; each fills in, or goes, as its request answers
		// Nixie 1.4.0 (the UX review's X3, CL-M5): no "New in Collections" or "New in Playlists": a box set is made when a film is
		// imported, so the row repeated "New in Movies" (and fed the hero); HasLatestRow
		var libraries = await JellyfinClient.GetUserViews();
		// 1.23.11 (m4): none is an empty server or a failed read (GetUserViews answers both with none): Home said nothing of the second,
		// and with nothing else on it "Nothing to watch yet"
		// (the release review, H2) the second ask's answer is the libraries: the first one's failure (a short drop) left none, and Home
		// went on with none: no "New" rows and nothing said
		var read = libraries.Count > 0;
		if (!read && await JellyfinClient.GetUserViewsOrNull() is { } again)
		{
			libraries = again;
			read = true;
		}

		var views = libraries.Where(HasLatestRow).Where(x => !NewInHidden(x)).ToList(); // 1.13 (silo2, #18): less the kinds the profile hid on Silo
		if (!read || (views.Count == 0 && RecentItems.Count > 0) || Outdated(newest))
		{
			return read; // the views could not be read: the cached rows stay (1.8.1: or a newer refresh is on its way)
		}

		// 1.13 (D1): "New films" and "New shows" (or, with Settings' switch, a row for each library), with the libraries of each
		// 1.14 (D1 with silo2): in the profile's order on Silo, and none that Silo's own Recently added row on Home stands for
		var specs = InSiloOrder(SiloLayout, HomeNewRows.Of(views, NewInEachLibrary).Where(x => !NewRowForSilo(x.Key)).ToList(), x => NewInKey(x.Key));
		var rows = specs.Select(spec => RecentItems.FirstOrDefault(x => x.Library.Id == spec.Key.Id && x.Library.Name == spec.Key.Name)
			?? (spec.Key.Id is { } id && _emptyLibraries.Contains(id) ? null : new NamedQueryResult(spec.Key))).ToList();
		foreach (var (spec, row) in specs.Zip(rows))
		{
			if (row is not null)
			{
				row.Libraries = spec.Libraries;
			}
		}

		var shown = rows.OfType<NamedQueryResult>().ToList();
		if (!shown.SequenceEqual(RecentItems))
		{
			RecentItems.Clear();
			foreach (var row in shown)
			{
				RecentItems.Add(row);
			}
		}

		await Task.WhenAll(specs.Zip(rows).Select(x => x.Second is { } row ? UpdateRecentRow(row, newest) : UpdateHiddenRow(x.First, specs, newest)));
		return true;
	}

	private async Task UpdateHiddenRow(HomeNewRow spec, IReadOnlyList<HomeNewRow> specs, Func<bool>? newest = null)
	{
		var row = new NamedQueryResult(spec.Key) { Libraries = spec.Libraries }; // 1.13 (D1): a row's libraries, one or a kind's
		if (await LatestOf(row) is not { Count: > 0 } items || Outdated(newest))
		{
			return; // still nothing recent (or the request failed; 1.8.1: or a newer refresh is on its way)
		}

		_emptyLibraries.Remove(spec.Key.Id!.Value);
		var position = specs.ToList().FindIndex(x => x.Key.Id == spec.Key.Id);
		row.Items = [.. items.Select(BaseItemViewModel.FromDto)];
		row.IsLoading = false;
		RecentItems.Insert(RecentItems.Count(x => specs.ToList().FindIndex(v => v.Key.Id == x.Library.Id) < position), row);
		RefreshHero();
	}

	private async Task UpdateRecentRow(NamedQueryResult row, Func<bool>? newest = null)
	{
		var changes = row.Changes;
		try
		{
			var items = await LatestOf(row); // 1.13 (D1): a merged row's libraries together
			// 1.14.5 (the review of wip/1145-minors, Minor 5): each failure in a row lengthens the wait before a visit asks it again
			// (1.23.12, H6: the newest refresh's only)
			if (row.Library.Id is { } rowId && !Outdated(newest))
			{
				if (items is null)
				{
					homeCache.RowFailed(JellyfinClient.BaseUrl ?? "", JellyfinClient.UserId, rowId);
				}
				else
				{
					homeCache.RowAnswered(JellyfinClient.BaseUrl ?? "", JellyfinClient.UserId, rowId);
				}
			}

			if (WindowLife.IsGone || (items is null && !row.IsLoading && !row.IsFailed))
			{
				return; // failed: a cached row stays
			}

			if (changes != row.Changes || Outdated(newest))
			{
				return; // asked for before a watch-state change the row shows: older than the row (1.8.1: or than a newer refresh)
			}

			if (items is null)
			{
				// 1.12.3 (QOL pass 2, item 20): the row failed alone, with nothing saved to show: a line with Try again in its place
				// (it was taken off the page, only logged)
				row.Retry ??= RetryRecentRow;
				row.IsFailed = true;
				// its place and its library's kind, never its name (rule 10: the review of wip/1122-small, Minor 4)
				SmartCollectionCatalog.Log?.LogInformation("Home: \"New in\" row {Place} ({Kind}) couldn't be read: its line with Try again shows", PlaceOf(row), KindOf(row));
				return;
			}

			row.IsFailed = false;
			if (items is { Count: 0 })
			{
				if (row.Library.Id is { } id)
				{
					_emptyLibraries.Add(id);
				}
				RecentItems.Remove(row);
				return;
			}

			row.Items = CardsOf(row.Items, items); // 1.23.11 (M2): in place
		}
		finally
		{
			if (!WindowLife.IsGone)
			{
				row.IsLoading = false;
				RefreshHero();
			}
		}
	}

	/// <summary>
	/// 1.12.3 (QOL pass 2, item 20): a "New in" row that failed alone, asked again by its Try again: its line says so while it asks,
	/// then its cards show, or its line again. Once at a time; a row the page no longer shows (a refresh, a sign-out) is not asked
	/// for. An answer is saved with the page (the review of wip/1122-small, Minor 2: Home opened again within five minutes showed the
	/// saved page, made before the row was read, without it), while the sign-in it was asked as is still the one in place.
	/// </summary>
	private async Task RetryRecentRow(NamedQueryResult row)
	{
		if (row.IsRetrying || !row.IsFailed || !RecentItems.Contains(row))
		{
			return;
		}

		var server = JellyfinClient.BaseUrl ?? "";
		var user = JellyfinClient.UserId;
		var place = PlaceOf(row);
		var watch = System.Diagnostics.Stopwatch.StartNew();
		row.IsRetrying = true;
		try
		{
			await UpdateRecentRow(row);
		}
		finally
		{
			row.IsRetrying = false;
		}

		SmartCollectionCatalog.Log?.LogInformation("Home: \"New in\" row {Place} ({Kind}) asked again in {Ms} ms: {Outcome}", place, KindOf(row), watch.ElapsedMilliseconds,
			row.IsFailed ? "still couldn't be read" : RecentItems.Contains(row) ? $"{row.Items.Count} card(s)" : "nothing new there now");
		if (!row.IsFailed)
		{
			await SaveShownAs(server, user);
		}
	}

	// a "New in" row in the logs: its place among them, and its library's kind (rule 10: never the library's name)
	private string PlaceOf(NamedQueryResult row) => $"{RecentItems.IndexOf(row) + 1} of {RecentItems.Count}";

	private static string KindOf(NamedQueryResult row) => row.Library.CollectionType?.ToString() ?? "mixed";

	/// <summary>
	/// 1.14 (the review of D1, Major 2): a watch state the server pushed, into Made by Nixie's cards; the hero's pick follows (a title
	/// watched to the end is no longer new: the next one of its row is the pick).
	/// </summary>
	private void ProcessNixieItemChanged(UserItemDataDto userData, Guid guid)
	{
		var any = false;
		foreach (var card in NixieRows.SelectMany(x => x.Items).Where(x => x.Id == guid).ToList())
		{
			ApplyUserData(card, userData);
			any = true;
		}

		if (any)
		{
			RefreshHero();
		}
	}

	private void ProcessRecentItemChanged(UserItemDataDto userData, Guid guid)
	{
		foreach (var library in RecentItems)
		{
			if (library.Items.FirstOrDefault(x => x.Id == guid) is not { } item)
			{
				continue;
			}

			ApplyUserData(item, userData);
			library.Changes++; // fluentfin-mpv: an answer asked for before this is older than the row
		}
	}

	/// <summary>
	/// 1.1.4 (the items review): a change the server pushed, into the card's model (its badges, its progress) and into the
	/// item record the card was made from, which the card's menu, Play and the shared Watched and Favorite toggles read:
	/// only the model was updated, so after playback marked an item watched its menu still said "Mark as watched" and sent
	/// the same state again.
	/// </summary>
	internal static void ApplyUserData(BaseItemViewModel item, UserItemDataDto changed)
	{
		var record = item.Dto.UserData ??= new UserItemDataDto { ItemId = item.Id };
		record.IsFavorite = changed.IsFavorite;
		record.Played = changed.Played;
		record.PlayedPercentage = changed.PlayedPercentage;
		record.UnplayedItemCount = changed.UnplayedItemCount;
		record.PlaybackPositionTicks = changed.PlaybackPositionTicks;
		record.PlayCount = changed.PlayCount ?? record.PlayCount;
		record.LastPlayedDate = changed.LastPlayedDate ?? record.LastPlayedDate;

		if (item.UserData is not { } model)
		{
			item.UserData = UserItemDataViewModel.FromDto(record);
			return;
		}

		model.IsFavorite = changed.IsFavorite;
		model.Played = changed.Played;
		model.PlayedPercentage = changed.PlayedPercentage;
		model.UnplayedItemCount = changed.UnplayedItemCount;
		model.PlaybackPositionTicks = changed.PlaybackPositionTicks;
		model.PlayCount = record.PlayCount;
		model.LastPlayedDate = record.LastPlayedDate;
	}

	/// <returns>1.23.11 (the Home rows hunt, m1): an episode watched to the end left the row: its show's next one is wanted.</returns>
	private bool ProcessContinueWatchingItemChanged(UserItemDataDto userData, Guid guid)
	{
		var ticks = userData.PlaybackPositionTicks ?? 0;
		var played = userData.Played == true;

		// Seaglass 1.1.4 (the review, item 1): an item waiting on its Undo that the server says changed elsewhere (played on
		// another device, marked watched): the Undo would put the old resume point back over the new one. The Undo goes;
		// an item with progress again is back in the row, as the server has it.
		// sg-cw: "marked watched" is a change of the watched mark: an episode watched again on Jellyfin 12 was watched in the
		// row already, and its removal's own message still says so
		if (Notice?.Removal is { Settled: false } pending && pending.Dto.Id == guid)
		{
			var markedWatched = played && pending.Dto.UserData?.Played != true;
			if (!markedWatched && ticks == 0)
			{
				pending.EchoSeen = true; // the removal's own message
			}
			else if (markedWatched || ticks != pending.PositionTicks)
			{
				pending.Settled = true;
				Notice = null;
				if (!markedWatched)
				{
					PutBack(pending);
				}
			}
		}

		// the removal's own message, after an Undo that came first (above): not applied, once
		if (_ownResumePoints.TryGetValue(guid, out var own))
		{
			_ownResumePoints.Remove(guid);
			if (played == own.Played && ticks == 0 && own.Ticks != 0 && _time.GetElapsedTime(own.SetAt) <= OwnResumePointFor)
			{
				return false;
			}
		}

		// sg-cw: the server spoke about an item the mpv player just played: what it says replaces the play's guess, and an
		// answer asked for before it is older than both rows (the review: Home's first answer, asked before the Stopped report,
		// put a just-watched episode back up next when it came after this message)
		if (_plays.Remove(guid))
		{
			_continueChanges++;
			_nextUpChanges++;
		}
		if (ContinueItems.FirstOrDefault(x => x.Id == guid) is not { } item)
		{
			return false;
		}

		_continueChanges++; // fluentfin-mpv: an answer asked for before this is older than the section
		// sg-cw: out with its resume point; a watched mark alone keeps it (an episode watched again on Jellyfin 12 is both). 1.12.3: a next
		// episode in Silo's row (no resume point to lose) stays on a change that leaves it none (a favourite), and goes once it's watched; one
		// already marked watched (a show watched again: the review's Major) stays on a change that leaves it so
		var watchedBefore = item.Dto.UserData?.Played == true && SilosNextEpisodes?.Invoke(item.Dto) == true;
		if ((userData.PlaybackPositionTicks is null or <= 0) && (ContinueWatchingRules.IsUnderWay(item.Dto) || (userData.Played == true && !watchedBefore)))
		{
			ContinueItems.Remove(item);
			_continueAnswer = [.. _continueAnswer.Where(x => x.Id != guid)];
			// 1.23.11 (m1): Up next left its show out while this row had it: the next episode Home already has shows at once, and one
			// watched to the end asks for the next (the row was only taken out: its last card left "Nothing to continue or up next")
			ShowNextUp();
			return played && item.Dto.Type == BaseItemDto_Type.Episode;
		}

		ApplyUserData(item, userData);
		if (_heroPlayed is not null)
		{
			RefreshHero(); // 1.25.1: its slide says where it stopped
		}

		return false;
	}

	/// <param name="nextWanted">1.23.11 (m1): an episode watched to the end just left Continue watching: Up next is asked again for its
	/// show's next one (on a native Silo sign-in Continue watching too: the next episode is in Silo's row).</param>
	private async Task ProcessNextUpItemChanged(UserItemDataDto userData, Guid guid, bool nextWanted = false)
	{
		var item = NextUpItems.FirstOrDefault(x => x.Id == guid);
		if (item is null && !nextWanted)
		{
			return;
		}

		if (item is not null)
		{
			ApplyUserData(item, userData);
		}

		if (userData.Played == true)
		{
			_nextUpChanges++; // fluentfin-mpv: this request's answer replaces any asked for before it
			await Task.WhenAll(UpdateNextUpItems(), nextWanted && SilosNextEpisodes is not null ? UpdateContinueItems() : Task.FromResult(true));
		}
	}

	// ---- sg-cw: what the mpv player just played, on Home at once -------------------------------------------------------------

	// plays that ended and are not reported yet (RecentPlays), by item: shown over the server's answers until it has them
	private readonly Dictionary<Guid, RecentPlay> _plays = [];

	// the item records of plays Home had no card for (an episode of a show watched again is on no row)
	private readonly Dictionary<Guid, BaseItemDto> _playItems = [];

	/// <summary>
	/// sg-cw: the player's Back makes this page before the player is left, so Home's first answers are older than the
	/// backend's Stopped report, and a play that put an item in Continue Watching (or took it out) did not show until R. Now
	/// the play shows the moment it ends (<see cref="RecentPlays"/>: an <c>ended</c> event, or one that ended before this page
	/// was made), over whatever the server answers meanwhile; once it is reported and the server shows it, Continue Watching
	/// and Next Up are asked again (the next episode comes from there), and answers asked before that are dropped.
	/// </summary>
	private void ListenToPlays()
	{
		if (recentPlays is null)
		{
			return;
		}

		recentPlays.Changes
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(play => _ = OnPlay(play))
			.DisposeWith(_disposable);
		foreach (var play in recentPlays.Recent(JellyfinClient.BaseUrl, JellyfinClient.UserId).Where(x => !x.Reported))
		{
			_plays[play.ItemId] = play;
		}

		if (_plays.Count > 0)
		{
			_ = FindPlayItems();
		}
	}

	internal async Task OnPlay(RecentPlay play)
	{
		try
		{
			if (!_shown || WindowLife.IsGone || !play.IsOf(JellyfinClient.BaseUrl, JellyfinClient.UserId))
			{
				return;
			}

			if (!play.Reported)
			{
				_plays[play.ItemId] = play;
				SetContinueItems(_continueAnswer);
				await FindPlayItems();
				return;
			}

			// the server has it (or never will): its answers are what shows now; one asked for before this is older
			_plays.Remove(play.ItemId);
			_continueChanges++;
			_nextUpChanges++;
			// 1.23.11 (the Home rows hunt, M3): asked after the report, never answered by a read begun before it (Silo's two rows share one
			// read: Home's own, begun before the stop was reported, was handed back and its old position kept as the new one)
			HomeReads.StartAfterNow(JellyfinClient);
			var serverUrl = JellyfinClient.BaseUrl ?? "";
			var userId = JellyfinClient.UserId;
			if (_heroPlayed is { } played && play.At >= played.Pressed)
			{
				played.IsKnown = true; // 1.25.1
			}

			var plays = PlaysKnown(); // 1.25.1
			var load = homeCache.LoadBegins(); // 1.25.1 (N-1)
			var takenOut = _takenOut.ToList();
			await Task.WhenAll(UpdateContinueItems(), UpdateNextUpItems());
			if (WindowLife.IsGone)
			{
				return; // 1.26.1: the rows didn't take it, so nothing is saved of it either
			}

			var rows = Unread(_continueReads.Read, _nextUpReads.Read); // 1.23.12 (H-3): by each row's newest read
			if (rows == HomeParts.None)
			{
				LetPlayedSlideGo(plays);
				_takenOut.ExceptWith(takenOut);
			}

			if (rows != HomeParts.None)
			{
				// 1.23.11 (the release review, H4): a read after the stop failed, so the rows still show what was there before it. Saved as
				// current, the old position showed for five minutes with nothing said and nothing asked: saved as a page with a part
				// unread (M1), the next visit says so and asks again after the wait
				_unreadWhy = LoadMessages.CheckServer();
				homeCache.RowFailed(serverUrl, userId, HomeCache.WholePage);
			}

			// 1.23.12 (the 1.23.11 Home review, H4): what these reads answered is no longer unread. With nothing else unread the warning goes, here and
			// from the saved page ("Some of Home couldn't be loaded" stayed over good rows until its wait was over). While a load is under
			// way, its end says how Home is
			// (the review's H-4) never "Nothing to watch yet" where every "New" row failed: that is Home not loaded, as a load says
			_unreadParts = (_unreadParts & HomeParts.Libraries) | rows;
			if (_unreadWhy is not null && _unreadParts == HomeParts.None && !(ShowsNothing && RecentItems.Any(x => x.IsFailed)))
			{
				_unreadWhy = null;
				homeCache.RowAnswered(serverUrl, userId, HomeCache.WholePage);
				if (!IsLoading)
				{
					State.ReadSince(ShowsNothing ? NothingYet() : LoadOutcome.Loaded);
					WatchingAnswered(!ShowsNothing);
				}
			}

			// 1.25.1 (N-1): both rows are of now: this Home is no older one any more, unless its libraries are still unread (then a later Home's page
			// takes the two rows alone)
			if (rows == HomeParts.None && _unreadParts == HomeParts.None)
			{
				_rowsLoad = Math.Max(_rowsLoad, load);
			}

			await SaveShown(byHand: true, rowsRead: rows == HomeParts.None);
		}
		catch (Exception)
		{
			// a refresh that fails leaves the rows as they are
		}
	}

	// a card for a play of an item Home has no record of: the server's record (its position is the play's)
	private async Task FindPlayItems()
	{
		foreach (var play in _plays.Values.Where(x => x.Guess == PlayGuess.Resumable && RecordOf(x.ItemId) is null).ToList())
		{
			if (await JellyfinClient.GetItem(play.ItemId) is { } record && _plays.ContainsKey(play.ItemId))
			{
				_playItems[play.ItemId] = record;
				SetContinueItems(_continueAnswer);
			}
		}
	}

	private BaseItemDto? RecordOf(Guid id) =>
		_continueAnswer.FirstOrDefault(x => x.Id == id)
		?? _nextUpAnswer.FirstOrDefault(x => x.Id == id)
		?? RecentItems.SelectMany(x => x.Items).Select(x => x.Dto).FirstOrDefault(x => x.Id == id)
		?? _playItems.GetValueOrDefault(id);

	// ---- Seaglass 1.1.4: Remove from Continue Watching, with an Undo -----------------------------------------------------

	/// <summary>The short notice under the rows after a removal (with its Undo), or null.</summary>
	[ObservableProperty]
	public partial HomeNotice? Notice { get; set; }

	bool IContinueWatchingRow.IsShown => _shown;

	Task IContinueWatchingRow.Remove(BaseItemDto dto) => RemoveFromContinueWatching(dto);

	/// <summary>
	/// Takes the item out of the row at once and clears its resume point on the server (Jellyfin has no "hide from
	/// Continue Watching": its list is the items with a resume point, so this is how jellyfin-web's own reset works), with
	/// an Undo on the notice that puts both back. A server that does not take it gets the card back and a notice saying so.
	/// </summary>
	public async Task RemoveFromContinueWatching(BaseItemDto dto)
	{
		if (dto.Id is not { } id || ContinueItems.FirstOrDefault(x => x.Id == id) is not { } item)
		{
			return;
		}

		var index = ContinueItems.IndexOf(item);
		var position = dto.UserData?.PlaybackPositionTicks ?? item.Dto.UserData?.PlaybackPositionTicks ?? 0;
		var removal = new ContinueRemoval(item, item.Dto, index, position, JellyfinClient.UserId, JellyfinClient.BaseUrl ?? "");
		_continueChanges++; // an answer asked for before this still has the item
		_plays.Remove(id); // sg-cw: a play just ended does not bring it back
		_takenOut.Add(id);
		if (_heroPlayed is { } played && (played.Slide.Key == id || played.Slide.Key == dto.SeriesId))
		{
			_heroPlayed = null; // 1.25.1: taken out by hand: the hero picks as before
		}

		ContinueItems.Remove(item);
		_continueAnswer = [.. _continueAnswer.Where(x => x.Id != id)];
		ShowNextUp();
		// 1.13 (clear): its kind can be off (NoticeKinds); 1.14.1 (BH-1141-m1): off, it is silent, its Undo still Ctrl+Z's
		Notice = new HomeNotice(RemovedText(item.Dto), removal) { Silent = !SaysRemovals };

		var trace = AnswerTrace.Begin(); // 1.11 (silo, S4): a request never sent gets its own words (NotDone)
		removal.Done = JellyfinClient.SetResumePosition(id, 0);
		var ok = await removal.Done;
		_continueChanges++; // nor does an answer asked for while the server took it
		if (ok)
		{
			await SaveShownAs(removal.Server, removal.User); // 1.12 (silo, B8: the review's Minor 2)
			return;
		}

		if (!removal.Settled)
		{
			removal.Settled = true;
			PutBack(removal);
			var what = $"Couldn't remove {ContinueWatchingRules.NameOf(item.Dto)}";
			SayFailed(LoadMessages.ActionFailed(what, NotDone(what, trace, SaysSilosWords)), removal); // 1.6.1 (BH-151-m2); 1.12 (B8: the review's Minor 3)
			Returned(item); // 1.12 (m2): the keyboard back on it, as after an Undo
		}
	}

	/// <summary>Undo on the notice: the card back where it was and its resume point back on the server.</summary>
	[RelayCommand]
	public async Task UndoRemoval()
	{
		if (Notice?.Hide is { Settled: false } hide)
		{
			await UndoHide(hide); // 1.12 (silo, B8): the notice's Undo is a hide's (every theme's Undo and Ctrl+Z come here)
			return;
		}

		if (Notice?.Removal is not { Settled: false } removal)
		{
			return;
		}

		removal.Settled = true;
		Notice = null;
		// the review, item 4: the resume point is the user's own data, set as whoever is signed in now
		if (removal.User != JellyfinClient.UserId || removal.Server != (JellyfinClient.BaseUrl ?? ""))
		{
			return;
		}

		PutBack(removal);
		if (!await removal.Done)
		{
			return; // the server never took the removal: nothing to put back there
		}

		var id = removal.Dto.Id!.Value;
		if (!removal.EchoSeen)
		{
			_ownResumePoints[id] = (removal.PositionTicks, _time.GetTimestamp(), removal.Dto.UserData?.Played == true);
		}

		var trace = AnswerTrace.Begin(); // 1.11 (silo, S4)
		var ok = await JellyfinClient.SetResumePosition(id, removal.PositionTicks);
		_continueChanges++;
		if (!ok)
		{
			_ownResumePoints.Remove(id);
			_takenOut.Add(id);
			ContinueItems.Remove(removal.Item);
			_continueAnswer = [.. _continueAnswer.Where(x => x.Id != id)];
			ShowNextUp();
			var what = $"Couldn't put {ContinueWatchingRules.NameOf(removal.Dto)} back";
			SayFailed(LoadMessages.ActionFailed(what, NotDone(what, trace, SaysSilosWords)), removal); // 1.6.1 (BH-151-m2); 1.12 (B8: the review's Minor 3)
		}

		await SaveShownAs(removal.Server, removal.User); // 1.12 (silo, B8: the review's Minor 2)
	}

	/// <summary>
	/// Why a removal, a hide or its Undo didn't happen: 1.11 (silo, S4: the review's Minor 2) a request that was never sent (a pause the server
	/// asked for, no sign-in, a title it can't be named by) in this PC's words; 1.12 (silo, B8: the review's Minor 5) the server answered no
	/// (a 4xx: "refused it"), or had a problem of its own (a 5xx, its owner named); else it didn't answer, as before. The 1.12 review (Minor):
	/// those two are Silo's only (<paramref name="silo"/>); a Jellyfin server keeps 1.11.2's words exactly, whatever it answered.
	/// </summary>
	// the sign-in is Silo's own (a native one keeps Home's hides): only there do NotDone's 1.12 words apply
	private bool SaysSilosWords => HomeDismissals.Of(JellyfinClient) is not null;

	// 1.12.3 (the review's Major): Silo's next episodes in Continue watching, on a native Silo sign-in only (the same test as above); null on
	// Jellyfin and Silo-compat, whose row is the server's resume list and keeps its watched filter
	private Func<BaseItemDto, bool>? SilosNextEpisodes => HomeDismissals.Of(JellyfinClient) is not null ? ContinueWatchingRules.SilosNextEpisode : null;

	internal static string NotDone(string what, AnswerTrace trace, bool silo) => trace switch
	{
		{ Withheld: { } why } => $"{what}: {LoadMessages.NotAsked(why)}",
		_ when !silo => $"{what}: {LoadMessages.ServerName()} didn't answer", // Jellyfin: as in 1.11.2
		{ Refused: true } => $"{what}: {LoadMessages.ServerName()} refused it.",
		{ Busy: true } => ItemUserData.BusyText(what), // 1.12 bug hunt (m1): a 429 or 503 is Silo's pause, not "didn't answer"
		{ ServersFault: true } => $"{what}: {LoadMessages.ServerName()} had a problem with it just now. Try again in a minute; if it keeps happening, its owner may need to know.",
		_ => $"{what}: {LoadMessages.ServerName()} didn't answer.", // 1.12 bug hunt (m1): Silo's ends with a full stop
	};

	/// <summary>The notice's time is up (or it was closed): it goes, and the removal stays.</summary>
	public void DismissNotice(HomeNotice notice)
	{
		if (ReferenceEquals(Notice, notice))
		{
			Notice = null;
		}
	}

	private void PutBack(ContinueRemoval removal)
	{
		_takenOut.Remove(removal.Dto.Id ?? Guid.Empty);
		_continueChanges++;
		if (!ContinueItems.Contains(removal.Item))
		{
			ContinueItems.Insert(Math.Min(removal.Index, ContinueItems.Count), removal.Item);
		}

		if (!_continueAnswer.Any(x => x.Id == removal.Dto.Id))
		{
			var answer = _continueAnswer.ToList();
			// where it was among the items shown: after the one shown before it
			var before = ContinueItems.IndexOf(removal.Item) is > 0 and var at ? ContinueItems[at - 1].Dto.Id : null;
			var place = before is null ? 0 : answer.FindIndex(x => x.Id == before) + 1;
			answer.Insert(Math.Clamp(place, 0, answer.Count), removal.Dto);
			_continueAnswer = answer;
		}

		ShowNextUp();
	}

	// 1.25.1 (N-1): the load this Home's rows were read by (HomeCache.LoadBegins); a saved page read by a later one is a later Home's
	private long _rowsLoad;

	// 1.25.1 (N-1): what was taken out of Continue watching (a title) or of both rows (a show) here since the rows were read
	private readonly HashSet<Guid> _takenOut = [];

	private HomeSnapshot WithoutTakenOut(HomeSnapshot page)
	{
		bool Stays(BaseItemDto x) => x.SeriesId is not { } series || !_takenOut.Contains(series);
		return page with
		{
			ContinueItems = [.. page.ContinueItems.Where(x => Stays(x) && !(x.Id is { } id && _takenOut.Contains(id)))],
			NextUpItems = [.. page.NextUpItems.Where(Stays)],
		};
	}

	// what the page shows now is the saved page (Back to Home shows it at once; without this the removed card came back
	// until the refresh)
	/// <param name="byHand">1.25.1: something was changed here (a removal, a hide, an Undo, a play): a page this Home may not be saved over is asked again by the next visit.</param>
	/// <param name="rowsRead">1.25.1: Continue watching and Up next were just read here (a stop's reads): such a page takes both.</param>
	private async Task SaveShown(bool byHand = false, bool rowsRead = false)
	{
		var serverUrl = JellyfinClient.BaseUrl;
		var userId = JellyfinClient.UserId;
		// 1.23.11 (the Home rows hunt, m6): a Home that loaded and has no row left to save (its last card just removed) is saved as that:
		// nothing was saved, and the page saved before, with the removed card, showed again on the next visit
		if ((Snapshot() ?? (CanKeep ? EmptySnapshot() : null)) is { } shown)
		{
			var cached = await homeCache.Get(serverUrl, userId);
			if (JellyfinClient.BaseUrl == serverUrl && JellyfinClient.UserId == userId)
			{
				// 1.25.1 (N-1): the saved page is a later Home's, and this one couldn't read its rows since: it stays as it is, without what was
				// taken out here (the card would come back with the next visit)
				if (cached.Load > _rowsLoad)
				{
					if (byHand)
					{
						if (rowsRead && cached.Snapshot is { } page)
						{
							var parts = cached.UnreadParts & HomeParts.Libraries;
							await homeCache.Save(serverUrl, userId, page with { ContinueItems = shown.ContinueItems, NextUpItems = shown.NextUpItems }, cached.ChangesSeen, cached.FailedRows,
								parts == HomeParts.None ? null : cached.UnreadWhy, parts, cached.Load);
						}
						else if (_takenOut.Count > 0 && cached.Snapshot is { } later)
						{
							await homeCache.Save(serverUrl, userId, WithoutTakenOut(later), cached.ChangesSeen, cached.FailedRows, cached.UnreadWhy, cached.UnreadParts, cached.Load);
						}

						homeCache.MarkStale();
					}

					return;
				}

				WatchlistSaved(); // 1.12 (B6)
				await homeCache.Save(serverUrl, userId, shown, cached.ChangesSeen, FailedRows(), _unreadWhy, _unreadParts, _rowsLoad); // 1.14.5 (BH-1123-m1); 1.23.11 (M1): as the last load left it
			}
		}
	}

	/// <summary>
	/// Nixie 1.14.5 (BH-1123-m1; the review of wip/1145-minors, Minor 5): the rows showing their own failure line and Try again, with
	/// their places. A snapshot never keeps such a row, so they are saved beside it: Home opened again within five minutes shows them
	/// in their places (they were dropped, Try again with them) and asks only them again, not the whole page (Silo's shelves with it,
	/// on every visit, to a server that may be answering Busy).
	/// </summary>
	private List<HomeFailedRow> FailedRows() =>
		[.. RecentItems.Select((row, index) => (row, index)).Where(x => x.row.IsFailed).Select(x => new HomeFailedRow(x.row.Library, x.index))];

	/// <summary>
	/// Nixie 1.14.5 (BH-1123-m1; the review's Minor 5): a fresh saved page shown, the rows that had failed on their own go back in their
	/// places with their line and Try again, and each whose backoff is over (<see cref="HomeCache.MayAskRowAgain"/>: 15 s after a first
	/// failure, doubling, at most five minutes) is asked again as its Try again asks: its cards, or its line again. Nothing else is asked.
	/// </summary>
	private async Task ShowFailedRowsAgain(IReadOnlyList<HomeFailedRow> failedRows, string serverUrl, Guid userId)
	{
		var rows = new List<NamedQueryResult>();
		foreach (var failed in failedRows.OrderBy(x => x.Index))
		{
			if (failed.Library.Id is not { } id || RecentItems.Any(x => x.Library.Id == id))
			{
				continue;
			}

			var row = new NamedQueryResult(failed.Library) { IsLoading = false, Retry = RetryRecentRow, IsFailed = true };
			RecentItems.Insert(Math.Min(failed.Index, RecentItems.Count), row);
			rows.Add(row);
		}

		if (rows.Count == 0)
		{
			return;
		}

		RefreshHero();
		var due = rows.Where(row => homeCache.MayAskRowAgain(serverUrl, userId, row.Library.Id!.Value)).ToList();
		SmartCollectionCatalog.Log?.LogInformation("Home: {Count} \"New in\" row(s) that couldn't be read shown again from the saved page; {Due} asked again now (the rest after their wait)", rows.Count, due.Count);
		await Task.WhenAll(due.Select(RetryRecentRow));
	}

	// Seaglass 1.1.4 (interaction audit, item 4): N and C no longer play the first Next Up or Continue Watching item (a stray
	// letter started a film); they take the focus to those rows (HomePage), and Enter plays from there
	internal GlobalCommands Commands => commands;
}

// fluentfin-mpv: was a record (Library, Items); a row now exists, showing a placeholder, before its items are in
public partial class NamedQueryResult(BaseItemDto library) : ObservableObject
{
	public BaseItemDto Library { get; } = library;

	/// <summary>Seaglass 1.1.4 (UX review, fix 9): the row's title, "New in Movies" (it was "Recently Added In Movies"). 1.13 (D1): "New films", "New shows".</summary>
	public string Title => HomeNewRows.KindOf(Library) is { } merged ? HomeNewRows.TitleOf(merged) : HomeRowTitles.NewIn(CollectionNames.DisplayLibrary(Library.Name)); // 1.6 collections: a tidy library name

	// 1.13 (D1)
	/// <summary>1.13 (D1): "New films" or "New shows": every library of its kind, merged (<see cref="HomeNewRows"/>).</summary>
	public bool IsMerged => HomeNewRows.KindOf(Library) is not null;

	/// <summary>
	/// 1.13 (D1): the libraries the row is read from: its own library, or a merged row's (set by Home from the views; none yet for a merged
	/// row shown from the saved page before the views were read: <see cref="HomeViewModel.LibrariesOf"/>).
	/// </summary>
	public IReadOnlyList<BaseItemDto> Libraries { get; set; } = HomeNewRows.KindOf(library) is null ? [library] : [];

	/// <summary>1.13 (D1): every card the row's last read gave (a merged row shows its first <see cref="HomeNewRows.MergedLength"/>; See all, these).</summary>
	public IReadOnlyList<BaseItemDto>? AllItems { get; set; }
	// end 1.13 (D1)

	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> Items { get; set; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasCards))]
	public partial bool IsLoading { get; set; } = true;

	/// <summary>
	/// 1.12.3 (QOL pass 2, item 20): the row's read failed with nothing saved to show: the page shows <see cref="LineText"/> and
	/// Try again (<see cref="TryAgainCommand"/>) in its place, under its title.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasCards))]
	public partial bool IsFailed { get; set; }

	/// <summary>
	/// 1.12.3: Try again is asking. The line stays where it is (no placeholder: a second failure would make the page jump twice)
	/// and so does its button, which keeps the keyboard; a press meanwhile does nothing.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(LineText))]
	public partial bool IsRetrying { get; set; }

	/// <summary>The row's cards show: read, and not failed.</summary>
	public bool HasCards => !IsLoading && !IsFailed;

	/// <summary>1.12.3: what Nixie couldn't do, and what the user can do here (rule 11).</summary>
	public const string FailedText = "Nixie couldn't load this row just now.";

	/// <summary>1.12.3: the line while Try again asks.</summary>
	public const string RetryingText = "Asking again…";

	/// <summary>The failed line's words: <see cref="FailedText"/>, or <see cref="RetryingText"/> while Try again asks.</summary>
	public string LineText => IsRetrying ? RetryingText : FailedText;

	/// <summary>1.12.3: Try again's Narrator name, with the row's title (several rows can fail at once).</summary>
	public string TryAgainName => $"Try again: {Title}";

	/// <summary>Set by Home when the row fails: asks for it again.</summary>
	internal Func<NamedQueryResult, Task>? Retry { get; set; }

	/// <summary>
	/// 1.12.3: the line's Try again (mouse, keyboard and gamepad alike). Never disabled while it asks (a disabled button drops the
	/// keyboard): a second press then does nothing (<see cref="HomeViewModel"/>'s retry checks <see cref="IsRetrying"/>).
	/// </summary>
	[RelayCommand(AllowConcurrentExecutions = true)]
	private Task TryAgain() => Retry?.Invoke(this) ?? Task.CompletedTask;

	/// <summary>Watch-state changes Home applied to this row's cards (an answer asked for before the latest is dropped).</summary>
	internal int Changes { get; set; }
}

/// <summary>Seaglass 1.1.4: the names of Home's rows.</summary>
public static class HomeRowTitles
{
	/// <summary>A library's row of its latest items: "New in Movies"; "New" for a library with no name.</summary>
	public static string NewIn(string? library) => string.IsNullOrWhiteSpace(library) ? "New" : $"New in {library.Trim()}";
}
