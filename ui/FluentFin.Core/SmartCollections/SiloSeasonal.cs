using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections.Builders;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.SmartCollections;

// Nixie 1.12 (silo, B7): Silo's seasonal picks fill Nixie's holiday rows (briefs/112-plan.md, B7; briefs/silo-plan.md, Phase 2b).
// Nixie's Christmas, Thanksgiving and Halloween rows were made of TMDb keywords alone, so a library without them had none. Silo's
// Seasonal Picks row is curated public lists (MDBList's, which Silo downloads and matches on the server) for the holiday in season, so
// its titles join Nixie's rows as candidates: Nixie's windows (SeasonalBuilder) and Nixie's order (Best.Ranked) stay. No outside
// service is asked by Nixie: only Silo, through the kept native session and the account's one budget. A server that isn't Silo, or a
// read that fails, leaves today's Nixie.

/// <summary>
/// Nixie 1.12 (silo, B7): Silo's seasonal picks, by Nixie's holiday (<see cref="SiloSeasonalRead.Holidays"/>): the titles of Silo's
/// Seasonal Picks row while it was on that holiday, tied to the index's titles. A holiday's picks stay until Silo's row is on it again
/// (<see cref="SiloSeasonalRead.KeptFor"/> at most), so Nixie's windows, which open before Silo's (Christmas on 20 November, Silo's on
/// 1 December), have last season's picks. Saved with the index under short names; an index of a server that isn't Silo has none.
/// </summary>
public sealed record SiloSeasonal
{
	/// <summary>
	/// When the last read that finished began: with <see cref="DayDone"/>, the next is due on another local day; without it,
	/// <see cref="SiloSeasonalRead.Again"/> after it.
	/// </summary>
	[JsonPropertyName("at")]
	public DateTimeOffset ReadAt { get; init; }

	/// <summary>When the last read began, done or not: the next waits <see cref="LibraryIndex.NativeDeltaEvery"/> from it.</summary>
	[JsonPropertyName("tried")]
	public DateTimeOffset TriedAt { get; init; }

	/// <summary>
	/// The review's Minor 1: whether the read at <see cref="ReadAt"/> settled its local day: it found Silo's row on one of Nixie's
	/// holidays whose window was open on the PC's date, or no row Silo shows follows one of those (nothing to wait for). A read before
	/// Silo's row moved on (1 December at 1 AM, the row still on Thanksgiving) leaves the day open.
	/// </summary>
	[JsonPropertyName("done")]
	public bool DayDone { get; init; }

	/// <summary>Each holiday's picks, by Nixie's key ("christmas", "thanksgiving", "halloween").</summary>
	[JsonPropertyName("h")]
	public IReadOnlyDictionary<string, SiloHolidayPicks> Holidays { get; init => field = value ?? new Dictionary<string, SiloHolidayPicks>(); } = new Dictionary<string, SiloHolidayPicks>();

	/// <summary>Whether two reads hold the same picks (the times aside): a read that brought nothing new publishes nothing.</summary>
	public bool SamePicks(SiloSeasonal? other) =>
		other is not null && Holidays.Count == other.Holidays.Count && Holidays.All(x => other.Holidays.TryGetValue(x.Key, out var o) && x.Value.Same(o));
}

/// <summary>Nixie 1.12 (silo, B7): one holiday's picks: the index's title ids in Silo's order, the row's title Silo gave, and when they were read.</summary>
public sealed record SiloHolidayPicks
{
	[JsonPropertyName("ids")]
	public Guid[] Titles { get; init => field = value ?? []; } = [];

