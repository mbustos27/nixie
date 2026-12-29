using System.Globalization;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.3.0, the Editorial theme's Library (Themes\Editorial\Views\EditorialLibraryPage): genre chips with their counts
/// over the library, and the grid split by letter with details in place. Additive: read from the titles the library
/// already holds and its Filter; nothing more is asked of the server.
/// </summary>
public partial class LibraryViewModel
{
	/// <summary>Every title of the library (unfiltered), for the "All" chip.</summary>
	public int EditorialTotal => _all.Count;

	/// <summary>
	/// "312 films · 41 unwatched · 18 added this month" (over the whole library). Nixie 1.4.1: while the rest of a big library
	/// loads, "Loading… 1,200 of 25,842 films"; when it stopped, "1,200 of 25,842 films · the rest didn't load".
	/// </summary>
	public string EditorialSummary()
	{
		var whole = Math.Max(_all.Count, _serverTotal ?? 0);
		if (_all.Count > 0 && (IsLoadingMore || (LoadStopped && whole > _all.Count)))
		{
			var count = EditorialLibrary.Count(whole, _library?.CollectionType);
			// 1.23.11: a pause the server asked for, while it is waited out and beside a read it stopped
			if (IsLoadingMore)
			{
				return _waitWords is { } wait ? $"{wait} · {_all.Count:N0} of {count} so far" : $"Loading… {_all.Count:N0} of {count}";
			}

			return $"{_all.Count:N0} of {count} · the rest didn't load{(StoppedWait() is { } pause ? $" · {pause}" : "")}";
		}

		if (_all.Count > 0 && CanLoadRest)
		{
			// 1.23.10: stopped with no count from the server: never said whole while it can go on
			return $"{EditorialLibrary.Count(_all.Count, _library?.CollectionType)} · the rest didn't load{(StoppedWait() is { } pause ? $" · {pause}" : "")}";
		}

		return EditorialLibrary.Summary(_all, _library?.CollectionType, DateTimeOffset.UtcNow);
	}

	/// <summary>The genre chips: the library's genres with how many titles have each, A to Z (the Filter menu's own counts).</summary>
	public IReadOnlyList<FilterOption> EditorialGenreChips() =>
		Facets.FirstOrDefault(f => f.Title == "Genres")?.Options ?? [];

	/// <summary>Titles not watched yet among those the other filters leave, for the Unwatched switch (Nixie 1.4.0: honest under a filter).</summary>
	public int EditorialUnwatched => UnwatchedCount;

	/// <summary>The genre the chips show as picked: the one genre the filter has, null for none (All) or several.</summary>
	public string? EditorialGenre => Filter.Genres.Count == 1 ? Filter.Genres[0] : null;

	/// <summary>
	/// A chip: only that genre (null: All, every genre). Nixie 1.4.0: the chips stay one genre at a time (a tab list); several
	/// genres (OR) are picked in the shared Filter panel ("More filters"), and then no genre chip is lit.
	/// </summary>
	public void EditorialPickGenre(string? genre)
	{
		if (genre == EditorialGenre && (genre is not null || Filter.Genres.Count == 0))
		{
			return;
		}

		Filter.Genres.Clear();
		if (genre is not null)
		{
			Filter.Genres.Add(genre);
		}
	}
}

/// <summary>Editorial: one line of the Library's grid split by letter: a section's heading, a row of posters, or details.</summary>
public abstract record EditorialLibraryLine;

/// <summary>
/// Editorial: the lines the Library's grid shows. Nixie 1.12.5 (the owner, 2026-12-08: the window froze about 35 s right after a sort was
/// picked while a library of 191,000 titles loaded): many lines changed at once are said as one change (a reset), not one each.
/// </summary>
public sealed class EditorialLines : System.Collections.ObjectModel.ObservableCollection<EditorialLibraryLine>
{
	/// <summary>Up to this many lines changed, a page's are replaced one by one (each line it left stays drawn, with the keyboard on it).</summary>
	public const int OneByOneUpTo = 24;

	/// <summary>The lines become <paramref name="lines"/>, said once.</summary>
	public void ResetTo(IReadOnlyList<EditorialLibraryLine> lines)
	{
		CheckReentrancy();
		Items.Clear();
		foreach (var line in lines)
		{
			Items.Add(line);
		}

		OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
		OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
		OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
	}

