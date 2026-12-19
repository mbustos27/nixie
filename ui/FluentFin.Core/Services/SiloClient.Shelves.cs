using System.Diagnostics;
using System.Text.Json;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.13 (silo2): Silo's own rows and the profile's Home layout (<see cref="ISiloShelves"/>), on S4's Home session (its budget, pauses,
/// mappers and ids). Each read asks one page of Silo's list (the contract's most cards), maps its cards as every catalog card is mapped, keeps
/// each title once in Silo's order, and leaves out what Nixie can't show (a book, an audiobook) and what the profile marked Not interested
/// (Silo's popular and recently added lists leave those out themselves; Watch tonight's taste picks and Because you watched are checked here
/// too). A read that fails answers null (logged by its kind, never a name or an address).
/// </summary>
public sealed partial class SiloClient : ISiloShelves
{
	/// <summary>Cards asked of Watch tonight (the contract's most).</summary>
	public const int WatchTonightMost = 20;

	/// <summary>Cards asked of Popular, Recently added and Because you watched (the contract's most).</summary>
	public const int ShelfMost = 50;

	/// <summary>The profile's newest favorites asked for Home's row (one page).</summary>
	public const int FavoritesRowMost = 50;

	internal static string ShelfPath(SiloShelfKind kind) => kind switch
	{
		SiloShelfKind.WatchTonight => $"/api/v2/recommendations/watch-tonight?limit={WatchTonightMost}&{HomePictures}",
		SiloShelfKind.Popular => $"/api/v2/recommendations/popular?limit={ShelfMost}&{HomePictures}",
		SiloShelfKind.RecentlyAdded => $"/api/v2/recommendations/recently-added?limit={ShelfMost}&{HomePictures}",
		_ => $"/api/v2/favorites?limit={FavoritesRowMost}&{HomePictures}",
	};

	internal const string HomeLayoutPath = "/api/v2/profile/sections/settings?scope=home";

	public async Task<SiloShelf?> ReadShelfAsync(SiloShelfKind kind, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			return null;
		}

		var watch = Stopwatch.StartNew();
		try
		{
			using var doc = await AskAsync(session, HttpMethod.Get, ShelfPath(kind), null, repeatable: true, cancellationToken);
			var items = Cards(session, doc.RootElement, out var left);
			session.Saved();
			var cold = kind == SiloShelfKind.WatchTonight && HomeJson.Flag(doc.RootElement, "is_cold") == true;
			// rule 10: the duration and counts only, never a name
			_logger.LogInformation("[silo] {Kind} read in {Ms} ms: {Count} cards{Left}{Cold}", kind, watch.ElapsedMilliseconds, items.Count,
				left > 0 ? $", {left} left out" : "", cold ? " (Silo's general picks)" : "");
			return new SiloShelf(kind, items) { Cold = cold };
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("Silo's " + kind + " row", ex);
			return null;
		}
	}

	public async Task<SiloHomeLayout?> ReadHomeLayoutAsync(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			return null;
		}

		try
		{
			// optional: Home shows its own order without it
			using var doc = await AskAsync(session, HttpMethod.Get, HomeLayoutPath, null, repeatable: true, cancellationToken, optional: true);
			var layout = SiloHomeLayout.Of(doc.RootElement);
			_logger.LogDebug("[silo] the profile's Home rows read: {Count}, {Hidden} hidden", layout.Sections.Count, layout.Sections.Count(x => x.Hidden));
			return layout;
		}
		catch (SiloException ex) when (ex.Status is 403 or 404 && !cancellationToken.IsCancellationRequested)
		{
			return SiloHomeLayout.None; // a Silo without profile sections, or a profile that may not have them: Home's own order
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the profile's Home rows", ex);
			return null;
		}
	}

	public async Task<IReadOnlyList<BaseItemDto>?> BecauseWatchedAsync(BaseItemDto watched, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || watched?.Id is not { } id || watched.Type is not (BaseItemDto_Type.Movie or BaseItemDto_Type.Series)
			|| ContentIdOf(session, id) is not { } contentId)
		{
			return null;
		}

		try
		{
			// optional: a row a page can do without
			using var doc = await AskAsync(session, HttpMethod.Get, $"/api/v2/recommendations/because-watched/{HomeJson.E(contentId)}?limit={ShelfMost}&{HomePictures}", null,
				repeatable: true, cancellationToken, optional: true);
			var items = Cards(session, doc.RootElement, out _);
			session.Saved();
			return [.. items.Where(x => x.Id != id)];
		}
		catch (SiloException ex) when (ex.Status == 404 && !cancellationToken.IsCancellationRequested)
		{
			return []; // a title Silo doesn't know: nothing because of it
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("Because you watched", ex);
			return null;
		}
	}

	public bool MarkedNotInterested(Guid id) => NotInterestedMarks?.Of(id) == true;

	// a list's cards as Home's items: each title once, in Silo's order, less what Nixie can't show and what the profile marked Not interested
	private List<BaseItemDto> Cards(ISiloHomeSession session, JsonElement root, out int left)
	{
		List<BaseItemDto> items = [];
		HashSet<Guid> seen = [];
		left = 0;
		foreach (var card in HomeJson.Items(root))
		{
			if (HomeJson.Flag(card, "user_state", "not_interested") == true)
			{
				left++;
				continue;
			}

			// Nixie 1.15.1: an episode is its show's card (each draws the show's poster): a show once, at its first card, in Silo's order
			if (session.Item(card, null) is { Id: { } } item && item.Type is BaseItemDto_Type.Movie or BaseItemDto_Type.Series or BaseItemDto_Type.Episode
				&& HomeTitles.TitleKey(item) is { } title && seen.Add(title))
			{
				items.Add(item);
			}
			else
			{
				left++;
			}
		}

		return items;
	}
}
