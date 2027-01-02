using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Mpv;

/// <summary>
/// 1.5 qacheck: the player page opened for a queue the page that opened it built (a playlist in its own order,
/// <see cref="GlobalCommands.PlayInOrder"/>): what the backend plays, and the item it starts with, so the loading screen
/// names it as it names an item page's Play.
/// </summary>
public sealed record QueuePlayRequest(BaseItemDto First, BridgePlayRequest Queue)
{
	/// <summary>1.26 (Watch together lock): the queue's items, for a queue of more than one title; null: they are all of one film or show.</summary>
	public IReadOnlyList<BaseItemDto>? Items { get; init; }

	/// <summary>1.26: nobody picked the first one (Shuffle, a playlist's own Play): a title that may not play now is skipped, also at the start.</summary>
	public bool AnyStart { get; init; }
}
