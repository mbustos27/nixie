using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using FluentFin.Dialogs;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;

namespace FluentFin.Converters;

/// <summary>
/// An item's More menu. Seaglass 1.1.3: its entries come from <see cref="ItemMenu"/> (every one does something, the
/// administrative ones only for administrators), and every entry runs through <see cref="ItemMenu.RunAsync"/>, so Delete
/// asks first, naming the item. No entry is wired to a command directly.
/// </summary>
public partial class JellyfinFlyoutConverter : IValueConverter
{
	/// <summary>
	/// Seaglass 1.1.3: cards set this. A card is one keyboard stop and its menu is the keyboard's way to play it; item pages
	/// and episode rows have a Play button of their own, so their menus do not repeat it.
	/// </summary>
	public bool IncludePlay { get; set; }

	/// <summary>
	/// Seaglass 1.1.4 (layout audit, item 23): Mark as watched and the favorite in the menu (cards and episode rows). An item
	/// page sets it false: its Watched and Favorite buttons are beside its More button.
	/// </summary>
	public bool IncludeToggles { get; set; } = true;

	public object? Convert(object value, Type targetType, object parameter, string language)
	{
		if (value is not BaseItemDto dto)
		{
			return null;
		}

		if (Groups(dto, IncludePlay, IncludeToggles).Count == 0)
		{
			return null;
		}

		var flyout = new MenuBarItemFlyout();
		var includePlay = IncludePlay;
		var includeToggles = IncludeToggles;
		Fill(flyout, dto, includePlay, includeToggles);
		// Seaglass 1.1.4 (interaction audit, item 3): made again each time it opens, from the item as it is then ("Mark as
		// unwatched" once it was marked, "Remove from favorites" once added): it was made once, when the card was
		flyout.Opening += (sender, _) =>
		{
			if (sender is MenuFlyout opening)
			{
				Fill(opening, dto, includePlay, includeToggles);
			}
		};
		return flyout;
	}

	private static void Fill(MenuFlyout flyout, BaseItemDto dto, bool includePlay, bool includeToggles)
	{
		flyout.Items.Clear();
		foreach (var group in Groups(dto, includePlay, includeToggles))
		{
			if (flyout.Items.Count > 0)
			{
				flyout.Items.Add(new MenuFlyoutSeparator());
			}

			foreach (var entry in group)
			{
				flyout.Items.Add(Make(entry, dto));
			}
		}
	}

	public object ConvertBack(object value, Type targetType, object parameter, string language)
	{
		throw new NotSupportedException();
	}

	/// <summary>
	/// Seaglass 1.1.3: a card's More button shows only when its menu has something (a collection or a person has nothing for
	/// someone who is not an administrator), so it never opens nothing.
	/// </summary>
	public static Visibility CardMenuVisibility(BaseItemDto? dto) =>
		dto is not null && Groups(dto, includePlay: true).Count > 0 ? Visibility.Visible : Visibility.Collapsed;

	/// <summary>
	/// Nixie 1.7.5 (the basics gate's menus check): an item page's More options. Its menu leaves out Play and the toggles (they
	/// are beside it), so for a user who isn't an administrator a series' or a season's has nothing (no video, no
	/// administration): the button showed, and a click opened nothing. It shows only with something in it, as a card's does
	/// (<see cref="CardMenuVisibility"/>). Every item header sets its More options through this (ItemHero, the themes').
	/// </summary>
	public static void ApplyPageMenu(Button more, BaseItemDto? dto)
	{
		var menu = PageMenuHasItems(dto) ? new JellyfinFlyoutConverter { IncludeToggles = false }.Convert(dto!, typeof(object), null!, "") as FlyoutBase : null;
		more.Flyout = menu;
		more.Visibility = menu is null ? Visibility.Collapsed : Visibility.Visible;
	}

