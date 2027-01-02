using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>Seaglass 1.1.3: a command of an item's More menu (what <see cref="ItemMenu"/> offers).</summary>
public enum ItemMenuCommand
{
	Play,
	ToggleWatched,
	ToggleFavorite,
	ResetWatchProgress,
	/// <summary>Seaglass 1.1.4: a card of Home's Continue Watching row: out of the row, its resume point cleared, with an Undo.</summary>
	RemoveFromContinueWatching,

	/// <summary>Nixie 1.26: a show's page menu and a season's: all of it unwatched, for a rewatch, asked first (<see cref="Services.StartOver"/>).</summary>
	StartOver,

	/// <summary>Nixie 1.26: its Undo, while it is there: its own command, so the entry does what it said.</summary>
	UndoStartOver,

	MediaInfo,
	EditMetadata,
	EditImages,
	EditSegments,
	EditSubtitles,
	Identify,
	RefreshMetadata,
	Delete,

	/// <summary>Nixie 1.10 (silo, B2): on a Silo server, Silo's "Not interested": <see cref="SmartCollections.SiloNotInterested"/>.</summary>
	NotInterested,

	/// <summary>
	/// Nixie 1.10 (silo, B2; the review's Minor 7): the mark cleared, "Show in suggestions again": its own command, so what the entry says is
	/// what it does whatever changed since the menu opened.
	/// </summary>
	ShowInSuggestions,

	/// <summary>
	/// Nixie 1.12 (silo, B8): on a Silo server, an episode's card in Home's Continue watching or Next up: Silo's home dismissal, which drops the
	/// whole show from both rows until an episode of it is watched again (<see cref="ItemMenu.HideShowText"/>), with an Undo.
	/// </summary>
	HideShow,

	/// <summary>Nixie 1.12 (Silo extras, B6): on a Silo server, the title onto the profile's watchlist (<see cref="Services.IWatchlist"/>).</summary>
	AddToWatchlist,

	/// <summary>Nixie 1.12 (B6): the title off the watchlist; its own command, so the entry does what it said when the menu opened.</summary>
	RemoveFromWatchlist,

	/// <summary>
	/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 (b)): a show this profile hid from Continue watching and Next up on this PC, on Silo: the
	/// dismissal undone (<see cref="Services.HiddenShows.ShowAgainAsync"/>), long after its notice's Undo is gone.
	/// </summary>
	ShowHiddenShow,

	/// <summary>
	/// Nixie 1.12.2 (F1): the item's page, first in the menu of a card that plays on a press (Continue watching's, <see cref="CardPresses"/>):
	/// "Details", or "Episode details". It takes Play's place there: Play is the press itself.
	/// </summary>
	OpenDetails,

	/// <summary>
	/// Nixie 1.13 (silo2, #14): a card of the watch history page (Account &gt; Watch history, a native Silo sign-in's): Silo hides its watches from
	/// the history, asked first (<see cref="Services.SiloHistory.RemovePrompt"/>), as nothing puts them back.
	/// </summary>
	RemoveFromHistory,

	/// <summary>Nixie 1.19 (social): copies a one-title suggestion for a friend (<see cref="Social.FriendSuggest"/>); on a film or show.</summary>
	SuggestToFriend,
	WatchTogether,

	/// <summary>Nixie 1.24 (friends): the title onto the list kept with a friend (<see cref="Social.OurListActions"/>); with several friends the entry asks whose.</summary>
	AddToOurList,

	/// <summary>Nixie 1.26: a film or show watched only together with a friend: asks, or says where it stands and opens to what can be done (<see cref="Social.Locks.WatchLockActions"/>).</summary>
	WatchLock,

	/// <summary>Nixie 1.21: a show or a season played in a random order (<see cref="WhatsNew.ShuffleSource"/>).</summary>
	Shuffle,
}