	/// <summary>
	/// Nixie 1.4.1: a big library's page, while more are coming: a line it left as it was (<paramref name="same"/>) stays, only a line it
	/// changed is replaced, in its place. Nixie 1.12.5: a page whose titles went all through the grid (a sort the server doesn't read in)
	/// changes nearly every line: more than <see cref="OneByOneUpTo"/> changed or gone, they are said anew at once (150,000 titles said
	/// 12,000 changes for each page, and the window froze for seconds at a time while the rest loaded). The lines a page adds after the last
	/// are added, however many: a page in the library's own order (some 80 new lines) said anew had every line in view drawn again.
	/// </summary>
	public void PageTo(IReadOnlyList<EditorialLibraryLine> lines, Func<EditorialLibraryLine, EditorialLibraryLine, bool> same) => _ = ReplaceFrom(0, lines, same);

	/// <summary>
	/// Nixie 1.14.3 (the owner, 2026-12-10: a library of 10,500 shows froze the window up to 1.2 s a page while it loaded): the lines
	/// from <paramref name="from"/> on become <paramref name="tail"/>, as <see cref="PageTo"/> does for every line; the lines before it
	/// are neither read nor said. A page made every line again and compared each with the last: work that grew with every title in.
	/// </summary>
	/// <returns>Whether the lines were said anew (a reset: more than <see cref="OneByOneUpTo"/> changed or gone).</returns>
	public bool ReplaceFrom(int from, IReadOnlyList<EditorialLibraryLine> tail, Func<EditorialLibraryLine, EditorialLibraryLine, bool> same)
	{
		from = Math.Clamp(from, 0, Count);
		var had = Count - from;
		var common = Math.Min(had, tail.Count);
		var changed = Math.Max(0, had - tail.Count); // (the lines gone; those added after the last aren't drawn until scrolled to)
		for (var i = 0; i < common && changed <= OneByOneUpTo; i++)
		{
			if (!same(this[from + i], tail[i]))
			{
				changed++;
			}
		}

		if (changed > OneByOneUpTo)
		{
			var lines = new List<EditorialLibraryLine>(from + tail.Count);
			for (var i = 0; i < from; i++)
			{
				lines.Add(Items[i]);
			}

			lines.AddRange(tail);
			ResetTo(lines);
			return true;
		}

		for (var i = 0; i < common; i++)
		{
			if (!same(this[from + i], tail[i]))
			{
				this[from + i] = tail[i];
			}
		}

		for (var i = Count - 1; i >= from + tail.Count; i--)
		{
			RemoveAt(i);
		}

		for (var i = common; i < tail.Count; i++)
		{
			Add(tail[i]);
		}

		return false;
	}
}

/// <summary>A section's heading: "B", "23 films".</summary>
/// <param name="FirstIndex">Where its first title is in the library as shown.</param>
public sealed record EditorialSectionLine(string Letter, string Caption, int FirstIndex) : EditorialLibraryLine
{
	/// <summary>Narrator: "B, 23 films".</summary>
	public string AutomationName => $"{(Letter == "#" ? "Numbers and signs" : Letter)}, {Caption}";
}

/// <summary>A row of posters; <paramref name="FirstIndex"/>: the first one's place in the library as shown.</summary>
public sealed record EditorialRowLine(IReadOnlyList<BaseItemViewModel> Items, int FirstIndex, string Letter, int Total = 0, IReadOnlyList<string?>? Tags = null) : EditorialLibraryLine
{
	/// <summary>Nixie 1.4.0: the grid's poster size as it is when the row is drawn (null: the medium width).</summary>
	public EditorialGridMetrics? Metrics { get; init; }

	/// <summary>
	/// The row's posters with their place in the library as shown (Narrator's "n of m"), their letter tags, and the posters'
	/// width now (read each time the row is drawn).
	/// </summary>
	public IReadOnlyList<EditorialCell> Cells => [.. Items.Select((item, i) => new EditorialCell(item, FirstIndex + i + 1, Metrics is { Total: > 0 } shown ? shown.Total : Total)
	{
		Tag = Tags is { } tags && i < tags.Count ? tags[i] : null,
		PosterWidth = Metrics?.PosterWidth ?? EditorialLibrary.PosterWidth,
		ListForm = Metrics?.ListForm ?? false,
	})];
}