	/// <summary>
	/// Nixie 1.13 (qol #8): a season pill's (tube's, tab's, line's) own menu, by a right click, the menu key, Shift+F10 or a gamepad's
	/// Menu: Mark as watched or unwatched for the whole season (with its Undo, ItemUserData), and the favorite. No Play: the pill
	/// shows the season. Null when there is nothing in it.
	/// </summary>
	public static FlyoutBase? SeasonMenu(BaseItemDto? dto) =>
		dto is null ? null : new JellyfinFlyoutConverter { IncludePlay = false, IncludeToggles = true }.Convert(dto, typeof(object), null!, "") as FlyoutBase;

	/// <summary>
	/// Nixie 1.13 (qol #8): a card's menu (Play, Mark as watched, the favorite, ...) for a control that isn't a card (a library's list
	/// row), so every title has the same menu wherever it shows.
	/// </summary>
	public static FlyoutBase? CardMenu(BaseItemDto? dto) =>
		dto is null ? null : new JellyfinFlyoutConverter { IncludePlay = true, IncludeToggles = true }.Convert(dto, typeof(object), null!, "") as FlyoutBase;

	/// <summary>Whether an item page's More options has anything in it (no Play, no toggles) for the user signed in.</summary>
	public static bool PageMenuHasItems(BaseItemDto? dto) => dto is not null && Groups(dto, includePlay: false, includeToggles: false).Count > 0;

	// Seaglass 1.1.4: a card of Home's Continue Watching row (its item record is registered by the row) offers to take it out
	internal static IReadOnlyList<IReadOnlyList<ItemMenuEntry>> Groups(BaseItemDto dto, bool includePlay, bool includeToggles = true) =>
		ItemMenu.For(dto, SessionInfo.CurrentUser, includePlay, CanEditSegments(), inContinueWatching: includePlay && ContinueWatchingRows.RowOf(dto) is not null,
			startOver: includePlay ? null : Core.Services.StartOver.App?.EntryFor(dto), // 1.26: a show's page and a season's menu
			includeToggles: includeToggles, notInterested: Core.SmartCollections.SiloNotInterested.App?.StateOf(dto.Id, dto.Type), // 1.10 (silo, B2): on Silo only
			hideShow: includePlay && HomeHides.CanHide(dto), // 1.12 (silo, B8): an episode's card on Home's two rows, on Silo only
			onWatchlist: Core.Services.Watchlists.MenuState(dto), // 1.12 (B6): on a native Silo sign-in only
			hiddenShow: Core.Services.HiddenShows.App?.Offers(dto) == true, // 1.12 (BH-112-M2): a show this profile hid, on Silo only
			pressPlays: includePlay && CardPresses.Of(dto) == CardPress.Play, // 1.12.2 (F1): Continue watching's card plays; its page first
			inHistory: includePlay && Core.ViewModels.WatchHistoryGrid.Of(dto) is not null, // 1.13 (silo2, #14)
			shuffle: true, // 1.21
			ourLists: Core.Social.OurListActions.Friends(Core.Social.Sync.FriendPresence.App, Core.Social.Inbox.FriendInbox.App), // 1.24 (friends)
			watchLock: Core.Social.Locks.WatchLockActions.MenuFor(dto, Core.Social.Locks.WatchLocks.App, Core.Social.Inbox.FriendInbox.App), // 1.26
			friends: true); // 1.19 (social); 1.13 (silo2, #14): inHistory is a card of the watch history page

	// an administrator signed in before the server's plugins were read has no list yet
	private static bool CanEditSegments() => SessionInfo.CurrentUser?.Policy?.IsAdministrator == true && SessionInfo.Plugins is not null && SessionInfo.CanEditMediaSegments();

