using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.ViewModels;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// signout-ux item 3: a non-fatal <c>error</c> once the item plays (a track or quality change the backend could not apply:
/// docs/BRIDGE.md §5, the item plays on) is shown as a brief notice that hides itself or can be dismissed; playback is not
/// touched. Before playback, or fatal, it stays the page's message as before.
/// </summary>
public sealed partial class VideoPlayerViewModelMpvTests
{
	private const string NotApplied = "A movie: the track or quality change could not be applied (the server offered no stream this player can play); it plays on as before";

	/// <summary>The notice's timers, in the order they were started; a test ends each when it wants.</summary>
	private readonly List<TaskCompletionSource> _noticeTimers = [];

	private async Task<VideoPlayerViewModel> PagePlayingWithNoticeTimers()
	{
		var vm = await PagePlaying();
		vm.MpvNoticeDelay = wait =>
		{
			Assert.Equal(vm.MpvNoticeDuration, wait);
			var timer = new TaskCompletionSource();
			_noticeTimers.Add(timer);
			return timer.Task;
		};
		return vm;
	}

	private static void Error(VideoPlayerViewModel vm, string message, bool fatal = false, string code = "mpv_failed") =>
		vm.OnMpvEvent(vm.MpvGeneration, new BridgeEvent("error", new JsonObject { ["code"] = code, ["message"] = message, ["fatal"] = fatal }));

	[Theory]
	[InlineData("mpv_failed")]
	[InlineData("server_unreachable")]
	public async Task AChangeThatCouldNotBeApplied_IsShownBriefly_AndPlaybackGoesOn(string code)
	{
		var vm = await PagePlayingWithNoticeTimers();
		vm.MpvNoticeDuration = TimeSpan.FromSeconds(6);

		Error(vm, NotApplied, code: code);

		Assert.Equal(NotApplied, vm.MpvNotice); // 1.10.0: no "MPV:" before the words
		// not the page's message (that one is for what ended or never started), and nothing stops
		Assert.Null(vm.MpvMessage);
		Assert.True(vm.IsMpvVideoVisible);
		Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
		_navigation.Verify(x => x.GoBack(), Times.Never);

		var timer = Assert.Single(_noticeTimers);
		timer.SetResult();

		Assert.Null(vm.MpvNotice);
		Assert.True(vm.IsMpvVideoVisible);
		Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
	}

	/// <summary>
	/// visual check: the bars above the video open and close from bools that say so whenever the text changes (bound to
	/// a function of the text, the notice's bar stayed open and empty once it went: x:Bind skips a function of null).
	/// </summary>
	[Fact]
	public async Task TheBarsOpenAndClose_WithTheirText()
	{
		var vm = await PagePlayingWithNoticeTimers();
		var changed = new List<string?>();
		vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

		Error(vm, NotApplied);
		Assert.True(vm.HasMpvNotice);
		_noticeTimers.Single().SetResult();

		Assert.Null(vm.MpvNotice);
		Assert.False(vm.HasMpvNotice);
		Assert.Equal(2, changed.Count(x => x == nameof(VideoPlayerViewModel.HasMpvNotice)));

		Error(vm, "fatal", fatal: true);
		Assert.True(vm.HasMpvMessage);
		vm.DismissMpvMessage();
		Assert.False(vm.HasMpvMessage);
		Assert.Null(vm.MpvMessage);
		Assert.Equal(2, changed.Count(x => x == nameof(VideoPlayerViewModel.HasMpvMessage)));

		// the same message again opens the bar again
		Error(vm, "fatal", fatal: true);
		Assert.True(vm.HasMpvMessage);
	}

	[Fact]
	public async Task TheNotice_IsRedacted()
	{
		var vm = await PagePlayingWithNoticeTimers();

		Error(vm, "A movie: the track or quality change could not be applied (GET http://jf:8096/Items/x/PlaybackInfo?api_key=secret-1 failed); it plays on as before", code: "server_unreachable");

		Assert.DoesNotContain("secret-1", vm.MpvNotice);
		Assert.Contains("api_key=***", vm.MpvNotice);
	}

	[Fact]
	public async Task ANewerNotice_TakesThePlaceOfTheOlder_AndStaysItsOwnTime()
	{
		var vm = await PagePlayingWithNoticeTimers();

		Error(vm, "first");
		Error(vm, "second");
		_noticeTimers[0].SetResult();

		Assert.Equal("second", vm.MpvNotice);
		_noticeTimers[1].SetResult();
		Assert.Null(vm.MpvNotice);
	}

