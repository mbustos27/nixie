using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12 (Silo extras, B6): Discover's titles the library doesn't have. A trending collection's page (Trending, Popular, Most anticipated,
/// Box office, and Home's "Trending on this server") lists, under its cards, the titles of its lists this server doesn't have, each with "Add to
/// watchlist": Silo keeps them by TMDb id and moves each to the library's watchlist (Home's "Your watchlist" row) when the library gets it. On a
/// native Silo sign-in only (<see cref="Watchlists.Of"/>); a Jellyfin server has no such list. Matched on this PC from the lists already read
/// (nothing sent to read it); which are on the watchlist already is one read of <c>/watchlist/titles</c>, behind the cards. Only where the server
/// keeps such titles (<see cref="IWatchlist.TitleRulesAsync"/>: while it takes requests), and never to a profile with age limits (the titles carry no
/// rating to hold to them); where an add also requests the title, the line and the buttons say so, and a title on the watchlist says what taking
/// it off does to its request.
/// </summary>
public partial class CollectionViewModel
{
	/// <summary>The list's titles the library doesn't have, best place first (none on Jellyfin, or for any other collection).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(OutsideTitlesTitle))]
	public partial IReadOnlyList<OutsideTitleViewModel> OutsideTitles { get; private set; } = [];

	/// <summary>"Not on this server · 12 titles" (the section's heading and its list's name); "" with none.</summary>
	public string OutsideTitlesTitle => OutsideTitles.Count == 0 ? "" : $"{WatchlistWords.OutsideHeading} · {OutsideCount(OutsideTitles.Count)}";

	/// <summary>The section's line under its heading (it says when an add also requests the title).</summary>
	[ObservableProperty]
	public partial string OutsideTitlesWhy { get; private set; } = WatchlistWords.OutsideWhy;

	/// <summary>The section's titles and their marks are in (tests wait for it).</summary>
	public Task OutsideTitlesRead { get; private set; } = Task.CompletedTask;

	internal static string OutsideCount(int count) => count == 1 ? "1 title" : count.ToString(CultureInfo.InvariantCulture) + " titles";

	// after a Nixie collection's cards: its lists' titles the library doesn't have (a trending collection on a native Silo sign-in only)
	private void ShowOutsideTitles(NixieCollection nixie)
	{
		if (Watchlists.Of(JellyfinClient) is not { } list || TrendingServices.Collections is not { } trending || SmartCollectionServices.Index?.Current is not { } index
			|| !TrendingBuilder.PageOrder.Contains(nixie.Collection.Kind))
		{
			return;
		}

		var titles = trending.OutsideFor(index, nixie.Collection.Id);
		if (titles.Count == 0)
		{
			return;
		}

		OutsideTitlesRead = ShowOutsideTitlesAsync(list, titles);
	}

	private async Task ShowOutsideTitlesAsync(IWatchlist list, IReadOnlyList<ListedTitle> titles)
	{
		if (await OutsideTitlesOf(JellyfinClient, list, titles, ApplyOutsideRules) is not { } shown)
		{
			return;
		}

		OutsideTitlesWhy = shown.Why;
		OutsideTitles = shown.Titles;
	}

	// an add found the server's rules changed since the page came (nothing was sent): the section follows them, or goes
	private void ApplyOutsideRules(WatchlistTitleRules rules)
	{
		if (FollowRules(OutsideTitles, rules) is { } why)
		{
			OutsideTitlesWhy = why;
		}
		else
		{
			OutsideTitles = [];
		}
	}

	/// <summary>The section's titles follow the server's rules now: its line, or null when none is offered now (the section goes).</summary>
	internal static string? FollowRules(IReadOnlyList<OutsideTitleViewModel> titles, WatchlistTitleRules rules)
	{
		if (!rules.Offered)
		{
			return null;
		}

		foreach (var title in titles)
		{
			title.AlsoRequests = rules.AlsoRequests;
		}

		return rules.AlsoRequests ? WatchlistWords.OutsideWhyRequests : WatchlistWords.OutsideWhy;
	}

