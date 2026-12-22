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
	private const string StreamBroke = "A movie: the server stopped sending it partway through.";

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
	public async Task AnErrorState_OfAnotherItem_OrOfNone_IsNotThisPagesFailure()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		await vm.OnNavigatedTo(movie);

		await PushState(vm, "error", Guid.NewGuid()); // the page before this one's
		await PushState(vm, "error", null);
		Assert.False(vm.HasMpvMessage);
		Assert.True(vm.IsMpvStarting);

		// and after this page's item played, another page's error state or an unnamed one still changes nothing
		await PushState(vm, "playing", movie.Id!.Value);
		await PushState(vm, "error", Guid.NewGuid());
		await PushState(vm, "error", null);
		Assert.False(vm.HasMpvMessage);
		Assert.False(vm.IsMpvStartScreenVisible);
		Assert.True(vm.IsMpvVideoVisible);
	}

	// Nixie 1.21.1 (the playback hunt's M2): the item played, then failed with nothing left loaded (its stream broke partway, or a
	// new stream for a quality, track or seek change would not load). The backend sends ended (error), the error event (not
	// fatal), and its state stays "error" for the same item: it never goes "idle". The page showed the words as a notice for 8
	// seconds and then sat black with the controls up. This test used to assert exactly that (no message after playing, then error)
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AnItemThatPlayed_ThenFails_KeepsItsWordsAndGoBack_AfterTheNoticeTimeIsOver(bool nixiesControls)
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(nixiesControls);
		var timers = new List<TaskCompletionSource>();
		vm.MpvNoticeDelay = _ =>
		{
			var timer = new TaskCompletionSource();
			timers.Add(timer);
			return timer.Task;
		};
		await vm.OnNavigatedTo(movie);
		await PushState(vm, "opening", movie.Id!.Value);
		await PushState(vm, "playing", movie.Id!.Value);
		Assert.False(vm.IsMpvStartScreenVisible);

		vm.OnMpvEvent(vm.MpvGeneration, new BridgeEvent("ended", new JsonObject { ["itemId"] = movie.Id.Value.ToString("N"), ["reason"] = "error" }));
		PushError(vm, StreamBroke);
		await PushState(vm, "error", movie.Id!.Value);

		AssertTheWordsAndGoBack(vm, StreamBroke);
		Assert.False(vm.HasMpvNotice); // the words are the message now, not also a notice under it
		Assert.Contains(_pageLog.Messages, m => m.Contains("the backend's state is error for the item that played", StringComparison.Ordinal));

		// the notice's 8 seconds are over, and later samples say "error" again: the words and Go back are still there
		foreach (var timer in timers)
		{
			timer.TrySetResult();
		}

		await Task.Yield();
		await PushState(vm, "error", movie.Id!.Value);
		await PushState(vm, "error", movie.Id!.Value);
		AssertTheWordsAndGoBack(vm, StreamBroke);
	}

	[Fact]
	public async Task AnItemThatPlayed_ThenFails_WithNoWordsFromTheBackend_SaysPlaybackStopped()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		await vm.OnNavigatedTo(movie);
		await PushState(vm, "playing", movie.Id!.Value);

		await PushState(vm, "error", movie.Id!.Value); // the state alone (its error event was lost, or came with no words)

		AssertTheWordsAndGoBack(vm, VideoPlayerViewModel.PlaybackStopped);
	}

	// the way out other than Go back: a new attempt of the item (a remote Play of the same film, say) takes the words away and
	// plays; and a change that could not be applied while the item plays on (state still "playing") stays a brief notice
	[Fact]
	public async Task AfterAPlayedItemFailed_ANewAttemptWaitsAndPlays_AndAnErrorWhileItPlaysOnIsStillANotice()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModelWithControls(use: true);
		await vm.OnNavigatedTo(movie);
		await PushState(vm, "opening", movie.Id!.Value);
		await PushState(vm, "playing", movie.Id!.Value);

		PushError(vm, "the quality could not be changed; it plays on as before");
		await PushState(vm, "playing", movie.Id!.Value);
		Assert.False(vm.HasMpvMessage);
		Assert.True(vm.HasMpvNotice);
		Assert.True(vm.IsMpvVideoVisible);
		Assert.False(vm.IsMpvStartScreenVisible);

		PushError(vm, StreamBroke);
		await PushState(vm, "error", movie.Id!.Value);
		AssertTheWordsAndGoBack(vm, StreamBroke);

		await PushState(vm, "opening", movie.Id!.Value);
		Assert.False(vm.HasMpvMessage);
		Assert.True(vm.IsMpvVideoVisible);
		await PushState(vm, "playing", movie.Id!.Value);
		Assert.False(vm.IsMpvStartScreenVisible);
		Assert.False(vm.HasMpvMessage);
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
