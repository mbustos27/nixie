using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Text;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Seaglass 1.1.4 (UX review, fixes 9 and 16): what the Library's bar says (the sort in use, the filters on, the count) and
/// its A-Z jump, apart from the page so they can be tested.
/// </summary>
public static class LibraryBrowse
{
	/// <summary>The sort's name, as its menu says it. Nixie 1.4.0 (the UX review's item 8): the name sort is "Title".</summary>
	public static string SortName(ItemSortBy sortBy) => sortBy switch
	{
		MyRating => "My rating", // 1.12 (silo, B4)
		ItemSortBy.Name => "Title",
		ItemSortBy.CommunityRating => "Community rating",
		ItemSortBy.CriticRating => "Critic rating",
		ItemSortBy.DateCreated => "Date added",
		ItemSortBy.DatePlayed => "Date played",
		ItemSortBy.PlayCount => "Play count",
		ItemSortBy.PremiereDate => "Release date",
		ItemSortBy.Runtime => "Runtime",
		WatchlistOrder => Services.WatchlistWords.Sort, // 1.12 (B6)
		_ => sortBy.ToString(),
	};

	/// <summary>
	/// Nixie 1.12 (Silo extras, B6): "Added to watchlist", a key of Nixie's own (no server sorts by it: the library sorts on this PC, and this value
	/// is never sent). Offered on a Silo sign-in only (<see cref="SortKeysWith"/>): the titles on the watchlist by when each was added, then the rest.
	/// </summary>
	public const ItemSortBy WatchlistOrder = (ItemSortBy)0x5712;

	/// <summary>The keys the Sort menu offers, in its order.</summary>
	public static IReadOnlyList<ItemSortBy> SortKeys { get; } =
	[
		ItemSortBy.Name, ItemSortBy.DateCreated, ItemSortBy.PremiereDate, ItemSortBy.CommunityRating, ItemSortBy.CriticRating,
		ItemSortBy.DatePlayed, ItemSortBy.PlayCount, ItemSortBy.Runtime,
	];

	/// <summary>
	/// Nixie 1.12 (silo, B4): "My rating", the user's own stars (the Journal's, Silo's on a native Silo sign-in), offered after the others
	/// only where the server keeps ratings (<see cref="Journal.IMyRatings.Offered"/>). Nixie's own sort, sorted on this PC: it is kept under a
	/// key of the SDK's no sort here uses (a server is never asked to sort by it; <see cref="Services.SiloPager"/>'s sorts don't map it).
	/// </summary>
	public const ItemSortBy MyRating = ItemSortBy.IsFavoriteOrLiked;

	/// <summary>
	/// Nixie 1.12: the keys of a Sort menu: B6's watchlist key (a Silo sign-in) after Date added, B4's "My rating" last when it is offered.
	/// </summary>
	/// <remarks>
	/// Nixie 1.23.10 (the Libraries review's Major 3): without <paramref name="plays"/> (a server whose cards carry no last play and no
	/// play count: native Silo), no "Date played" and no "Play count": a sort the cards can't be put in isn't offered.
	/// </remarks>
	public static IReadOnlyList<ItemSortBy> SortKeysWith(bool watchlist = false, bool myRating = false, bool plays = true)
	{
		IReadOnlyList<ItemSortBy> keys = watchlist ? [.. SortKeys.Take(2), WatchlistOrder, .. SortKeys.Skip(2)] : SortKeys;
		keys = plays ? keys : [.. keys.Where(x => x is not (ItemSortBy.DatePlayed or ItemSortBy.PlayCount))];
		return myRating ? [.. keys, MyRating] : keys;
	}

	/// <summary>
	/// Nixie 1.4.0 (the UX review's X5, item 8): the direction a key opens in: titles A to Z, the shortest first, and every
	/// date, rating and play count newest, highest or most first (Date added opened oldest first).
	/// </summary>
	public static SortOrder NaturalOrder(ItemSortBy sortBy) => sortBy switch
	{
		ItemSortBy.Name or ItemSortBy.Runtime => SortOrder.Ascending,
		_ => SortOrder.Descending,
	};

	/// <summary>The direction in words, for the key: "A to Z", "newest first", "highest first", "most played first", "shortest first".</summary>
	public static string DirectionWords(ItemSortBy sortBy, SortOrder order)
	{
		var descending = order == SortOrder.Descending;
		return sortBy switch
		{
			ItemSortBy.Name => descending ? "Z to A" : "A to Z",
			ItemSortBy.DateCreated or ItemSortBy.DatePlayed or ItemSortBy.PremiereDate or WatchlistOrder => descending ? "newest first" : "oldest first", // 1.12 (B6)
			ItemSortBy.CommunityRating or ItemSortBy.CriticRating or MyRating => descending ? "highest first" : "lowest first",
			ItemSortBy.PlayCount => descending ? "most played first" : "least played first",
			ItemSortBy.Runtime => descending ? "longest first" : "shortest first",
			_ => descending ? "descending" : "ascending",
		};
	}