	/// <summary>Silo's row title for it ("Christmas Favorites"): kept for the log and tests, never shown alone.</summary>
	[JsonPropertyName("t")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? Label { get; init; }

	[JsonPropertyName("at")]
	public DateTimeOffset ReadAt { get; init; }

	public bool Same(SiloHolidayPicks other) => Label == other.Label && Titles.SequenceEqual(other.Titles);
}

/// <summary>
/// Nixie 1.12 (silo, B7): a Seasonal Picks row the profile shows: its id, and the holidays its config lets it follow (Silo's theme keys;
/// null when the config wasn't given).
/// </summary>
internal sealed record SiloSeasonalRow(string Id, IReadOnlySet<string>? Follows);

/// <summary>
/// Nixie 1.12 (silo, B7): one read of Silo's seasonal picks for the index (<see cref="SiloSeasonal"/>), through the kept native session:
/// <list type="number">
/// <item>the holidays Silo's Seasonal Picks rows can follow (<c>GET /api/v2/sections/seasonal-themes</c>): whether Silo has any of Nixie's
/// three, and each one's name and its vibes' row titles (how a row Silo titled without a key is told apart);</item>
/// <item>the profile's Home rows (<c>GET /api/v2/profile/sections/settings</c>): the Seasonal Picks ones (<c>seasonal_themed</c>), at most
/// <see cref="SectionsMost"/>;</item>
/// <item>each one's cards (<c>GET /api/v2/home/sections/{id}/items</c>): its holiday from its <c>title_key</c>
/// (<c>home.section.seasonal.&lt;theme&gt;.&lt;vibe&gt;</c>), else its title, and its titles tied by provider ids
/// (<see cref="SiloIdMap"/>). A row out of season has no cards and no holiday's key, and is passed by.</item>
/// </list>
/// One request at a time, each tried <see cref="SiloCatalogRead.Tries"/> times; a busy server's pause is waited out by the account's
/// budget; a refused session stops the read; a 403 or 404 is "none" for that part. Nothing is written to Silo.
/// </summary>
internal sealed class SiloSeasonalRead(Func<string, CancellationToken, Task<JsonDocument>> get, SiloBudget budget, TimeProvider time, ILogger? log)
{
	/// <summary>Nixie's holiday rows Silo's picks fill: its keys are Silo's theme keys (<c>SeasonalTheme.key</c>).</summary>
	public static IReadOnlyList<string> Holidays { get; } = [Christmas, Thanksgiving, Halloween];

	public const string Christmas = "christmas";
	public const string Thanksgiving = "thanksgiving";
	public const string Halloween = "halloween";

	/// <summary>Seasonal Picks rows read at most (a server's row and the profile's own).</summary>
	public const int SectionsMost = 4;

	/// <summary>A holiday's picks are used this long after they were read at most (until the same holiday next year, and a month).</summary>
	public static readonly TimeSpan KeptFor = TimeSpan.FromDays(400);

	/// <summary>
	/// The review's Minor 1: how soon a read that left its day open (<see cref="SiloSeasonal.DayDone"/>) is followed by the next, at
	/// the most: Silo's row moves on by its server's days (UTC by default), hours after the PC's.
	/// </summary>
	public static readonly TimeSpan Again = TimeSpan.FromHours(3);

	/// <summary>Silo's key of a seasonal row's in-season title: <c>home.section.seasonal.&lt;theme&gt;.&lt;vibe&gt;</c>.</summary>
	public const string TitleKeyPrefix = "home.section.seasonal.";

	/// <summary>The requests this read made (every try).</summary>
	public int Requests { get; private set; }

	/// <summary>Whether the read is still wanted (Settings: In season on); checked before each request (rule 9).</summary>
	internal Func<bool> Wanted { get; init; } = () => true;

	/// <summary>How a short pause between tries is waited (tests shorten it).</summary>
	internal Func<TimeSpan, CancellationToken, Task> Pause { get; init; } = Task.Delay;

	/// <summary>
	/// Whether one of Nixie's holiday windows is open on <paramref name="local"/> (the PC's own date): only then is Silo asked
	/// (<see cref="SeasonalBuilder.IsHalloween"/>, <see cref="SeasonalBuilder.IsThanksgiving"/>, <see cref="SeasonalBuilder.IsChristmas"/>).
	/// </summary>
	public static bool AnyOpen(DateTimeOffset local) => Holidays.Any(x => Open(x, local));

	/// <summary>Whether Nixie's window for <paramref name="holiday"/> (one of <see cref="Holidays"/>) is open on <paramref name="local"/>.</summary>
	public static bool Open(string holiday, DateTimeOffset local) => holiday switch
	{
		Christmas => SeasonalBuilder.IsChristmas(local),
		Thanksgiving => SeasonalBuilder.IsThanksgiving(local),
		Halloween => SeasonalBuilder.IsHalloween(local),
		_ => false,
	};