/// <summary>A poster of a row, with its place: <paramref name="Position"/> of <paramref name="Size"/>.</summary>
public sealed record EditorialCell(BaseItemViewModel Item, int Position, int Size)
{
	/// <summary>Nixie 1.4.0 (the UX review's E-M5, item 12): the letter of the first title of a letter, on its poster ("M"); else null.</summary>
	public string? Tag { get; init; }

	public bool HasTag => !string.IsNullOrEmpty(Tag);

	/// <summary>Nixie 1.4.0: the poster's width when its row was drawn (EditorialGridMetrics).</summary>
	public double PosterWidth { get; init; } = EditorialLibrary.PosterWidth;

	/// <summary>1.6 colpage: drawn as a line of the list view.</summary>
	public bool ListForm { get; init; }
}

/// <summary>
/// Nixie 1.4.0 (the release's layout cycle): the width the Library grid's posters have now, one object the page owns and each
/// row reads as it is drawn, so a poster has its width before it is first measured. A binding to the page reached a new poster
/// only once it was in the window: every row the grid made was measured 12 px taller than it then became, and a far scroll (the
/// scroll bar, Narrator) sent the grid's layout round for 30 s (a LayoutCycleException) and left the window unusable.
/// </summary>
public sealed class EditorialGridMetrics
{
	public double PosterWidth { get; set; } = EditorialLibrary.PosterWidth;

	/// <summary>1.6 colpage: the list view (one title a line) rather than the grid.</summary>
	public bool ListForm { get; set; }

	/// <summary>
	/// Nixie 1.14.3: the titles the grid shows now, each poster's "of m" as its row is drawn (0: the row's own count). The last page made
	/// every line again only for its "n of m", and the window held for half a second drawing the rows in view anew.
	/// </summary>
	public int Total { get; set; }
}

/// <summary>The opened poster's details, under its row.</summary>
public sealed record EditorialDetailsLine(BaseItemViewModel Item) : EditorialLibraryLine;

/// <summary>Editorial: the Library grid's pure parts (tested in EditorialThemeTests).</summary>
public static class EditorialLibrary
{
	/// <summary>A poster's width and the gap between posters (12 across at 1920).</summary>
	public const double PosterWidth = 136, Gap = 16;

	/// <summary>How many posters a row holds in <paramref name="width"/> (at least 2).</summary>
	public static int Columns(double width, double poster = PosterWidth) => Math.Max(2, (int)Math.Floor((width + Gap) / (poster + Gap)));

	/// <summary>
	/// The grid's lines: the titles (in the library's order) cut into rows of <paramref name="columns"/>; sorted by name,
	/// each letter is a section of its own with its heading ("B", "23 films"); <paramref name="opened"/>'s details follow
	/// its row.
	/// </summary>
	public static IReadOnlyList<EditorialLibraryLine> Lines(IReadOnlyList<BaseItemViewModel> items, int columns, bool byLetter, Guid? opened, BaseItemDto_CollectionType? kind)
	{
		var lines = new List<EditorialLibraryLine>();
		columns = Math.Max(1, columns);
		void AddRows(int start, int end, string letter)
		{
			for (var i = start; i < end; i += columns)
			{
				var row = new List<BaseItemViewModel>();
				for (var j = i; j < Math.Min(end, i + columns); j++)
				{
					row.Add(items[j]);
				}

				lines.Add(new EditorialRowLine(row, i, letter, items.Count));
				if (opened is { } id && row.FirstOrDefault(x => x.Id == id) is { } item)
				{
					lines.Add(new EditorialDetailsLine(item));
				}
			}
		}

		if (!byLetter)
		{
			AddRows(0, items.Count, "");
			return lines;
		}

		var start = 0;
		while (start < items.Count)
		{
			var letter = LibraryBrowse.LetterOf(LibraryBrowse.SortKey(items[start]));
			var end = start + 1;
			while (end < items.Count && LibraryBrowse.LetterOf(LibraryBrowse.SortKey(items[end])) == letter)
			{
				end++;
			}

			lines.Add(new EditorialSectionLine(letter, Count(end - start, kind), start));
			AddRows(start, end, letter);
			start = end;
		}

		return lines;
	}