	[Fact]
	public async Task ADismissedNotice_IsGone_AndTheSameOneShowsAgainNextTime()
	{
		var vm = await PagePlayingWithNoticeTimers();
		var shown = 0;
		vm.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(VideoPlayerViewModel.MpvNotice) && vm.MpvNotice is not null)
			{
				shown++;
			}
		};

		Error(vm, NotApplied);
		vm.DismissMpvNotice();
		Assert.Null(vm.MpvNotice);
		Error(vm, NotApplied);

		// the bar hears it again (it was closed by its button: the text alone would not reopen it)
		Assert.Equal(2, shown);
		Assert.Equal(NotApplied, vm.MpvNotice); // 1.10.0: no "MPV:" before the words
		// the first one's time running out does not take the second away
		_noticeTimers[0].SetResult();
		Assert.Equal(NotApplied, vm.MpvNotice); // 1.10.0: no "MPV:" before the words
	}

	[Fact]
	public async Task AMessageAboutTheEnd_ReplacesTheNotice()
	{
		var vm = await PagePlayingWithNoticeTimers();
		Error(vm, NotApplied);

		vm.OnMpvStatus(vm.MpvGeneration, new MpvBackendStatus(MpvBackendState.Crashed, LastError: "The mpv backend stopped unexpectedly (exit code 3)"));

		Assert.Null(vm.MpvNotice);
		Assert.Contains("exit code 3", vm.MpvMessage);
	}

	// 1.10.0: an error with no words of its own gets Nixie's, never "MPV: " and nothing
	[Fact]
	public async Task AnErrorWithNoWords_GetsNixiesOwn()
	{
		var vm = await PagePlayingWithNoticeTimers();

		Error(vm, "");
		Assert.Equal(VideoPlayerViewModel.NotDoneGoesOn, vm.MpvNotice);
		Error(vm, " ", fatal: true);
		Assert.Equal(VideoPlayerViewModel.PlaybackStopped, vm.MpvMessage);

		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var before = CreateViewModel();
		await before.OnNavigatedTo(movie);
		Error(before, "");
		Assert.Equal(VideoPlayerViewModel.CouldNotPlay, before.MpvMessage);
	}

	[Fact]
	public async Task AFatalError_StaysThePagesMessage()
	{
		var vm = await PagePlayingWithNoticeTimers();

		Error(vm, "mpv is gone", fatal: true);

		Assert.Equal("mpv is gone", vm.MpvMessage);
		Assert.True(vm.MpvMessageIsError);
		Assert.Null(vm.MpvNotice);
		Assert.Empty(_noticeTimers);
	}

	[Fact]
	public async Task AnErrorBeforePlayback_StaysThePagesMessage()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModel();
		await vm.OnNavigatedTo(movie);

		Error(vm, "A movie could not be opened");

		Assert.Equal("A movie could not be opened", vm.MpvMessage);
		Assert.Null(vm.MpvNotice);
	}

	/// <summary>The backend's words for a progress or Stopped report the server refused (bridge.py Bridge.REPORT_REFUSED).</summary>
	private const string ReportRefused = "The server refused this playback's report, so your place in it isn't being saved";

	/// <summary>
	/// 1.6.1 (BH-151-m8): the sign-in ends mid-playback; the backend's progress reports are refused, and it says so once
	/// (a non-fatal <c>auth_failed</c>, docs/BRIDGE.md §5). The app asks the server itself: an ended sign-in takes the
	/// notice's place with Sign in again, and playback is not touched. The player said nothing before.
	/// </summary>
	[Fact]
	public async Task ARefusedProgressReport_WhenTheSignInEnded_AsksToSignInAgain_AndPlaysOn()
	{
		var vm = await PagePlayingWithNoticeTimers();
		var checks = 0;
		_client.Setup(x => x.GetCurrentUser()).Returns(() =>
		{
			checks++;
			FluentFin.Core.SignInState.MarkEnded(); // as SignInWatch does when /Users/Me is refused too
			return Task.FromResult<Jellyfin.Sdk.Generated.Models.UserDto?>(null);
		});
		try
		{
			Error(vm, ReportRefused, code: "auth_failed");

			Assert.Equal(1, checks);
			Assert.StartsWith("Your sign-in to ", vm.MpvMessage);
			Assert.True(vm.MpvSignInNeeded, "with Sign in again");
			Assert.Null(vm.MpvNotice);
			Assert.True(vm.IsMpvVideoVisible, "it plays on");
			Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
		}
		finally
		{
			FluentFin.Core.SignInState.SignedIn();
		}
	}

	[Fact]
	public async Task ARefusedProgressReport_WhenTheSignInIsGood_IsANotice()
	{
		var vm = await PagePlayingWithNoticeTimers();
		_client.Setup(x => x.GetCurrentUser()).ReturnsAsync(new Jellyfin.Sdk.Generated.Models.UserDto());

		Error(vm, ReportRefused, code: "auth_failed");

		Assert.Equal(ReportRefused, vm.MpvNotice);
		Assert.Null(vm.MpvMessage);
		Assert.False(vm.MpvSignInNeeded);
		Assert.True(vm.IsMpvVideoVisible);
	}

	/// <summary>
	/// Nixie 1.22 (the review of S1, Major 2): Silo stops taking the PIN profile's proof mid-film. The player said "The server
	/// refused this playback's report, so your place in it isn't being saved" and never named the PIN. Now it says whose PIN is
	/// needed and when to enter it, as a notice: the video plays on and nothing opens over it.
	/// </summary>
	[Fact]
	public async Task ARefusedProgressReport_WhenSiloAsksForThePinAgain_NamesThePin_AndPlaysOn()
	{
		var vm = await PagePlayingWithNoticeTimers();
		_client.Setup(x => x.GetCurrentUser()).ReturnsAsync(new Jellyfin.Sdk.Generated.Models.UserDto());
		vm.PinNeeded = () => new FluentFin.Core.Services.SiloProofRefusal(1, "key", "p-kid", "Kid");

		Error(vm, ReportRefused, code: "auth_failed");

		Assert.Equal("Kid needs its PIN again, so your place isn't saved yet. Enter the PIN after this video and Nixie saves it.", vm.MpvNotice);
		Assert.Null(vm.MpvMessage);
		Assert.False(vm.MpvSignInNeeded);
		Assert.True(vm.IsMpvVideoVisible, "it plays on");
		Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
		Assert.False(vm.MpvPinNeeded); // and no button that would open a prompt over the video
		Assert.False(vm.HasMpvAction);

		// another error while the PIN is needed keeps its own words
		Error(vm, NotApplied);
		Assert.Equal(NotApplied, vm.MpvNotice);
	}

	/// <summary>Nixie 1.22: a start refused for the PIN says so (it said the backend's "couldn't be played" words, or "Nothing to play.").</summary>
	[Fact]
	public async Task AStartRefused_WhenSiloAsksForThePinAgain_NamesThePin()
	{
		const string words = "This profile needs its PIN again before this can play. Enter it, then play this again.";
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		_client.Setup(x => x.GetCurrentUser()).ReturnsAsync(new Jellyfin.Sdk.Generated.Models.UserDto());
		var vm = CreateViewModel();
		vm.PinNeeded = () => new FluentFin.Core.Services.SiloProofRefusal(1, "key", "p-kid", null);
		await vm.OnNavigatedTo(movie);

		Error(vm, "This couldn't be played", fatal: true, code: "auth_failed");

		Assert.Equal(words, vm.MpvMessage);
		Assert.True(vm.MpvMessageIsError);
		Assert.Null(vm.MpvNotice);
		Assert.False(vm.IsMpvVideoVisible);

		// Nixie 1.22 (Major 1): nothing plays, so the bar offers the PIN prompt: Enter PIN, where Sign in again shows for a sign-in
		Assert.True(vm.MpvPinNeeded);
		Assert.Equal((true, "Enter PIN", false), (vm.HasMpvAction, vm.MpvActionText, vm.MpvSignInNeeded));
		var (asked, backs) = (0, 0);
		var answer = FluentFin.Core.Services.SiloPinAnswer.Declined;
		vm.AskPin = () =>
		{
			asked++;
			return Task.FromResult(answer);
		};
		vm.GoBack = () =>
		{
			backs++;
			return true;
		};
		await vm.MpvMessageActionCommand.ExecuteAsync(null); // Not now: the words and the button stay, nothing navigates
		Assert.Equal((1, 0, words, true), (asked, backs, vm.MpvMessage, vm.MpvPinNeeded));
		answer = FluentFin.Core.Services.SiloPinAnswer.Renewed;
		await vm.MpvMessageActionCommand.ExecuteAsync(null); // the PIN entered: back to the page play was pressed on
		Assert.Equal((2, 1), (asked, backs));
		Assert.Null(vm.MpvMessage);
		Assert.False(vm.HasMpvAction);
		Assert.Equal("Sign in again", vm.MpvActionText);

		// and when the queue's own read was refused (a show's episodes): the PIN, not "couldn't be loaded from the server"
		var show = new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Guid.NewGuid(), Name = "A show", Type = Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Series };
		var unread = CreateViewModel();
		unread.PinNeeded = () => new FluentFin.Core.Services.SiloProofRefusal(1, "key", "p-kid", null);
		await unread.OnNavigatedTo(show);
		Assert.Equal(words, unread.MpvMessage);
		Assert.True(unread.MpvMessageIsError);
	}
}