	/// <summary>
	/// The read: the picks it found laid over what the index had (<see cref="SiloIndex.Seasonal"/>), whether it finished, and why not.
	/// <see cref="SiloSeasonal.TriedAt"/> is when it began, done or not; <see cref="SiloSeasonal.ReadAt"/> and
	/// <see cref="SiloSeasonal.DayDone"/> only when it finished. A holiday's picks older than <see cref="KeptFor"/> go; so do, when the
	/// read finished, those of a holiday no row Silo shows follows any longer (the review's Minor 3). A read that stopped keeps them.
	/// </summary>
	public async Task<(SiloSeasonal Seasonal, bool Complete, string Why)> ReadAsync(IndexSnapshot index, CancellationToken cancellationToken)
	{
		var began = time.GetUtcNow();
		var watch = Stopwatch.StartNew();
		var had = index.Silo?.Seasonal ?? new SiloSeasonal();
		var holidays = new Dictionary<string, SiloHolidayPicks>(had.Holidays, StringComparer.Ordinal);
		var why = "";
		var sections = 0;
		var found = new List<string>();
		var gone = new HashSet<string>(StringComparer.Ordinal);

		// 1. the holidays Silo's rows can follow: their names and vibes' titles, by theme
		Dictionary<string, string>? titles = null;
		var (catalog, noCatalog) = await Ask("/api/v2/sections/seasonal-themes", cancellationToken).ConfigureAwait(false);
		using (catalog)
		{
			titles = noCatalog ? [] : catalog is null ? null : TitlesOf(catalog.RootElement);
			why = titles is null ? "the holidays couldn't be read" : why;
		}

		// 2. the profile's Seasonal Picks rows it shows (none asked when Silo follows none of Nixie's holidays)
		List<SiloSeasonalRow>? rows = null;
		if (why.Length == 0 && titles!.Count > 0)
		{
			var (settings, noSettings) = await Ask("/api/v2/profile/sections/settings", cancellationToken).ConfigureAwait(false);
			using (settings)
			{
				rows = noSettings ? [] : settings is null ? null : SeasonalRows(settings.RootElement);
				why = rows is null ? "the Home rows couldn't be read" : why;
			}
		}

		// 3. each row's cards, tied to the index's titles, under the holiday it is on now
		if (why.Length == 0 && rows is { Count: > 0 })
		{
			var map = new SiloIdMap(index.Entries);
			foreach (var id in rows.Take(SectionsMost).Select(x => x.Id))
			{
				var (section, none) = await Ask($"/api/v2/home/sections/{Uri.EscapeDataString(id)}/items?image_size=small", cancellationToken).ConfigureAwait(false);
				using (section)
				{
					if (none)
					{
						gone.Add(id); // removed since the settings were read: it follows nothing now
						continue;
					}

					if (section is null)
					{
						why = "a Seasonal Picks row couldn't be read";
						break;
					}

					sections++;
					if (HolidayOf(section.RootElement, titles!) is not { } holiday)
					{
						continue; // out of season, a holiday Nixie has no row for, or a title Nixie can't place
					}

					var picks = new SiloHolidayPicks { Titles = [.. Tied(section.RootElement, map)], Label = Text(section.RootElement, "title"), ReadAt = began };
					// two rows on one holiday (the server's and the profile's): their titles together, the first row's first
					holidays[holiday] = found.Contains(holiday) && holidays.TryGetValue(holiday, out var first)
						? picks with { Titles = [.. first.Titles.Concat(picks.Titles).Distinct()], Label = first.Label }
						: picks;
					if (!found.Contains(holiday))
					{
						found.Add(holiday);
					}
				}
			}
		}

		foreach (var old in holidays.Where(x => began - x.Value.ReadAt > KeptFor || x.Value.ReadAt - began > TimeSpan.FromDays(1)).Select(x => x.Key).ToList())
		{
			holidays.Remove(old); // last season's, past its use (or dated ahead of this PC's clock)
		}

		var complete = why.Length == 0;
		var dropped = 0;
		var dayDone = had.DayDone;
		if (complete)
		{
			// the review's Minor 3: Silo's answer is whole, so a holiday no row it shows follows (not enabled, the row hidden or removed,
			// a route this Silo hasn't) loses its picks, and Nixie's row is its own again; a read that stopped (a failure, a 5xx) keeps them
			var offered = titles!.Values.ToHashSet(StringComparer.Ordinal);
			var follows = (rows ?? []).Where(x => !gone.Contains(x.Id)).SelectMany(x => x.Follows ?? offered).ToHashSet(StringComparer.Ordinal);
			follows.IntersectWith(offered);
			follows.UnionWith(found);
			foreach (var stopped in holidays.Keys.Where(x => !follows.Contains(x)).ToList())
			{
				holidays.Remove(stopped);
				dropped++;
			}

			// the review's Minor 1: the day is done when the row was on a holiday whose window is open on the PC's date, or when no row
			// follows one (nothing to wait for); else Silo's row hasn't moved on yet, and it's asked again after Again
			var local = TimeZoneInfo.ConvertTime(began, time.LocalTimeZone);
			var open = Holidays.Where(x => Open(x, local)).ToHashSet(StringComparer.Ordinal);
			dayDone = found.Any(open.Contains) || !follows.Overlaps(open);
		}

		var seasonal = had with { TriedAt = began, ReadAt = complete ? began : had.ReadAt, DayDone = dayDone, Holidays = holidays };
		log?.LogInformation("Library index: Silo's seasonal picks{Part}: {Holidays} of Nixie's holidays offered, {Rows} Seasonal Picks rows read, on {Found}; {Titles} titles tied, {Dropped} holidays' picks dropped; {Next}; {Requests} requests, {Seconds:0.0} s",
			complete ? "" : " (stopped: " + why + ")", titles?.Values.Distinct().Count() ?? 0, sections, found.Count == 0 ? "none" : string.Join(", ", found),
			found.Sum(x => holidays[x].Titles.Length), dropped, !complete ? "asked again later" : dayDone ? "done for today" : "Silo's row hasn't moved on: asked again in 3 h",
			Requests, watch.Elapsed.TotalSeconds);
		return (seasonal, complete, why);
	}

