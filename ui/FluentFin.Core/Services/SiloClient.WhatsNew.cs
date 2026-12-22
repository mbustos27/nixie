using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

// Nixie 1.21 (shuffle)
public sealed partial class SiloClient
{
	/// <summary>Where a stretch begins (tests fix it).</summary>
	internal Func<int, int> ShufflePlace { get; set; } = Random.Shared.Next;

	/// <summary>
	/// Silo sorts nothing at random (docs/SILO-NATIVE.md), so a big library gives a stretch of its titles from a place picked at random: two
	/// requests, three when all of the stretch is watched, however big it is (the pager seeks).
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>?> GetShuffleTitles(BaseItemDto library, int most, CancellationToken cancellationToken = default)
	{
		if (await GetLibraryItems(library, 0, most, withTotal: true, cancellationToken) is not { Items: { } first } page)
		{
			return null;
		}

		if (page.TotalRecordCount is not { } total || total <= first.Count)
		{
			return first;
		}

		// a stretch with nothing left to watch: one more, from a place away from it (the last ones go round to the first)
		var places = Math.Max(1, total - most + 1);
		var start = ShufflePlace(places);
		var there = await StretchAsync(start);
		if (there is null || there.Any(x => x.UserData?.Played != true))
		{
			return there ?? first;
		}

		var away = places > 2 * most ? most + ShufflePlace(places - (2 * most)) : places / 2;
		return await StretchAsync((start + away) % places) is { } other && other.Any(x => x.UserData?.Played != true) ? other : there;

		async Task<IReadOnlyList<BaseItemDto>?> StretchAsync(int at) =>
			at == 0 ? first : await GetLibraryItems(library, at, most, withTotal: false, cancellationToken) is { Items: { Count: > 0 } items } ? items : null;
	}
}
