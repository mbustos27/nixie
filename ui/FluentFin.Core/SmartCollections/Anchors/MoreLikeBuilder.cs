using System.Diagnostics;
using System.Globalization;
using FluentFin.Core.SmartCollections.Builders;

namespace FluentFin.Core.SmartCollections.Anchors;

/// <summary>
/// Nixie 1.8 (P1-2): "More like &lt;title&gt;" (the report's "Because you watched", said of the title): the titles of its kind
/// not watched yet that share an anchor's rare features (<see cref="TitleSimilarity"/>), its own franchise left to "Next
/// in". The <see cref="Considered"/> most alike, ordered by similarity times quality (the report's order), the first
/// <see cref="Most"/>; made only with <see cref="Least"/> or more alike. One a recent anchor, in the slots' order (the
/// lineup takes up to two). "Shares space, anime and Megumi Hayashibara · 12 shows". 1.9 (Phase 3, R1; the critical
/// review's option 5): one a title played in the last 30 days (a show under way too), newest first, at most six
/// (<see cref="AnchorData.Lately"/>), each without the titles a newer one shows.
/// </summary>
public sealed class MoreLikeBuilder(Func<BuildContext, IAnchorSource>? source = null) : ISmartCollectionBuilder
{
	public const string IdPrefix = "like:";

	/// <summary>The gate table's size floor: unwatched titles alike.</summary>
	public const int Least = 8;

	/// <summary>What the collection shows.</summary>
	public const int Most = 20;

	/// <summary>The most alike that quality may reorder: past these, a better rating doesn't make a title alike.</summary>
	public const int Considered = 60;

	/// <summary>The shared features the reason line names, of the first <see cref="ReasonFrom"/> titles.</summary>
	public const int Named = 3;

	public const int ReasonFrom = 8;

	// 1.10 (silo, B2)
	/// <summary>
	/// 1.10 (silo, B2): how much a Silo card's likeness is lifted for each of Silo's lists that holds it ("because you watched", "similar"):
	/// Silo knows what was watched together, which Nixie can't see; Nixie's own likeness still decides most of the order.
	/// </summary>
	public const double SiloLift = 0.1;

	/// <summary>1.10 (silo, B2): the reason's second fact when Silo's picks are among the first shown.</summary>
	public const string WithSiloPicks = "With Silo's picks";
	// end 1.10

	public SmartCollectionKind Kind => SmartCollectionKind.MoreLike;

	public IEnumerable<SmartCollection> Build(BuildContext context)
	{
		// a library's presets strip builds every published kind over one library's titles (Whole): a personal slot is no chip
		if (context.Whole)
		{
			return [];
		}

		var watch = Stopwatch.StartNew();
		var data = AnchoredSlots.DataOf(context, (source ?? IndexAnchorSource.For)(context));
		// 1.9 (Phase 3, R1): one a title played in the last 30 days, newest first (1.8's turns fill in when there are fewer), each
		// of titles no newer one shows: two sitcoms of one company opened on the same posters
		var anchors = data.Lately.ToList();
		var made = new List<SmartCollection>();
		var shown = new HashSet<Guid>();
		foreach (var anchor in anchors)
		{
			if (For(context, data, anchor, shown) is { } like)
			{
				made.Add(like);
				shown.UnionWith(like.ItemIds);
			}
		}
		context.Gates.Count(Kind, anchors.Count, made.Count, made.Count);
		if (anchors.Count > 0)
		{
			// rule 10: its own time in the census line (the similarity is made here, once an index read)
			context.Gates.Note(Kind, string.Create(CultureInfo.InvariantCulture, $"{anchors.Count} anchors, {watch.ElapsedMilliseconds} ms"));
		}

		return made;
	}

