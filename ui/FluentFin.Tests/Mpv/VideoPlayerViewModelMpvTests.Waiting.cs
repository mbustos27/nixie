using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.ViewModels;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.12.2 (the black player page, 1.12.0's gate: silo-noplay in Drive-in on a busy PC): the page shows a visible waiting
/// state until the outcome is known, then the outcome, and never a black page with neither.
/// </summary>
public sealed partial class VideoPlayerViewModelMpvTests
{
	private const string NoVersion = "the server has no version of this that can play here";

	private static void PushError(VideoPlayerViewModel vm, string message) =>
		vm.OnMpvEvent(vm.MpvGeneration, new BridgeEvent("error", new JsonObject { ["code"] = "mpv_failed", ["message"] = message, ["fatal"] = false }));

	private static void AssertTheWordsAndGoBack(VideoPlayerViewModel vm, string words)
	{
		Assert.Equal(words, vm.MpvMessage);
		Assert.True(vm.HasMpvMessage);
		Assert.False(vm.IsMpvVideoVisible);
		Assert.True(vm.IsMpvStartScreenVisible);
		Assert.False(vm.IsMpvStarting);
		Assert.Equal("Go back", vm.MpvLeaveText);
		Assert.True(vm.LeaveMpvCommand.CanExecute(null));
		Assert.Equal("", vm.MpvStatusText);
	}

	// the race that left 1.12.0's page black: the backend's monitor read its sample while the start still opened and sent it after
	// the start's error; the page took that "opening" for a new attempt (words gone, video shown), and the "error" state after it
	// changed nothing
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AnOpeningSentAfterTheStartsError_ThenItsErrorState_EndsWithTheWords(bool nixiesControls)
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(nixiesControls);
		await vm.OnNavigatedTo(movie);
		await PushState(vm, "opening", movie.Id!.Value);

		PushError(vm, NoVersion);
		AssertTheWordsAndGoBack(vm, NoVersion);

		await PushState(vm, "opening", movie.Id!.Value); // read before the error, sent after it
		await PushState(vm, "error", movie.Id!.Value);

		AssertTheWordsAndGoBack(vm, NoVersion);
		Assert.Contains(_pageLog.Messages, m => m.Contains("the backend's state is error for an item that never played", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AnErrorStateAlone_ForThisPagesItem_IsTheStartsFailure_InPlainWords()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		await vm.OnNavigatedTo(movie);

		await PushState(vm, "error", movie.Id!.Value);

		AssertTheWordsAndGoBack(vm, VideoPlayerViewModel.CouldNotPlay);
	}

	[Fact]
	public async Task AnErrorState_OfAnotherItem_OrAfterSomethingPlayed_IsNotAStartFailure()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		await vm.OnNavigatedTo(movie);

		await PushState(vm, "error", Guid.NewGuid()); // the page before this one's
		await PushState(vm, "error", null);
		Assert.False(vm.HasMpvMessage);
		Assert.True(vm.IsMpvStarting);

		await PushState(vm, "playing", movie.Id!.Value);
		await PushState(vm, "error", movie.Id!.Value);
		Assert.False(vm.HasMpvMessage);
		Assert.False(vm.IsMpvStartScreenVisible);
	}

	// the waiting state: with Nixie's controls (the default; XAML draws over their video) the loading screen stays up from the
	// backend's taking the play until the item plays, the video already shown under it at its size
	[Fact]
	public async Task WithNixiesControls_TheLoadingScreenStaysOverTheVideo_UntilTheItemPlays()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);

		await vm.OnNavigatedTo(movie);

		Assert.True(vm.IsMpvVideoVisible);
		Assert.True(vm.IsMpvStartScreenVisible);
		Assert.True(vm.IsMpvStarting);
		Assert.Equal("Starting playback…", vm.MpvStatusText);
		Assert.Equal("Cancel", vm.MpvLeaveText);
		Assert.True(vm.LeaveMpvCommand.CanExecute(null));
		Assert.Equal("A movie", vm.MpvStartingTitle);

		await PushState(vm, "opening", movie.Id!.Value);
		Assert.True(vm.IsMpvStartScreenVisible);
		Assert.True(vm.IsMpvStarting);

		await PushState(vm, "playing", movie.Id!.Value);
		Assert.False(vm.IsMpvStartScreenVisible);
		Assert.False(vm.IsMpvStarting);
		Assert.Equal("", vm.MpvStatusText);
		Assert.False(vm.LeaveMpvCommand.CanExecute(null));

		// a restart (a track or quality change) or the next item opens under the video: no loading screen once it played
		await PushState(vm, "opening", movie.Id!.Value);
		await PushState(vm, "opening", Guid.NewGuid());
		Assert.False(vm.IsMpvStartScreenVisible);
		Assert.False(vm.IsMpvStarting);
	}

	[Fact]
	public async Task WithNixiesControls_AFailedStart_TurnsTheWaitingIntoTheWords()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		await vm.OnNavigatedTo(movie);
		await PushState(vm, "opening", movie.Id!.Value);
		Assert.True(vm.IsMpvStarting);

		PushError(vm, NoVersion);

		AssertTheWordsAndGoBack(vm, NoVersion);
		await PushState(vm, "idle", null); // nothing "ended": the words stay
		AssertTheWordsAndGoBack(vm, NoVersion);
	}

	[Fact]
	public async Task WithNixiesControls_ANewAttemptAfterAFailure_WaitsAgain_ThenPlays()
	{
		// a remote Play of the same film, say: the words go, the waiting comes back (not a black page), then the video
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		await vm.OnNavigatedTo(movie);
		PushError(vm, NoVersion);

		await PushState(vm, "opening", movie.Id!.Value);
		Assert.False(vm.HasMpvMessage);
		Assert.True(vm.IsMpvStartScreenVisible);
		Assert.True(vm.IsMpvStarting);
		Assert.Equal("Starting playback…", vm.MpvStatusText);
		Assert.Equal("Cancel", vm.MpvLeaveText);

		await PushState(vm, "playing", movie.Id!.Value);
		Assert.False(vm.IsMpvStartScreenVisible);
	}

	// the review's Major 1: after an episode played, the next one failed before the backend ever showed it opening (the backend
	// sends ended, error, then state "error" naming it); "reached play" was still the first one's, so the error was only an
	// 8-second notice and the state was skipped: the page sat black. Either controls mode, and the next item's notice goes
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task TheNextItemFailing_BeforeItOpened_AfterTheFirstPlayed_IsAStartFailure(bool nixiesControls)
	{
		var movie = Movie();
		var second = Guid.NewGuid();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(nixiesControls);
		await vm.OnNavigatedTo(new QueuePlayRequest(movie, new BridgePlayRequest([BridgePlayRequest.ToBridgeId(movie.Id!.Value), BridgePlayRequest.ToBridgeId(second)], 0, 0, null, null, null)));
		await PushState(vm, "opening", movie.Id!.Value);
		await PushState(vm, "playing", movie.Id!.Value);
		Assert.False(vm.IsMpvStartScreenVisible);

		vm.OnMpvEvent(vm.MpvGeneration, new BridgeEvent("ended", new JsonObject { ["itemId"] = movie.Id.Value.ToString("N"), ["reason"] = "eof" }));
		PushError(vm, NoVersion);
		await PushState(vm, "error", second);

		AssertTheWordsAndGoBack(vm, NoVersion);
		Assert.False(vm.HasMpvNotice);
		Assert.Contains(_pageLog.Messages, m => m.Contains("the backend's state is error for an item that never played", StringComparison.Ordinal));

		// the state again (a later sample) changes nothing; nothing "ended" either
		await PushState(vm, "error", second);
		await PushState(vm, "idle", null);
		AssertTheWordsAndGoBack(vm, NoVersion);
	}

	// the way out of the waiting when the item ends before it plays (an empty file) and the page has nowhere to go back to (the
	// self-test's page): "Playback ended", not still waiting under it
	[Fact]
	public async Task WithNixiesControls_AnItemThatEndsBeforeItPlays_StopsWaiting()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		vm.GoBack = () => false;
		await vm.OnNavigatedTo(movie);
		await PushState(vm, "opening", movie.Id!.Value);
		Assert.True(vm.IsMpvStarting);

		await PushState(vm, "idle", null);

		Assert.False(vm.IsMpvStarting);
		Assert.Equal("Playback ended", vm.MpvStatusText);
		Assert.True(vm.IsMpvStartScreenVisible);
		Assert.False(vm.HasMpvMessage);
		Assert.Equal("Go back", vm.MpvLeaveText);
		Assert.True(vm.LeaveMpvCommand.CanExecute(null));
	}

	[Fact]
	public async Task WithMpvsOwnControls_TheVideoWindowStillShowsWhenThePlayIsTaken()
	{
		// mpv's window covers XAML: the loading screen can't wait over it, and under it its button would keep the keyboard
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: false);

		await vm.OnNavigatedTo(movie);
		await PushState(vm, "opening", movie.Id!.Value);

		Assert.True(vm.IsMpvVideoVisible);
		Assert.False(vm.IsMpvStartScreenVisible);
		Assert.False(vm.IsMpvStarting);
	}
}
