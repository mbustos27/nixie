using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.15.1: what a Home row shows of a list of titles. Pure. (Joined in 1.16 by <c>ShownSet</c>, one set of titles for a whole
/// screen: it keys on <see cref="TitleKey"/> and takes <see cref="Row"/>'s poster-first order.)
/// </summary>
public static class HomeTitles
{
	/// <summary>A row's titles with a poster only; one without a poster follows only to reach this many cards.</summary>
	public const int LeastCards = 3;

	/// <summary>
	/// The title a card stands for: an episode's show, else the card itself. Silo's lists hold episodes, and each draws its show's
	/// poster, so two episodes of one show are one title on a screen.
	/// </summary>
	public static Guid? TitleKey(BaseItemDto dto) => dto.Type == BaseItemDto_Type.Episode ? dto.SeriesId ?? dto.Id : dto.Id;

	/// <summary>
	/// A row's titles with a poster first (each group in its own order); one without a poster follows only to reach
	/// <paramref name="least"/> cards, so a row isn't a wall of blank tiles.
	/// </summary>
	public static List<Guid> WithArtFirst(IReadOnlyList<Guid> ids, Func<Guid, bool> hasPoster, int least = LeastCards)
	{
		var distinct = ids.Distinct().ToList();
		var art = distinct.Where(hasPoster).ToList();
		var need = Math.Min(least, distinct.Count) - art.Count;
		return need > 0 ? [.. art, .. distinct.Where(x => !hasPoster(x)).Take(need)] : art;
	}

	/// <summary>A row's first <paramref name="most"/> titles: with a poster first, unless <paramref name="ownOrder"/> (a franchise or an award, whose order means something).</summary>
	public static List<Guid> Row(IReadOnlyList<Guid> ids, int most, bool ownOrder, Func<Guid, bool> hasPoster) =>
		[.. (ownOrder ? ids.Distinct().ToList() : WithArtFirst(ids, hasPoster)).Take(most)];
}