/// <summary>
/// Seaglass 1.1.3: one line of an item's More menu. 1.12 (silo, B8): <paramref name="Detail"/>, the rest of what it does when one line can't
/// say it all (its tooltip, and what Narrator reads after the name).
/// </summary>
/// <param name="Choices">1.24 (friends): the entry opens to these, one of which is picked; null: it does its one thing.</param>
public sealed record ItemMenuEntry(ItemMenuCommand Command, string Text, string? Detail = null, IReadOnlyList<ItemMenuChoice>? Choices = null);

/// <summary>1.24 (friends): one friend of <see cref="ItemMenuCommand.AddToOurList"/>.</summary>
public sealed record ItemMenuChoice(string Id, string Name);

/// <summary>Seaglass 1.1.3: what a destructive action asks before it runs; the dialog's default button is Cancel.</summary>
public sealed record ConfirmPrompt(string Title, string Message, string ConfirmText);

/// <summary>
/// Seaglass 1.1.3 (UX review, prioritised fix 3): what an item's More menu holds, in groups (Converters\JellyfinFlyoutConverter
/// draws it, a separator between two groups). Every entry does something: upstream's "Play all from here", "Shuffle", "Add to
/// playlist" and "Add to collection" had no command and are gone; "Copy Download URL" is gone because the URL carries the
/// access token (<c>api_key</c>) and the clipboard is readable by every app; "Play On" is gone, and "Play" is only on cards
/// (a card is one keyboard stop, and its menu is the keyboard's way to play it: item pages and episode rows have a Play
/// button). Editing and refreshing the server's metadata are for administrators, as jellyfin-web has it.
/// </summary>
public static class ItemMenu
{
	/// <summary>The groups for <paramref name="dto"/>; none is empty. <paramref name="user"/>'s policy decides the administrative entries.</summary>
	/// <param name="inContinueWatching">
	/// Seaglass 1.1.4: the card is in Home's Continue Watching row: "Remove from Continue Watching" (with an Undo) instead of
	/// "Reset Watch Progress", which does the same on the server.
	/// </param>
	/// <param name="includeToggles">
	/// Seaglass 1.1.4 (layout audit, item 23): Mark as watched and the favorite; an item page leaves them out (its own Watched
	/// and Favorite buttons are beside the menu), cards and episode rows keep them.
	/// </param>
	/// <param name="notInterested">
	/// Nixie 1.10 (silo, B2): Silo's Not interested for this title (<see cref="SmartCollections.SiloNotInterested.StateOf"/>): null, not
	/// offered (a server that isn't Silo); false, "Not interested"; true, marked: "Show in suggestions again".
	/// </param>
	/// <param name="hideShow">
	/// Nixie 1.12 (silo, B8): the card is an episode's in Home's Continue watching or Next up on a Silo server (<c>HomeHides.CanHide</c>): "Hide
	/// show from Continue watching and Next up". Never on a Jellyfin server.
	/// </param>
	/// <param name="onWatchlist">
	/// Nixie 1.12 (B6): the title's place on Silo's watchlist (<see cref="Services.Watchlists.MenuState"/>): null, not offered (a server that
	/// isn't Silo); false, "Add to watchlist"; true, "Remove from watchlist". On item pages too (they have no watchlist button of their own).
	/// </param>
	/// <param name="hiddenShow">
	/// Nixie 1.12 (BH-112-M2 (b)): a show this profile hid on this PC, on Silo (<see cref="Services.HiddenShows.Offers"/>): "Show in Continue
	/// watching and Next up again".
	/// </param>
	/// <param name="pressPlays">
	/// Nixie 1.12.2 (F1): the card plays on a press (Continue watching's, <see cref="CardPresses.Of(BaseItemDto?)"/>): with
	/// <paramref name="includePlay"/>, its page comes first ("Details", "Episode details") in Play's place, one step away.
	/// </param>
	/// <param name="shuffle">Nixie 1.21: "Shuffle" on a show or a season, on its page too (no other button there has it).</param>
	/// <param name="ourLists">Nixie 1.24 (friends): the friends a list can be kept with (<see cref="Social.OurListActions.Friends"/>); null or empty: not offered.</param>
	/// <param name="watchLock">Nixie 1.26: the Watch together lock's line (<see cref="Social.Locks.WatchLockActions.MenuFor"/>); null: none.</param>
	/// <param name="inHistory">Nixie 1.13 (silo2, #14): the card is on the watch history page: "Remove from watch history".</param>
	/// <param name="startOver">Nixie 1.26: Start over's entry, or its Undo's (<see cref="Services.StartOver.EntryFor"/>); null: none. Never on a card.</param>
	public static IReadOnlyList<IReadOnlyList<ItemMenuEntry>> For(BaseItemDto dto, UserDto? user, bool includePlay, bool canEditSegments, bool inContinueWatching = false, bool includeToggles = true, ItemMenuEntry? startOver = null,
		bool? notInterested = null, bool hideShow = false, bool? onWatchlist = null, bool hiddenShow = false, bool pressPlays = false, bool inHistory = false, bool friends = false, bool shuffle = false,
		IReadOnlyList<ItemMenuChoice>? ourLists = null, ItemMenuEntry? watchLock = null)
	{
		if (dto.Type is not { } type)
		{
			return [];
		}

		var policy = user?.Policy;
		var admin = policy?.IsAdministrator == true;
		var playable = type is BaseItemDto_Type.Movie or BaseItemDto_Type.Season or BaseItemDto_Type.Series or BaseItemDto_Type.Episode;
		var video = type is BaseItemDto_Type.Movie or BaseItemDto_Type.Episode;

		List<ItemMenuEntry> yours = [];
		// 1.12.2 (F1): a card whose press plays has its page first instead of Play
		var detailsFirst = includePlay && pressPlays && dto.Id is not null;
		if (detailsFirst)
		{
			yours.Add(new(ItemMenuCommand.OpenDetails, CardPresses.DetailsText(dto)));
		}

		if (playable)
		{
			if (includePlay && !detailsFirst)
			{
				yours.Add(new(ItemMenuCommand.Play, "Play"));
			}

			if (shuffle && WhatsNew.ShuffleSource.Offers(dto))
			{
				yours.Add(new(ItemMenuCommand.Shuffle, ShuffleText, ShuffleDetail));
			}

			if (includeToggles)
			{
				yours.Add(new(ItemMenuCommand.ToggleWatched, dto.UserData?.Played == true ? "Mark as unwatched" : "Mark as watched"));
				yours.Add(new(ItemMenuCommand.ToggleFavorite, dto.UserData?.IsFavorite == true ? "Remove from favorites" : "Add to favorites"));
			}
		}

		// 1.12 (B6): Silo's watchlist, after the toggles, on a film or show only
		if (onWatchlist is { } listed && type is (BaseItemDto_Type.Movie or BaseItemDto_Type.Series) && dto.Id is not null)
		{
			yours.Add(listed ? new(ItemMenuCommand.RemoveFromWatchlist, Services.WatchlistWords.Remove) : new(ItemMenuCommand.AddToWatchlist, Services.WatchlistWords.Add));
		}

		// 1.10 (silo, B2): Silo's Not interested, after the toggles, on a film or show only
		if (notInterested is { } marked && type is (BaseItemDto_Type.Movie or BaseItemDto_Type.Series) && dto.Id is not null)
		{
			yours.Add(marked ? new(ItemMenuCommand.ShowInSuggestions, ShowAgainText, ShowAgainDetail) : new(ItemMenuCommand.NotInterested, NotInterestedText, NotInterestedDetail));
		}

		// 1.19 (social): a film or show with an id every server shares can be suggested to a friend
		if (friends && type is (BaseItemDto_Type.Movie or BaseItemDto_Type.Series) && (Social.FriendSuggest.TitleOf(dto) is not null || Services.SharedIds.Unread(dto))) // 1.21: a card without its ids has them read when chosen
		{
			yours.Add(new(ItemMenuCommand.SuggestToFriend, Social.FriendSuggest.MenuText, Social.FriendSuggest.DetailNow));
			if (ourLists is { Count: > 0 })
			{
				yours.Add(new(ItemMenuCommand.AddToOurList, Social.OurListActions.MenuText, Social.OurListActions.DetailFor(ourLists), ourLists.Count > 1 ? ourLists : null));
			}
		}

		if (watchLock is not null)
		{
			yours.Add(watchLock); // 1.26
		}

		// 1.19 (social, Watch together, Beta): a film or an episode can be watched in step with a friend
		if (friends && type is (BaseItemDto_Type.Movie or BaseItemDto_Type.Episode) && dto.Id is not null)
		{
			yours.Add(new(ItemMenuCommand.WatchTogether, Social.WatchTogetherViewModel.Title, Social.WatchTogetherViewModel.MenuDetail));
		}

		if (inContinueWatching && dto.Id is not null)
		{
			yours.Add(new(ItemMenuCommand.RemoveFromContinueWatching, "Remove from Continue watching", RemoveDetail));
		}
		else if (video && dto.UserData?.PlaybackPositionTicks is > 0 && dto.Id is not null)
		{
			yours.Add(new(ItemMenuCommand.ResetWatchProgress, "Reset watch progress", ResetDetail));
		}

		if (startOver is not null && !includePlay && type is BaseItemDto_Type.Series or BaseItemDto_Type.Season)
		{
			yours.Add(startOver); // 1.26
		}

		// 1.12 (silo, B8): Silo's hide, after Remove (which clears one resume point; this drops the whole show)
		if (hideShow && type == BaseItemDto_Type.Episode && dto.Id is not null && dto.SeriesId is not null)
		{
			yours.Add(new(ItemMenuCommand.HideShow, HideShowText, HideShowDetail));
		}

		// 1.12 (BH-112-M2 (b)): a show hidden that way, on its own page (and its card): shown again
		if (hiddenShow && type == BaseItemDto_Type.Series && dto.Id is not null)
		{
			yours.Add(new(ItemMenuCommand.ShowHiddenShow, Services.HiddenShows.ShowAgainText));
		}

		// 1.13 (silo2, #14): the watch history page's own, last of the card's
		if (inHistory && dto.Id is not null)
		{
			yours.Add(new(ItemMenuCommand.RemoveFromHistory, Services.SiloHistory.RemoveText));
		}

		List<ItemMenuEntry> metadata = [];
		if (video)
		{
			metadata.Add(new(ItemMenuCommand.MediaInfo, "Media info"));
		}

		if (admin)
		{
			metadata.Add(new(ItemMenuCommand.EditMetadata, "Edit metadata…"));
			metadata.Add(new(ItemMenuCommand.EditImages, "Edit images…"));
		}

		if (admin && canEditSegments)
		{
			metadata.Add(new(ItemMenuCommand.EditSegments, "Edit segments"));
		}

		// jellyfin-web: subtitle management is its own permission, which administrators always have
		if (video && (admin || policy?.EnableSubtitleManagement == true))
		{
			metadata.Add(new(ItemMenuCommand.EditSubtitles, "Edit subtitles…"));
		}

		if (admin && type is not BaseItemDto_Type.CollectionFolder)
		{
			metadata.Add(new(ItemMenuCommand.Identify, "Identify…"));
		}

		if (admin)
		{
			metadata.Add(new(ItemMenuCommand.RefreshMetadata, "Refresh metadata…"));
		}

		List<ItemMenuEntry> delete = [];
		if (admin && DeleteText(type) is { } deleteText)
		{
			delete.Add(new(ItemMenuCommand.Delete, deleteText));
		}

		return [.. new[] { yours, metadata, delete }.Where(x => x.Count > 0)];
	}

