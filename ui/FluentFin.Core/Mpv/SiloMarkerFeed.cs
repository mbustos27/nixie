using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.10 (silo, B3): Silo's own markers for one player page on a Silo server (one with a kept native session): for each item
/// and version this page's playback opens (a <c>state</c> with its <c>itemId</c> and <c>mediaSourceId</c>), once, in the background:
/// the version's Silo file id from the item's <c>MediaSources[].Path</c> (one Jellyfin-layer read of the item, kept for the page),
/// then its markers (<see cref="SiloMarkers.ReadAsync"/>: kept, budgeted, bounded), handed to the backend with <c>set_markers</c>
/// (docs/BRIDGE.md §4). Playback never waits for any of it: a late answer is laid over the item from then on (the backend lists a
/// marker already passed without skipping it by itself), and one that never comes changes nothing (the server's own segments stay).
/// A backend that doesn't know <c>set_markers</c> (<c>unknown_cmd</c>) is sent no more. Never throws.
/// </summary>
public sealed class SiloMarkerFeed(SiloMarkers markers, string key, Func<Guid, Task<BaseItemDto?>> item, Func<string, JsonObject, Task> send, ILogger logger)
{
	private readonly ConcurrentDictionary<string, (string FileId, long? RunTimeTicks, int? Season, Guid? SeasonId)> _files = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, Task<BaseItemDto?>> _items = new(StringComparer.Ordinal);
	private string? _last;
	private volatile bool _off;

	/// <summary>The account this page plays as (<see cref="HomeCache.FileKey"/>).</summary>
	public string Key => key;

	/// <summary>The reads started (tests wait for them).</summary>
	internal Task Pending { get; private set; } = Task.CompletedTask;

	/// <summary>A <c>state</c> of this page's playback: an item and version not read yet starts its read.</summary>
	public void OnState(BridgeState state)
	{
		if (_off || state.ItemId is not { Length: > 0 } itemId || state.MediaSourceId is not { Length: > 0 } sourceId)
		{
			return;
		}

		var pair = Id(itemId) + "|" + Id(sourceId);
		if (pair == _last)
		{
			return;
		}

		_last = pair;
		Pending = ReadAsync(itemId, sourceId);
	}

	/// <summary>The markers known for an item this page played (by its version's file), for the offer to save a skip; null when not known.</summary>
	public SiloFileMarkers? MarkersOf(string? itemId) =>
		itemId is not null && _files.TryGetValue(Id(itemId), out var file) ? markers.Cached(key, file.FileId) : null;

	/// <summary>The season of an item this page played (its number and id: a save writes that season only); nulls when not known.</summary>
	public (int? Number, Guid? Id) SeasonOf(string? itemId) =>
		itemId is not null && _files.TryGetValue(Id(itemId), out var file) ? (file.Season, file.SeasonId) : (null, null);

	private async Task ReadAsync(string itemId, string sourceId)
	{
		var watch = Stopwatch.StartNew();
		try
		{
			if (!markers.IsSilo(key) || !Guid.TryParse(itemId, out var id))
			{
				return;
			}

			var dto = await _items.GetOrAdd(Id(itemId), _ =>
			{
				markers.CountLayerRead(key); // the review's Minor 9: in the account's one budget
				return item(id);
			}).ConfigureAwait(false);
			if (dto is null)
			{
				_items.TryRemove(Id(itemId), out _); // asked again when the item plays next (this play goes on without)
			}

			var sources = dto?.MediaSources ?? [];
			var source = sources.FirstOrDefault(x => x.Id is { } s && Id(s) == Id(sourceId)) ?? (sources.Count == 1 ? sources[0] : null);
			if (SiloMarkers.FileIdOf(source?.Path) is not { } fileId)
			{
				logger.LogInformation("[silo] no Silo file for item {Item}'s version: its markers aren't read", Id(itemId));
				return;
			}

			var runtime = source!.RunTimeTicks ?? dto!.RunTimeTicks;
			_files[Id(itemId)] = (fileId, runtime, dto!.ParentIndexNumber, dto.SeasonId);
			var read = await markers.ReadAsync(key, fileId, runtime).ConfigureAwait(false);
			if (read is null)
			{
				return; // not known (late, failed): nothing said, the server's own segments stay
			}

			// the review's Major 1: for this version, always, none included (Silo's whole say for it)
			await send(Bridge.Commands.SetMarkers, BridgeCommands.SetMarkers(itemId, sourceId, read.Markers)).ConfigureAwait(false);
			logger.LogInformation("[silo] Silo's markers handed to the player for item {Item} {Ms} ms after it opened", Id(itemId), watch.ElapsedMilliseconds);
		}
		catch (BridgeCommandException ex) when (ex.Code == "unknown_cmd")
		{
			_off = true;
			logger.LogInformation("[silo] the player's backend doesn't take Silo's markers; the server's own segments are used");
		}
		catch (Exception ex)
		{
			logger.LogInformation("[silo] Silo's markers for item {Item} weren't used ({Error})", Id(itemId), BridgeRedaction.Redact(ex.Message));
		}
	}

	private static string Id(string id) => id.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
}