	private static MenuFlyoutItemBase Make(ItemMenuEntry entry, BaseItemDto dto)
	{
		// 1.24 (friends): more than one friend to keep a list with: the entry opens to their names
		if (entry.Choices is { } choices)
		{
			var more = new MenuFlyoutSubItem { Text = entry.Text, Icon = IconFor(entry.Command, dto) };
			foreach (var choice in choices)
			{
				var one = new MenuFlyoutItem { Text = choice.Name };
				Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(one, entry.Command is ItemMenuCommand.WatchLock ? $"{entry.Text}: {choice.Name}" : $"{entry.Text}, with {choice.Name}");
				OnPress(one, entry, dto, choice);
				more.Items.Add(one);
			}

			return more;
		}

		var item = new MenuFlyoutItem { Text = entry.Text, Icon = IconFor(entry.Command, dto) };
		// 1.12 (silo, B8): what one line can't say (Hide show's "until you watch it again" and the watch service), on hover and to Narrator
		if (entry.Detail is { Length: > 0 } detail)
		{
			ToolTipService.SetToolTip(item, detail);
			Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(item, detail);
		}

		// 1.2.0 (the button review, L46): Delete in the danger ink (it is the last entry, after a separator)
		if (entry.Command is ItemMenuCommand.Delete && Application.Current?.Resources.TryGetValue("NixieDangerForegroundBrush", out var danger) == true && danger is Microsoft.UI.Xaml.Media.Brush ink)
		{
			item.Foreground = ink;
		}
		OnPress(item, entry, dto);
		return item;
	}

	/// <param name="choice">1.24 (friends): the one of the entry's choices this item is.</param>
	private static void OnPress(MenuFlyoutItem item, ItemMenuEntry entry, BaseItemDto dto, ItemMenuChoice? choice = null)
	{
		Task Run(ItemMenuCommand command, BaseItemDto title) => choice is null ? JellyfinFlyoutConverter.Run(command, title) : command == ItemMenuCommand.WatchLock ? WatchLock(title, choice.Id) : AddToOurList(title, choice.Id);
		item.Click += async (sender, _) =>
		{
			var root = (sender as UIElement)?.XamlRoot;
			await ItemMenu.RunAsync(entry, dto, prompt => ConfirmDialog.AskAsync(root, prompt), Run);
		};
	}

	internal static string? GlyphFor(ItemMenuCommand command, BaseItemDto? dto) => command switch
	{
		// 1.2.0 (the button review): favourites add / remove by state (L36), Reset is "play from start" (L38), Media info's own (L39)
		ItemMenuCommand.ToggleFavorite => dto?.UserData?.IsFavorite == true ? "" : "",
		ItemMenuCommand.ResetWatchProgress => "",
		ItemMenuCommand.MediaInfo => "",
		_ => null,
	};

