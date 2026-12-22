using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Search;

/// <summary>
/// Nixie 1.5 (search): what the PC asks the server (docs/research/search.md, "The request shape Nixie uses"): one
/// <c>/Items</c> request per kind (people through <c>/Persons</c>) and <c>/Search/Hints</c>, together; the query's
/// longest word when the whole query finds nothing (the server matches one substring in the order typed: "night dead"
/// finds nothing, "night" finds Night of the Living Dead); and the shows of strongly matching episodes that did not come
/// back by name.
/// </summary>
public static class SearchRunner
{
	/// <summary>Per kind (Jellyfin 12.x asks its providers for three times this, and counts only those).</summary>
	public const int Limit = 100;

	/// <summary>/Search/Hints' one limit, over every kind.</summary>
	public const int HintLimit = 60;

	/// <summary>At most this many shows are fetched for their episodes (one request each).</summary>
	public const int ShowsForEpisodes = 6;

	/// <summary>
	/// The results page's answer. 1.21.1 (R1): null when the search failed: every kind that was asked couldn't be read, or
	/// nothing was found and the titles couldn't be read (movies, shows or episodes: so "No results. Check the spelling" is
	/// never said of a search whose titles didn't reach the server). Otherwise the results, found or none, carry the kinds
	/// that couldn't be read (<see cref="RankedResults.Failed"/>) for the page to name: with only People unread, a misspelled
	/// title is still "No results", with "People couldn't be searched" beside it. A kind the server wasn't asked for
	/// (<see cref="NotSearched"/>) is neither read nor failed.
	/// </summary>
	public static async Task<RankedResults?> Run(IJellyfinClient client, string query)
	{
		// review (m6): nothing to match ("%", "!!!"): no request (the server's LIKE would answer everything)
		if (new SearchQuery(query).IsEmpty)
		{
			return RankedResults.Empty(query);
		}

		var answers = await Ask(client, query);
		if (answers is null)
		{
			return null;
		}

		if (answers.Lists.Values.All(a => a.Count == 0) && SearchText.LongestWord(query) is { } word)
		{
			answers = await Ask(client, word) ?? answers;
		}

		var failed = answers.Failed;
		var draft = SearchRanking.Build(query, answers.Lists);
		var shown = draft.GroupOf(SearchKind.Shows)?.Strong.Concat(draft.GroupOf(SearchKind.Shows)!.Weak).Select(s => s.Item.Id).ToHashSet() ?? [];
		var missing = (draft.GroupOf(SearchKind.Episodes)?.Strong ?? [])
			.Select(e => e.Item.SeriesId)
			.OfType<Guid>()
			.Where(id => !shown.Contains(id))
			.Distinct()
			.Take(ShowsForEpisodes)
			.ToList();
		if (missing.Count == 0)
		{
			return Answer(draft, failed);
		}

		var shows = await Task.WhenAll(missing.Select(async id =>
		{
			try
			{
				return await client.GetItem(id);
			}
			catch (Exception)
			{
				return null;
			}
		}));
		// R4: the show of a matching episode couldn't be read (the clients answer null for a failed read): said, as any unread
		// kind is. It was left out with no word
		if (shows.Any(s => s is null))
		{
			failed = new HashSet<SearchKind>(failed) { SearchKind.Shows };
		}

		return Answer(SearchRanking.Build(query, answers.Lists, shows.OfType<BaseItemDto>()), failed);
	}

	/// <summary>The kinds a title is found by: nothing found with one of these unread is a failed search, never "No results".</summary>
	private static readonly SearchKind[] Titles = [SearchKind.Movies, SearchKind.Shows, SearchKind.Episodes];

	// 1.21.1 (R1): nothing found and the titles unread is a failed search, not "No results"; else the results name the unread
	// kinds (the review: with only People unread, a misspelled film title became "Couldn't search")
	private static RankedResults? Answer(RankedResults results, IReadOnlySet<SearchKind> failed) =>
		failed.Count == 0 ? results
		: results.Count == 0 && Titles.Any(failed.Contains) ? null
		: results with { Failed = [.. SearchKinds.All.Where(k => failed.Contains(k.Kind))] };

	/// <summary>The kinds' lists, and the kinds that were asked and couldn't be read.</summary>
	private sealed record Answers(Dictionary<SearchKind, IReadOnlyList<BaseItemDto>> Lists, IReadOnlySet<SearchKind> Failed);

	/// <summary>The search box's suggestions (movies and shows), with the same longest-word retry; null when the search failed.</summary>
	public static async Task<BaseItemDtoQueryResult?> Suggest(IJellyfinClient client, string query)
	{
		if (new SearchQuery(query).IsEmpty)
		{
			return new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 }; // review (m6): "No results", no request
		}

		var result = await client.Search(query);
		if (result is { Items.Count: 0 } && SearchText.LongestWord(query) is { } word)
		{
			result = await client.Search(word) ?? result;
		}

		return result;
	}

	/// <summary>
	/// Every kind on its own (people through /Persons), and /Search/Hints beside them (the second review: ranking only the
	/// first 100 of each kind can't surface a title the server never returned). The hints' items the kinds did not bring
	/// are fetched by id and added; each item once. Null when every request failed: 1.21.1 (R1) every kind that was asked
	/// (a <see cref="NotSearched"/> answer was not asked, so it can't stand for a search that worked), and the hints too.
	/// </summary>
	private static async Task<Answers?> Ask(IJellyfinClient client, string term)
	{
		var hintsTask = Try(() => client.SearchHints(term, HintLimit));
		var kindTasks = SearchKinds.All.Select(kind => Try(() => kind.Kind == SearchKind.People
			? client.SearchPeople(term, Limit)
			: client.Search(term, kind.ServerKinds, Limit))).ToArray();
		var answers = await Task.WhenAll(kindTasks);
		var hints = await hintsTask;
		var failed = SearchKinds.All.Zip(answers).Where(x => x.Second is null).Select(x => x.First.Kind).ToHashSet();
		var asked = answers.Count(a => a is not NotSearched);
		if (failed.Count > 0 && failed.Count == asked && hints is null)
		{
			return null;
		}

		var lists = SearchKinds.All.Zip(answers).ToDictionary(x => x.First.Kind, x => (x.Second?.Items ?? []).Where(i => i is not null).ToList());
		var seen = lists.Values.SelectMany(l => l).Select(i => i.Id).OfType<Guid>().ToHashSet();
		var missing = (hints?.SearchHints ?? [])
			.Where(h => SearchKinds.KindOf(h.Type) is not null)
			.Select(h => h.Id ?? h.ItemId)
			.OfType<Guid>()
			.Where(seen.Add)
			.ToList();
		if (missing.Count > 0 && await Try(() => client.GetSearchItems(missing)) is { Items: { } found })
		{
			foreach (var item in found)
			{
				if (item is not null && SearchKinds.KindOf(item.Type) is { } kind)
				{
					lists[kind].Add(item);
				}
			}
		}

		return new Answers(lists.ToDictionary(x => x.Key, x => (IReadOnlyList<BaseItemDto>)x.Value), failed);
	}

	private static async Task<T?> Try<T>(Func<Task<T?>> ask) where T : class
	{
		try
		{
			return await ask();
		}
		catch (Exception)
		{
			return null;
		}
	}
}