	/// <summary>
	/// The section's titles and its line; null where the server doesn't keep titles it lacks (requests off there, or the profile may not request:
	/// its <c>/watchlist/titles</c> would refuse every add), the profile has age limits (or they aren't known), or the rules can't be read.
	/// </summary>
	internal static async Task<(IReadOnlyList<OutsideTitleViewModel> Titles, string Why)?> OutsideTitlesOf(IJellyfinClient client, IWatchlist list, IReadOnlyList<ListedTitle> titles,
		Action<WatchlistTitleRules>? rulesChanged = null)
	{
		if (await list.TitleRulesAsync() is not { Offered: true } rules)
		{
			return null;
		}

		// those already on the watchlist show so, with their requests (a read that failed shows each as not on it: adding one again changes nothing)
		var on = (await list.ReadTitlesAsync())?.GroupBy(x => (x.Kind, x.TmdbId)).ToDictionary(x => x.Key, x => x.First()) ?? [];
		return ([.. titles.Select(x =>
		{
			var tmdb = long.Parse(x.Tmdb!, CultureInfo.InvariantCulture);
			var listed = on.GetValueOrDefault((x.Kind, tmdb));
			return new OutsideTitleViewModel(client, x.Kind, tmdb, x.Title, x.Year)
			{
				AlsoRequests = rules.AlsoRequests,
				OnWatchlist = listed is not null,
				Request = listed?.Request ?? WatchlistRequest.None,
				RulesChanged = rulesChanged,
			};
		})], rules.AlsoRequests ? WatchlistWords.OutsideWhyRequests : WatchlistWords.OutsideWhy);
	}
}

/// <summary>Nixie 1.12 (B6): one title of a list the library doesn't have, on a collection's page: its name and year, and its watchlist button.</summary>
public partial class OutsideTitleViewModel(IJellyfinClient client, ListedKind kind, long tmdbId, string title, int? year) : ObservableObject
{
	public ListedKind Kind { get; } = kind;

	public long TmdbId { get; } = tmdbId;

	public string Title { get; } = title.Trim();

	public int? Year { get; } = year;

	/// <summary>On this server an add also requests the title (Silo's <c>watchlist_requests</c>): the button says so.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ButtonText), nameof(ButtonName))]
	public partial bool AlsoRequests { get; set; }

	/// <summary>The profile's own request for it (the review's Major 1: taking it off withdraws a pending one; one sent on stays).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ButtonName), nameof(RequestNote))]
	public partial WatchlistRequest Request { get; set; }

	/// <summary>An add found the server's rules changed since the page came (nothing sent): the page follows them.</summary>
	public Action<WatchlistTitleRules>? RulesChanged { get; init; }

	/// <summary>Under the title while it's on the watchlist with a request of the profile's own: what taking it off does to it; "" otherwise.</summary>
	public string RequestNote => OnWatchlist ? WatchlistWords.RequestNote(Request) : "";

	/// <summary>"Heat (1995) · Film", as the row shows it.</summary>
	public string Text => (Year is { } y ? $"{Title} ({y.ToString(CultureInfo.InvariantCulture)})" : Title) + " · " + (Kind == ListedKind.Movie ? "Film" : "Show");

	/// <summary>On the watchlist (as far as this page knows: its read, then its own adds and removals).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ButtonText), nameof(ButtonName), nameof(Glyph), nameof(RequestNote))]
	public partial bool OnWatchlist { get; set; }

	/// <summary>A write is on its way (the button waits).</summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ToggleCommand))]
	public partial bool Busy { get; private set; }

	/// <summary>"Add to watchlist" ("Add and request" where an add requests it), or "On your watchlist" once it is (pressed again, it takes it off).</summary>
	public string ButtonText => OnWatchlist ? WatchlistWords.MarkTip : AlsoRequests ? WatchlistWords.AddAndRequest : WatchlistWords.Add;

	/// <summary>
	/// The button's name for Narrator and its tooltip: "Add Heat to your watchlist" (" and request it" there) / "Remove Heat from your watchlist", with
	/// what that does to its request (<see cref="WatchlistWords.RemoveName"/>).
	/// </summary>
	public string ButtonName => OnWatchlist ? WatchlistWords.RemoveName(Title, Request) : $"Add {Title} to your watchlist{(AlsoRequests ? " and request it" : "")}";

	/// <summary>The button's icon: a check once on it, else a plus.</summary>
	public string Glyph => OnWatchlist ? "" : "";

	private bool CanToggle => !Busy;

	/// <summary>Puts it on the watchlist, or takes it off; what Silo didn't take says why (the window's notice) and the button stays as it was.</summary>
	[RelayCommand(CanExecute = nameof(CanToggle))]
	public async Task Toggle()
	{
		var want = !OnWatchlist;
		Busy = true;
		try
		{
			// an add reads the server's rules again first (as offered: AlsoRequests); its Undo (the window's notice) puts the button back too
			// 1.23.9 (the shipped-feature review's 7): a removal reads a pending request again first; sent on since, the button says so (Request)
			if (await WatchlistActions.SetTitleAsync(Watchlists.Of(client), Kind, TmdbId, Title, want, Request, want ? AlsoRequests : null, RulesChanged, Undone,
				now => Request = now) is { } answer)
			{
				Request = want ? answer.Request : WatchlistRequest.None;
				OnWatchlist = want;
			}
		}
		finally
		{
			Busy = false;
		}
	}

	private void Undone(bool onWatchlist)
	{
		OnWatchlist = onWatchlist;
		Request = WatchlistRequest.None;
	}
}