	private static IconElement IconFor(ItemMenuCommand command, BaseItemDto dto) => GlyphFor(command, dto) is { } glyph ? new FontIcon { Glyph = glyph } : command switch
	{
		ItemMenuCommand.Play => new SymbolIcon { Symbol = Symbol.Play },
		ItemMenuCommand.ToggleWatched => new FontIcon { Glyph = "" },
		ItemMenuCommand.StartOver => new FontIcon { Glyph = "\uE892" }, // 1.26: Segoe's "Previous", back to the start ("Refresh" is Refresh metadata's)
		ItemMenuCommand.UndoStartOver => new FontIcon { Glyph = "\uE7A7" }, // Segoe's "Undo"
		ItemMenuCommand.RemoveFromContinueWatching => new FontIcon { Glyph = "" },
		ItemMenuCommand.EditMetadata => new SymbolIcon { Symbol = Symbol.Edit },
		ItemMenuCommand.EditImages => new FontIcon { Glyph = "" },
		ItemMenuCommand.EditSegments => new FontIcon { Glyph = "" },
		ItemMenuCommand.EditSubtitles => new SymbolIcon { Symbol = Symbol.ClosedCaption },
		ItemMenuCommand.Identify => new SymbolIcon { Symbol = Symbol.Find }, // its own icon (layout audit, item 13): Edit metadata has the pencil
		ItemMenuCommand.RefreshMetadata => new SymbolIcon { Symbol = Symbol.Refresh },
		ItemMenuCommand.Delete => new SymbolIcon { Symbol = Symbol.Delete },
		ItemMenuCommand.NotInterested => new FontIcon { Glyph = "" }, // 1.10 (silo, B2): Segoe's "Dislike"
		ItemMenuCommand.ShowInSuggestions => new FontIcon { Glyph = "" }, // Segoe's "Like"
		ItemMenuCommand.HideShow => new FontIcon { Glyph = "" }, // 1.12 (silo, B8): Segoe's "Hide"
		ItemMenuCommand.AddToWatchlist or ItemMenuCommand.RemoveFromWatchlist => new FontIcon { Glyph = WatchlistGlyph }, // 1.12 (B6)
		ItemMenuCommand.ShowHiddenShow => new FontIcon { Glyph = "" }, // 1.12 (BH-112-M2): Segoe's "View", Hide's opposite
		ItemMenuCommand.OpenDetails => new FontIcon { Glyph = "" }, // 1.12.2 (F1): Segoe's "Info"
		ItemMenuCommand.RemoveFromHistory => new FontIcon { Glyph = "" }, // 1.13 (silo2, #14): Segoe's "History"
		ItemMenuCommand.SuggestToFriend => new FontIcon { Glyph = "\uE72D" }, // 1.19 (social): Segoe's "Share"
		ItemMenuCommand.WatchTogether => new FontIcon { Glyph = "\uE716" }, // 1.19 (social): Segoe's "Group"
		ItemMenuCommand.AddToOurList => new FontIcon { Glyph = "\uE8FD" }, // 1.24 (friends): Segoe's "BulletedList"
		ItemMenuCommand.WatchLock => new FontIcon { Glyph = "\uE72E" }, // 1.26: Segoe's "Lock"
		ItemMenuCommand.Shuffle => new FontIcon { Glyph = "\uE8B1" }, // 1.21: Segoe's "Shuffle"
		_ => new FontIcon { Glyph = "" },
	};

	// Seaglass 1.1.4: the row the card is in takes it out (at once, with an Undo on Home's notice)
	private static readonly AsyncRelayCommand<BaseItemDto> s_removeFromContinueWatching =
		new(dto => dto is null ? Task.CompletedTask : ContinueWatchingRows.RowOf(dto)?.Remove(dto) ?? Task.CompletedTask,
			AsyncRelayCommandOptions.AllowConcurrentExecutions); // two cards taken out in a row: the second does not wait for the first's answer

	// 1.26: a start over's Undo from the menu, where the keyboard and the gamepad have it beside the notice's
	private static readonly AsyncRelayCommand<BaseItemDto> s_undoStartOver = new(dto => dto is null || Core.Services.StartOver.App is not { } it ? Task.CompletedTask : it.UndoPressAsync(dto));

	// 1.10 (silo, B2): Silo's Not interested and its clear (its Undo is in the window's notice); the review's Minor 7: each its own command, so
	// the entry does what it said when the menu opened
	private static readonly AsyncRelayCommand<BaseItemDto> s_notInterested =
		new(dto => dto is null || Core.SmartCollections.SiloNotInterested.App is not { } silo ? Task.CompletedTask : silo.SetAsync(dto, notInterested: true),
			AsyncRelayCommandOptions.AllowConcurrentExecutions);

	private static readonly AsyncRelayCommand<BaseItemDto> s_showInSuggestions =
		new(dto => dto is null || Core.SmartCollections.SiloNotInterested.App is not { } silo ? Task.CompletedTask : silo.SetAsync(dto, notInterested: false),
			AsyncRelayCommandOptions.AllowConcurrentExecutions);

