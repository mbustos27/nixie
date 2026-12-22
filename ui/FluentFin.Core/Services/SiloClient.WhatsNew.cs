using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

// Nixie 1.21 (shuffle)
public sealed partial class SiloClient
{
	/// <summary>
	/// Silo sorts nothing at random (docs/SILO-NATIVE.md), so a big library gives a stretch of its titles from a place picked at random: two
	/// requests, however big it is (the pager seeks).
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

		var start = Random.Shared.Next(0, Math.Max(1, total - most + 1));
		return start > 0 && await GetLibraryItems(library, start, most, withTotal: false, cancellationToken) is { Items.Count: > 0 } there ? there.Items : first;
	}
}
