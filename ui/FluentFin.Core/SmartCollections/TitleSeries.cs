using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.22: the franchises of a server that names none. A film's franchise is its TMDb collection
/// (<see cref="IndexEntry.TmdbCollection"/>); a Silo whose box sets are off sends no such id for any film, and "Franchises" and
/// "Next in" were empty there. These are read from what the index already has: numbered titles ("X", "X 2", "X III: Y",
/// "X: Part Two") and shared ones ("X: A", "X: B", "X and the C"), each backed by the films' studios, people, genres and years.
/// Nothing is asked of the server or of anyone else.
/// <para>
/// Precision first: a wrong franchise is worse than none, so a film with nothing to back it stays out, two films that could
/// both be the one meant leave both out, and a library whose films do name TMDb collections (<see cref="KnownShare"/>) is
/// never guessed at: there, a film without one belongs to none.
/// </para>
/// </summary>
public sealed partial class TitleSeries
{
	/// <summary>The share of the films with a TMDb collection from which the library is taken to know its franchises.</summary>
	public const double KnownShare = 0.01;

	/// <summary>The highest number read as a sequel's: "Apollo 13" is caught by <see cref="Skip"/>, "Area 51" and "2049" here.</summary>
	private const int HighestNumber = 20;

	/// <summary>How far a number may jump from the film before it (one film of the series missing), with a studio or a person shared.</summary>
	private const int Skip = 2;

	/// <summary>Years from one film of a series to the next: with a studio or a person shared, and with genres alone.</summary>
	private const int YearsApart = 25;
	private const int YearsApartOnGenres = 12;

	/// <summary>Years apart for films sharing words, when they share both a studio and a person (a sequel made decades later).</summary>
	private const int YearsApartOnBoth = 45;

	/// <summary>Films that share only the words before a colon need this many (two when one film is named by those words alone).</summary>
	private const int SharedLeast = 3;

	/// <summary>
	/// More films than this with the same words are a heading's, no series (the longest here are of some fifty), and aren't compared film by
	/// film: with hundreds that took a second of every start's rows.
	/// </summary>
	private const int SharedMost = 100;

	private static readonly ConditionalWeakTable<CanonicalTitles, TitleSeries> Made = new();
	private readonly Dictionary<Guid, Series> _of = [];

	/// <summary>One series: its key ("title:…", stable while its name is), its name as its films write it, its films.</summary>
	public sealed record Series(string Key, string Name, IReadOnlyList<IndexEntry> Films);

	/// <summary>The series found, in no order.</summary>
	public IReadOnlyList<Series> All { get; private set; } = [];

	/// <summary>The series of <paramref name="titles"/>, made once for them (the builders share one).</summary>
	/// <param name="silo">
	/// A Silo's titles: it is asked for its films' box sets a hundred a day, so a film without one may be asked yet, and
	/// <see cref="KnownShare"/> says nothing: every series there went at once when 1 % of the films had one.
	/// </param>
	public static TitleSeries For(CanonicalTitles titles, bool silo = false) => Made.GetValue(titles, x => new TitleSeries(x.Entries, silo));

	/// <summary>The franchise a series became (<paramref name="key"/> is the series'): the TMDb collection one of its films got; null: none yet.</summary>
	public string? BecameOf(string key) => _became.GetValueOrDefault(key);

	private readonly Dictionary<string, string> _became = new(StringComparer.Ordinal);

	/// <summary>The series a film is in; null for none.</summary>
	public Series? Of(Guid film) => _of.GetValueOrDefault(film);

	/// <summary>Whether a franchise's key is a series', not a TMDb collection's id.</summary>
	public static bool Is(string key) => key.StartsWith(KeyPrefix, StringComparison.Ordinal);

	private const string KeyPrefix = "title:";

	/// <summary>
	/// A film's franchise: its TMDb collection; else the one another film of its series has (the rest of them are asked in the days after); else
	/// its series' key; null for none.
	/// </summary>
	public string? KeyOf(IndexEntry film) => !string.IsNullOrEmpty(film.TmdbCollection) ? film.TmdbCollection : Of(film.Id) is { } series ? BecameOf(series.Key) ?? series.Key : null;

	// a film as its title reads: the words before its number and the number, and the words before each colon or dash
	private sealed record Read(IndexEntry Film, int Year, string Whole)
	{
		public string? Stem { get; init; }

		public string? StemText { get; init; }

		public int Number { get; init; }

		public IReadOnlyList<(string Stem, string Text)> Shared { get; init; } = [];
	}

