using System.Text.Json;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (qol #11, the QOL pass of 2026-12-07): the searches a user ran, newest first, kept on this PC per server and user
/// (<see cref="KeptChoices"/>, view <see cref="View"/>), so the empty search box offers them again (a click into it, or Down) with
/// "Clear recent searches" under them. A search is kept when it is run: Enter on its words, See all, a recent search chosen again, or a
/// title opened from its suggestions (the words typed). The same words in another case are one search (the newest kept). Nothing is
/// sent anywhere; Clear forgets them all.
/// </summary>
public static class RecentSearches
{
	public const string View = "search:recent";

	/// <summary>How many are offered (the newest).</summary>
	public const int Most = 8;

	/// <summary>Words longer than this are kept cut to it (a pasted paragraph is not a search to offer again).</summary>
	public const int LongestKept = 100;

	public static IReadOnlyList<string> Read(ILocalSettingsService? settings, string? serverUrl, Guid user) =>
		Decode(KeptChoices.Read(settings, serverUrl, user, View));

	/// <summary>Keeps <paramref name="query"/> as the newest; the list as it is now.</summary>
	public static IReadOnlyList<string> Add(ILocalSettingsService? settings, string? serverUrl, Guid user, string? query)
	{
		var list = With(Read(settings, serverUrl, user), query);
		KeptChoices.Save(settings, serverUrl, user, View, Encode(list));
		return list;
	}

	public static void Clear(ILocalSettingsService? settings, string? serverUrl, Guid user) => KeptChoices.Save(settings, serverUrl, user, View, null);

	/// <summary>The list with <paramref name="query"/> first: trimmed, once (any case), at most <see cref="Most"/>; blank words change nothing.</summary>
	public static IReadOnlyList<string> With(IReadOnlyList<string> list, string? query)
	{
		var words = Clean(query);
		if (words is null)
		{
			return list;
		}

		return [.. list.Where(x => !string.Equals(x, words, StringComparison.CurrentCultureIgnoreCase)).Prepend(words).Take(Most)];
	}

	/// <summary>The empty box's list: the recent searches, then Clear; none when there are none.</summary>
	public static IReadOnlyList<object> Rows(IReadOnlyList<string> list) =>
		list.Count == 0 ? [] : [.. list.Select(q => (object)new SearchRecent(q)), new SearchClearRecent()];

	public static string? Encode(IReadOnlyList<string> list) => list.Count == 0 ? null : JsonSerializer.Serialize(list);

	/// <summary>A kept value read back; none for nothing, or a value that can't be read.</summary>
	public static IReadOnlyList<string> Decode(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return [];
		}

		try
		{
			var read = JsonSerializer.Deserialize<string?[]>(text) ?? [];
			IReadOnlyList<string> list = [];
			foreach (var item in Enumerable.Reverse(read))
			{
				list = With(list, item);
			}

			return list;
		}
		catch (JsonException)
		{
			return [];
		}
	}

	private static string? Clean(string? query)
	{
		var words = string.Join(' ', (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		return words.Length == 0 ? null : words.Length > LongestKept ? words[..LongestKept].TrimEnd() : words;
	}
}