	/// <summary>
	/// The collection of one anchor; null when fewer than <see cref="Least"/> titles are alike. 1.9 (Phase 3, R1): none of
	/// <paramref name="taken"/> (the titles a newer anchor's More like shows).
	/// </summary>
	internal static SmartCollection? For(BuildContext context, AnchorData data, Anchor anchor, IReadOnlySet<Guid>? taken = null)
	{
		var title = anchor.Title;
		// review (Minor, stream a): not watched by the anchors' own rule (a show at 90 % of its episodes is watched)
		var like = data.LikeOf(title); // 1.8 (stream l): and not its own franchise; made once an index read
		if (taken is { Count: > 0 })
		{
			like = [.. like.Where(x => !taken.Contains(x.Title.Id))]; // 1.9 (Phase 3, R1)
		}

		// 1.10 (silo, B2): on Silo, its "because you watched" and "similar" cards join Nixie's own likes as candidates (never one marked Not
		// interested, started, of its own franchise or another kind); Nixie ranks them all by its likeness, a Silo card lifted by SiloLift
		// for each of Silo's lists that holds it, times its score
		var notInterested = SiloSuggestions.NotInterested(context);
		var candidates = new Dictionary<Guid, (IndexEntry Title, double Likeness, bool FromSilo)>();
		foreach (var (x, similarity) in like.Take(Considered))
		{
			if (!notInterested.Contains(x.Id))
			{
				candidates[x.Id] = (x, similarity, false);
			}
		}

		var franchise = title.TmdbCollection;
		foreach (var (x, lists, _) in SiloSuggestions.LikesOf(context, title))
		{
			if (x.Kind != title.Kind || notInterested.Contains(x.Id) || taken?.Contains(x.Id) == true || data.Started(x)
				|| !string.IsNullOrEmpty(franchise) && string.Equals(x.TmdbCollection, franchise, StringComparison.Ordinal))
			{
				continue;
			}

			var nixie = candidates.TryGetValue(x.Id, out var own) ? own.Likeness : data.Similarity.Of(title, x);
			candidates[x.Id] = (x, nixie + (SiloLift * lists), !candidates.ContainsKey(x.Id));
		}

		if (candidates.Count < Least)
		{
			return null;
		}

		var picked = candidates.Values
			.OrderByDescending(x => x.Likeness * data.ScoreOf(x.Title))
			.ThenBy(x => x.Title.OrderName, StringComparer.OrdinalIgnoreCase)
			.ThenBy(x => x.Title.Id)
			.Take(Most)
			.ToList();
		var shown = picked.Select(x => x.Title).ToList();
		// 1.10 (silo, B2): what they share first (Nixie's words); Silo's picks said when any of the first shown is Silo's alone, and then a
		// decade alone is no reason ("Shares the 2010s" of titles Silo picked for what was watched together)
		var silo = picked.Take(ReasonFrom).Any(x => x.FromSilo);
		var features = data.Similarity.Shared(title, shown.Take(ReasonFrom), Named);
		var shared = silo && features.All(x => x.Kind == TitleSimilarity.FeatureKind.Decade) ? [] : features.Select(x => x.Label).ToList();
		// the count alone: every title is unwatched, and the title says what they are like
		var count = ReasonCount.OfAll(shown);
		var reason = shared.Count > 0 ? silo ? ReasonLine.Of($"Shares {AnchoredSlots.Listed(shared)}", WithSiloPicks, count) : ReasonLine.Of($"Shares {AnchoredSlots.Listed(shared)}", count)
			: silo ? ReasonLine.Of(Builders.TasteClusterBuilder.SiloPicks, count)
			: new ReasonLine { Count = count };
		// its order is the collection's own on its page (the most alike and best first), not A to Z
		// 1.8.1 (the owner's library, fix 1): its anchor's date, which the lineup ranks the personal picks by
		return Make.Of(context, $"{IdPrefix}{title.Id:N}", SmartCollectionKind.MoreLike, NixieTitles.MoreLike(title.Name), reason, hasOwnOrder: false, shown)
			with { InListOrder = true, AnchoredAt = anchor.When };
	}
}