	// 1.12 (silo, B8): Home hides the card's show from both rows (at once, with an Undo on its notice); not on Home any more, nothing
	private static readonly AsyncRelayCommand<BaseItemDto> s_hideShow =
		new(dto => dto is null ? Task.CompletedTask : HomeHides.RowOf(dto)?.HideShow(dto) ?? Task.CompletedTask,
			AsyncRelayCommandOptions.AllowConcurrentExecutions);

	// 1.13 (silo2, #14): the history page takes the card out once Silo took it (asked first: ItemMenu.RunAsync); not on it any more, nothing
	// 1.19 (social): copies a signed one-title suggestion; the window's notice says what was copied
	// 1.21 (friend inbox): or sends it to a friend, asked in a window
	private static readonly AsyncRelayCommand<BaseItemDto> s_suggestToFriend = new(dto => App.Dialogs.SuggestToFriendCommand.ExecuteAsync(dto));

	// 1.24 (friends): onto the list kept with a friend; no friend named: the only one there is
	private static Task AddToOurList(BaseItemDto? dto, string? friendId) =>
		Core.Social.OurListActions.RunAsync(dto, friendId, Core.Social.Sync.FriendPresence.App, Core.Social.Inbox.FriendInbox.App, id => App.GetService<Core.Contracts.Services.IJellyfinClient>().GetItem(id));

	private static readonly AsyncRelayCommand<BaseItemDto> s_addToOurList = new(dto => AddToOurList(dto, null));

	// 1.26: a title watched only together with a friend
	private static async Task WatchLock(BaseItemDto? dto, string? choice) =>
		ItemUserData.Say(await Core.Social.Locks.WatchLockActions.RunAsync(dto, choice, Core.Social.Locks.WatchLocks.App, Core.Social.Inbox.FriendInbox.App, id => App.GetService<Core.Contracts.Services.IJellyfinClient>().GetItem(id)));

	private static readonly AsyncRelayCommand<BaseItemDto> s_watchLock = new(dto => WatchLock(dto, null));

	// 1.19 (social, Watch together, Beta): the invite screen (the party takes the title the player has)
	private static readonly AsyncRelayCommand<BaseItemDto> s_watchTogether =
		new(dto => Core.Social.WatchTogetherViewModel.ShowFor?.Invoke(null, dto) ?? Task.CompletedTask); // 1.23: the invite names this title by its ids

	private static readonly AsyncRelayCommand<BaseItemDto> s_removeFromHistory =
		new(dto => dto is null ? Task.CompletedTask : Core.ViewModels.WatchHistoryGrid.Of(dto)?.RemoveAsync(dto) ?? Task.CompletedTask,
			AsyncRelayCommandOptions.AllowConcurrentExecutions);

	/// <summary>1.12 (B6): the watchlist's glyph (Segoe's "FavoriteList"), in the menu and on the cards' mark.</summary>
	public const string WatchlistGlyph = "";

	// 1.12 (B6): Silo's watchlist, on and off (the window's notice says it, with an Undo); each its own command, so the entry does what it said
	private static readonly AsyncRelayCommand<BaseItemDto> s_addToWatchlist =
		new(dto => dto is null ? Task.CompletedTask : Core.Services.WatchlistActions.SetAsync(Core.Services.Watchlists.Current, dto, onWatchlist: true),
			AsyncRelayCommandOptions.AllowConcurrentExecutions);

	private static readonly AsyncRelayCommand<BaseItemDto> s_removeFromWatchlist =
		new(dto => dto is null ? Task.CompletedTask : Core.Services.WatchlistActions.SetAsync(Core.Services.Watchlists.Current, dto, onWatchlist: false),
			AsyncRelayCommandOptions.AllowConcurrentExecutions);

	// 1.12 (BH-112-M2 (b)): a show hidden from Home's two rows shown there again (the window's notice says so); its own command
	private static readonly AsyncRelayCommand<BaseItemDto> s_showHiddenShow =
		new(dto => dto is null || Core.Services.HiddenShows.App is not { } hidden ? Task.CompletedTask : hidden.ShowAgainAsync(dto),
			AsyncRelayCommandOptions.AllowConcurrentExecutions);

