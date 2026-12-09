using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>
/// One season in the season page's picker: <see cref="IsCurrent"/> is the season being shown. Nixie 1.13 (qol #27): with how much of it
/// is watched (<see cref="Watched"/> of <see cref="Total"/>, 0 of 0 while the series' episodes are not in), shown on the pill.
/// </summary>
public sealed record SeasonPill(BaseItemDto Dto, bool IsCurrent, int Watched = 0, int Total = 0)
{
	public string Name => string.IsNullOrWhiteSpace(Dto.Name) ? $"Season {Dto.IndexNumber}" : Dto.Name;

	/// <summary>Nixie 1.13 (qol #27): "2 of 8 watched"; "" while the count isn't known.</summary>
	public string Progress => Total > 0 ? $"{Watched} of {Total} watched" : "";

	/// <summary>Nixie 1.13 (qol #27): "2 of 8", for a pill with little room (Drive-in's tubes); "" while not known.</summary>
	public string ShortProgress => Total > 0 ? $"{Watched} of {Total}" : "";

	public bool HasProgress => Total > 0;

	/// <summary>How much is watched, 0 to 1.</summary>
	public double Fraction => Total > 0 ? Math.Clamp((double)Watched / Total, 0, 1) : 0;

	/// <summary>What Narrator reads: the season, that it is the one on screen, and how much of it is watched (1.13).</summary>
	public string AutomationName => (IsCurrent ? $"{Name}, current season" : Name) + (Total > 0 ? $", {Progress}" : "");

	/// <summary>Nixie 1.13 (qol #27): the pill's tooltip: "Season 2: 2 of 8 watched".</summary>
	public string ToolTip => Total > 0 ? $"{Name}: {Progress}" : Name;
}

/// <summary>Seaglass: the other seasons of a series and the episode after this one, for the season and episode pages.</summary>
public static class ItemSiblings
{
	/// <summary>
	/// The series' seasons in order as pills; empty when there is only one (nothing to pick). Nixie 1.13 (qol #27): each with how
	/// many of its episodes are watched, from the series' <paramref name="episodes"/> the page already keeps (Play's label reads
	/// them; nothing more is asked of the server), else from the season's own counts when the server sent them.
	/// </summary>
	public static List<SeasonPill> SeasonPills(IEnumerable<BaseItemDto>? seasons, Guid current, IReadOnlyList<BaseItemDto>? episodes = null)
	{
		var ordered = (seasons ?? []).Where(s => s.Type == BaseItemDto_Type.Season)
			.OrderBy(s => s.IndexNumber ?? int.MaxValue)
			.ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
			.ToList();
		if (ordered.Count < 2)
		{
			return [];
		}

		var bySeason = (episodes ?? []).Where(e => e.SeasonId is not null).GroupBy(e => e.SeasonId!.Value).ToDictionary(g => g.Key, g => g.ToList());
		return [.. ordered.Select(s =>
		{
			var (watched, total) = Counts(s, bySeason);
			return new SeasonPill(AsCounted(s, watched, total), s.Id == current, watched, total);
		})];
	}

	/// <summary>Nixie 1.13 (qol #27): how many of a season's episodes are watched, of how many; (0, 0) when not known.</summary>
	public static (int Watched, int Total) Counts(BaseItemDto season, IReadOnlyDictionary<Guid, List<BaseItemDto>> episodesBySeason)
	{
		if (season.Id is { } id && episodesBySeason.TryGetValue(id, out var own) && own.Count > 0)
		{
			return (own.Count(e => e.UserData?.Played == true), own.Count);
		}

		return season.ChildCount is > 0 and var total && season.UserData?.UnplayedItemCount is { } unplayed
			? (Math.Clamp(total - unplayed, 0, total), total)
			: (0, 0);
	}

