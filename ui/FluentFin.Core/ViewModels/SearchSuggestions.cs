using System.Globalization;
using System.Reactive.Linq;
using FluentFin.Core.Search;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Seaglass 1.1.4 (interaction audit, item 2): an item in the search box's list. The box shows <see cref="Name"/> while the
/// arrows are on it (the AutoSuggestBox's TextMemberPath), and Narrator reads <see cref="ToString"/> ("Quiet Brightwater,
/// 2019, series"): the list's items are named from it. It used to be the bare BaseItemDto, read as its type's name.
/// </summary>
public sealed record SearchSuggestion(BaseItemDto Item)
{
	public string Name => Item.Name ?? "";

	public override string ToString() => SearchLabels.For(Item);
}

/// <summary>
/// fluentfin-mpv: a row of the search box's list that is not an item: no results, or a search that failed (choosing it
/// searches again). The box keeps the query (<see cref="Name"/>) while the arrows are on it; Narrator reads the message.
/// </summary>
public sealed record SearchMessage(string Query, string Title, string Message, bool CanRetry)
{
	public string Name => Query;

	public override string ToString() => $"{Title}. {Message}";
}

/// <summary>Seaglass 1.1.4: the list's last row when it shows only some of the matches: the results page.</summary>
public sealed record SearchSeeAll(string Query, int Count)
{
	public string Name => Query;

	public string Title => $"See all {Count} results";

	public override string ToString() => $"See all {Count} results for “{Query}”";
}

/// <summary>
/// Nixie 1.13 (qol #11): a recent search, in the empty box's list (a click into the box, or Down): choosing it searches again (the results
/// page). The box shows the query while the arrows are on it; Narrator reads "Recent search: sunny".
/// </summary>
public sealed record SearchRecent(string Query)
{
	public string Name => Query;

	public override string ToString() => $"Recent search: {Query}";
}

/// <summary>Nixie 1.13 (qol #11): the recent searches' last row: forgets them all. The box stays empty while the arrows are on it.</summary>
public sealed record SearchClearRecent
{
	public const string Title = "Clear recent searches";

	public string Name => "";

	public override string ToString() => Title;
}

/// <summary>The suggestions for one query.</summary>
public sealed record SearchUpdate(string Query, IReadOnlyList<object> Suggestions)
{
	/// <summary>Seaglass 1.1.4 (review): the search was dropped (Enter, a page change, a sign-out): an empty, closed list.</summary>
	public static SearchUpdate Dropped { get; } = new("", []);

	public bool IsDropped => ReferenceEquals(this, Dropped);
}

/// <summary>What the search box does when its query is submitted (Enter, a click on a row, the search button).</summary>
public abstract record SearchAction
{
	private SearchAction()
	{
	}

	/// <summary>Opens the item; the box clears.</summary>
	public sealed record Open(BaseItemDto Item) : SearchAction;

	/// <summary>Searches again at once (a failed search's row).</summary>
	public sealed record Retry(string Query) : SearchAction;

	/// <summary>Nixie 1.13 (qol #11): the recent searches forgotten; the list closes, the keyboard stays in the box.</summary>
	public sealed record ClearRecent : SearchAction;

	/// <summary>The results page for the query, grouped by type.</summary>
	public sealed record ShowResults(string Query) : SearchAction;

	public sealed record Nothing : SearchAction;
}

/// <summary>
/// fluentfin-mpv: the title bar's search (docs/research/ux-review.md S1, S2): results, "no results", or a failure with a
/// way to try again, instead of an empty list; and only the newest query's answer, never an older one that came back late.
/// Seaglass 1.1.4 (interaction audit, item 2): conventional: the arrows only move through the list (choosing a row puts its
/// name in the box and opens nothing), Enter on a row opens it, Enter on the text opens the results page.
/// </summary>
public static class SearchSuggestions
{
	/// <summary>How many items the list shows (layout audit: 5-6); more matches add a "See all" row (the results page has them all).</summary>
	public const int Shown = 6;