	/// <summary>The words of the other direction ("Z to A" for "A to Z").</summary>
	public static string OtherDirectionWords(ItemSortBy sortBy, SortOrder order) =>
		DirectionWords(sortBy, order == SortOrder.Descending ? SortOrder.Ascending : SortOrder.Descending);

	/// <summary>What the Sort button shows in every theme: "Title · A to Z", "Date added · newest first".</summary>
	public static string SortText(ItemSortBy sortBy, SortOrder order) => $"{SortName(sortBy)} · {DirectionWords(sortBy, order)}";

	/// <summary>
	/// What Narrator hears for the Sort button: the words it shows first (WCAG 2.5.3, label in name), then what it is:
	/// "Title, A to Z, Sort".
	/// </summary>
	public static string SortButtonName(ItemSortBy sortBy, SortOrder order) => $"{SortName(sortBy)}, {DirectionWords(sortBy, order)}, Sort";

	/// <summary>The direction button for Narrator, what it is and what a click does: "A to Z, switch to Z to A".</summary>
	public static string SortOrderButtonName(ItemSortBy sortBy, SortOrder order) =>
		$"{Capital(DirectionWords(sortBy, order))}, switch to {OtherDirectionWords(sortBy, order)}";

	private static string Capital(string words) => words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];

	/// <summary>The arrow beside the sort's name: up for ascending, down for descending (Segoe Fluent Icons).</summary>
	public static string SortGlyph(SortOrder order) => order == SortOrder.Descending ? "" : "";

	/// <summary>The filters on: Unwatched, Favorites, a preset's titles, and every genre, tag, year and rating picked counts one.</summary>
	public static int ActiveFilters(LibraryFilter filter) =>
		(filter.Unwatched ? 1 : 0) + (filter.Favorites ? 1 : 0) + (filter.Preset is null ? 0 : 1) + (filter.Watchlist ? 1 : 0) + FilterCount(filter); // 1.12 (B6): the watchlist

	/// <summary>1.6 colpage (LB3): Filter's own count: the genres, tags, years and ratings picked in it (the switches have their own place).</summary>
	public static int FilterCount(LibraryFilter filter) => filter.Genres.Count + filter.Tags.Count + filter.Years.Count + filter.OfficialRatings.Count;

	/// <summary>The Filter button's words: "Filter", or "Filter (2)" with two on.</summary>
	public static string FilterText(int active) => active > 0 ? $"Filter ({active})" : "Filter";

	/// <summary>Below this window width (DIPs) the library toolbar is compact (<see cref="CompactToolbar"/>).</summary>
	public const double CompactToolbarBelow = 720;

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-m2): in a window under <see cref="CompactToolbarBelow"/> wide, Sort shows its icon alone
	/// (its name and tooltip still say the order) and Filter gives up its least width, so Sort, its direction, Filter and View all
	/// fit beside the library's title. At 500 px Filter was cut at the window's edge and View was gone, with no way to them.
	/// </summary>
	public static bool CompactToolbar(double windowWidth) => windowWidth > 0 && windowWidth < CompactToolbarBelow;

	/// <summary>
	/// What Narrator hears for the Filter button: "Filter (2 on)". 1.5 (the button review's L25): it starts with the words the
	/// button shows ("Filter (2)"), so a speech user can say what they see.
	/// </summary>
	public static string FilterButtonName(int active) => active switch
	{
		0 => "Filter (none on)",
		_ => $"Filter ({active} on)",
	};

	/// <summary>"368 movies", "1 show", "12 of 368 movies" when filters hide some.</summary>
	public static string CountText(int shown, int total, BaseItemDto_CollectionType? collection)
	{
		var (one, many) = Words(collection);
		return shown == total
			? $"{total:N0} {(total == 1 ? one : many)}"
			: $"{shown:N0} of {total:N0} {(total == 1 ? one : many)}";
	}

	private static (string One, string Many) Words(BaseItemDto_CollectionType? collection) => collection switch
	{
		BaseItemDto_CollectionType.Movies => ("movie", "movies"),
		BaseItemDto_CollectionType.Tvshows => ("show", "shows"),
		_ => ("item", "items"),
	};

	/// <summary>Nixie 1.4.1 (big libraries): while the rest loads: "Loading… 1,200 of 25,842 movies".</summary>
	public static string LoadingText(int loaded, int total, BaseItemDto_CollectionType? collection)
	{
		var (one, many) = Words(collection);
		return $"Loading… {loaded:N0} of {total:N0} {(total == 1 ? one : many)}";
	}

	/// <summary>Nixie 1.4.1: a page failed every try: "1,200 of 25,842 movies · the rest didn't load".</summary>
	/// <param name="wait">Nixie 1.23.11: the pause the server asked for that still runs (<see cref="WaitWords"/>), said after it; null: none.</param>
	public static string StoppedText(int loaded, int total, BaseItemDto_CollectionType? collection, string? wait = null)
	{
		var (one, many) = Words(collection);
		var why = wait is null ? "" : $" · {wait}";
		if (total <= loaded)
		{
			// 1.23.10: the server gave no count (or one already passed): how many are in, and that it isn't all
			return $"{loaded:N0} {(loaded == 1 ? one : many)} · the rest didn't load{why}";
		}

		return $"{loaded:N0} of {total:N0} {(total == 1 ? one : many)} · the rest didn't load{why}";
	}

	/// <summary>
	/// Nixie 1.23.11 (1.23.10's known issue: a long wait asked by the server looks like a load that is stuck): the pause the server asked
	/// for, <paramref name="left"/> of it from <paramref name="now"/>: "Silo asked Nixie to wait a moment" up to a minute, else until
	/// when, by this PC's clock ("… to wait until 4:36 PM": the minute after it ends, so the read never goes on later than said).
	/// </summary>
	public static string WaitWords(string server, TimeSpan left, DateTimeOffset now, System.Globalization.CultureInfo? culture = null)
	{
		var who = server == "the server" ? "The server" : server;
		if (left <= TimeSpan.FromMinutes(1))
		{
			return $"{who} asked {AppIdentity.Name} to wait a moment";
		}

		var until = (now + left).ToLocalTime();
		until = until.AddTicks(-(until.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(until.Ticks % TimeSpan.TicksPerMinute == 0 ? 0 : 1);
		// (a pause can be held into the next day: the time alone would read as today's)
		var day = until.Date == now.ToLocalTime().Date ? "" : until.Date == now.ToLocalTime().Date.AddDays(1) ? " tomorrow" : $" on {until.ToString("dddd", culture ?? System.Globalization.CultureInfo.CurrentCulture)}";
		return $"{who} asked {AppIdentity.Name} to wait until {until.ToString("t", culture ?? System.Globalization.CultureInfo.CurrentCulture)}{day}";
	}

	/// <summary>Nixie 1.23.11: while a pause is waited out: "Silo asked Nixie to wait until 4:36 PM · 1,200 of 25,842 movies so far".</summary>
	public static string WaitingText(string wait, int loaded, int total, BaseItemDto_CollectionType? collection)
	{
		var (one, many) = Words(collection);
		return $"{wait} · {loaded:N0} of {total:N0} {(total == 1 ? one : many)} so far";
	}

	/// <summary>
	/// Nixie 1.4.1: filters on over a library not all in: "12 of 1,200 movies so far" while it loads, "12 of 1,200 loaded
	/// movies" when it stopped.
	/// </summary>
	public static string PartCountText(int shown, int loaded, BaseItemDto_CollectionType? collection, bool loading)
	{
		var (one, many) = Words(collection);
		var words = loaded == 1 ? one : many;
		return loading ? $"{shown:N0} of {loaded:N0} {words} so far" : $"{shown:N0} of {loaded:N0} loaded {words}";
	}

	/// <summary>Nixie 1.4.0 (item 2): the applied-filter row's count line: "Showing 223 of 320 movies".</summary>
	public static string ShowingText(int shown, int total, BaseItemDto_CollectionType? collection) => $"Showing {CountText(shown, total, collection)}";

	/// <summary>
	/// Nixie 1.4.0 (item 13): the A to Z shows from this many titles shown; under it the grid is one or two screens, where a
	/// jump list only costs room (Microsoft's semantic zoom guidance; the UX review's X16: it showed for a six-film collection).
	/// </summary>
	public const int LettersFrom = 48;

	/// <summary>
	/// Nixie 1.4.0 (item 13, large libraries): where the view is: "M · 324 of 1,000" (the letter of the first title in view,
	/// sorted by title), else "324 of 1,000"; <paramref name="index"/> counts from 0.
	/// </summary>
	public static string PositionText(string? letter, int index, int total)
	{
		if (total <= 0 || index < 0)
		{
			return "";
		}

		var place = $"{Math.Min(index + 1, total):N0} of {total:N0}";
		return string.IsNullOrEmpty(letter) ? place : $"{letter} · {place}";
	}

	/// <summary>
	/// Nixie 1.4.0 (item 4, type-to-jump): the first title, from <paramref name="from"/> on and round, whose sort name or name
	/// starts with what was typed (any case, accents ignored), else null.
	/// </summary>
	public static int? TypeAhead(IReadOnlyList<BaseItemViewModel> items, string typed, int from = 0)
	{
		if (items.Count == 0 || string.IsNullOrWhiteSpace(typed))
		{
			return null;
		}

		var compare = CultureInfo.CurrentCulture.CompareInfo;
		const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
		var start = Math.Clamp(from, 0, items.Count - 1);
		for (var i = 0; i < items.Count; i++)
		{
			var item = items[(start + i) % items.Count];
			if (compare.IsPrefix(SortKey(item).TrimStart(), typed, options) || compare.IsPrefix((item.Name ?? "").TrimStart(), typed, options))
			{
				return (start + i) % items.Count;
			}
		}

		return null;
	}

	/// <summary>
	/// Nixie 1.4.0 (item 13): the A to Z in every theme: # and A to Z always, in one shape (a letter no title starts with is
	/// dimmed, skipped by the arrows and silent to Narrator), then any other key the titles have (Б, 漢).
	/// </summary>
	/// <summary>
	/// Nixie 1.4.0 integration (the big-library stream with the A to Z): the tiles of <paramref name="letters"/> set into the
	/// existing <paramref name="tiles"/> when they are the same letters in the same order (every page of a big library moved
	/// the jumps and made the tiles anew, so the keyboard on a letter fell out of the A to Z each time); false when the
	/// letters themselves changed, and the tiles must be made anew.
	/// </summary>
	public static bool UpdateTiles(IReadOnlyList<LetterTile> tiles, IReadOnlyList<LetterJump> letters)
	{
		var fresh = Tiles(letters);
		if (fresh.Count != tiles.Count || !fresh.Select(t => t.Letter).SequenceEqual(tiles.Select(t => t.Letter)))
		{
			return false;
		}

		for (var i = 0; i < tiles.Count; i++)
		{
			tiles[i].Jump = fresh[i].Jump;
			tiles[i].Position = fresh[i].Position;
			tiles[i].Size = fresh[i].Size;
		}

		return true;
	}

	public static IReadOnlyList<LetterTile> Tiles(IReadOnlyList<LetterJump> letters)
	{
		var byLetter = letters.ToDictionary(l => l.Letter, StringComparer.OrdinalIgnoreCase);
		var tiles = new List<LetterTile>();
		foreach (var letter in "#ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c => c.ToString()))
		{
			tiles.Add(new LetterTile(letter, byLetter.GetValueOrDefault(letter)));
			byLetter.Remove(letter);
		}

		tiles.AddRange(letters.Where(l => byLetter.ContainsKey(l.Letter)).Select(l => new LetterTile(l.Letter, l)));
		var reachable = tiles.Where(t => t.HasTitles).ToList();
		foreach (var tile in reachable)
		{
			tile.Position = reachable.IndexOf(tile) + 1;
			tile.Size = reachable.Count;
		}

		return tiles;
	}

	/// <summary>
	/// The A-Z key of a title (the review, item 6): its first letter without accents (Éclair: E), the Latin letters that do
	/// not come apart under Unicode folded by hand (Ł: L, Ø: O, Æ: A, ß: S...); a letter of another cased script (Cyrillic,
	/// Greek, Armenian) is its own key in capitals (Брат: Б); a script without capitals has one key for all its titles
	/// (Chinese, Japanese kana, Korean, Arabic, Hebrew, Thai, Devanagari: 漢, あ, 한, ع, א, ก, अ); a number or a sign is "#".
	/// </summary>
	/// <summary>
	/// Nixie 1.3.1 (the UX review's CL-M6): what a title sorts and files under: Jellyfin's SortName ("Matrix" for "The
	/// Matrix"; the server's own rules and the user's forced sort name), else its name.
	/// </summary>
	public static string SortKey(BaseItemViewModel item) => string.IsNullOrWhiteSpace(item.SortName) ? item.Name ?? "" : item.SortName;

	public static string LetterOf(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return "#";
		}

		// Nixie 1.12.5 (the 35 s freeze after a sort on a 191,000-title server): a title that starts with an ASCII character, almost
		// every one, without normalizing it (a string made for each title each time the A to Z or the letter tags were made); the
		// same answer as the full way below (an ASCII character is its own decomposition)
		var first = name.AsSpan().TrimStart()[0];
		if (first < 0x80)
		{
			return first is >= 'a' and <= 'z' ? AsciiLetters[first - 'a'] : first is >= 'A' and <= 'Z' ? AsciiLetters[first - 'A'] : "#";
		}

		foreach (var rune in name.Trim().Normalize(NormalizationForm.FormD).EnumerateRunes())
		{
			var category = Rune.GetUnicodeCategory(rune);
			if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
			{
				continue;
			}

			if (!Rune.IsLetter(rune))
			{
				return "#";
			}

			var upper = Rune.ToUpperInvariant(rune);
			if (upper.Value is >= 'A' and <= 'Z')
			{
				return ((char)upper.Value).ToString();
			}

			if (LatinFolds.TryGetValue(upper.Value, out var folded))
			{
				return folded;
			}

			if (ScriptKey(rune.Value) is { } script)
			{
				return script;
			}

			// a cased letter of another script: its capital; a caseless one of a script not listed: itself
			return upper.ToString();
		}

		return "#";
	}

	// Nixie 1.12.5: A to Z, one string each
	private static readonly string[] AsciiLetters = [.. Enumerable.Range('A', 26).Select(c => ((char)c).ToString())];

	// Latin letters with no decomposition to a base letter
	private static readonly Dictionary<int, string> LatinFolds = new()
	{
		['Ł'] = "L", ['Ŀ'] = "L", ['Ø'] = "O", ['Œ'] = "O", ['Æ'] = "A", ['Đ'] = "D", ['Ð'] = "D", ['Þ'] = "T", ['Ŧ'] = "T",
		['Ħ'] = "H", ['Ŋ'] = "N", ['ẞ'] = "S", ['ß'] = "S", ['ı'] = "I", ['Ɨ'] = "I", ['ĸ'] = "K", ['Ƒ'] = "F", ['Ʒ'] = "Z",
	};

	// one key for every title of a script without capitals (they sort together, and a key per character would be hundreds)
	private static string? ScriptKey(int c) => c switch
	{
		>= 0x3040 and <= 0x30FF or >= 0x31F0 and <= 0x31FF or >= 0xFF66 and <= 0xFF9F => "あ",           // kana: あ
		>= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF => "漢", // Han: 漢
		>= 0xAC00 and <= 0xD7AF or >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F => "한",           // Hangul: 한
		>= 0x0600 and <= 0x06FF or >= 0x0750 and <= 0x077F => "ع",                                      // Arabic: ع
		>= 0x0590 and <= 0x05FF => "א",                                                                // Hebrew: א
		>= 0x0E00 and <= 0x0E7F => "ก",                                                                // Thai: ก
		>= 0x0900 and <= 0x097F => "अ",                                                                // Devanagari: अ
		_ => null,
	};

	/// <summary>
	/// The A-Z jump of a list in its order (the library sorted by name, filtered): each key that some title has, once, in
	/// the order the list meets them, with the place of its first title, and of the first title of every later run of it
	/// (a key whose titles the sort does not keep together: the letter steps through them).
	/// </summary>
	public static IReadOnlyList<LetterJump> Letters(IEnumerable<string?> sortedNames)
	{
		var runs = new Dictionary<string, List<int>>();
		var order = new List<string>();
		string? previous = null;
		var index = 0;
		foreach (var name in sortedNames)
		{
			var letter = LetterOf(name);
			if (!runs.TryGetValue(letter, out var starts))
			{
				runs[letter] = starts = [];
				order.Add(letter);
			}

			if (letter != previous)
			{
				starts.Add(index);
			}

			previous = letter;
			index++;
		}

		return [.. order.Select(letter => new LetterJump(letter, runs[letter][0]) { Runs = [.. runs[letter]] })];
	}
}

/// <summary>Seaglass 1.1.4: one button of the Library's A-Z jump: the letter and where its first title is in the library.</summary>
public sealed record LetterJump(string Letter, int Index)
{
	/// <summary>Where each run of titles with this key starts (the first is <see cref="Index"/>): pressed again, the letter goes on to the next.</summary>
	public IReadOnlyList<int> Runs { get; init; } = [Index];

	/// <summary>What Narrator hears: "Jump to M", "Jump to titles that start with a number or a sign".</summary>
	public string Name => Letter == "#" ? "Jump to titles that start with a number or a sign" : $"Jump to {Letter}";

	public bool Equals(LetterJump? other) => other is not null && Letter == other.Letter && Index == other.Index && Runs.SequenceEqual(other.Runs);

	public override int GetHashCode() => HashCode.Combine(Letter, Index, Runs.Count);
}

/// <summary>
/// Nixie 1.14.5: <see cref="LibraryBrowse.Letters"/> of a list kept as the list changes, read again only from the first place that
/// changed: a big library's page goes in after the titles in, so only its own titles are read (every title, every page, took the window
/// up to 50 ms a page at 190,000 titles). The same jumps as <see cref="LibraryBrowse.Letters"/> of the whole list.
/// </summary>
public sealed class LetterRuns
{
	private readonly Dictionary<string, List<int>> _runs = [];
	private readonly List<string> _order = [];
	private IReadOnlyList<LetterJump> _jumps = [];
	private string? _previous;
	private int _read;

	/// <summary>How many of the list's titles were read (the tests' measure of the work).</summary>
	internal long TitlesRead { get; private set; }

	/// <summary>Everything forgotten: the next <see cref="Update{T}"/> reads the whole list.</summary>
	public void Clear()
	{
		_runs.Clear();
		_order.Clear();
		_jumps = [];
		_previous = null;
		_read = 0;
	}

	/// <summary>
	/// The jumps of <paramref name="list"/>, whose titles before <paramref name="changedFrom"/> are those read last time (in their places):
	/// the rest are read again. The same list as last time when no jump changed.
	/// </summary>
	public IReadOnlyList<LetterJump> Update<T>(IReadOnlyList<T> list, Func<T, string?> name, int changedFrom)
	{
		var from = Math.Clamp(changedFrom, 0, Math.Min(_read, list.Count));
		var changed = false;
		if (from < _read)
		{
			changed = Forget(from);
			_previous = from == 0 ? null : LibraryBrowse.LetterOf(name(list[from - 1]));
		}

		for (var index = from; index < list.Count; index++)
		{
			var letter = LibraryBrowse.LetterOf(name(list[index]));
			if (!_runs.TryGetValue(letter, out var starts))
			{
				_runs[letter] = starts = [];
				_order.Add(letter);
			}

			if (letter != _previous)
			{
				starts.Add(index);
				changed = true;
			}

			_previous = letter;
		}

		TitlesRead += list.Count - from;
		_read = list.Count;
		if (changed)
		{
			_jumps = [.. _order.Select(letter => new LetterJump(letter, _runs[letter][0]) { Runs = [.. _runs[letter]] })];
		}

		return _jumps;
	}

	// the runs that start at from or after: a letter left with none goes (its first title was after from: one of the last in _order)
	private bool Forget(int from)
	{
		var changed = false;
		for (var i = _order.Count - 1; i >= 0; i--)
		{
			var starts = _runs[_order[i]];
			var keep = starts.Count;
			while (keep > 0 && starts[keep - 1] >= from)
			{
				keep--;
			}

			if (keep == starts.Count)
			{
				continue;
			}

			changed = true;
			if (keep == 0)
			{
				_runs.Remove(_order[i]);
				_order.RemoveAt(i);
			}
			else
			{
				starts.RemoveRange(keep, starts.Count - keep);
			}
		}

		return changed;
	}
}

/// <summary>
/// Seaglass 1.1.4: where the user was in a library when they left it for an item (the sort, the filters, the card), so Back
/// puts them there again. Kept for the session, per user and library.
/// </summary>
public sealed record LibraryPlace(ItemSortBy SortBy, SortOrder Order, IReadOnlyList<string> Genres, IReadOnlyList<string> Tags,
	IReadOnlyList<string> Years, IReadOnlyList<string> OfficialRatings, Guid? ItemId, double Offset = 0, bool Unwatched = false, bool Favorites = false,
	bool Watchlist = false, // 1.12 (B6): the watchlist filter
	bool ForYou = false); // Nixie 1.13 (D2): For you's rows were shown (Back and R show them again)

public static class LibraryPlaces
{
	private const int Kept = 16;
	private static readonly Lock s_lock = new();
	private static readonly List<(Guid User, Guid Library, LibraryPlace Place)> s_places = [];

	public static void Remember(Guid user, Guid library, LibraryPlace place)
	{
		lock (s_lock)
		{
			s_places.RemoveAll(x => x.User == user && x.Library == library);
			s_places.Add((user, library, place));
			if (s_places.Count > Kept)
			{
				s_places.RemoveAt(0);
			}
		}
	}

	public static LibraryPlace? Recall(Guid user, Guid library)
	{
		lock (s_lock)
		{
			return s_places.LastOrDefault(x => x.User == user && x.Library == library).Place;
		}
	}
}

/// <summary>
/// Seaglass 1.1.4 (interaction audit, item 12): one list of the Filter menu (genres, years, ratings, tags): each value the
/// library's titles have, with how many have it, as a check box bound to the filter's own list of picked values. Nixie
/// 1.4.0 (the UX review's X4): the counts are counted again on every filter change, against the other filters on (they were
/// counted once, at load), and a value that would leave nothing is greyed, not hidden.
/// </summary>
public sealed class FilterFacet
{
	private readonly ObservableCollection<string> _picked;

	private FilterFacet(FilterGroup group, string title, IReadOnlyList<FilterOption> options, ObservableCollection<string> picked)
	{
		Group = group;
		Title = title;
		Options = options;
		_picked = picked;
		picked.CollectionChanged += Picked_CollectionChanged;
	}

	private void Picked_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		foreach (var option in Options)
		{
			option.Refresh();
		}
	}

	/// <summary>Nixie 1.4.1: replaced by new lists: no longer follows the picks (each list made again was kept alive by them).</summary>
	public void Detach() => _picked.CollectionChanged -= Picked_CollectionChanged;

	public FilterGroup Group { get; }

	public string Title { get; }

	public IReadOnlyList<FilterOption> Options { get; }

	/// <summary>
	/// The lists for a library's titles, those with values only: genres and tags A to Z, years newest first, ratings A to Z. Nixie 1.14
	/// (1.13's known issue: a kept genre the library no longer has filtered invisibly): a value picked that no title has is listed too,
	/// ticked, with a count of 0, so it can be taken off alone (nothing is dropped for the user: the titles may not all be read yet).
	/// </summary>
	public static IReadOnlyList<FilterFacet> From(IReadOnlyList<BaseItemDto> items, LibraryFilter filter)
	{
		var tally = new FacetTally();
		foreach (var item in items)
		{
			tally.Add(item);
		}

		return From(tally, filter);
	}

	/// <summary>
	/// Nixie 1.14.5: the lists from <paramref name="tally"/>, the values its titles have (counted as they came in): the same lists as
	/// <see cref="From(IReadOnlyList{BaseItemDto}, LibraryFilter)"/> for those titles, each value's count of every title, made from the
	/// values alone. Made from every title again once the last page was in, they took the window 0.5 to 0.85 s at 190,000 titles.
	/// </summary>
	public static IReadOnlyList<FilterFacet> From(FacetTally tally, LibraryFilter filter)
	{
		var facets = new List<FilterFacet>();

		void Add(FilterGroup group, string title, IReadOnlyDictionary<string, int> had, ObservableCollection<string> picked, bool newestFirst = false)
		{
			// (the values in the order the titles brought them, as the lists were made before: a tie in the order keeps it)
			var counted = had.Select(x => (Value: x.Key, Count: x.Value))
				.Concat(picked.Where(p => !string.IsNullOrWhiteSpace(p) && !had.ContainsKey(p)).Distinct(StringComparer.Ordinal).Select(p => (Value: p, Count: 0)));
			counted = newestFirst ? counted.OrderByDescending(x => x.Value, StringComparer.Ordinal) : counted.OrderBy(x => x.Value, StringComparer.CurrentCultureIgnoreCase);
			var options = counted.Select(x => new FilterOption(x.Value, x.Count, picked)).ToList();
			if (options.Count > 0)
			{
				facets.Add(new FilterFacet(group, title, options, picked));
			}
		}

		Add(FilterGroup.Genres, "Genres", tally.Genres, filter.Genres);
		Add(FilterGroup.Years, "Years", tally.Years, filter.Years, newestFirst: true);
		Add(FilterGroup.Ratings, "Ratings", tally.Ratings, filter.OfficialRatings);
		Add(FilterGroup.Tags, "Tags", tally.Tags, filter.Tags);
		return facets;
	}

	/// <summary>Each value's count again: the titles that have it among those the other filters on let through.</summary>
	public void Recount(IEnumerable<BaseItemViewModel> items, LibraryFilter filter) => Count(items, filter, adding: false);

	/// <summary>
	/// Nixie 1.12.5: <paramref name="added"/>, titles not counted yet, added to each value's count (the filters as they were at the
	/// last <see cref="Recount"/>). A big library's page or fold counted only its own titles: every title again, each time, took the
	/// window 100 to 350 ms at 190,000 titles.
	/// </summary>
	public void CountMore(IEnumerable<BaseItemViewModel> added, LibraryFilter filter) => Count(added, filter, adding: true);

	private void Count(IEnumerable<BaseItemViewModel> items, LibraryFilter filter, bool adding)
	{
		var counts = new Dictionary<string, int>(StringComparer.Ordinal);
		foreach (var item in items)
		{
			if (!filter.Matches(item, Group))
			{
				continue;
			}

			// each value of the title's once (a genre listed twice is one). Nixie 1.12.5: with nothing made for each title (a year's text,
			// a Distinct): 190,000 titles counted while a big library loaded took the window 100 ms and made a million objects
			switch (Group)
			{
				case FilterGroup.Genres:
					CountEach(counts, item.Genres);
					break;
				case FilterGroup.Tags:
					CountEach(counts, item.Tags);
					break;
				case FilterGroup.Ratings when !string.IsNullOrWhiteSpace(item.OfficialRating):
					Count(counts, item.OfficialRating);
					break;
				case FilterGroup.Years when item.ProductionYear is > 0 and var year:
					Count(counts, YearText(year));
					break;
			}
		}

		foreach (var option in Options)
		{
			option.Count = (adding ? option.Count : 0) + counts.GetValueOrDefault(option.Value);
		}
	}

	private static void Count(Dictionary<string, int> counts, string value) =>
		System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(counts, value, out _)++;

	// each value once, as Distinct would
	private static void CountEach(Dictionary<string, int> counts, List<string>? values)
	{
		if (values is null)
		{
			return;
		}

		for (var i = 0; i < values.Count; i++)
		{
			if (values.IndexOf(values[i], 0, i) < 0)
			{
				Count(counts, values[i]);
			}
		}
	}

	// a year as the Filter menu writes it, made once
	private static readonly string?[] s_years = new string?[4000];

	internal static string YearText(int year) => year < s_years.Length
		? s_years[year] ??= year.ToString(CultureInfo.InvariantCulture)
		: year.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Nixie 1.14.5 (190,000 titles: the last page held the window about 1 s): the values a library's titles have for the Filter menu (genres,
/// years, ratings, tags), each with how many titles have it, counted as each title comes in: the lists are made from it once every page is
/// in, with no title read again. Each title counts once per value (a genre listed twice is one); blank values are not counted.
/// </summary>
public sealed class FacetTally
{
	private readonly Dictionary<string, int> _genres = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _years = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _ratings = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _tags = new(StringComparer.Ordinal);

	/// <summary>How many titles were counted.</summary>
	public int Titles { get; private set; }

	// Nixie 1.14.5 (the review): titles added to any tally on this thread (in the app the window's), so a test can tell the last page
	// counted only its own titles and made no lists from every title again (FilterFacet.From over a library's titles makes a tally too)
	[ThreadStatic]
	private static long t_added;

	internal static long TitlesAddedOnThisThread => t_added;

	public IReadOnlyDictionary<string, int> Genres => _genres;

	public IReadOnlyDictionary<string, int> Years => _years;

	public IReadOnlyDictionary<string, int> Ratings => _ratings;

	public IReadOnlyDictionary<string, int> Tags => _tags;

	public void Add(BaseItemViewModel item) => Add(item.Genres, item.ProductionYear, item.OfficialRating, item.Tags);

	public void Add(BaseItemDto item) => Add(item.Genres, item.ProductionYear, item.OfficialRating, item.Tags);

	private void Add(List<string>? genres, int? year, string? rating, List<string>? tags)
	{
		Titles++;
		t_added++;
		CountEach(_genres, genres);
		if (year is > 0 and var y)
		{
			Count(_years, FilterFacet.YearText(y));
		}

		if (!string.IsNullOrWhiteSpace(rating))
		{
			Count(_ratings, rating);
		}

		CountEach(_tags, tags);
	}

	public void Clear()
	{
		Titles = 0;
		_genres.Clear();
		_years.Clear();
		_ratings.Clear();
		_tags.Clear();
	}

	private static void Count(Dictionary<string, int> counts, string value) =>
		System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(counts, value, out _)++;

	// each value once, as Distinct would
	private static void CountEach(Dictionary<string, int> counts, List<string>? values)
	{
		if (values is null)
		{
			return;
		}

		for (var i = 0; i < values.Count; i++)
		{
			if (!string.IsNullOrWhiteSpace(values[i]) && values.IndexOf(values[i], 0, i) < 0)
			{
				Count(counts, values[i]);
			}
		}
	}
}

/// <summary>
/// Seaglass 1.1.4: one check box of the Filter menu: a value, how many titles have it, and whether it is picked. Nixie 1.4.0:
/// its count follows the other filters; at 0 (and not picked) it is greyed.
/// </summary>
public sealed partial class FilterOption(string value, int count, ObservableCollection<string> picked) : ObservableObject
{
	public string Value { get; } = value;

	/// <summary>How many titles the other filters on leave that have it.</summary>
	public int Count
	{
		get;
		set
		{
			if (SetProperty(ref field, value))
			{
				OnPropertyChanged(nameof(Label));
				OnPropertyChanged(nameof(Name));
				OnPropertyChanged(nameof(IsAvailable));
			}
		}
	} = count;

	/// <summary>"Drama (12)".</summary>
	public string Label => $"{Value} ({Count})";

	/// <summary>For Narrator: "Drama, 12 titles".</summary>
	public string Name => Count == 1 ? $"{Value}, 1 title" : $"{Value}, {Count} titles";

	/// <summary>Nixie 1.4.0: something to pick: it would leave titles, or it is picked (and can be taken off).</summary>
	public bool IsAvailable => Count > 0 || IsChecked;

	/// <summary>Picked: in the filter's list (a click adds or removes it; a change of the list from elsewhere shows here).</summary>
	public bool IsChecked
	{
		get => picked.Contains(Value);
		set
		{
			if (value == IsChecked)
			{
				return;
			}

			if (value)
			{
				picked.Add(Value);
			}
			else
			{
				picked.Remove(Value);
			}
		}
	}

	internal void Refresh()
	{
		OnPropertyChanged(nameof(IsChecked));
		OnPropertyChanged(nameof(IsAvailable));
	}
}