	/// <summary>
	/// The holiday a Seasonal Picks row is on (one of <see cref="Holidays"/>), from its <c>title_key</c>, else from its title (a vibe's
	/// title or the holiday's name, as <paramref name="titles"/> has them); null when it's on none of them (out of season: no cards).
	/// </summary>
	internal static string? HolidayOf(JsonElement section, IReadOnlyDictionary<string, string> titles)
	{
		if (section.ValueKind != JsonValueKind.Object || !section.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0)
		{
			return null;
		}

		if (Text(section, "title_key") is { } key && key.StartsWith(TitleKeyPrefix, StringComparison.Ordinal))
		{
			var theme = key[TitleKeyPrefix.Length..].Split('.')[0];
			return Holidays.Contains(theme) ? theme : null;
		}

		return Text(section, "title") is { } title && titles.TryGetValue(title.Trim(), out var named) ? named : null;
	}

	// the row and vibe titles of Silo's holidays that Nixie has rows for, to the holiday's key (case aside); empty when it has none
	internal static Dictionary<string, string> TitlesOf(JsonElement root)
	{
		var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (!root.TryGetProperty("themes", out var themes) || themes.ValueKind != JsonValueKind.Array)
		{
			return titles;
		}

		foreach (var theme in themes.EnumerateArray())
		{
			if (Text(theme, "key") is not { } key || !Holidays.Contains(key))
			{
				continue;
			}

			var names = new List<string?> { Text(theme, "name") };
			if (theme.TryGetProperty("vibes", out var vibes) && vibes.ValueKind == JsonValueKind.Array)
			{
				names.AddRange(vibes.EnumerateArray().SelectMany(v => new[] { Text(v, "title"), Text(v, "name") }));
			}

			foreach (var name in names.OfType<string>().Select(x => x.Trim()).Where(x => x.Length > 0))
			{
				titles.TryAdd(name, key);
			}
		}

		return titles;
	}

	// the profile's Seasonal Picks rows it shows, in the page's order, each once: a row it hid is passed by (the review's Minor 2), and
	// one it removed isn't listed. The cards of the first SectionsMost are read
	internal static List<SiloSeasonalRow> SeasonalRows(JsonElement root)
	{
		var rows = new List<SiloSeasonalRow>();
		if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
		{
			return rows;
		}

		foreach (var row in items.EnumerateArray())
		{
			if (Text(row, "section_type") == "seasonal_themed" && Text(row, "id") is { Length: > 0 } id && rows.All(x => x.Id != id)
				&& !(row.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.True))
			{
				rows.Add(new SiloSeasonalRow(id, FollowsOf(row)));
			}
		}

		return rows;
	}