	/// <summary>
	/// Typed queries are searched once the typing pauses for <paramref name="quiet"/>; queries in <paramref name="now"/>
	/// (choosing "try again") at once, and they drop a typed query still waiting for its pause. A newer query drops the answer
	/// of any older one still running. Seaglass 1.1.4 (review): a signal in <paramref name="drop"/> (Enter, a page change, a
	/// sign-out) goes through the same pause at once: a typed query still waiting is dropped, the answer of one still running
	/// is never shown (a slow search used to open its list over the results page Enter had opened), the list is emptied
	/// (<see cref="SearchUpdate.Dropped"/>), and the last typed query is forgotten, so typing it again searches again.
	/// </summary>
	public static IObservable<SearchUpdate> Pipeline(IObservable<string> typed, IObservable<string> now, Func<string, Task<BaseItemDtoQueryResult?>> search, TimeSpan quiet, IObservable<System.Reactive.Unit>? drop = null) =>
		typed.Select(query => (string?)query)
			.Merge((drop ?? Observable.Never<System.Reactive.Unit>()).Select(_ => (string?)null))
			.DistinctUntilChanged()
			.Select(query => (Query: query, Wait: query is null ? TimeSpan.Zero : quiet))
			.Merge(now.Select(query => (Query: (string?)query, Wait: TimeSpan.Zero)))
			.Throttle(x => Observable.Timer(x.Wait))
			.Select(x => x.Query is not { } query
				? Observable.Return(SearchUpdate.Dropped)
				: Observable.FromAsync(() => search(query))
					.Catch((Exception _) => Observable.Return<BaseItemDtoQueryResult?>(null))
					.Select(result => new SearchUpdate(query, For(query, result))))
			.Switch();

	/// <summary>What the list shows for a query's answer (null = the search failed).</summary>
	public static IReadOnlyList<object> For(string query, BaseItemDtoQueryResult? result)
	{
		if (result is null)
		{
			return [new SearchMessage(query, FailedTitle, "Choose this to try again.", CanRetry: true)];
		}

		// Nixie 1.5 (search): ranked as the results page ranks (FluentFin.Core.Search): strong matches first, and the weak
		// ones only when nothing matches strongly; the server's order was shown as it came
		var ranked = SearchRanking.Suggest(query, result.Items);
		if (ranked.Count == 0)
		{
			return [new SearchMessage(query, $"No results for “{query}”", "Check the spelling, or try fewer words.", CanRetry: false)];
		}

		List<object> rows = [.. ranked.Take(Shown).Select(x => new SearchSuggestion(x))];
		var all = result.Items!.Count(x => SearchKinds.KindOf(x.Type) is not null);
		if (all > rows.Count)
		{
			rows.Add(new SearchSeeAll(query, all));
		}

		return rows;
	}

	/// <summary>Seaglass 1.1.4 (layout audit, item 10): a failed search, in plain words (it named the server by its address).</summary>
	public const string FailedTitle = "Can't search right now";

	/// <summary>
	/// The query was submitted: with a row chosen (Enter on it, or a click), that row's action; with none, the results page
	/// for the text. A "no results" row and an empty box do nothing.
	/// </summary>
	public static SearchAction OnSubmitted(object? chosen, string? text) => chosen switch
	{
		SearchSuggestion suggestion => new SearchAction.Open(suggestion.Item),
		BaseItemDto item => new SearchAction.Open(item),
		SearchMessage { CanRetry: true } failed => new SearchAction.Retry(failed.Query),
		SearchSeeAll all => new SearchAction.ShowResults(all.Query),
		SearchRecent recent => new SearchAction.ShowResults(recent.Query), // 1.13 (qol #11)
		SearchClearRecent => new SearchAction.ClearRecent(),
		null when !string.IsNullOrWhiteSpace(text) => new SearchAction.ShowResults(text.Trim()),
		_ => new SearchAction.Nothing(),
	};
}

/// <summary>Seaglass 1.1.4: what Narrator reads for a search result: its name, its year, what it is.</summary>
public static class SearchLabels
{
	public static string For(BaseItemDto item)
	{
		List<string> parts = [];
		void Add(string? part)
		{
			if (!string.IsNullOrWhiteSpace(part))
			{
				parts.Add(part.Trim());
			}
		}

		Add(item.Type == BaseItemDto_Type.Episode && !string.IsNullOrWhiteSpace(item.SeriesName) ? $"{item.SeriesName.Trim()}: {item.Name}" : item.Name);
		Add(item.ProductionYear?.ToString(CultureInfo.InvariantCulture));
		Add(Kind(item.Type));
		return string.Join(", ", parts);
	}

	/// <summary>The type in words ("movie", "show"), as Narrator reads it; null for a type the search does not return.</summary>
	public static string? Kind(BaseItemDto_Type? type) => type switch
	{
		BaseItemDto_Type.Movie => "movie",
		BaseItemDto_Type.Series => "show",
		BaseItemDto_Type.Episode => "episode",
		BaseItemDto_Type.Person => "person",
		BaseItemDto_Type.BoxSet => "collection",
		// 1.5.1 fixes (BH-150-m7)
		BaseItemDto_Type.Video => "video",
		BaseItemDto_Type.MusicVideo => "music video",
		_ => null,
	};

	/// <summary>
	/// Seaglass 1.1.4 (layout audit, item 10): the type under a suggestion ("Show", "Movie"); it showed the raw kind
	/// ("Series", and a collection would read "BoxSet").
	/// </summary>
	public static string KindTitle(BaseItemDto_Type? type) => Kind(type) is { Length: > 0 } kind ? char.ToUpperInvariant(kind[0]) + kind[1..] : "";
}
