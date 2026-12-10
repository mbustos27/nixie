using System.Xml.Linq;
using FluentFin.Converters;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Shortcuts;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): the window's key handler gives Ctrl+Z and the gamepad's X (Y until 1.12.2) to the newest notice's
/// Undo (one owner: no Home page keeps a Ctrl+Z of its own, which won over the window's and undid the older notice), and a hidden show's
/// menu shows it again. What the user sees in each theme (Y, D-pad Down into the notice, the keyboard on the card that came back, two
/// notices apart) is the basics gate's (silo112-hide). Uses statics (SessionInfo, HiddenShows.App): runs alone.
/// </summary>
[Collection(Mpv.AloneCollection.Name)]
public sealed class UndoNoticeKeysTests : IDisposable
{
	private readonly UserDto? _signedIn = SessionInfo.CurrentUser;
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-hidden-shows-ui-" + Guid.NewGuid().ToString("N"));

	public UndoNoticeKeysTests() => SessionInfo.CurrentUser = new UserDto { Id = Guid.NewGuid(), Name = "viewer", Policy = new UserPolicy { IsAdministrator = false } };

	public void Dispose()
	{
		SessionInfo.CurrentUser = _signedIn!;
		HiddenShows.App = null;
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (DirectoryNotFoundException)
		{
		}
	}

	[Theory]
	[InlineData(true, true, ShortcutContext.Browsing, false, true)]
	[InlineData(false, true, ShortcutContext.Browsing, false, false)]  // another key
	[InlineData(true, false, ShortcutContext.Browsing, false, false)]  // no notice with an Undo: the key goes on (a text box's Ctrl+Z, the page's)
	[InlineData(true, true, ShortcutContext.Player, false, false)]     // the player's keys are its own
	[InlineData(true, true, ShortcutContext.SignedOut, false, false)]
	[InlineData(true, true, ShortcutContext.Browsing, true, false)]    // a menu or dialog holds the keys
	public void TheWindow_GivesTheUndoKey_ToTheNewestNotice_WhileBrowsing(bool undoKey, bool notice, ShortcutContext context, bool popup, bool takes) =>
		Assert.Equal(takes, WindowShortcuts.TakesUndo(undoKey, notice, context, popup));

