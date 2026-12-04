using System.Diagnostics;
using System.Globalization;
using FluentFin.Core.SmartCollections.Anchors;

namespace FluentFin.Core.SmartCollections.Builders;

/// <summary>
/// Nixie 1.10 (silo, B2; 1.9's deferred R4): the taste clusters. Silo's "For you" rows (one per taste cluster of the profile,
/// <see cref="SiloRecs.Rows"/>) become candidates, not finished rows: Nixie names each by the played titles nearest it and orders it its
/// own way.
/// <list type="number">
/// <item>Each played title (<see cref="AnchorData.Played"/>: a show with an episode played, a film played to its end) joins the row it is
/// nearest: Nixie's likeness (<see cref="TitleSimilarity"/>) to the row's first <see cref="CardsCompared"/> titles of its kind, averaged,
/// and Silo's own say (the share of the row's titles in the played title's "because you watched" or "similar" cards, × <see cref="SiloSays"/>),
/// at least <see cref="NearLeast"/>. A title joins one row at most.</item>
/// <item>A row with fewer than <see cref="PlayedLeast"/> played titles is not made: like a category of filters alone, it must hold two of
/// them to be named honestly ("For fans of X and Y"), never by Silo's genre label alone.</item>
/// <item>Its title names the two weightiest of them (<see cref="Taste"/>'s weight × nearness: a show binged first); its reason says what
/// its titles share (<see cref="TitleSimilarity.Shared"/>), else that they are Silo's picks, and names the other played titles inside.</item>
/// <item>Its titles: those the user hasn't started first, then those started, then those finished (its played titles among them), each
/// "Best for you" (<see cref="Best.ForYou"/>, 1.9.1's per-category order). None marked Not interested on Silo.</item>
/// <item>Made with <see cref="Floor"/> or more not started (the lineup's floor).</item>
/// </list>
/// Its id is its two named titles' ("taste:&lt;id&gt;+&lt;id&gt;"), so a cluster named so is the same collection from week to week
/// (the lineup's week holds). Nothing on a server that isn't Silo, or before Silo's rows are read.
/// </summary>
public sealed class TasteClusterBuilder : ISmartCollectionBuilder
{
	public const string IdPrefix = "taste:";

	/// <summary>Not-started titles a cluster needs (the lineup's floor).</summary>
	public const int Floor = 8;

	/// <summary>Played titles a cluster needs: two to name it by.</summary>
	public const int PlayedLeast = 2;

	/// <summary>The played titles a cluster holds at most (after its not-started ones), the nearest first.</summary>
	public const int PlayedMost = 30;

	/// <summary>A row's titles of a kind a played title is compared with (its first: Silo's best).</summary>
	public const int CardsCompared = 12;

	/// <summary>Of a row's titles, those Silo's say is measured on.</summary>
	public const int SiloCompared = 20;

	/// <summary>How much Silo's own say (the share of a row's titles among a played title's Silo cards) counts beside Nixie's likeness.</summary>
	public const double SiloSays = 0.5;

	/// <summary>The least nearness a played title joins a row with: below it, the row isn't like it.</summary>
	public const double NearLeast = 0.04;

	/// <summary>The shared features a reason names, of the first <see cref="MoreLikeBuilder.ReasonFrom"/> titles.</summary>
	public const int Named = 3;

	public SmartCollectionKind Kind => SmartCollectionKind.TasteCluster;

	public IEnumerable<SmartCollection> Build(BuildContext context)
	{
		// a library's presets strip builds every published kind over one library's titles (Whole): a cluster is no chip
		if (context.Whole)
		{
			return [];
		}

		var rows = SiloSuggestions.Rows(context);
		if (rows.Count == 0)
		{
			return [];
		}

		var watch = Stopwatch.StartNew();
		var data = AnchoredSlots.DataOf(context, IndexAnchorSource.For(context));
		// the rows' titles and where the played titles go: made once an index read (each page's build of it uses them)
		var recs = context.Index.Silo!.Recs!;
		if (!s_placed.TryGetValue(context.Index, out var placed) || !ReferenceEquals(placed.Recs, recs))
		{
			var notInterested = SiloSuggestions.NotInterested(context);
			var rowCards = rows.Select(row => CardsOf(context, row, notInterested)).ToList();
			placed = new Placement(recs, rowCards, Place(context, data, rowCards), Taste.Of(context.Titles, context.Index.SeriesPlays));
			s_placed.AddOrUpdate(context.Index, placed);
		}

		var (cards, members, taste) = (placed.Cards, placed.Members, placed.Taste);
		var made = new List<SmartCollection>();
		for (var i = 0; i < rows.Count; i++)
		{
			if (Cluster(context, data, taste, cards[i], members[i]) is { } cluster)
			{
				made.Add(cluster);
			}
		}

		context.Gates.Count(Kind, rows.Count, members.Count(x => x.Count >= PlayedLeast), made.Count);
		context.Gates.Note(Kind, string.Create(CultureInfo.InvariantCulture, $"{rows.Count} Silo rows, {members.Sum(x => x.Count)} played titles placed, {watch.ElapsedMilliseconds} ms"));
		return made;
	}

