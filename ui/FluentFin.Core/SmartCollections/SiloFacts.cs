using System.Text.Json.Serialization;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.10 (silo, B1): what Silo's native catalog knows of one title that its Jellyfin layer doesn't send (briefs/silo-plan.md, "The
/// biggest find"): TMDb's keywords (the layer's <c>Tags</c> are empty on every list), the critics' and audience scores, TMDb's and IMDb's
/// ratings, the networks, the box set (a TMDb collection id), the content rating and the runtime. Kept lean, under short names, beside the
/// title in the saved index (<see cref="SiloIndex"/>), and laid over the Jellyfin fields the builders read (<see cref="SiloOverlay"/>).
/// </summary>
public sealed record SiloFacts
{
	/// <summary>The native catalog's content id ("movie-tmdb-603"): what the box-set read asks by.</summary>
	[JsonPropertyName("id")]
	public string ContentId { get; init; } = "";

	/// <summary>The matchable keywords (<see cref="Keywords.Kept"/>: lower case, the categories' vetted list), as the index keeps tags.</summary>
	[JsonPropertyName("k")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string[]? Keywords { get; init; }

	/// <summary>1.22: the matchable keywords its summary says, for a title the server sent no keyword for (<see cref="SummaryKeywords"/>): guesses, never the server's.</summary>
	[JsonPropertyName("g")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string[]? Guessed { get; init; }

	/// <summary>How many keywords the title had before the list (kept for the census; the review's Minor 11: it doesn't back a rating).</summary>
	[JsonPropertyName("kc")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public int KeywordCount { get; init; }

	/// <summary>A show's networks ("HBO", "BBC One"): the categories' network rules match them as studios.</summary>
	[JsonPropertyName("n")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string[]? Networks { get; init; }

	/// <summary>Rotten Tomatoes' critics' score, 0-100 (only while the server's admin shows it).</summary>
	[JsonPropertyName("c")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public float? Critic { get; init; }

	/// <summary>Rotten Tomatoes' audience score, 0-100 (only while the server's admin shows it).</summary>
	[JsonPropertyName("a")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public float? Audience { get; init; }

	/// <summary>TMDb's rating, 0-10.</summary>
	[JsonPropertyName("t")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public double? Tmdb { get; init; }

	/// <summary>IMDb's rating, 0-10.</summary>
	[JsonPropertyName("i")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public double? Imdb { get; init; }

	/// <summary>The film's box set: its TMDb collection id (Silo's box set id is it), as <see cref="IndexEntry.TmdbCollection"/>.</summary>
	[JsonPropertyName("b")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? BoxSet { get; init; }

	[JsonPropertyName("r")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? ContentRating { get; init; }

	/// <summary>Minutes.</summary>
	[JsonPropertyName("m")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public int? Runtime { get; init; }

	/// <summary>Whether two titles' facts read alike (the lists by their items, not their references).</summary>
	public bool Same(SiloFacts? other) =>
		other is not null && ContentId == other.ContentId && KeywordCount == other.KeywordCount && Critic == other.Critic && Audience == other.Audience
		&& Tmdb == other.Tmdb && Imdb == other.Imdb && BoxSet == other.BoxSet && ContentRating == other.ContentRating && Runtime == other.Runtime
		&& (Keywords ?? []).SequenceEqual(other.Keywords ?? [], StringComparer.Ordinal) && (Guessed ?? []).SequenceEqual(other.Guessed ?? [], StringComparer.Ordinal) && (Networks ?? []).SequenceEqual(other.Networks ?? [], StringComparer.Ordinal);
}

/// <summary>
/// Nixie 1.10 (silo, B1): the native catalog's facts of one server and user's index: by the index's (Jellyfin-layer) title id, with when
/// the last whole native read and the last read of what changed began, and the box sets' names. Saved with the index (its revision 5);
/// an index without it (an older one, or a server that isn't Silo) has none, and a Silo server's is read once a native session is kept.
/// </summary>
public sealed record SiloIndex
{
	public static SiloIndex Empty { get; } = new();

	/// <summary>When the last whole native read that finished began.</summary>
	public DateTimeOffset WholeAt { get; init; }

	/// <summary>When the last read of what changed (the titles added since, newest first) that read down to the index's newest began; <see cref="WholeAt"/> when none since.</summary>
	public DateTimeOffset DeltaAt { get; init; }

	/// <summary>
	/// The review's Major 2: when the last read of what changed began, done or not: the next waits
	/// <see cref="LibraryIndex.NativeDeltaEvery"/> from it (one that stopped at its pages was asked again at every page visit).
	/// </summary>
	public DateTimeOffset DeltaTriedAt { get; init; }

	/// <summary>
	/// The review's Major 2: more titles were added since the last whole read than a read of what changed reads (2,000): the whole read
	/// comes forward (within <see cref="LibraryIndex.NativeDeltaEvery"/> of the last one at most), not reads of what changed one after
	/// another. Cleared by a whole read that finishes.
	/// </summary>
	public bool WholeDue { get; init; }

	/// <summary>The newest <c>added_at</c> the native catalog had at the last read: the next read of what changed reads down to it.</summary>
	public DateTimeOffset NewestAdded { get; init; }

	/// <summary>Each title's facts, by the index's title id (every copy of a title has its own entry).</summary>
	public IReadOnlyDictionary<Guid, SiloFacts> Facts { get; init => field = value ?? new Dictionary<Guid, SiloFacts>(); } = new Dictionary<Guid, SiloFacts>();

	/// <summary>The box sets' names Silo gives (TMDb's, "… Box Set"), by their TMDb collection id.</summary>
	public IReadOnlyDictionary<string, string> BoxSetNames { get; init => field = value ?? new Dictionary<string, string>(); } = new Dictionary<string, string>();

	/// <summary>Films whose box set was asked (found or not), by title id, and when: asked again after <see cref="SiloCatalogRead.BoxSetAskedFor"/>.</summary>
	public IReadOnlyDictionary<Guid, DateTimeOffset> BoxSetAsked { get; init => field = value ?? new Dictionary<Guid, DateTimeOffset>(); } = new Dictionary<Guid, DateTimeOffset>();

	/// <summary>
	/// 1.10's release candidate: box sets taken as off until then (25 films in a row in no box set). No longer read or set (cleared at
	/// the next box-set step): whether box sets are on is Silo's to say (<see cref="SiloCatalogRead.BoxSetsOn"/>). Kept so a saved index
	/// with it still loads.
	/// </summary>
	public DateTimeOffset? BoxSetsOffUntil { get; init; }

	/// <summary>Native titles no index title could be tied to at the last whole read (a count, for the log).</summary>
	public int Untied { get; init; }

	/// <summary>
	/// Nixie 1.10 (silo, B2): Silo's recommendations for the profile (<see cref="SiloRecs"/>), read at most once a local day after a whole
	/// read; null until the first.
	/// </summary>
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public SiloRecs? Recs { get; init; }

	// 1.12 (silo, B7)
	/// <summary>
	/// Nixie 1.12 (silo, B7): Silo's seasonal picks for Nixie's holiday rows (<see cref="SiloSeasonal"/>), read at most once a local day
	/// while one of their windows is open; null until the first.
	/// </summary>
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public SiloSeasonal? Seasonal { get; init; }
	// end 1.12 (silo, B7)

	/// <summary>
	/// Nixie 1.12 (silo, B4; the review's 4): the profile's own ratings (<see cref="SiloRatings"/>), read on their own at most once a local
	/// day after a whole read, whatever the recommendations' switches say; null until the first.
	/// </summary>
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public SiloRatings? Ratings { get; init; }
}

/// <summary>
/// Nixie 1.10 (silo, B1): ties a native catalog title to the index's titles. Native <c>content_id</c>s ("movie-tmdb-603") are not the
/// Jellyfin layer's item ids; Silo's layer encodes the content id into its GUIDs, but that is not documented, so Nixie ties by the provider
/// ids both sides carry: TMDb, then TheTVDB, then IMDb, a film only to a film and a show only to a show. A card without the id members
/// gives its provider id from its content id. Every copy of a title (a film in two libraries) is tied. A title no id ties gets no facts.
/// </summary>
public sealed class SiloIdMap
{
	private readonly Dictionary<(IndexKind, char, string), List<Guid>> _ids = [];

	public SiloIdMap(IEnumerable<IndexEntry> entries)
	{
		foreach (var entry in entries)
		{
			if (entry is null)
			{
				continue;
			}

			Add(entry.Kind, 't', Number(entry.Tmdb), entry.Id);
			Add(entry.Kind, 'v', Number(entry.Tvdb), entry.Id);
			Add(entry.Kind, 'i', Imdb(entry.Imdb), entry.Id);
		}
	}

	private void Add(IndexKind kind, char provider, string? id, Guid title)
	{
		if (id is null)
		{
			return;
		}

		if (!_ids.TryGetValue((kind, provider, id), out var list))
		{
			_ids[(kind, provider, id)] = list = [];
		}

		if (!list.Contains(title))
		{
			list.Add(title);
		}
	}

	/// <summary>The index titles a native title is (its copies); empty when none ties.</summary>
	public IReadOnlyList<Guid> Find(IndexKind kind, string? tmdb, string? tvdb, string? imdb, string? contentId)
	{
		var (fromContent, provider) = FromContentId(contentId);
		tmdb ??= provider == 't' ? fromContent : null;
		tvdb ??= provider == 'v' ? fromContent : null;
		imdb ??= provider == 'i' ? fromContent : null;
		foreach (var (p, id) in new[] { ('t', Number(tmdb)), ('v', Number(tvdb)), ('i', Imdb(imdb)) })
		{
			if (id is not null && _ids.TryGetValue((kind, p, id), out var found))
			{
				return found;
			}
		}

		return [];
	}

	/// <summary>The provider id a content id carries ("movie-tmdb-603": 603 of TMDb); none for another form.</summary>
	internal static (string? Id, char Provider) FromContentId(string? contentId)
	{
		if (string.IsNullOrEmpty(contentId))
		{
			return (null, ' ');
		}

		var parts = contentId.Split('-', 3);
		return parts.Length == 3 ? parts[1].ToLowerInvariant() switch
		{
			"tmdb" => (parts[2], 't'),
			"tvdb" => (parts[2], 'v'),
			"imdb" => (parts[2], 'i'),
			_ => (null, ' '),
		} : (null, ' ');
	}

	// as CanonicalTitles reads ids: a placeholder (0 or less, an IMDb id that isn't "tt" and digits) is no id
	private static string? Number(string? id) =>
		long.TryParse(id?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0
			? n.ToString(System.Globalization.CultureInfo.InvariantCulture)
			: null;

	private static string? Imdb(string? id) =>
		id?.Trim().ToLowerInvariant() is { Length: > 2 } imdb && imdb.StartsWith("tt", StringComparison.Ordinal) && imdb.AsSpan(2).IndexOfAnyExceptInRange('0', '9') < 0 ? imdb : null;
}

/// <summary>
/// Nixie 1.10 (silo, B1): the native facts laid over the index's titles, so every builder reads them as it reads the Jellyfin fields:
/// <list type="bullet">
/// <item>the matchable keywords join <see cref="IndexEntry.Tags"/> (Collections 2's keyword rules, the seasonal rows, More like); their
/// count does not back a rating (the review's Minor 11: TMDb gives most titles keywords, which says nothing of how good they are);</item>
/// <item>a show's networks join its <see cref="IndexEntry.Studios"/> (the categories' network rules name networks as studios);</item>
/// <item>the critics' score fills <see cref="IndexEntry.Critic"/> and the audience's <see cref="IndexEntry.Audience"/> (the quality score's
/// backing: Acclaimed and Best rated aren't flat); IMDb's rating, else TMDb's, fills a missing <see cref="IndexEntry.Rating"/>;</item>
/// <item>the box set fills <see cref="IndexEntry.TmdbCollection"/> (Franchises, Next in);</item>
/// <item>the content rating and runtime fill missing ones.</item>
/// </list>
/// What the Jellyfin layer sends wins where it sends anything (a facts' value only fills a gap, or joins a list). Applying again with the
/// same facts changes nothing. The review's Minor 11: laid over facts laid before (<paramref name="before"/> of <see cref="Apply"/>), what
/// those gave is taken off first, so a newer native value replaces the older one at the next native read (a value the Jellyfin layer
/// sent equal to the old native one is taken as native: the same value comes back unless Silo changed it).
/// </summary>
public static class SiloOverlay
{
	/// <summary>
	/// The index with its native facts laid over its titles; the same index when it has none. <paramref name="before"/>: the facts its
	/// titles were laid with until now (taken off first, title by title); null for titles read afresh from the Jellyfin layer.
	/// </summary>
	public static IndexSnapshot Apply(IndexSnapshot index, SiloIndex? before = null)
	{
		var silo = index.Silo;
		if (silo is not { Facts.Count: > 0 } && before is not { Facts.Count: > 0 })
		{
			return index;
		}

		var entries = index.Entries;
		List<IndexEntry>? changed = null;
		for (var i = 0; i < entries.Count; i++)
		{
			if (entries[i] is not { } entry)
			{
				continue;
			}

			var old = before?.Facts.TryGetValue(entry.Id, out var o) == true ? o : null;
			var now = silo?.Facts.TryGetValue(entry.Id, out var n) == true ? n : null;
			if (old is null && now is null || ReferenceEquals(old, now) || old is not null && old.Same(now))
			{
				if (now is not null && Over(entry, now) is var same && !ReferenceEquals(same, entry))
				{
					changed ??= [.. entries];
					changed[i] = same;
				}

				continue;
			}

			var laid = now is null ? Under(entry, old!) : Over(old is null ? entry : Under(entry, old), now);
			if (!laid.Equals(entry))
			{
				changed ??= [.. entries];
				changed[i] = laid;
			}
		}

		return changed is null ? index : index with { Entries = changed };
	}

	/// <summary>One title with what <paramref name="old"/> laid over it taken off (a value equal to the old native one is taken as it).</summary>
	public static IndexEntry Under(IndexEntry entry, SiloFacts old)
	{
		var tags = Without(entry.Tags, old.Keywords);
		var studios = entry.Kind == IndexKind.Series ? Without(entry.Studios, old.Networks) : entry.Studios;
		var critic = old.Critic is { } c && entry.Critic == c ? null : entry.Critic;
		var audience = old.Audience is { } a && entry.Audience == a ? null : entry.Audience;
		var rating = (old.Imdb is > 0 ? old.Imdb : old.Tmdb is > 0 ? old.Tmdb : null) is { } r && entry.Rating == r ? null : entry.Rating;
		var collection = old.BoxSet is { } b && entry.TmdbCollection == b ? null : entry.TmdbCollection;
		var official = old.ContentRating is { } cr && entry.OfficialRating == cr ? null : entry.OfficialRating;
		var runtime = old.Runtime is > 0 and var m && entry.RunTimeTicks == m * TimeSpan.TicksPerMinute ? null : entry.RunTimeTicks;
		return entry with { Tags = tags, Guessed = [], Studios = studios, Critic = critic, Audience = audience, Rating = rating, TmdbCollection = collection, OfficialRating = official, RunTimeTicks = runtime };
	}

	private static string[] Without(string[] have, string[]? take)
	{
		if (take is not { Length: > 0 } || have.Length == 0)
		{
			return have;
		}

		var kept = have.Where(x => !take.Contains(x, StringComparer.OrdinalIgnoreCase)).ToArray();
		return kept.Length == have.Length ? have : kept;
	}

	/// <summary>
	/// The TMDb name of a box set Silo named (its id is the TMDb collection's), for Franchises and Next in when TMDb's export isn't on:
	/// Silo shows TMDb's trailing "Collection" as "Box Set", so it is put back ("The Matrix Box Set" is TMDb's "The Matrix Collection",
	/// which <see cref="FranchiseNames.FromTmdb"/> reads); null when Silo named none.
	/// </summary>
	public static string? BoxSetName(IndexSnapshot? index, string tmdbCollection) =>
		index?.Silo?.BoxSetNames.TryGetValue(tmdbCollection, out var title) == true && !string.IsNullOrWhiteSpace(title)
			? title.Trim().EndsWith(" Box Set", StringComparison.Ordinal) ? title.Trim()[..^" Box Set".Length] + " Collection" : title.Trim()
			: null;

	/// <summary>One title with its facts laid over (itself when they add nothing).</summary>
	public static IndexEntry Over(IndexEntry entry, SiloFacts facts)
	{
		var tags = Join(entry.Tags, facts.Keywords);
		// 1.22: what its summary says, only where the server says nothing
		var guessed = tags.Length > 0 || facts.Guessed is not { Length: > 0 } said ? [] : entry.Guessed.SequenceEqual(said, StringComparer.Ordinal) ? entry.Guessed : said;
		var studios = entry.Kind == IndexKind.Series ? Join(entry.Studios, facts.Networks) : entry.Studios;
		var critic = entry.Critic ?? facts.Critic;
		var audience = entry.Audience ?? facts.Audience;
		var rating = entry.Rating is > 0 ? entry.Rating : facts.Imdb is > 0 ? facts.Imdb : facts.Tmdb is > 0 ? facts.Tmdb : entry.Rating;
		var collection = entry.TmdbCollection ?? facts.BoxSet;
		var official = string.IsNullOrEmpty(entry.OfficialRating) ? facts.ContentRating ?? entry.OfficialRating : entry.OfficialRating;
		var runtime = entry.RunTimeTicks is > 0 ? entry.RunTimeTicks : facts.Runtime is > 0 and var minutes ? minutes * TimeSpan.TicksPerMinute : entry.RunTimeTicks;
		if (ReferenceEquals(tags, entry.Tags) && guessed.Length == entry.Guessed.Length && (guessed.Length == 0 || ReferenceEquals(guessed, entry.Guessed)) && ReferenceEquals(studios, entry.Studios) && critic == entry.Critic && audience == entry.Audience
			&& rating == entry.Rating && collection == entry.TmdbCollection && official == entry.OfficialRating && runtime == entry.RunTimeTicks)
		{
			return entry;
		}

		return entry with
		{
			Tags = tags,
			Guessed = guessed,
			Studios = studios,
			Critic = critic,
			Audience = audience,
			Rating = rating,
			TmdbCollection = collection,
			OfficialRating = official,
			RunTimeTicks = runtime,
		};
	}

	// the list with the values it lacks (case aside) added; the same array when it lacks none
	private static string[] Join(string[] have, string[]? add)
	{
		if (add is not { Length: > 0 })
		{
			return have;
		}

		List<string>? joined = null;
		foreach (var value in add)
		{
			if (!string.IsNullOrWhiteSpace(value) && !have.Contains(value, StringComparer.OrdinalIgnoreCase) && joined?.Contains(value, StringComparer.OrdinalIgnoreCase) != true)
			{
				(joined ??= [.. have]).Add(value);
			}
		}

		return joined is null ? have : [.. joined];
	}
}