	/// <summary>
	/// The one way a menu entry runs (the converter's every item goes through it): Delete asks first with
	/// <see cref="DeletePrompt"/> and runs only on a yes; the others run at once. True when <paramref name="run"/> ran.
	/// </summary>
	public static async Task<bool> RunAsync(ItemMenuEntry entry, BaseItemDto dto, Func<ConfirmPrompt, Task<bool>> confirm, Func<ItemMenuCommand, BaseItemDto, Task> run)
	{
		if (entry.Command == ItemMenuCommand.Delete && !await confirm(DeletePrompt(dto)))
		{
			return false;
		}

		// 1.13 (silo2, #14): a removal Silo can't put back is asked first too
		if (entry.Command == ItemMenuCommand.RemoveFromHistory && !await confirm(Services.SiloHistory.RemovePrompt(dto)))
		{
			return false;
		}

		// 1.26: its question says whether there is an Undo, which it finds out first
		if (entry.Command == ItemMenuCommand.StartOver)
		{
			return Services.StartOver.App is { } startOver && await startOver.PressAsync(dto, confirm);
		}

		await run(entry.Command, dto);
		return true;
	}

	/// <summary>1.21: the entry that shuffles a show or a season.</summary>
	public const string ShuffleText = "Shuffle";

	/// <summary>What Shuffle takes: the engine's rule (<see cref="WhatsNew.ShuffleOrder"/>).</summary>
	public const string ShuffleDetail = "Plays what you haven't watched yet in a random order, or all of it once you've watched everything.";