	/// <summary>
	/// The played titles placed, the latest played first, at most this many: a heavy viewer's thousands of films played years ago say less of
	/// a taste cluster than what was played lately, and every one would be compared with every row.
	/// </summary>
	public const int PlacedMost = 2000;

	// what an index read's rows are made of (its recommendations, their titles, the played titles placed, the evidence's weights)
	private sealed record Placement(SiloRecs Recs, List<List<IndexEntry>> Cards, List<List<(Anchor Played, double Near)>> Members, Taste Taste);

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IndexSnapshot, Placement> s_placed = new();

	// a row's titles (copies are one), each once, in Silo's order; none marked Not interested
	internal static List<IndexEntry> CardsOf(BuildContext context, SiloTasteRow row, IReadOnlySet<Guid> notInterested)
	{
		var titles = new List<IndexEntry>(row.Titles.Length);
		var seen = new HashSet<Guid>();
		foreach (var id in row.Titles)
		{
			if (context.Titles.TitleOf(id) is { } title && !notInterested.Contains(title.Id) && seen.Add(title.Id))
			{
				titles.Add(title);
			}
		}

		return titles;
	}

	/// <summary>Each played title placed in the row it is nearest (at least <see cref="NearLeast"/>), with its nearness: one list a row.</summary>
	internal static List<List<(Anchor Played, double Near)>> Place(BuildContext context, AnchorData data, IReadOnlyList<List<IndexEntry>> rows)
	{
		var members = rows.Select(_ => new List<(Anchor, double)>()).ToList();
		var inRows = rows.Select(r => r.Select(x => x.Id).ToHashSet()).ToList();
		foreach (var played in data.Played.Take(PlacedMost))
		{
			var silo = SiloSuggestions.LikesOf(context, played.Title).Select(x => x.Title.Id).ToHashSet();
			var (best, near) = (-1, 0.0);
			for (var i = 0; i < rows.Count; i++)
			{
				// a row that holds the played title itself (Silo leaves out what the profile watched: one only begun) is Silo saying it is of that taste
				var n = Near(data, played.Title, rows[i], silo) + (inRows[i].Contains(played.Title.Id) ? SiloSays : 0);
				if (n > near)
				{
					(best, near) = (i, n);
				}
			}

			if (best >= 0 && near >= NearLeast)
			{
				members[best].Add((played, near));
			}
		}

		return members;
	}

	/// <summary>
	/// How near a played title is to a row: Nixie's likeness to the row's first <see cref="CardsCompared"/> titles of its kind, averaged
	/// (0 when the row has none of its kind), plus Silo's say: the share of the row's first <see cref="SiloCompared"/> titles among the played
	/// title's Silo cards (<paramref name="silo"/>), × <see cref="SiloSays"/>.
	/// </summary>
	internal static double Near(AnchorData data, IndexEntry played, IReadOnlyList<IndexEntry> row, IReadOnlySet<Guid> silo)
	{
		var (sum, count) = (0.0, 0);
		foreach (var title in row)
		{
			if (title.Kind != played.Kind || title.Id == played.Id)
			{
				continue;
			}

			sum += data.Similarity.Alike(played, title); // a rare feature shared, as More like's gate: a common decade alone is no likeness
			if (++count >= CardsCompared)
			{
				break;
			}
		}

		var likeness = count == 0 ? 0 : sum / count;
		if (silo.Count == 0 || row.Count == 0)
		{
			return likeness;
		}

		var compared = Math.Min(SiloCompared, row.Count);
		var said = row.Take(compared).Count(x => silo.Contains(x.Id));
		return likeness + (SiloSays * said / compared);
	}