	// the holidays a row follows, as Silo's seasonal recipe takes its config: enabled_themes when it has any, else the older single
	// theme; null when the config isn't given (taken as every holiday Silo offers: nothing is dropped on what isn't known)
	private static IReadOnlySet<string>? FollowsOf(JsonElement row)
	{
		if (!row.TryGetProperty("config", out var config) || config.ValueKind != JsonValueKind.Object)
		{
			return null;
		}

		if (config.TryGetProperty("enabled_themes", out var enabled) && enabled.ValueKind == JsonValueKind.Array && enabled.GetArrayLength() > 0)
		{
			return enabled.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal);
		}

		return Text(config, "theme") is { Length: > 0 } theme ? new HashSet<string>(StringComparer.Ordinal) { theme } : new HashSet<string>(StringComparer.Ordinal);
	}

	// the index titles a row's cards tie to, in their order, each once (the first copy of each)
	private static IEnumerable<Guid> Tied(JsonElement root, SiloIdMap map)
	{
		if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
		{
			yield break;
		}

		var seen = new HashSet<Guid>();
		foreach (var item in items.EnumerateArray())
		{
			if (SiloCatalogRead.Card(item) is { Type: { } kind } card && map.Find(kind, card.Tmdb, card.Tvdb, card.Imdb, card.ContentId) is { Count: > 0 } ids && seen.Add(ids[0]))
			{
				yield return ids[0];
			}
		}
	}

	// one request, tried again after a pause (the budget waits out a busy server's); (null, false) when every try failed, the session
	// was refused or the read is no longer wanted; (null, true) for a 403 or 404 (none)
	private async Task<(JsonDocument? Doc, bool Missing)> Ask(string path, CancellationToken cancellationToken)
	{
		for (var tried = 1; ; tried++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (!Wanted() || budget.Spent)
			{
				return (null, false);
			}

			try
			{
				Requests++;
				return (await get(path, cancellationToken).ConfigureAwait(false), false);
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Other && ex.Status is 403 or 404)
			{
				return (null, true); // a route this server doesn't serve, or one the profile may not use: asked again on another day
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Refused || ex.Failure == SiloFailure.Other && ex.Status is 400 or 422)
			{
				log?.LogInformation("Library index: Silo refused a seasonal picks read ({Status} {Code}): the read stops", ex.Status, ex.Code ?? "");
				return (null, false);
			}
			catch (SiloException ex) when (tried < SiloCatalogRead.Tries)
			{
				log?.LogInformation("Library index: a seasonal picks read didn't come ({Failure} {Status}), try {Try} of {Tries}", ex.Failure, ex.Status, tried, SiloCatalogRead.Tries);
				if (ex.Failure != SiloFailure.Busy)
				{
					await Pause(TimeSpan.FromSeconds(tried), cancellationToken).ConfigureAwait(false);
				}
			}
			catch (SiloException ex)
			{
				log?.LogInformation("Library index: a seasonal picks read didn't come after {Tries} tries ({Failure} {Status})", SiloCatalogRead.Tries, ex.Failure, ex.Status);
				return (null, false);
			}
		}
	}

	private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// Nixie 1.12 (silo, B7): what the seasonal rows read of <see cref="SiloSeasonal"/>: a holiday's picks as titles (copies are one,
/// <see cref="CanonicalTitles"/>), in Silo's order; none for an index that has none (a server that isn't Silo), or picks older than
/// <see cref="SiloSeasonalRead.KeptFor"/>. Made once a build context and holiday.
/// </summary>
internal static class SiloSeasonalPicks
{
	private static readonly ConditionalWeakTable<BuildContext, Dictionary<string, IReadOnlyList<IndexEntry>>> s_made = new();

	public static IReadOnlyList<IndexEntry> Of(BuildContext context, string holiday)
	{
		if (context.Index.Silo?.Seasonal is not { } seasonal || !seasonal.Holidays.TryGetValue(holiday, out var picks) || picks.Titles.Length == 0
			|| context.Now - picks.ReadAt > SiloSeasonalRead.KeptFor)
		{
			return [];
		}

		var made = s_made.GetValue(context, _ => new Dictionary<string, IReadOnlyList<IndexEntry>>(StringComparer.Ordinal));
		lock (made)
		{
			if (!made.TryGetValue(holiday, out var titles))
			{
				var seen = new HashSet<Guid>();
				made[holiday] = titles = [.. picks.Titles.Select(context.Titles.TitleOf).OfType<IndexEntry>().Where(x => seen.Add(x.Id))];
			}

			return titles;
		}
	}
}