	/// <summary>
	/// Nixie 1.4.0 (the UX review's E-M5, item 12): the grid's lines with the rows flowing across letters (each letter started a
	/// row: 1 to 11 posters a row, 4 collections on a screen), the first title of each letter tagged with it when
	/// <paramref name="tagLetters"/> (sorted by title); <paramref name="opened"/>'s details follow its row. The rows read their
	/// posters' width from <paramref name="metrics"/> as they are drawn.
	/// </summary>
	public static IReadOnlyList<EditorialLibraryLine> Flow(IReadOnlyList<BaseItemViewModel> items, int columns, bool tagLetters, Guid? opened, EditorialGridMetrics? metrics = null) =>
		FlowFrom(items, 0, columns, tagLetters, opened, metrics);

	/// <summary>
	/// Nixie 1.14.3: the lines of <see cref="Flow"/> from title <paramref name="start"/> on (the first title of a row: a multiple of
	/// <paramref name="columns"/>), its letter tagged against the title before it, as the whole flow would have them. Each row's
	/// titles and tags are an array of its own size (the lists grew three times a row, two lists a row).
	/// </summary>
	public static IReadOnlyList<EditorialLibraryLine> FlowFrom(IReadOnlyList<BaseItemViewModel> items, int start, int columns, bool tagLetters, Guid? opened, EditorialGridMetrics? metrics = null)
	{
		columns = Math.Max(1, columns);
		start = Math.Clamp(start, 0, items.Count);
		var lines = new List<EditorialLibraryLine>(((items.Count - start + columns - 1) / columns) + (opened is null ? 0 : 1));
		string? previous = tagLetters && start > 0 ? LibraryBrowse.LetterOf(LibraryBrowse.SortKey(items[start - 1])) : null;
		for (var i = start; i < items.Count; i += columns)
		{
			var count = Math.Min(items.Count, i + columns) - i;
			var row = new BaseItemViewModel[count];
			var tags = tagLetters ? new string?[count] : null; // (untagged: none, as a row's Cells read it)
			string? first = null;
			BaseItemViewModel? opens = null;
			for (var j = 0; j < count; j++)
			{
				var item = items[i + j];
				row[j] = item;
				if (tagLetters)
				{
					var letter = LibraryBrowse.LetterOf(LibraryBrowse.SortKey(item));
					first ??= letter;
					tags![j] = letter != previous ? letter : null;
					previous = letter;
				}

				if (opened is { } id && opens is null && item.Id == id)
				{
					opens = item;
				}
			}

			lines.Add(new EditorialRowLine(row, i, first ?? "", items.Count, tags) { Metrics = metrics });
			if (opens is not null)
			{
				lines.Add(new EditorialDetailsLine(opens));
			}
		}

		return lines;
	}

	/// <summary>
	/// Nixie 1.14.3: where <paramref name="lines"/> (made by <see cref="Flow"/> for the titles as they were, <paramref name="columns"/> a
	/// row) part from <paramref name="items"/> now: the line of the first row that would be made differently (not full, not beginning
	/// where the rows before it end, or a title in it changed or moved) and the title it begins with; the lines' end and the titles
	/// they hold when every row is as it would be. Lines kept before it are kept whole: the rows after are <see cref="FlowFrom"/> that
	/// title, and a page that only adds titles after the last re-flows the last row and its own. References only: nothing is made.
	/// Nixie 1.14.5 (the libflow review's Minor): it walks every row before the change, so a call is O(titles in): at 190,000 titles
	/// some 190,000 reference reads, well under a millisecond, with nothing allocated (EditorialLibraryFlow1145Tests). A page's work
	/// that grew with the titles was the lines made and compared field by field, which stay O(the page).
	/// </summary>
	public static (int Line, int Index) Continue(IReadOnlyList<EditorialLibraryLine> lines, IReadOnlyList<BaseItemViewModel> items, int columns)
	{
		columns = Math.Max(1, columns);
		var index = 0;
		for (var i = 0; i < lines.Count; i++)
		{
			if (lines[i] is not EditorialRowLine row)
			{
				continue; // (details stay with the row before them)
			}

			if (row.FirstIndex != index || row.Items.Count != columns || index + columns > items.Count)
			{
				return (i, index);
			}

			for (var j = 0; j < columns; j++)
			{
				if (!ReferenceEquals(row.Items[j], items[index + j]))
				{
					return (i, index);
				}
			}

			index += columns;
		}

		return (lines.Count, index);
	}