	[Theory]
	[InlineData("Views/HomePage.xaml")]
	[InlineData("Themes/DriveIn/Views/DriveInHomePage.xaml")]
	[InlineData("Themes/Cinematic/Views/CinematicHomePage.xaml")]
	[InlineData("Themes/Editorial/Views/EditorialHomePage.xaml")]
	public void NoHomePage_KeepsACtrlZOfItsOwn_AndItsNoticeJoinsTheWindowsStack(string page)
	{
		// m9: Home's page-level Ctrl+Z won over the window's and undid the older notice; the window's key handler is the one owner now
		var path = AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. page.Split('/')]));
		var doc = XDocument.Load(path);
		Assert.DoesNotContain(doc.Descendants().Where(e => e.Name.LocalName == "KeyboardAccelerator"), e => (string?)e.Attribute("Key") == "Z");
		var code = File.ReadAllText(path + ".cs");
		Assert.Contains("HomeNoticeSlot(NoticePanel, UndoButton, NoticeCloseButton, Undo, HideNoticesButton, ", code, StringComparison.Ordinal); // 1.13 (clear): its kind's button too
		Assert.Contains("_noticeSlot.Show(notice);", code, StringComparison.Ordinal);
		Assert.Contains("_noticeSlot.Detach();", code, StringComparison.Ordinal);
	}

	[Fact]
	public void TheWindowsNotice_ListensFromTheStart_NotFromTheFirstCardMade()
	{
		// the gate's m9 step in Editorial: its Home makes no card or item hero (they started the listening), so a film taken off the watchlist
		// from Home's row said nothing and offered no Undo
		var app = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("ui", "FluentFin", "App.xaml.cs")));
		var launched = app[app.IndexOf("protected async override void OnLaunched", StringComparison.Ordinal)..];
		Assert.Contains("FluentFin.Controls.UndoToast.Listen();", launched[..launched.IndexOf("MainWindow.AppWindow.Closing", StringComparison.Ordinal)], StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("Views/HomePage.xaml.cs", 2)]
	[InlineData("Themes/Cinematic/Views/CinematicHomePage.xaml.cs", 1)]
	[InlineData("Themes/DriveIn/Views/DriveInHomePage.xaml.cs", 2)]
	public void TheCardThatCameBack_IsFocusedWithItsRowBroughtIntoView(string page, int rows)
	{
		// the gate's pad step in Cinematic: A on the notice's Undo with the page at its bottom (the gamepad's way down to it) left the keyboard
		// nowhere: Up next was out of view and its 13th card, made for the keyboard, was let go again (ShelfRow.FocusItemInView)
		var code = File.ReadAllText(AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. page.Split('/')])));
		var focusCard = code[code.IndexOf("private bool FocusCard(BaseItemViewModel item)", StringComparison.Ordinal)..];
		focusCard = focusCard[..(focusCard.IndexOf("\n\t}", StringComparison.Ordinal) + 3)];
		Assert.Equal(rows, focusCard.Split(".FocusItemInView(").Length - 1);
		Assert.DoesNotContain(".FocusItem(x => ReferenceEquals(x, item)", focusCard, StringComparison.Ordinal);
	}

	// a Silo client, as far as the menu and its run go: its sign-in, and Home's dismissals (each DELETE noted)
	private static (Mock<IJellyfinClient> Client, List<(Guid Id, HomeSurface Surface)> Deletes) Silo()
	{
		var deletes = new List<(Guid, HomeSurface)>();
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns("http://127.0.0.1:8290");
		client.SetupGet(x => x.UserId).Returns(Guid.Parse("11111111-2222-3333-4444-555555555555"));
		client.As<IHomeDismissals>().Setup(x => x.UndismissAsync(It.IsAny<BaseItemDto>(), It.IsAny<HomeSurface>(), It.IsAny<CancellationToken>()))
			.Callback<BaseItemDto, HomeSurface, CancellationToken>((dto, surface, _) => deletes.Add((dto.Id!.Value, surface)))
			.ReturnsAsync(true);
		return (client, deletes);
	}

	[Fact]
	public async Task AHiddenShowsMenu_OffersToShowItAgain_AndChoosingItSendsTheHidesDelete_AndNothingElse()
	{
		var (client, deletes) = Silo();
		HiddenShows.App = new HiddenShows(_folder, client.Object, null);
		var series = Guid.NewGuid();
		var episode = Guid.NewGuid();
		HiddenShows.App.Hid("http://127.0.0.1:8290", client.Object.UserId, series, episode, HomeSurface.ContinueWatching, "Iron Lighthouses");
		var show = new BaseItemDto { Id = series, Type = BaseItemDto_Type.Series, Name = "Iron Lighthouses", UserData = new() };

		// on the show's page (its More options: no Play, no toggles) and on its card
		var pageEntry = JellyfinFlyoutConverter.Groups(show, includePlay: false, includeToggles: false).SelectMany(x => x).Single(x => x.Command == Core.ItemMenuCommand.ShowHiddenShow);
		Assert.Equal("Show in Continue watching and Next up again", pageEntry.Text);
		Assert.True(JellyfinFlyoutConverter.PageMenuHasItems(show));
		Assert.Contains(JellyfinFlyoutConverter.Groups(show, includePlay: true).SelectMany(x => x), x => x.Command == Core.ItemMenuCommand.ShowHiddenShow);

		await JellyfinFlyoutConverter.Run(Core.ItemMenuCommand.ShowHiddenShow, show);

		Assert.Equal([(episode, HomeSurface.ContinueWatching)], deletes);
		client.As<IHomeDismissals>().Verify(x => x.UndismissAsync(It.IsAny<BaseItemDto>(), It.IsAny<HomeSurface>(), It.IsAny<CancellationToken>()), Times.Once);
		client.As<IHomeDismissals>().Verify(x => x.DismissAsync(It.IsAny<BaseItemDto>(), It.IsAny<HomeSurface>(), It.IsAny<CancellationToken>()), Times.Never);
		Assert.DoesNotContain(JellyfinFlyoutConverter.Groups(show, includePlay: false, includeToggles: false).SelectMany(x => x), x => x.Command == Core.ItemMenuCommand.ShowHiddenShow);
	}

	[Fact]
	public void OnAJellyfinServer_NoShowsMenuOffersIt()
	{
		var jellyfin = new Mock<IJellyfinClient>();
		jellyfin.SetupGet(x => x.BaseUrl).Returns("http://127.0.0.1:8096");
		jellyfin.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		HiddenShows.App = new HiddenShows(_folder, jellyfin.Object, null);
		var series = Guid.NewGuid();
		HiddenShows.App.Hid("http://127.0.0.1:8096", jellyfin.Object.UserId, series, Guid.NewGuid(), HomeSurface.NextUp, "Lost");

		Assert.DoesNotContain(JellyfinFlyoutConverter.Groups(new BaseItemDto { Id = series, Type = BaseItemDto_Type.Series, UserData = new() }, includePlay: true).SelectMany(x => x),
			x => x.Command == Core.ItemMenuCommand.ShowHiddenShow);
	}
}
