using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Hints;
using FluentFin.Core.Services;
using FluentFin.Core.Tests.Outside;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (clear, qol pass 2 #18: "every one has an X and a 'don't show again' for the kind"): the notices that say what was just done,
/// with an Undo (Home's after a title left a row, the window's after a change to a title), have "Don't show these again" beside their X.
/// Off, the thing is still done and nothing is said; a failure is always said; Settings &gt; Appearance shows them again.
/// </summary>
public sealed class ClearNoticeKindTests : IDisposable
{
	static ClearNoticeKindTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly MemoryStore _settings = new();
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-113-notices-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;
	private readonly List<(Guid Id, long Ticks)> _resumeSet = [];
	private bool _serverTakesIt = true;

	public ClearNoticeKindTests()
	{
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		_client.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example");
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000113"));
		_client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
		_client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>()))
			.Returns((Guid id, long ticks) => { _resumeSet.Add((id, ticks)); return Task.FromResult(_serverTakesIt); });
	}

	public void Dispose()
	{
		_cache.Dispose();
		TestFolder.Delete(_folder);
	}

	private BaseItemDto Film(string name) => new()
	{
		Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie,
		UserData = new UserItemDataDto { PlaybackPositionTicks = 5_000, LastPlayedDate = _clock.GetUtcNow() - TimeSpan.FromDays(1) },
	};

	private async Task<HomeViewModel> Home(params BaseItemDto[] resume)
	{
		_client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [.. resume] });
		_client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		var home = new HomeViewModel(_client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(),
			Mock.Of<Settings.ISettings>()), _cache, _settings, _clock);
		await home.OnNavigatedTo(null!);
		return home;
	}

	private static List<string?> Names(IEnumerable<BaseItemViewModel> items) => [.. items.Select(x => x.Dto.Name)];

	[Fact]
	public async Task DontShowTheseAgain_TurnsTheKindOff_SaysWhereItComesBack_AndTheRemovalStays()
	{
		var a = Film("Arrival"); var b = Film("Brazil");
		var home = await Home(a, b);
		await home.RemoveFromContinueWatching(a);
		Assert.True(home.Notice is { CanUndo: true });

		home.HideRemovedNotices();

		Assert.True(NoticeKinds.IsHidden(_settings, NoticeKinds.HomeRemoved));
		Assert.False(NoticeKinds.IsHidden(_settings, NoticeKinds.Changes)); // that kind only
		Assert.Equal("Turned off: notices after a title leaves Continue watching or Up next. Settings > Appearance shows them again.", home.Notice!.Message);
		Assert.False(home.Notice.CanUndo); // no Undo (and so no button for the kind) on the words that say it's off
		await home.UndoRemoval();
		Assert.Equal(["Brazil"], Names(home.ContinueItems)); // the removal stays, as after the X
		Assert.Equal([(a.Id!.Value, 0L)], _resumeSet);       // nothing else sent
	}

	[Fact]
	public async Task WithTheKindOff_ARemovalIsDone_AndNothingIsSaid_ButAFailureIs()
	{
		var a = Film("Arrival"); var b = Film("Brazil");
		NoticeKinds.Hide(_settings, NoticeKinds.HomeRemoved);
		var home = await Home(a, b);

		await home.RemoveFromContinueWatching(a);
		Assert.Equal(["Brazil"], Names(home.ContinueItems));
		Assert.Equal([(a.Id!.Value, 0L)], _resumeSet);
		Assert.True(home.Notice is { Silent: true }); // 1.14.1 (BH-1141-m1): not drawn or said (the pages), its Undo kept for Ctrl+Z

		_serverTakesIt = false; // rule 11: what Nixie couldn't do is always said
		await home.RemoveFromContinueWatching(b);
		Assert.Equal(["Brazil"], Names(home.ContinueItems)); // put back
		Assert.StartsWith("Couldn't remove Brazil", home.Notice!.Message);
		Assert.False(home.Notice.CanUndo);
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m1): with the kind off, a removal still has its Undo (Ctrl+Z, the gamepad's X: the page's silent notice) for
	/// the notice's usual time, which puts the card and its resume point back. Until then the removal was kept nowhere: Ctrl+Z did nothing and
	/// the resume point was gone for good.
	/// </summary>
	[Fact]
	public async Task RemovalWithNoticesOff_CtrlZ_PutsTheCardAndResumePointBack()
	{
		var a = Film("Arrival"); var b = Film("Brazil");
		NoticeKinds.Hide(_settings, NoticeKinds.HomeRemoved);
		var home = await Home(a, b);

		await home.RemoveFromContinueWatching(a);
		Assert.True(home.Notice is { Silent: true, CanUndo: true }, "the removal is kept for its Undo");
		home.HideRemovedNotices(); // no button on a silent notice: and the view model's guard does nothing
		Assert.True(home.Notice is { Silent: true, CanUndo: true });

		await home.UndoRemoval(); // Ctrl+Z (the window's key handler gives it to the silent notice's Undo)

		Assert.Equal(["Arrival", "Brazil"], Names(home.ContinueItems));
		Assert.Equal([(a.Id!.Value, 0L), (a.Id!.Value, 5_000L)], _resumeSet); // the resume point back on the server
		Assert.Null(home.Notice);
		await home.UndoRemoval(); // a held key: nothing more
		Assert.Equal(2, _resumeSet.Count);
	}

	/// <summary>Nixie 1.14.1 (BH-1141-m1): its time up (the page's timer, as for a notice drawn), the silent Undo goes and the removal stays.</summary>
	[Fact]
	public async Task RemovalWithNoticesOff_ItsTimeUp_TheRemovalStays()
	{
		var a = Film("Arrival"); var b = Film("Brazil");
		NoticeKinds.Hide(_settings, NoticeKinds.HomeRemoved);
		var home = await Home(a, b);
		await home.RemoveFromContinueWatching(a);

		home.DismissNotice(home.Notice!);
		await home.UndoRemoval();

		Assert.Equal(["Brazil"], Names(home.ContinueItems));
		Assert.Equal([(a.Id!.Value, 0L)], _resumeSet);
	}

	[Fact]
	public async Task TheButton_DoesNothing_OnAFailuresNotice()
	{
		var a = Film("Arrival");
		var home = await Home(a);
		_serverTakesIt = false;
		await home.RemoveFromContinueWatching(a);
		var failure = home.Notice;

		home.HideRemovedNotices(); // the page shows the button with Undo only; this is the view model's own guard

		Assert.Same(failure, home.Notice);
		Assert.Empty(NoticeKinds.Hidden(_settings));
	}

	[Fact]
	public void Settings_SaysWhatIsOff_AndShowThemAgain_BringsEveryKindBack()
	{
		var notices = new NoticeSettingsViewModel(_settings);
		Assert.Equal("Every notice shows. \"Don't show these again\" on a notice turns its kind off. A failure is always said.", notices.Text);
		Assert.Equal("Show them again", notices.ShowAgainText);

		NoticeKinds.Hide(_settings, NoticeKinds.Changes);
		NoticeKinds.Hide(_settings, NoticeKinds.HomeRemoved);
		var said = new List<string?>();
		notices.PropertyChanged += (_, e) => said.Add(e.PropertyName);
		Assert.Equal("Turned off: notices after a title leaves Continue watching or Up next, and after a change to a title (watched, progress, watchlist). A failure is always said.",
			notices.Text); // Settings' order, whatever order they went off in

		notices.ShowAgainCommand.Execute(null);

		Assert.Empty(NoticeKinds.Hidden(_settings));
		Assert.Contains(nameof(NoticeSettingsViewModel.Text), said);
		Assert.StartsWith("Every notice shows.", notices.Text);
	}

	[Fact]
	public void AKindIsKeptOnce_AndAnUnknownIdOrALaterVersionsKind_IsLeftAlone()
	{
		NoticeKinds.Hide(_settings, NoticeKinds.Changes);
		NoticeKinds.Hide(_settings, NoticeKinds.Changes);
		NoticeKinds.Hide(_settings, "not-a-kind");
		Assert.Equal("[\"changes\"]", _settings.Values[NoticeKinds.Key]!.ToJsonString());

		_settings.Values[NoticeKinds.Key] = System.Text.Json.Nodes.JsonNode.Parse("[\"from-1.14\", 3, null, \"home-removed\"]");
		Assert.Equal([NoticeKinds.HomeRemoved], NoticeKinds.Hidden(_settings));
		_settings.Values[NoticeKinds.Key] = System.Text.Json.Nodes.JsonNode.Parse("{\"broken\": true}");
		Assert.Empty(NoticeKinds.Hidden(_settings));
		Assert.Empty(NoticeKinds.Hidden(null));
	}

	// ---- the views (WinUI's, not run here: their text)

	public static TheoryData<string[]> HomePages => new()
	{
		new[] { "FluentFin", "Views", "HomePage.xaml" },
		new[] { "FluentFin", "Themes", "Cinematic", "Views", "CinematicHomePage.xaml" },
		new[] { "FluentFin", "Themes", "DriveIn", "Views", "DriveInHomePage.xaml" },
		new[] { "FluentFin", "Themes", "Editorial", "Views", "EditorialHomePage.xaml" },
	};

	[Theory]
	[MemberData(nameof(HomePages))]
	public void EveryThemesHomeNotice_HasTheButton_BetweenUndoAndItsX(params string[] path)
	{
		var xaml = ClearPaths.Text(path);
		var notice = xaml[xaml.IndexOf("x:Name=\"NoticePanel\"", StringComparison.Ordinal)..];
		var undo = notice.IndexOf("x:Name=\"UndoButton\"", StringComparison.Ordinal);
		var hide = notice.IndexOf("x:Name=\"HideNoticesButton\"", StringComparison.Ordinal);
		var close = notice.IndexOf("x:Name=\"NoticeCloseButton\"", StringComparison.Ordinal);
		Assert.True(undo > 0 && hide > undo && close > hide, string.Join('/', path));
		Assert.Contains("Content=\"Don't show these again\"", notice[hide..close]);
		Assert.Contains("Grid.Column=\"2\"", notice[hide..close]);
		Assert.Contains("Visibility=\"Collapsed\"", notice[hide..close]); // shown with Undo only (HomeNoticeSlot)
		Assert.Contains("Grid.Column=\"3\"", notice[close..(close + 200)]);
		var columns = notice[..undo];
		Assert.Equal(4, columns.Split("<ColumnDefinition ").Length - 1);

		var code = ClearPaths.Text([.. path[..^1], path[^1] + ".cs"]);
		Assert.Contains("HideNoticesButton, () => ViewModel.HideRemovedNotices())", code);
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m1): every theme's Home draws and says no silent notice (its kind off): its words (a live region) are empty and
	/// its panel collapsed; the slot puts it in the window's stack not drawn, so Ctrl+Z and X still undo it.
	/// </summary>
	[Theory]
	[MemberData(nameof(HomePages))]
	public void EveryThemesHome_DrawsAndSaysNoSilentNotice(params string[] path)
	{
		var code = ClearPaths.Text([.. path[..^1], path[^1] + ".cs"]);
		Assert.Contains("NoticeText.Text = ", code);
		Assert.Contains("HomeNoticeSlot.TextOf(notice);", code);
		Assert.DoesNotContain("NoticeText.Text = notice?.Message", code);
		Assert.True(code.Contains("NoticePanel.Visibility = HomeNoticeSlot.VisibilityOf(notice);", StringComparison.Ordinal)
			|| code.Contains("NoticePanel.Visibility = NoticeVisibility(notice);", StringComparison.Ordinal), string.Join('/', path));
	}

	[Fact]
	public void TheSlot_PutsASilentNotice_InTheStackNotDrawn()
	{
		var slot = ClearPaths.Text("FluentFin", "Controls", "HomeNoticeSlot.cs");
		Assert.Contains("drawn: !notice.Silent);", slot);
		Assert.Contains("public static Visibility VisibilityOf(HomeNotice? notice) => notice is null or { Silent: true } ? Visibility.Collapsed : Visibility.Visible;", slot);
		Assert.Contains("public static string TextOf(HomeNotice? notice) => notice is null or { Silent: true } ? \"\" : notice.Message;", slot);
		Assert.Contains("public static Microsoft.UI.Xaml.Visibility NoticeVisibility(HomeNotice? notice) => FluentFin.Controls.HomeNoticeSlot.VisibilityOf(notice);",
			ClearPaths.Text("FluentFin", "Views", "HomePage.xaml.cs"));
	}

	[Fact]
	public void TheSlot_ShowsTheButtonWithUndoOnly_AndTheWindowsNotice_FollowsItsKind()
	{
		var slot = ClearPaths.Text("FluentFin", "Controls", "HomeNoticeSlot.cs");
		Assert.Contains("_hide.Visibility = notice?.CanUndo == true ? Visibility.Visible : Visibility.Collapsed;", slot);
		Assert.Contains("NoticeFocus.OnKeyDown(e, ownKeys: false, undo, hide, close)", slot); // Left/Right reach it

		var toast = ClearPaths.Text("FluentFin", "Controls", "UndoToast.cs");
		// 1.26: not Start over's: its question promised the Undo (UndoOffer.Always)
		Assert.Contains("if (offer is { Always: false } && Core.Hints.NoticeKinds.IsHidden(Settings, Core.Hints.NoticeKinds.Changes))", toast);
		Assert.Contains("new Control?[] { undo, hide, close }", toast);
		Assert.Contains("Show(Core.Hints.NoticeKinds.HiddenSaid(Core.Hints.NoticeKinds.Changes), null);", toast);

		var settings = ClearPaths.Text("FluentFin", "Views", "SettingsPage.xaml");
		Assert.Contains("Description=\"{x:Bind Notices.Text, Mode=OneWay}\"", settings);
		Assert.Contains("Command=\"{x:Bind Notices.ShowAgainCommand}\"", settings);
	}
}