	// what each entry does once ItemMenu.RunAsync lets it run (after the yes, for Delete)
	internal static Task Run(ItemMenuCommand command, BaseItemDto dto)
	{
		(ICommand? Action, object? Parameter) target = command switch
		{
			ItemMenuCommand.Play => (App.Commands.PlayDtoCommand, dto),
			ItemMenuCommand.ToggleWatched => (App.Commands.ToggleWatchedCommand, dto),
			ItemMenuCommand.ToggleFavorite => (App.Commands.ToggleFavoriteCommand, dto),
			ItemMenuCommand.ResetWatchProgress => (App.Commands.ResetWatchProgressOfCommand, dto), // 1.5: with an Undo (L38)
			ItemMenuCommand.RemoveFromContinueWatching => (s_removeFromContinueWatching, dto),
			ItemMenuCommand.StartOver => (null, null), // 1.26: asked and run by ItemMenu.RunAsync
			ItemMenuCommand.UndoStartOver => (s_undoStartOver, dto),
			ItemMenuCommand.MediaInfo => (App.Dialogs.MediaInfoDialogCommand, dto),
			ItemMenuCommand.EditMetadata => (App.Dialogs.EditMetadataDialogCommand, dto),
			ItemMenuCommand.EditImages => (App.Dialogs.EditImagesDialogCommand, dto),
			ItemMenuCommand.EditSegments => (App.Commands.NavigateToSegmentsEditorCommand, dto),
			ItemMenuCommand.EditSubtitles => (App.Dialogs.EditSubtitlesDialogCommand, dto),
			ItemMenuCommand.Identify => (App.Dialogs.IdentifyDialogCommand, dto),
			ItemMenuCommand.RefreshMetadata => (App.Dialogs.RefreshMetadataDialogCommand, dto.Id),
			ItemMenuCommand.Delete => (App.Commands.DeleteItemCommand, dto),
			ItemMenuCommand.NotInterested => (s_notInterested, dto), // 1.10 (silo, B2)
			ItemMenuCommand.ShowInSuggestions => (s_showInSuggestions, dto),
			ItemMenuCommand.HideShow => (s_hideShow, dto), // 1.12 (silo, B8)
			ItemMenuCommand.AddToWatchlist => (s_addToWatchlist, dto), // 1.12 (B6)
			ItemMenuCommand.RemoveFromWatchlist => (s_removeFromWatchlist, dto),
			ItemMenuCommand.ShowHiddenShow => (s_showHiddenShow, dto), // 1.12 (BH-112-M2)
			ItemMenuCommand.OpenDetails => (App.Commands.DisplayDtoCommand, dto), // 1.12.2 (F1)
			ItemMenuCommand.RemoveFromHistory => (s_removeFromHistory, dto), // 1.13 (silo2, #14)
			ItemMenuCommand.SuggestToFriend => (s_suggestToFriend, dto), // 1.19 (social)
			ItemMenuCommand.WatchTogether => (s_watchTogether, dto), // 1.19 (social)
			ItemMenuCommand.AddToOurList => (s_addToOurList, dto), // 1.24 (friends)
			ItemMenuCommand.WatchLock => (s_watchLock, dto), // 1.26
			ItemMenuCommand.Shuffle => (App.Commands.ShuffleCommand, dto), // 1.21
			_ => (null, null),
		};
		var (action, parameter) = target;

		if (action is IAsyncRelayCommand asyncAction)
		{
			return asyncAction.CanExecute(parameter) ? asyncAction.ExecuteAsync(parameter) : Task.CompletedTask;
		}

		if (action?.CanExecute(parameter) == true)
		{
			action.Execute(parameter);
		}

		return Task.CompletedTask;
	}
}
