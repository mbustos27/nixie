using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.ViewModels;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// 1.12.3 play: the backend reopens a stream that went silent (docs/BRIDGE.md §5 <c>reconnecting</c>): a short "Reconnecting"
/// note each time, and after the third the backend's <c>stream_lost</c> words, kept above the stopped video until closed,
/// replaced or playback moves on by itself. Nothing is sent to the backend for either: the backend does the reopening. And
/// the play names the profile's Subtitles mode, so the backend drops a kept subtitle choice made under another one.
/// </summary>
public sealed partial class VideoPlayerViewModelMpvTests
{
	private const string Lost = "The stream of \"A movie\" stopped, and opening it again 3 times didn't bring it back. Check this PC's connection, then play it again.";

	private static readonly long Second = TimeSpan.FromSeconds(1).Ticks;

	private async Task<(VideoPlayerViewModel Vm, Guid Id)> MoviePlayingWithNoticeTimers()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModel();
		await vm.OnNavigatedTo(movie);
		await PushState(vm, "playing", movie.Id!.Value);
		vm.MpvNoticeDelay = wait =>
		{
			Assert.Equal(vm.MpvNoticeDuration, wait);
			var timer = new TaskCompletionSource();
			_noticeTimers.Add(timer);
			return timer.Task;
		};
		return (vm, movie.Id!.Value);
	}

	private static void Reconnecting(VideoPlayerViewModel vm, Guid? itemId, int attempt, int of = 3) =>
		vm.OnMpvEvent(vm.MpvGeneration, new BridgeEvent("reconnecting", new JsonObject { ["itemId"] = itemId?.ToString("N"), ["attempt"] = attempt, ["of"] = of }));

	private static void Position(VideoPlayerViewModel vm, long ticks) =>
		vm.OnMpvEvent(vm.MpvGeneration, new BridgeEvent("position", new JsonObject { ["positionTicks"] = ticks, ["durationTicks"] = 3600 * Second }));

	/// <summary>Playback moving on from <paramref name="from"/>: a position event every half second, as the backend sends them.</summary>
	private static long PlaysOn(VideoPlayerViewModel vm, long from, int events)
	{
		for (var i = 1; i <= events; i++)
		{
			Position(vm, from + (i * Second / 2));
		}

		return from + (events * Second / 2);
	}

	[Theory]
	[InlineData("OnlyForced")]
	[InlineData(null)]
	public async Task ThePlay_NamesTheProfilesSubtitlesMode(string? mode)
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModel();
		vm.SubtitleModeName = () => mode;

		await vm.OnNavigatedTo(movie);

		var play = _backend.Args("play");
		Assert.Equal(mode, (string?)play["subtitleMode"]);
		Assert.Equal(mode is not null, play.ContainsKey("subtitleMode"));
	}

	[Fact]
	public async Task AReopen_ShowsAShortReconnectingNote_AndTouchesNothing()
	{
		var (vm, id) = await MoviePlayingWithNoticeTimers();

		Reconnecting(vm, id, 1);

		Assert.Equal(VideoPlayerViewModel.ReconnectingText, vm.MpvNotice);
		Assert.True(vm.HasMpvNotice, "the bar is open");
		Assert.Null(vm.MpvMessage);
		Assert.True(vm.IsMpvVideoVisible);
		Assert.False(vm.IsMpvStartScreenVisible, "no loading screen over the stopped video");
		Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
		_navigation.Verify(x => x.GoBack(), Times.Never);

		// short: it goes by itself
		Assert.Single(_noticeTimers).SetResult();
		Assert.Null(vm.MpvNotice);
		Assert.False(vm.HasMpvNotice);
	}

	[Fact]
	public async Task TheSecondAndThirdReopen_SayWhichTheyAre()
	{
		var (vm, id) = await MoviePlayingWithNoticeTimers();

		Reconnecting(vm, id, 1);
		Reconnecting(vm, id, 2);
		Assert.Equal("The stream stopped again. Reconnecting (2 of 3)…", vm.MpvNotice);
		Reconnecting(vm, id, 3);
		Assert.Equal("The stream stopped again. Reconnecting (3 of 3)…", vm.MpvNotice);

		// the first note's time running out leaves the newest
		_noticeTimers[0].SetResult();
		Assert.Equal("The stream stopped again. Reconnecting (3 of 3)…", vm.MpvNotice);
	}

	[Fact]
	public async Task TheNote_GoesOncePlaybackMovesOnByItself_NotOnASeek()
	{
		var (vm, id) = await MoviePlayingWithNoticeTimers();
		var at = PlaysOn(vm, 100 * Second, 10); // it played before it stopped

		Reconnecting(vm, id, 1);
		Position(vm, at); // the reopened play, where it stopped
		Position(vm, at + (60 * Second)); // a seek: not playback moving
		var on = PlaysOn(vm, at + (60 * Second), 3);
		Assert.Equal(VideoPlayerViewModel.ReconnectingText, vm.MpvNotice);

		PlaysOn(vm, on, 1);

		Assert.Null(vm.MpvNotice);
		Assert.Single(_noticeTimers); // its own time, not run out
		Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
	}

	[Fact]
	public async Task PlaybackBeforeTheStall_DoesNotTakeTheNoteAway()
	{
		var (vm, id) = await MoviePlayingWithNoticeTimers();
		var at = PlaysOn(vm, 100 * Second, 10);

		Reconnecting(vm, id, 1);
		Position(vm, at + (Second / 2)); // one step on: not yet "moving"

		Assert.Equal(VideoPlayerViewModel.ReconnectingText, vm.MpvNotice);
	}

	[Fact]
	public async Task AReopenBeforeAnythingPlayed_OrOfAnotherItem_SaysNothing()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModel();
		await vm.OnNavigatedTo(movie);

		Reconnecting(vm, movie.Id!.Value, 1);
		Assert.Null(vm.MpvNotice); // the loading screen says it is starting

		await PushState(vm, "playing", movie.Id!.Value);
		Reconnecting(vm, Guid.NewGuid(), 1);
		Assert.Null(vm.MpvNotice);
	}

	[Fact]
	public async Task TheStreamLost_StaysAboveTheStoppedVideo_UntilClosed()
	{
		var (vm, id) = await MoviePlayingWithNoticeTimers();
		Reconnecting(vm, id, 3);

		Error(vm, Lost, code: "stream_lost");

		Assert.Equal(Lost, vm.MpvMessage);
		Assert.True(vm.HasMpvMessage, "the bar is open");
		Assert.True(vm.MpvMessageIsError);
		Assert.Null(vm.MpvNotice); // the words take the note's place
		Assert.True(vm.IsMpvVideoVisible, "the video stays where it stopped");
		Assert.Single(_noticeTimers); // the note's: the words have no time of their own
		Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
		_navigation.Verify(x => x.GoBack(), Times.Never);

		_noticeTimers[0].SetResult();
		Assert.Equal(Lost, vm.MpvMessage);

		vm.DismissMpvMessage();
		Assert.False(vm.HasMpvMessage);
	}

	[Fact]
	public async Task TheStreamLost_GoesWhenPlaybackMovesOnByItself_NotOnASeek()
	{
		var (vm, _) = await MoviePlayingWithNoticeTimers();
		var at = PlaysOn(vm, 100 * Second, 10);

		Error(vm, Lost, code: "stream_lost");
		Position(vm, at + (30 * Second)); // the viewer seeks: still stopped, as far as anyone can tell
		Assert.Equal(Lost, vm.MpvMessage);

		PlaysOn(vm, at + (30 * Second), 4);

		Assert.Null(vm.MpvMessage);
		Assert.False(vm.HasMpvMessage);
	}

	[Fact]
	public async Task OtherWordsInTheBar_AreNotTakenAwayByPlaybackMovingOn()
	{
		var (vm, _) = await MoviePlayingWithNoticeTimers();
		var at = PlaysOn(vm, 100 * Second, 10);
		Error(vm, Lost, code: "stream_lost");
		vm.DismissMpvMessage();
		Error(vm, "mpv is gone", fatal: true);

		PlaysOn(vm, at, 4);

		Assert.Equal("mpv is gone", vm.MpvMessage);
	}

	[Fact]
	public async Task TheStreamLost_WithNoWords_GetsNixiesOwn_AndIsRedacted()
	{
		var (vm, _) = await MoviePlayingWithNoticeTimers();

		Error(vm, " ", code: "stream_lost");
		Assert.Equal(VideoPlayerViewModel.StreamLostText, vm.MpvMessage);
		Assert.DoesNotContain("Jellyfin", vm.MpvMessage);
		Assert.DoesNotContain("your server", vm.MpvMessage, StringComparison.OrdinalIgnoreCase);

		Error(vm, "The stream of \"A movie\" stopped (GET http://jf:8096/Videos/x/stream?api_key=secret-1)", code: "stream_lost");
		Assert.DoesNotContain("secret-1", vm.MpvMessage);
	}

	[Fact]
	public async Task AFatalStreamLost_IsThePagesMessageAsAnyFatalError()
	{
		var (vm, _) = await MoviePlayingWithNoticeTimers();

		Error(vm, "gone", fatal: true, code: "stream_lost");

		Assert.Equal("gone", vm.MpvMessage);
		Assert.Empty(_noticeTimers);
	}
}