	/// <summary>
	/// Nixie 1.13 (the review of the qol stream, Minor 5): the season's record as its count says, so its menu never says otherwise: all
	/// its episodes watched is watched (the menu offers Mark as unwatched), any left is not (Mark as watched). The season list is the
	/// server's answer, kept as it came, and is never changed here: a copy, only when it says otherwise; the season itself when the
	/// count isn't known or agrees.
	/// </summary>
	public static BaseItemDto AsCounted(BaseItemDto season, int watched, int total)
	{
		if (total <= 0 || (season.UserData?.Played == true) == (watched >= total))
		{
			return season;
		}

		var copy = ItemCopies.Of(season);
		copy.UserData = ItemCopies.Of(season.UserData) ?? new UserItemDataDto { ItemId = season.Id };
		copy.UserData.Played = watched >= total;
		copy.UserData.UnplayedItemCount = Math.Max(0, total - watched);
		return copy;
	}

	/// <summary>Nixie 1.13 (qol #27): whether two lists of pills show the same (a list made again only to say the same is not shown again).</summary>
	public static bool SameShown(IReadOnlyList<SeasonPill> shown, IReadOnlyList<SeasonPill> fresh) =>
		shown.Count == fresh.Count && shown.Zip(fresh).All(x => x.First.Dto.Id == x.Second.Dto.Id && x.First.IsCurrent == x.Second.IsCurrent
			&& x.First.Watched == x.Second.Watched && x.First.Total == x.Second.Total && x.First.Name == x.Second.Name
			&& x.First.Dto.UserData?.Played == x.Second.Dto.UserData?.Played); // 1.13 (Minor 5): its menu's words too

	/// <summary>
	/// Nixie 1.4.1: the seasons either side of <paramref name="current"/> in the pills' order (the one before, the one after),
	/// to be asked ahead: the next click is most often one of them. Empty when <paramref name="current"/> is not a pill.
	/// </summary>
	public static IReadOnlyList<BaseItemDto> Around(IEnumerable<BaseItemDto>? seasons, Guid current)
	{
		var pills = SeasonPills(seasons, current);
		var at = pills.FindIndex(p => p.IsCurrent);
		if (at < 0)
		{
			return [];
		}

		var around = new List<BaseItemDto>(2);
		if (at + 1 < pills.Count)
		{
			around.Add(pills[at + 1].Dto); // the next first: asked first
		}

		if (at > 0)
		{
			around.Add(pills[at - 1].Dto);
		}

		return around;
	}

	/// <summary>
	/// Nixie 1.5: the seasons beyond the ones either side of <paramref name="current"/> (<see cref="Around"/>), nearest first
	/// (the one after before the one before), for a show of at most <paramref name="most"/> seasons: a far jump (Season 1 to
	/// Season 9) waited for the server once. Empty for a longer show (each season is a request) or when
	/// <paramref name="current"/> is not a pill.
	/// </summary>
	public static IReadOnlyList<BaseItemDto> Further(IEnumerable<BaseItemDto>? seasons, Guid current, int most)
	{
		var pills = SeasonPills(seasons, current);
		var at = pills.FindIndex(p => p.IsCurrent);
		if (at < 0 || pills.Count > most)
		{
			return [];
		}

		var further = new List<BaseItemDto>(Math.Max(0, pills.Count - 3));
		for (var distance = 2; distance < pills.Count; distance++)
		{
			if (at + distance < pills.Count)
			{
				further.Add(pills[at + distance].Dto);
			}

			if (at - distance >= 0)
			{
				further.Add(pills[at - distance].Dto);
			}
		}

		return further;
	}

	/// <summary>The episode that follows <paramref name="current"/> in its season; null for the last one or when it is not listed.</summary>
	public static BaseItemDto? NextEpisode(IEnumerable<BaseItemDto>? episodes, Guid current)
	{
		var ordered = (episodes ?? []).Where(e => e.Type == BaseItemDto_Type.Episode)
			.OrderBy(e => e.IndexNumber ?? int.MaxValue)
			.ToList();
		var at = ordered.FindIndex(e => e.Id == current);
		return at >= 0 && at + 1 < ordered.Count ? ordered[at + 1] : null;
	}
}
