using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>What a card does when it is pressed (a click, Enter, Space, a gamepad's A, Narrator's Invoke).</summary>
public enum CardPress
{
	/// <summary>The item's page (every card but Continue watching's).</summary>
	Open,

	/// <summary>Playback from the saved spot, as the item page's Play (Continue watching's cards).</summary>
	Play,
}

/// <summary>
/// Nixie 1.12.2 (F1, "fewer clicks"): a Continue watching card plays on a press, as docs/SHORTCUTS.md has said since 1.1.4 and as
/// Peacock's resume tiles do; its details stay one step away, first in its menu (the menu key, a gamepad's Menu, a right click,
/// More options). Up next and every other row still open the item's page. One rule for every theme's card (the shared card, Cinematic's
/// still, Editorial's Up next line) and for Continue watching's See all grid, whose cards are the row's own records.
/// </summary>
public static class CardPresses
{
	/// <summary>
	/// What pressing the card of <paramref name="dto"/> does: <see cref="CardPress.Play"/> for a Continue watching record
	/// (<see cref="ContinueWatchingRows.Holds"/>) of a type that plays (<see cref="Plays"/>); else <see cref="CardPress.Open"/>, so an
	/// item of a type nothing plays still opens (or says it can't), never nothing.
	/// </summary>
	public static CardPress Of(BaseItemDto? dto) => Of(dto, ContinueWatchingRows.Holds(dto));

	/// <summary><see cref="Of(BaseItemDto?)"/> with the row's answer given (<paramref name="inContinueWatching"/>), for the tests.</summary>
	public static CardPress Of(BaseItemDto? dto, bool inContinueWatching) =>
		dto?.Id is not null && inContinueWatching && Plays(dto.Type) ? CardPress.Play : CardPress.Open;

	/// <summary>The types the player starts from a card: a film, an episode, a video, a music video, a trailer (MpvQueue plays each).</summary>
	public static bool Plays(BaseItemDto_Type? type) => type is BaseItemDto_Type.Movie or BaseItemDto_Type.Episode or BaseItemDto_Type.Video
		or BaseItemDto_Type.MusicVideo or BaseItemDto_Type.Trailer;

	/// <summary>The menu's way to the page of a card that plays (its first entry): "Episode details" for an episode, else "Details".</summary>
	public static string DetailsText(BaseItemDto? dto) => dto?.Type == BaseItemDto_Type.Episode ? "Episode details" : "Details";
}
