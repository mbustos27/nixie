using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (F1, "fewer clicks"): a Continue watching card plays on a press (a click, Enter, A, Narrator's Invoke), from the saved
/// spot, as docs/SHORTCUTS.md has said since 1.1.4; its details are first in its menu, one step away. Up next and every other card still
/// open the page. What each theme draws and does (the card, Cinematic's still, Editorial's line; mouse, keyboard and gamepad; Jellyfin
/// and Silo) is the basics gate's (clicks-resume).
/// </summary>
public sealed class CardPressesTests
{
	private static readonly UserDto Viewer = new() { Policy = new UserPolicy { IsAdministrator = false } };

	private sealed class Row : IContinueWatchingRow
	{
		public bool IsShown { get; set; } = true;

		public Task Remove(BaseItemDto dto) => Task.CompletedTask;
	}

	private static BaseItemDto Item(BaseItemDto_Type type, long? position = 6_000_000_000) => new()
	{
		Id = Guid.NewGuid(),
		Name = "Bridge of Avalon",
		Type = type,
		SeriesName = type == BaseItemDto_Type.Episode ? "Iron Lighthouses" : null,
		UserData = new UserItemDataDto { PlaybackPositionTicks = position },
	};

	[Theory]
	[InlineData(BaseItemDto_Type.Movie, CardPress.Play)]
	[InlineData(BaseItemDto_Type.Episode, CardPress.Play)]
	[InlineData(BaseItemDto_Type.Video, CardPress.Play)]
	[InlineData(BaseItemDto_Type.MusicVideo, CardPress.Play)]
	[InlineData(BaseItemDto_Type.Trailer, CardPress.Play)]
	[InlineData(BaseItemDto_Type.Series, CardPress.Open)]    // nothing to resume: its page (never a silent nothing)
	[InlineData(BaseItemDto_Type.Season, CardPress.Open)]
	[InlineData(BaseItemDto_Type.Audio, CardPress.Open)]     // a type the player doesn't start from a card: the page, or its can't-open words
	[InlineData(BaseItemDto_Type.Book, CardPress.Open)]
	[InlineData(BaseItemDto_Type.Person, CardPress.Open)]
	public void AContinueWatchingCard_PlaysWhenItsTitlePlays(BaseItemDto_Type type, CardPress press) =>
		Assert.Equal(press, CardPresses.Of(Item(type), inContinueWatching: true));

	[Theory]
	[InlineData(BaseItemDto_Type.Movie)]
	[InlineData(BaseItemDto_Type.Episode)]
	public void EveryOtherCard_StillOpensThePage(BaseItemDto_Type type)
	{
		Assert.Equal(CardPress.Open, CardPresses.Of(Item(type), inContinueWatching: false));
		Assert.Equal(CardPress.Open, CardPresses.Of(Item(type, position: null), inContinueWatching: false));
	}

	[Fact]
	public void NoItem_NoId_IsNoPlay()
	{
		Assert.Equal(CardPress.Open, CardPresses.Of(null, inContinueWatching: true));
		Assert.Equal(CardPress.Open, CardPresses.Of(new BaseItemDto { Type = BaseItemDto_Type.Movie }, inContinueWatching: true));
		Assert.Equal(CardPress.Open, CardPresses.Of(new BaseItemDto { Id = Guid.NewGuid() }, inContinueWatching: true)); // no type
	}

	[Fact]
	public void TheRow_Is_TheRecordHomeRegistered_OnHomeOrInItsSeeAll()
	{
		var row = new Row();
		var inRow = Item(BaseItemDto_Type.Episode);
		var sameTitleElsewhere = Item(BaseItemDto_Type.Episode);
		sameTitleElsewhere.Id = inRow.Id; // Up next's or a library's card of the same episode: a record of its own
		ContinueWatchingRows.Register(inRow, row);

		Assert.Equal(CardPress.Play, CardPresses.Of(inRow));
		Assert.Equal(CardPress.Open, CardPresses.Of(sameTitleElsewhere));

		// See all: Home is left (its row isn't shown), the grid's cards are the row's own records: they still play; the menu's Remove
		// stays Home's own
		row.IsShown = false;
		Assert.Equal(CardPress.Play, CardPresses.Of(inRow));
		Assert.Null(ContinueWatchingRows.RowOf(inRow));
		Assert.True(ContinueWatchingRows.Holds(inRow));
		Assert.False(ContinueWatchingRows.Holds(null));
	}

	[Fact]
	public void ItsMenu_PutsTheDetailsFirst_InPlaysPlace()
	{
		var film = Item(BaseItemDto_Type.Movie);
		var episode = Item(BaseItemDto_Type.Episode);

		var filmMenu = ItemMenu.For(film, Viewer, includePlay: true, canEditSegments: false, inContinueWatching: true, pressPlays: true).SelectMany(x => x).ToList();
		var episodeMenu = ItemMenu.For(episode, Viewer, includePlay: true, canEditSegments: false, inContinueWatching: true, pressPlays: true).SelectMany(x => x).ToList();

		Assert.Equal((ItemMenuCommand.OpenDetails, "Details"), (filmMenu[0].Command, filmMenu[0].Text));
		Assert.Equal((ItemMenuCommand.OpenDetails, "Episode details"), (episodeMenu[0].Command, episodeMenu[0].Text));
		Assert.DoesNotContain(filmMenu, e => e.Command == ItemMenuCommand.Play); // the press is Play
		Assert.Contains(filmMenu, e => e.Command == ItemMenuCommand.RemoveFromContinueWatching); // the rest as before
		Assert.Contains(filmMenu, e => e.Command == ItemMenuCommand.ToggleWatched);
		Assert.Single(filmMenu, e => e.Command == ItemMenuCommand.OpenDetails);
	}

	[Fact]
	public void EveryOtherCardsMenu_KeepsPlayFirst_AndNoDetails()
	{
		var upNext = Item(BaseItemDto_Type.Episode, position: null);
		var card = ItemMenu.For(upNext, Viewer, includePlay: true, canEditSegments: false).SelectMany(x => x).ToList();
		var page = ItemMenu.For(upNext, Viewer, includePlay: false, canEditSegments: false, includeToggles: false, pressPlays: true).SelectMany(x => x).ToList();

		Assert.Equal(ItemMenuCommand.Play, card[0].Command);
		Assert.DoesNotContain(card, e => e.Command == ItemMenuCommand.OpenDetails);
		Assert.DoesNotContain(page, e => e.Command == ItemMenuCommand.OpenDetails); // an item page's menu: it is the page
	}

	[Fact]
	public void AVideoInContinueWatching_StillGetsItsDetails()
	{
		// a home video has no Play entry in a card's menu (ItemMenu's "playable"); its press plays, so its menu still leads to its page
		var video = Item(BaseItemDto_Type.Video);
		var menu = ItemMenu.For(video, Viewer, includePlay: true, canEditSegments: false, pressPlays: true).SelectMany(x => x).ToList();
		Assert.Equal(ItemMenuCommand.OpenDetails, menu[0].Command);
	}
}