	/// <summary>1.10 (silo, B2): the entry that marks a title Not interested on Silo.</summary>
	public const string NotInterestedText = "Not interested";

	/// <summary>1.10 (silo, B2): the entry that clears the mark.</summary>
	public const string ShowAgainText = "Show in suggestions again";

	// ---- Nixie 1.13 (clear): what an entry does, when its name can't say it all (its tooltip and Narrator's help text; facts, no advice)

	/// <summary>Not interested's result (<see cref="SmartCollections.SiloNotInterested"/>): two places, and what it leaves alone.</summary>
	public const string NotInterestedDetail = "Leaves it out of Silo's suggestions and Made by Nixie. Search and the libraries still show it.";

	/// <summary>The mark cleared.</summary>
	public const string ShowAgainDetail = "Lets it back into Silo's suggestions and Made by Nixie.";

	/// <summary>Home's Remove (<c>HomeViewModel.RemoveFromContinueWatching</c>): the resume point is cleared, as the server has no hide; Undo puts it back.</summary>
	public const string RemoveDetail = "Forgets where you stopped, so it leaves the row. Undo puts it back.";

	/// <summary>Reset watch progress: the resume point cleared.</summary>
	public const string ResetDetail = "Forgets where you stopped, so it plays from the start.";

	/// <summary>
	/// 1.12 (silo, B8): Silo's home dismissal of an episode (<c>PUT home/dismissals/{surface}/{id}</c>): every card of its show leaves both
	/// rows, not only this one.
	/// </summary>
	public const string HideShowText = "Hide show from Continue watching and Next up";