	/// <summary>
	/// Nixie 1.14.3: a big library's page, while more are coming: <paramref name="lines"/> follow <paramref name="items"/> from the first row
	/// the page changed (<see cref="Continue"/>; its titles after the last: the last row and the page's own), the lines before it neither
	/// made again nor compared line by line (<see cref="EditorialLines.ReplaceFrom"/>; Continue reads their titles by reference only). <paramref name="continues"/> false (the columns, the letters or the
	/// form changed since the lines were made): from the first. Returns the title the lines were made from, how many were made, and
	/// whether they were said anew (<see cref="EditorialLines.ReplaceFrom"/>).
	/// </summary>
	public static (int From, int Made, bool Anew) Page(EditorialLines lines, IReadOnlyList<BaseItemViewModel> items, int columns, bool tagLetters, Guid? opened,
		EditorialGridMetrics? metrics, bool continues = true)
	{
		var (line, start) = continues ? Continue(lines, items, columns) : (0, 0);
		var tail = FlowFrom(items, start, columns, tagLetters, opened, metrics);
		var anew = lines.ReplaceFrom(line, tail, SameLine);
		return (start, tail.Count, anew);
	}

	/// <summary>
	/// Nixie 1.4.1: the same line, as a page's rebuild sees it: the same posters in the same place, the same letters (their "n of m"
	/// aside: the grid's metrics carry it). Nixie 1.14.3: read in place (each comparison made enumerators and pairs); no tag is none.
	/// </summary>
	public static bool SameLine(EditorialLibraryLine a, EditorialLibraryLine b) => (a, b) switch
	{
		(EditorialRowLine x, EditorialRowLine y) => x.FirstIndex == y.FirstIndex && x.Letter == y.Letter && SameCells(x, y),
		(EditorialDetailsLine x, EditorialDetailsLine y) => ReferenceEquals(x.Item, y.Item),
		_ => a == b,
	};

	/// <summary>Nixie 1.14.3: lines as they are, line for line (<see cref="SameLine"/>): a rebuild that finds them so leaves them drawn.</summary>
	public static bool SameLines(IReadOnlyList<EditorialLibraryLine> a, IReadOnlyList<EditorialLibraryLine> b)
	{
		if (a.Count != b.Count)
		{
			return false;
		}

		for (var i = 0; i < a.Count; i++)
		{
			if (!SameLine(a[i], b[i]))
			{
				return false;
			}
		}

		return true;
	}