	// "Stem 2", "Stem II", "Stem 2: More", "Stem: Part Two", "Stem Vol. 2". Words count as numbers only after Part, Chapter,
	// Volume or Episode ("The Magnificent Seven", "Fantastic Four")
	[GeneratedRegex(@"^(?<stem>.*?\S)(?:\s*[:,–—-])?\s+(?:(?:part|chapter|volume|vol\.?|episode)\s+(?<n>\d{1,2}|[ivx]+|one|two|three|four|five|six|seven|eight|nine|ten)|(?<n>\d{1,2}|[IVX]+))(?:\s*[:–—]\s*\S.*|\s+-\s+\S.*)?$",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex Numbered();

	// where the words two films share end: a colon, a dash between spaces, "and the"
	[GeneratedRegex(@":\s+|\s+[–—-]\s+|\s+and the\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex Ends();

	private static readonly string[] Words = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
	private static readonly string[] Roman = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI", "XVII", "XVIII", "XIX", "XX"];

	// films listed under one heading that is no franchise: documentary strands ("Untold: …"), concerts
	private static readonly HashSet<string> Strands = new(StringComparer.OrdinalIgnoreCase) { "Documentary", "Music", "News", "Reality", "Talk" };

	// words of a heading that says who shows its films, not a story they share: plays and operas filmed, a host's evenings
	private static readonly HashSet<string> Umbrella = new(StringComparer.Ordinal) { "live", "presents", "theatre", "theater", "opera", "ballet", "playhouse", "festival" };

	// words many titles begin with: two films that share them share nothing
	private static readonly HashSet<string> Plain = new(StringComparer.Ordinal)
	{
		"the", "and", "for", "with", "from", "once", "upon", "time", "little", "big", "great", "good", "bad", "last", "first", "new", "old", "black", "white", "red", "blue", "green", "dark", "dead", "night", "day",
		"love", "man", "men", "woman", "women", "girl", "boy", "house", "home", "life", "death", "american", "before", "after", "how", "what", "who", "when", "where", "why", "not", "you", "your", "his", "her", "our", "their",
		"one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "this", "that", "all", "saint", "san", "los", "las", "new", "christmas", "holiday", "secret", "young", "north", "south", "east", "west",
	};

	private readonly HashSet<Guid> _taken = [];
	private readonly List<(string Stem, string Text, List<Read> Films)> _found = [];

	private TitleSeries(IReadOnlyList<IndexEntry> entries, bool silo)
	{
		var films = entries.Where(x => x is { Kind: IndexKind.Movie, Name.Length: > 0 }).ToList();
		if (films.Count == 0 || (!silo && films.Count(x => !string.IsNullOrEmpty(x.TmdbCollection)) >= Math.Max(1, KnownShare * films.Count)))
		{
			return;
		}

		// a film with no year can't be placed before or after another
		var read = films.Where(x => x.Year is > 1880).Select(ReadOf).ToList();
		var named = read.ToLookup(x => x.Whole, StringComparer.Ordinal);
		var shared = read.SelectMany(x => x.Shared.Select(s => (s.Stem, s.Text, Read: x))).ToLookup(x => x.Stem, x => (x.Text, x.Read), StringComparer.Ordinal);

		// "X and the Last: Part 1" and "Part 2" are the end of X's series, when two more of its films are here: after the shared words
		bool Ending(IGrouping<string, Read> group) => group.First().Shared.Any(s => s.Stem.Length < group.Key.Length && group.Key.StartsWith(s.Stem, StringComparison.Ordinal)
			&& shared[s.Stem].Select(x => x.Read).Concat(named[s.Stem]).Count(x => !x.Whole.StartsWith(group.Key, StringComparison.Ordinal)) >= 2);
		var numbered = read.Where(x => x.Stem is not null).GroupBy(x => x.Stem!, StringComparer.Ordinal).ToLookup(Ending);
		void Number(IGrouping<string, Read> group) => ByNumber(group.Key, [.. group], [.. named[group.Key]], [.. shared[group.Key].Select(x => x.Read)]);
		foreach (var group in numbered[false])
		{
			Number(group);
		}

		// the most films first, then the longer words ("Mission: Impossible" before "Mission")
		foreach (var group in shared.OrderByDescending(x => x.Count()).ThenByDescending(x => x.Key.Length).ThenBy(x => x.Key, StringComparer.Ordinal))
		{
			if (group.Count() > SharedMost || group.Key.Split(' ').Any(Umbrella.Contains))
			{
				continue; // "National Theatre Live: Hamlet": who shows it, not what it is of
			}

			ByWords(group.Key, group.First().Text, [.. group.Select(x => x.Read).DistinctBy(x => x.Film.Id)], [.. named[group.Key]]);
		}

		foreach (var group in numbered[true])
		{
			Number(group);
		}

		ByStart(read);

		All = [.. _found.GroupBy(x => x.Stem, StringComparer.Ordinal).SelectMany(g => g.Select(x =>
			new Series($"{KeyPrefix}{x.Stem}" + (g.Count() > 1 ? $"|{x.Films.Min(f => f.Year)}" : ""), x.Text, [.. x.Films.Select(f => f.Film)])))];
		foreach (var series in All)
		{
			var known = series.Films.Select(x => x.TmdbCollection).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.Ordinal).ToList();
			if (known.Count > 1)
			{
				continue; // TMDb says they are of two
			}

			if (known.Count == 1)
			{
				_became[series.Key] = known[0]!;
			}

			foreach (var film in series.Films)
			{
				_of[film.Id] = series;
			}
		}

		All = [.. All.Where(x => x.Films.All(f => string.IsNullOrEmpty(f.TmdbCollection)))];
	}

	private static Read ReadOf(IndexEntry film)
	{
		var name = film.Name.Trim();
		var read = new Read(film, film.Year!.Value, Key(name))
		{
			Shared = !MayShare(name) ? [] : [.. Ends().Matches(name).Select(m => name[..m.Index].Trim()).Where(x => Key(x).Length >= 3).Select(x => (Key(x), x)).DistinctBy(x => x.Item1)],
		};
		return MayBeNumbered(name) && Numbered().Match(name) is { Success: true } match && NumberOf(match.Groups["n"].Value) is > 0 and <= HighestNumber and var number
			? read with { Stem = Key(match.Groups["stem"].Value), StemText = match.Groups["stem"].Value.TrimEnd(' ', ':', ',', '-', '–', '—'), Number = number }
			: read;
	}

	private static int NumberOf(string text) =>
		int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number
			: Math.Max(Array.FindIndex(Words, x => x.Equals(text, StringComparison.OrdinalIgnoreCase)), Array.FindIndex(Roman, x => x.Equals(text, StringComparison.OrdinalIgnoreCase))) + 1;

	// most titles have neither, and a library has 150,000 of them: the patterns only read those that might
	private static bool MayShare(string name) => name.AsSpan().IndexOfAny(":-–—") >= 0 || name.Contains(" and the ", StringComparison.OrdinalIgnoreCase);

	private static bool MayBeNumbered(string name)
	{
		foreach (var word in name.AsSpan().Split(' '))
		{
			var text = name.AsSpan(word).TrimEnd(":,–—-");
			if (word.Start.Value > 0 && text.Length > 0 && (char.IsAsciiDigit(text[0]) || !text.ContainsAnyExcept("IVXivx")
				|| Before.Contains(text.ToString())))
			{
				return true;
			}
		}

		return false;
	}

	private static readonly HashSet<string> Before = new(StringComparer.OrdinalIgnoreCase) { "part", "chapter", "volume", "vol", "vol.", "episode" };

	// the title without case or punctuation: "Mission: Impossible -" and "Mission Impossible" are one
	private static string Key(string text)
	{
		var key = new System.Text.StringBuilder(text.Length + 4);
		var gap = false;
		void Add(char c)
		{
			if (gap && key.Length > 0)
			{
				key.Append(' ');
			}

			gap = false;
			key.Append(c);
		}

		foreach (var c in text)
		{
			switch (c)
			{
				case '\'' or '’':
					break;
				case '&':
					gap = true;
					Add('a');
					key.Append("nd");
					gap = true;
					break;
				case ' ' or ':' or ',' or '.' or '-' or '–' or '—' or '!' or '?' or '/' or '"':
					gap = true;
					break;
				default:
					Add(char.ToLowerInvariant(c));
					break;
			}
		}

		// "The Evil Dead", "Evil Dead II"
		var made = key.ToString();
		return made.StartsWith("the ", StringComparison.Ordinal) && made.Length > 4 ? made[4..] : made;
	}

	// ---- numbered ------------------------------------------------------------------------------------------------------------

	private void ByNumber(string stem, List<Read> numbered, List<Read> named, List<Read> shared)
	{
		// each number belongs to the latest film of that name before it: "Frost 2" (2019) is the 2013 "Frost"'s, not the 2010 one's
		var firsts = named.Concat(numbered.Where(x => x.Number == 1)).DistinctBy(x => x.Film.Id).OrderBy(x => x.Year).ToList();
		foreach (var run in numbered.Where(x => x.Number > 1).GroupBy(x => firsts.Where(f => f.Year <= x.Year).Select(f => (int?)f.Year).LastOrDefault()))
		{
			var chain = new List<Read>();
			var skipped = false; // a number is missing between two of them
			if (run.Key is { } year)
			{
				// two films of that name in that year: either could be the first
				if (firsts.Where(f => f.Year == year).ToList() is not [var first])
				{
					continue;
				}

				chain.Add(first);
			}

			foreach (var number in run.GroupBy(x => x.Number).OrderBy(x => x.Key))
			{
				var last = chain.Count == 0 ? null : chain[^1];
				var from = last is null ? 1 : Math.Max(last.Number, 1);
				if (last is null && number.Key != 2)
				{
					break; // no first film and no second: "Henry V", "Apollo 13"
				}

				var fits = number.Where(x => last is null || (x.Year >= last.Year && number.Key - from <= Skip && Backed(x, chain, number.Key - from > 1))).ToList();
				if (fits.Count > 1)
				{
					fits = [.. fits.Where(x => chain.Exists(c => Strong(x.Film, c.Film)))];
				}

				if (fits is not [var next])
				{
					break;
				}

				skipped |= number.Key - from > 1;
				chain.Add(next);
			}

			// with no first film here, two numbers alone could be anything's ("Richard II", "Richard III"), and so could one that
			// skips a number ("Route", "Route 3"): three
			if (chain.Count < (run.Key is null || skipped ? 3 : 2))
			{
				continue;
			}

			// and the films of the series with no number ("X: The Return"), backed by a studio or a person
			var (begins, ends) = (chain[0].Year, chain[^1].Year);
			foreach (var other in (shared.Count > SharedMost ? [] : shared).Where(x => x.Number == 0 && !chain.Contains(x) && x.Year >= begins - (run.Key is null ? 5 : 0) && x.Year <= ends + YearsApart).DistinctBy(x => x.Film.Id).OrderBy(x => x.Year).ToList())
			{
				if (chain.Exists(c => Strong(other.Film, c.Film) && Genres(other.Film, c.Film)))
				{
					chain.Add(other);
				}
			}

			Take(stem, chain.Find(x => x.Whole == stem)?.Film.Name.Trim() ?? chain.Find(x => x.StemText is not null)!.StemText!, chain);
		}
	}

	private static bool Backed(Read film, List<Read> chain, bool jumped)
	{
		var near = chain[^1];
		return chain.Exists(x => Person(film.Film, x.Film) || (Studio(film.Film, x.Film) && Genres(film.Film, x.Film))) ? film.Year - near.Year <= YearsApart
			: !jumped && film.Year - near.Year <= YearsApartOnGenres && Genres(film.Film, near.Film) && !Apart(film.Film, near.Film);
	}

	// ---- shared words --------------------------------------------------------------------------------------------------------

	private void ByWords(string stem, string text, List<Read> films, List<Read> named)
	{
		films = [.. films.Where(x => !_taken.Contains(x.Film.Id) && !Strand(x.Film)).OrderBy(x => x.Year).ThenBy(x => x.Film.Id)];
		if (films.Count == 0)
		{
			return;
		}

		// the film named by the words alone, when there is one: the latest before them
		var bases = named.Where(x => !_taken.Contains(x.Film.Id) && !Strand(x.Film) && x.Year <= films[0].Year).OrderBy(x => x.Year).ToList();
		var first = bases.Count > 0 && bases.Count(x => x.Year == bases[^1].Year) == 1 ? bases[^1] : null;
		// the longest run of them, from whichever film begins it: an older film of that name may have nothing to do with the rest
		List<Read> all = first is null ? films : [first, .. films], chain = [];
		for (var i = 0; i < all.Count - chain.Count; i++)
		{
			List<Read> run = [all[i]];
			foreach (var film in all.Skip(i + 1))
			{
				if (run.Exists(c => Genres(film.Film, c.Film) && Strong(film.Film, c.Film)) && (film.Year - run[^1].Year <= YearsApartOnGenres || run.Exists(c => film.Year - c.Year <= YearsApartOnBoth && Both(film.Film, c.Film))))
				{
					run.Add(film);
				}
			}

			chain = run.Count > chain.Count ? run : chain;
		}

		// a pair is the first film and one with a person of it: a studio makes many films of one hero. With no first film, three, two of
		// them with a person in common; and one word alone is a subject then ("Christmas: …"), not a series. That person is in half
		// of the others at least: a heading with one actor in two of its many films is a shelf
		var led = first is not null && chain[0] == first;
		if ((chain.Count >= SharedLeast && (led || (stem.Contains(' ') && chain.Exists(a => chain.Count(b => a != b && Person(a.Film, b.Film)) * 2 >= chain.Count))))
			|| (chain.Count == 2 && led && Person(chain[0].Film, chain[1].Film)))
		{
			Take(stem, first is not null && chain.Contains(first) ? first.Film.Name.Trim() : text, chain);
		}
	}

	// ---- the same first words ------------------------------------------------------------------------------------------------

	// "Bill & Ted's Bogus Journey", "Bill & Ted Face the Music": two telling words the titles begin with, and a person in every one of them.
	// Every film here that begins so must fit, or the words tell nothing; and they aren't the name of one of the films' makers ("Tyler Perry's …")
	private void ByStart(List<Read> read)
	{
		foreach (var group in read.Select(x => (Read: x, Start: StartOf(x.Film.Name))).Where(x => x.Start is not null).GroupBy(x => x.Start!, x => x.Read, StringComparer.Ordinal))
		{
			var films = group.OrderBy(x => x.Year).ThenBy(x => x.Film.Id).ToList();
			if (films.Count < 2 || films.Exists(x => _taken.Contains(x.Film.Id) || Strand(x.Film)) || films.Select(x => x.Whole).Distinct(StringComparer.Ordinal).Count() < films.Count
				|| films.Exists(x => x.Film.People.Any(p => p?.Name is { } name && StartOf(name) == group.Key)))
			{
				continue;
			}

			var led = films[0].Film.People.Any(p => p?.Name is { Length: > 0 } name && films.TrueForAll(x => x.Film.People.Any(y => string.Equals(y?.Name, name, StringComparison.OrdinalIgnoreCase))));
			if (led && films.Skip(1).Zip(films, (x, before) => x.Year - before.Year <= YearsApartOnBoth && Genres(x.Film, before.Film)).All(x => x))
			{
				Take(group.Key, NameOf(films[0].Film.Name, group.Key), films);
			}
		}
	}

	// a title's first two words when both tell something ("bill and ted" is two); null when they don't
	private static string? StartOf(string name)
	{
		var words = Key(name.Replace("'s ", " ", StringComparison.Ordinal).Replace("’s ", " ", StringComparison.Ordinal)).Split(' ');
		var second = words.Length > 2 && words[1] == "and" ? 2 : 1;
		return words.Length > second && Tells(words[0]) && Tells(words[second]) ? string.Join(' ', words.Take(second + 1)) : null;
	}

	private static bool Tells(string word) => word.Length >= 3 && !Plain.Contains(word) && !Umbrella.Contains(word) && word.All(char.IsLetter);

	// the first words as the title writes them, without the possessive
	private static string NameOf(string title, string start)
	{
		var name = string.Join(' ', title.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(start.Split(' ').Length)).TrimEnd(':', ',');
		return name.EndsWith("'s", StringComparison.Ordinal) || name.EndsWith("’s", StringComparison.Ordinal) ? name[..^2] : name;
	}

	// a strand of documentaries or concerts, or a comedian's specials ("Name: A", "Name: B": comedy and nothing else)
	private static bool Strand(IndexEntry film) => film.Genres.Any(x => x is not null && Strands.Contains(x)) || film.Genres is ["Comedy"];

	// ---- what backs two films ------------------------------------------------------------------------------------------------

	private static bool Strong(IndexEntry a, IndexEntry b) => Studio(a, b) || Person(a, b);

	private static bool Both(IndexEntry a, IndexEntry b) => Studio(a, b) && Person(a, b);

	private static bool Studio(IndexEntry a, IndexEntry b) => a.Studios.Any(x => x is not null && b.Studios.Contains(x, StringComparer.OrdinalIgnoreCase));

	private static bool Person(IndexEntry a, IndexEntry b) => a.People.Any(x => x?.Name is { Length: > 0 } name && b.People.Any(y => string.Equals(y?.Name, name, StringComparison.OrdinalIgnoreCase)));

	// both name their studios, or both their people, and none is the same: a sequel in name only
	private static bool Apart(IndexEntry a, IndexEntry b) => (a.Studios.Length > 0 && b.Studios.Length > 0 && !Studio(a, b)) || (a.People.Length > 0 && b.People.Length > 0 && !Person(a, b));

	private static bool Genres(IndexEntry a, IndexEntry b) => a.Genres.Any(x => x is not null && b.Genres.Contains(x, StringComparer.OrdinalIgnoreCase));

	private void Take(string stem, string text, List<Read> films)
	{
		if (films.Exists(x => _taken.Contains(x.Film.Id)))
		{
			return; // in another series already
		}

		_taken.UnionWith(films.Select(x => x.Film.Id));
		_found.Add((stem, text, films));
	}
}