	/// <summary>
	/// 1.12 (silo, B8): the rest of what Silo's hide does (its contract, <c>dismissHomeItem</c>): it holds until an episode of the show is
	/// watched again, here or in any app on the server; and where the profile connected a watch service with dropped-show sync on, Silo sends
	/// it the drop (for the services that take one; the Undo's DELETE undrops it).
	/// </summary>
	public const string HideShowDetail =
		"Until you watch an episode of it again. If a watch service is connected with dropped-show sync on, the server may tell it you dropped the show.";

	private static string? DeleteText(BaseItemDto_Type type) => type switch
	{
		BaseItemDto_Type.Movie => "Delete movie…",
		BaseItemDto_Type.Series => "Delete series…",
		BaseItemDto_Type.Season => "Delete season…",
		_ => null,
	};

	/// <summary>What Delete asks first: it deletes the files on the server, for every user, so the item is named.</summary>
	public static ConfirmPrompt DeletePrompt(BaseItemDto dto)
	{
		var name = string.IsNullOrWhiteSpace(dto.Name) ? "this item" : dto.Name.Trim();
		var what = dto.Type switch
		{
			BaseItemDto_Type.Series => "series",
			BaseItemDto_Type.Season when !string.IsNullOrWhiteSpace(dto.SeriesName) => $"season of {dto.SeriesName.Trim()}",
			BaseItemDto_Type.Season => "season",
			_ => "item",
		};

		return new($"Delete {name}?",
			$"This {what} and its files are deleted from the server, for every user. This can't be undone.",
			"Delete");
	}
}