	// one row's collection; null when it holds fewer than PlayedLeast played titles or fewer than Floor not started
	private SmartCollection? Cluster(BuildContext context, AnchorData data, Taste taste, List<IndexEntry> cards, List<(Anchor Played, double Near)> members)
	{
		if (members.Count < PlayedLeast)
		{
			return null;
		}

		// the nearest played titles only (Taste's weight breaking ties): a heavy viewer's cluster isn't hundreds of films watched after
		// its fifty picks
		members = [.. members.OrderByDescending(x => x.Near * Math.Max(taste.WeightOf(x.Played.Title.Id), 0.25)).ThenBy(x => x.Played.Title.Id).Take(PlayedMost)];
		var source = IndexAnchorSource.For(context);
		var played = members.Select(x => x.Played.Title.Id).ToHashSet();
		var (fresh, started, finished) = MicroGenreBuilder.Watched([.. cards.Where(x => !played.Contains(x.Id)), .. members.Select(x => x.Played.Title)], context, source);
		if (fresh.Count < Floor)
		{
			return null;
		}

		// named by the two weightiest played titles inside (a binged show first), never one whose name speaks of the viewer ("You")
		var named = members
			.Where(x => NixieTitles.Check(x.Played.Title.Name) is null)
			.OrderByDescending(x => Math.Max(taste.WeightOf(x.Played.Title.Id), 0.25) * x.Near)
			.ThenBy(x => x.Played.When is null).ThenByDescending(x => x.Played.When ?? DateTimeOffset.MinValue)
			.ThenBy(x => x.Played.Title.Id)
			.Take(2)
			.Select(x => x.Played.Title)
			.ToList();
		if (named.Count < PlayedLeast)
		{
			return null;
		}

		var fits = new Dictionary<Guid, double>();
		List<IndexEntry> ordered = [.. Best.ForYou(fresh, context, fits), .. Best.ForYou(started, context, fits), .. Best.ForYou(finished, context, fits)];
		var title = NixieTitles.ForFansOf(named[0].Name, named[1].Name);
		var count = ReasonCount.Titles(ordered.Count, ReasonCount.OnlyOf(ordered), fresh.Count);
		// what its titles share with the titles it is named by (Nixie's own words), else that they are Silo's picks; then the other played
		// titles inside, the latest played first
		// (a decade alone is no reason: "Shares the 2010s")
		var shared = named.Select(x => data.Similarity.Shared(x, fresh.Where(t => t.Kind == x.Kind).Take(MoreLikeBuilder.ReasonFrom), Named))
			.FirstOrDefault(x => x.Any(f => f.Kind != TitleSimilarity.FeatureKind.Decade))?.Select(f => f.Label).ToList() ?? [];
		var fact = shared.Count > 0 ? $"Shares {AnchoredSlots.Listed(shared)}" : SiloPicks;
		var others = ReasonFacts.With(members.Where(x => !named.Contains(x.Played.Title))
			.OrderBy(x => x.Played.When is null).ThenByDescending(x => x.Played.When ?? DateTimeOffset.MinValue).ThenBy(x => x.Played.Title.OrderName, StringComparer.OrdinalIgnoreCase)
			.Select(x => x.Played.Title.Name));
		var reason = others.Length > 0 ? ReasonLine.Of(fact, others, count) : ReasonLine.Of(fact, count);
		var id = IdPrefix + string.Join("+", named.Select(x => x.Id.ToString("N")).Order(StringComparer.Ordinal));
		var when = members.Max(x => x.Played.When);
		return Make.Of(context, id, Kind, title, reason, hasOwnOrder: false, ordered,
			why: $"{reason.FactsText}{ReasonLine.Separator}{WhyLine}") with { AnchoredAt = when };
	}

	/// <summary>The reason's fact when the titles share nothing Nixie may name: they are Silo's picks for the titles named.</summary>
	public const string SiloPicks = "Silo's picks";

	/// <summary>The Collection page's line after the reason's facts: where the titles come from and how they are ordered.</summary>
	public const string WhyLine = "Silo's picks for a taste, ordered by Nixie: the titles not started first, best for you first";
}