	private static bool SameCells(EditorialRowLine x, EditorialRowLine y)
	{
		if (x.Items.Count != y.Items.Count)
		{
			return false;
		}

		for (var i = 0; i < x.Items.Count; i++)
		{
			if (!ReferenceEquals(x.Items[i], y.Items[i]))
			{
				return false;
			}
		}

		var tags = Math.Max(x.Tags?.Count ?? 0, y.Tags?.Count ?? 0);
		for (var i = 0; i < tags; i++)
		{
			if (!string.Equals(x.Tags is { } xt && i < xt.Count ? xt[i] : null, y.Tags is { } yt && i < yt.Count ? yt[i] : null, StringComparison.Ordinal))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>"23 films", "1 show", "4 titles".</summary>
	public static string Count(int count, BaseItemDto_CollectionType? kind)
	{
		var (one, many) = kind switch
		{
			BaseItemDto_CollectionType.Movies => ("film", "films"),
			BaseItemDto_CollectionType.Tvshows => ("show", "shows"),
			_ => ("title", "titles"),
		};
		return $"{count.ToString("N0", CultureInfo.CurrentCulture)} {(count == 1 ? one : many)}";
	}

	/// <summary>The line and column of the title at <paramref name="index"/> in the library as shown, or null.</summary>
	public static (int Line, int Column)? Find(IReadOnlyList<EditorialLibraryLine> lines, int index)
	{
		for (var i = 0; i < lines.Count; i++)
		{
			if (lines[i] is EditorialRowLine row && index >= row.FirstIndex && index < row.FirstIndex + row.Items.Count)
			{
				return (i, index - row.FirstIndex);
			}
		}

		return null;
	}

	/// <summary>
	/// Nixie 1.4.0 (the release's layout cycle): whether something from <paramref name="top"/> down <paramref name="height"/> (in
	/// the view's own coordinates) shows, at least in part, in a view <paramref name="viewport"/> high.
	/// </summary>
	public static bool PartlyInView(double top, double height, double viewport) =>
		viewport > 0 && height >= 0 && top < viewport && top + height > 0;

	/// <summary>
	/// Nixie 1.4.0 (the release's layout cycle): whether something from <paramref name="top"/> down <paramref name="height"/> (in
	/// the view's own coordinates) lies within one view of a view <paramref name="viewport"/> high: in it, or less than a view
	/// above or below. Further away, the keyboard's poster no longer goes with the view (the keyboard follows the scroll).
	/// </summary>
	public static bool WithinAViewOf(double top, double height, double viewport) =>
		viewport > 0 && height >= 0 && top < 2 * viewport && top + height > -viewport;

	/// <summary>The grid's offset that puts a row whose top is <paramref name="rowTop"/> (in the grid) where the first row sits: 8 px under the view's top.</summary>
	public static double RowToTop(double rowTop, double scrollable) => Math.Clamp(rowTop - 8, 0, Math.Max(0, scrollable));

	/// <summary>The line of the section heading of <paramref name="letter"/>, or -1.</summary>
	public static int SectionOf(IReadOnlyList<EditorialLibraryLine> lines, string letter)
	{
		for (var i = 0; i < lines.Count; i++)
		{
			if (lines[i] is EditorialSectionLine section && section.Letter == letter)
			{
				return i;
			}
		}

		return -1;
	}

	/// <summary>
	/// The keyboard in the grid: from the title at <paramref name="index"/>, the arrow keys' title (Left and Right along the
	/// library's order, across rows; Up and Down to the nearest column of the row above or below, across sections), or null
	/// at an end. Nixie 1.3.1: Page Up and Page Down go <paramref name="rowsPerPage"/> rows up or down in the same column (as
	/// far as there are rows: the first or the last row at the ends), as the other themes' grids do.
	/// </summary>
	public static int? Move(IReadOnlyList<EditorialLibraryLine> lines, int index, int count, string key, int rowsPerPage = 1)
	{
		if (key is "PageUp" or "PageDown")
		{
			int? landed = null;
			for (var i = 0; i < Math.Max(1, rowsPerPage); i++)
			{
				if (Move(lines, landed ?? index, count, key == "PageDown" ? "Down" : "Up") is not { } next)
				{
					break;
				}

				landed = next;
			}

			return landed;
		}

		switch (key)
		{
			case "Left":
				return index > 0 ? index - 1 : null;
			case "Right":
				return index < count - 1 ? index + 1 : null;
			case "Home":
				return 0;
			case "End":
				return count - 1;
		}

		if (Find(lines, index) is not { } at || key is not ("Up" or "Down"))
		{
			return null;
		}

		var step = key == "Down" ? 1 : -1;
		for (var i = at.Line + step; i >= 0 && i < lines.Count; i += step)
		{
			if (lines[i] is EditorialRowLine row)
			{
				return row.FirstIndex + Math.Min(at.Column, row.Items.Count - 1);
			}
		}

		return null;
	}

	/// <summary>"312 films · 41 unwatched · 18 added this month" (the parts it has).</summary>
	public static string Summary(IReadOnlyList<BaseItemViewModel> items, BaseItemDto_CollectionType? kind, DateTimeOffset now)
	{
		if (items.Count == 0)
		{
			return "";
		}

		var unwatched = items.Count(x => x.UserData?.Played != true);
		var added = items.Count(x => x.DateCreated is { } at && now - at <= TimeSpan.FromDays(30));
		var parts = new List<string> { Count(items.Count, kind) };
		if (unwatched > 0)
		{
			parts.Add($"{unwatched.ToString("N0", CultureInfo.CurrentCulture)} unwatched");
		}

		if (added > 0)
		{
			parts.Add($"{added.ToString("N0", CultureInfo.CurrentCulture)} added this month");
		}

		return string.Join(" · ", parts);
	}

	/// <summary>
	/// Nixie 1.3.1 (the UX review's E-M4, WCAG 2.5.3): the Sort button's name starts with the words it shows. Nixie 1.4.0: the
	/// shared words ("Title · A to Z" shows, "Title, A to Z, Sort" is heard), as in every theme.
	/// </summary>
	public static string SortButtonName(ItemSortBy sortBy, SortOrder order, bool inPlaylistOrder, string sortButtonName) =>
		inPlaylistOrder ? $"{LibraryViewModel.PlaylistOrderName}, Sort" : LibraryBrowse.SortButtonName(sortBy, order);

	/// <summary>Nixie 1.3.1: a playlist in its own order says so.</summary>
	public static string SortWords(ItemSortBy sortBy, SortOrder order, bool inPlaylistOrder) =>
		inPlaylistOrder ? LibraryViewModel.PlaylistOrderName : SortWords(sortBy, order);

	/// <summary>Nixie 1.4.0 (item 8): the direction in words on the button in every theme: "Title · A to Z", "Date added · newest first".</summary>
	public static string SortWords(ItemSortBy sortBy, SortOrder order) => LibraryBrowse.SortText(sortBy, order);
}

/// <summary>
/// 1.6 colpage (theme polish): Editorial's list view, a magazine's index: each title a line with its small poster, the title,
/// "1979 · 1h 52m · PG", a short line from its overview, and where the user is with it ("Watched", "45% watched", "5 left").
/// View > List in the toolbar, kept per library; the grid's keyboard and Narrator model (one poster a stop, "n of m").
/// </summary>
public static class EditorialListForm
{
	/// <summary>A list line's poster: 64 wide (96 high), and the line's height.</summary>
	public const double ArtWidth = 64, LineHeight = 112;

	/// <summary>The facts: the poster's own line ("1979 · 1h 52m", "3 seasons") and the rating.</summary>
	public static string Facts(BaseItemDto? dto)
	{
		var meta = EditorialCards.PosterMeta(dto);
		var rating = dto?.OfficialRating?.Trim();
		return string.Join(" · ", new[] { meta, rating ?? "" }.Where(x => !string.IsNullOrEmpty(x)));
	}

	/// <summary>The overview's first sentence, at most <paramref name="most"/> characters (cut at a word, with an ellipsis); "" when none.</summary>
	public static string ShortLine(BaseItemDto? dto, int most = 140)
	{
		var text = (dto?.Overview ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
		while (text.Contains("  ", StringComparison.Ordinal))
		{
			text = text.Replace("  ", " ", StringComparison.Ordinal);
		}

		if (text.Length == 0)
		{
			return "";
		}

		var end = text.IndexOfAny(['.', '!', '?']);
		var sentence = end is > 0 and var e && e < most ? text[..(e + 1)] : text;
		if (sentence.Length <= most)
		{
			return sentence;
		}

		var cut = sentence.LastIndexOf(' ', most - 1);
		return $"{sentence[..(cut > most / 2 ? cut : most - 1)].TrimEnd(',', ';', ':', ' ')}…";
	}

	/// <summary>Where the user is with it: "Watched", "45% watched", "5 left" (a show or a set), or "" (not started).</summary>
	public static string State(BaseItemDto? dto)
	{
		if (ItemBadges.ToWatch(dto) > 0)
		{
			return $"{ItemBadges.ToWatchText(dto)} left";
		}

		if (ItemBadges.Watched(dto))
		{
			return "Watched";
		}

		return EditorialCards.Progress(dto) is > 0 and var percent ? $"{Math.Round(percent).ToString(CultureInfo.CurrentCulture)}% watched" : "";
	}
}
