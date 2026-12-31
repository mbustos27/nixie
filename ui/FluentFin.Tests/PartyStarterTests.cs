using FluentFin.Controls;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Social;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.12 (Watch together): a friend starts something and this PC starts it by itself: the player page, the show's episodes around it, the
/// party's place. What the two windows show is the harness's (tools\ui-harness\watchparty).
/// </summary>
public sealed class PartyStarterTests
{
	private static readonly Guid Show = Guid.NewGuid();
	private static readonly TimeSpan At = TimeSpan.FromMinutes(12);


	private readonly Mock<INavigationServiceCore> _navigation = new();
	private readonly List<QueuePlayRequest> _asked = [];
	private bool _open, _signedIn = true, _still = true;
	private string? _playing;
	private IWatchPlayer? _player;
	private int _attention;
	private Action? _onLook; // each time the starter looks for the player

	private PartyStarter Starter(Action? onOpen = null, TimeSpan? playerWait = null)
	{
		_navigation.Setup(x => x.NavigateTo("FluentFin.ViewModels.VideoPlayerViewModel", It.IsAny<object?>(), It.IsAny<bool>())).Returns((string _, object? request, bool _) =>
		{
			_asked.Add((QueuePlayRequest)request!);
			_open = true;
			onOpen?.Invoke();
			return true;
		});
		return new(_navigation.Object, () => _open, () => _signedIn, act => act(), () => _playing, () => { _onLook?.Invoke(); return _player; }, () => _attention++, NullLogger.Instance)
		{
			Look = TimeSpan.FromMilliseconds(5),
			PageWait = TimeSpan.FromMilliseconds(100),
			PlayerWait = playerWait ?? TimeSpan.FromMilliseconds(300),
		};
	}

	private void Takes(IWatchPlayer? player = null)
	{
		_player = player ?? Mock.Of<IWatchPlayer>();
		_playing = _asked[^1].Queue.StartItemId;
	}

	private static BaseItemDto Episode(int season, int number, bool missing = false) => new()
	{
		Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeriesId = Show, ParentIndexNumber = season, IndexNumber = number,
		LocationType = missing ? BaseItemDto_LocationType.Virtual : BaseItemDto_LocationType.FileSystem,
	};


	[Fact]
	public async Task AFilm_StartsInThePlayer_AtThePartysPlace_NotThisProfilesResumePoint()
	{
		var film = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = TimeSpan.FromMinutes(70).Ticks } };
		var starter = Starter(() => Takes());
		Assert.True(await starter.StartAsync(new(film), At, paused: false, () => _still));
		var asked = Assert.Single(_asked);
		Assert.Same(film, asked.First);
		Assert.Equal(At.Ticks, asked.Queue.StartPositionTicks);
		Assert.Equal([film.Id!.Value.ToString("N")], asked.Queue.ItemIds);
		Assert.Equal(1, _attention);
		Assert.False(starter.BusyWithOther); // the party's own start is never "something else"
	}

	[Fact]
	public async Task AnEpisode_StartsWithItsShowAroundIt_SoTheNextOneFollows()
	{
		BaseItemDto[] all = [Episode(1, 1), Episode(1, 2), Episode(2, 1)];
		var starter = Starter(() => Takes());
		Assert.True(await starter.StartAsync(new(all[1], 1, 2) { Queue = [.. all.Select(e => e.Id!.Value)] }, At, paused: false, () => _still));
		var asked = Assert.Single(_asked);
		Assert.Same(all[1], asked.First);
		Assert.Equal(1, asked.Queue.StartIndex);
		Assert.Equal(all.Select(e => e.Id!.Value.ToString("N")), asked.Queue.ItemIds);
		_playing = all[2].Id!.Value.ToString("D"); // the queue went on to another of the show's, with the id written the other way
		Assert.False(starter.BusyWithOther);
	}

	[Fact]
	public async Task AnEpisodeWithNoFile_StartsNothing()
	{
		Assert.False(await Starter().StartAsync(new(Episode(1, 2, missing: true), 1, 2), At, false, () => _still));
		Assert.Empty(_asked);
	}

	[Fact]
	public async Task PausedThere_PausedHere_OnceThePlayerHasTheItem()
	{
		var player = new Mock<IWatchPlayer>();
		player.Setup(x => x.SetPausedAsync(true)).Returns(Task.CompletedTask);
		Assert.True(await Starter(() => Takes(player.Object)).StartAsync(new(new BaseItemDto { Id = Guid.NewGuid() }), At, paused: true, () => _still));
		player.Verify(x => x.SetPausedAsync(true), Times.Once);
	}

	[Fact]
	public async Task ThePlayerBeforeIt_IsNeverTakenForTheNewOne()
	{
		var old = new Mock<IWatchPlayer>();
		(_open, _player, _playing) = (true, old.Object, Guid.NewGuid().ToString("N"));
		var starter = Starter(); // the page of the new item never gets its player: the old one is still what the party holds
		Assert.True(await starter.StartAsync(new(new BaseItemDto { Id = Guid.NewGuid() }), At, paused: true, () => _still));
		old.Verify(x => x.SetPausedAsync(It.IsAny<bool>()), Times.Never);
	}

	[Fact]
	public async Task SignedOut_OrNoPage_OrLeftOnTheLoadingScreen_IsNotStarted()
	{
		var film = new FoundTitle(new BaseItemDto { Id = Guid.NewGuid() });
		_signedIn = false;
		Assert.False(await Starter().StartAsync(film, At, false, () => _still));
		Assert.Empty(_asked);
		_signedIn = true;
		Assert.False(await Starter(() => _open = false).StartAsync(film, At, false, () => _still)); // the page didn't come up
		// Back on the loading screen: the page is up, and the starter has begun to look for its player. The long wait only bounds a busy PC
		var starter = Starter(() => _onLook = () => _open = false, playerWait: TimeSpan.FromSeconds(30));
		await Assert.ThrowsAsync<OperationCanceledException>(() => starter.StartAsync(film, At, false, () => _still)); // the person's own way out, not a failure
	}

	[Fact]
	public async Task AnEpisodeWithNoListAroundIt_PlaysByItself()
	{
		var episode = Episode(1, 1);
		Assert.True(await Starter(() => Takes()).StartAsync(new(episode, 1, 1), At, false, () => _still));
		Assert.Equal([episode.Id!.Value.ToString("N")], Assert.Single(_asked).Queue.ItemIds);
	}

	[Fact]
	public async Task APlayerThePartyCantMove_StartsNothing_AndSaysWhy()
	{
		string? said = null;
		var starter = new PartyStarter(_navigation.Object, () => false, () => true, act => act(), () => null, () => null, () => { }, NullLogger.Instance)
		{
			CanFollow = () => false,
			Say = text => said = text,
		};
		Assert.False(await starter.StartAsync(new(new BaseItemDto { Id = Guid.NewGuid() }), At, false, () => _still));
		Assert.Equal(PartyStarter.NoControls, said);
		Assert.Empty(_asked);
	}

	[Fact]
	public async Task LeftOrAnotherProfile_BeforeTheWindowsTurn_OpensNothing()
	{
		Action? turn = null;
		_navigation.Setup(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>())).Callback(() => _open = true).Returns(true);
		var starter = new PartyStarter(_navigation.Object, () => _open, () => _signedIn, act => turn = act, () => _playing, () => _player, () => _attention++, NullLogger.Instance);
		var starting = starter.StartAsync(new(new BaseItemDto { Id = Guid.NewGuid() }), At, false, () => _still);
		_still = false; // Leave, with the window busy
		turn!();
		Assert.False(await starting);
		_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);
		Assert.Equal(0, _attention); // nor does the taskbar flash
	}

	[Fact]
	public async Task TheNextEpisode_AlreadyInItsOwnPlayer_IsNotOpenedOverIt()
	{
		var next = Episode(1, 2);
		var starter = Starter();
		(_open, _playing) = (true, next.Id!.Value.ToString("D"));
		Assert.True(await starter.StartAsync(new(next, 1, 2), At, false, () => _still));
		Assert.Empty(_asked);
		Assert.False(starter.BusyWithOther); // and it is the party's now
	}

	[Fact]
	public void ATitleThatCantBeRead_LogsNoMessage() // an HttpRequestException's message can hold the server's address
	{
		var page = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "ViewModels", "VideoPlayerViewModel.Watch.cs"));
		Assert.Contains("couldn't read the title's ids: {Kind}\", ex.GetType().Name", page);
	}

	[Fact]
	public async Task APageThatThrows_IsFalse_NeverAThrow()
	{
		Assert.False(await Starter(() => throw new InvalidOperationException()).StartAsync(new(new BaseItemDto { Id = Guid.NewGuid() }), At, false, () => _still));
	}

	[Fact]
	public async Task BusyWithOther_IsAFilmThePartyDidNotStart()
	{
		var starter = Starter(() => Takes());
		Assert.False(starter.BusyWithOther); // no player
		_open = true;
		Assert.True(starter.BusyWithOther); // a player still loading what the person opened
		_playing = Guid.NewGuid().ToString("N");
		Assert.True(starter.BusyWithOther);
		(_open, _playing) = (false, null);
		Assert.True(await starter.StartAsync(new(new BaseItemDto { Id = Guid.NewGuid() }), At, false, () => _still));
		Assert.False(starter.BusyWithOther);
		_playing = Guid.NewGuid().ToString("N"); // the person opened another film over it
		Assert.True(starter.BusyWithOther);
		(_open, _playing) = (false, null);
		starter.PlayerClosed();
		_open = true; // the next one opened by hand, not loaded yet
		Assert.True(starter.BusyWithOther);
	}

	// ---- the player's lines

	[Theory]
	[InlineData(PartyStage.Starting, "Sam is watching Film.", PartyStage.Watching, "Watching with Sam.", true)]
	[InlineData(PartyStage.Watching, "Watching with Sam.", PartyStage.Watching, "Sam paused.", true)]
	[InlineData(PartyStage.Watching, "Sam paused.", PartyStage.Watching, "Sam pressed play.", true)]
	[InlineData(PartyStage.Watching, "Sam pressed play.", PartyStage.Watching, "Watching with Sam.", false)] // its time is over: no news
	[InlineData(PartyStage.Watching, "Watching with Sam.", PartyStage.Watching, "Watching with Sam.", false)] // only the detail (how far apart) changed
	[InlineData(PartyStage.Watching, "Watching with Sam.", PartyStage.Watching, "You paused.", false)]
	[InlineData(PartyStage.Watching, "Watching with Sam.", PartyStage.Holding, "Waiting for Sam to load.", true)]
	[InlineData(PartyStage.Watching, "Watching with Sam.", PartyStage.Holding, "Loading.", false)]
	[InlineData(PartyStage.Holding, "Waiting for Sam to load.", PartyStage.Watching, "Watching with Sam.", true)]
	[InlineData(PartyStage.Watching, "Watching with Sam.", PartyStage.Reconnecting, "Reconnecting to Sam.", true)]
	[InlineData(PartyStage.Watching, "Watching with Sam.", PartyStage.Ended, "Sam left.", true)]
	[InlineData(PartyStage.Ended, "Sam left.", PartyStage.None, "", false)]
	public void ThePlayer_SaysWhatTheFriendDid_Once(PartyStage was, string line, PartyStage now, string next, bool said) =>
		Assert.Equal(said ? next : null, PartyPlayerLines.Of(new(was, "Sam", line, "", "", true), new(now, "Sam", next, "0.6 s behind.", "", true)));

	[Fact]
	public void ThePlayer_LeavesAQuestionToItsBar() =>
		Assert.Null(PartyPlayerLines.Of(PartyView.None, View(PartyStage.AskToSwitch, "Watch it too")));

	// ---- the bar

	private static PartyView View(PartyStage stage, string action = "") => new(stage, "Sam", "line", "", action, true);

	[Theory]
	[InlineData(PartyStage.None, "", false, false, false, false)]          // no party, no bar
	[InlineData(PartyStage.WaitingForTitle, "", false, false, false, true)] // any page
	[InlineData(PartyStage.Ended, "", false, false, false, true)]           // why it ended
	[InlineData(PartyStage.Watching, "", true, false, false, false)]        // the player has its chip
	[InlineData(PartyStage.Watching, "", true, true, false, false)]
	[InlineData(PartyStage.AskToSwitch, "Watch it too", true, false, false, false)]
	[InlineData(PartyStage.AskToSwitch, "Watch it too", true, true, false, true)]   // the question is asked over the other film
	[InlineData(PartyStage.AskToSwitch, "Watch it too", true, true, true, false)]   // the small player has no room
	[InlineData(PartyStage.AskToSwitch, "Watch it too", false, true, false, false)] // a page going away
	public void TheBar_ShowsOnPages_AndInThePlayerOnlyAQuestion(PartyStage stage, string action, bool playerOpen, bool inPlayer, bool mini, bool shows) =>
		Assert.Equal(shows, PartyBar.Shows(View(stage, action), playerOpen, inPlayer, mini));

	[Fact]
	public void TheHarnessView_ReadsAsWritten()
	{
		Assert.Equal(new PartyView(PartyStage.AskToSwitch, "Sam", "Sam is watching something else.", "", "Watch it too", true), HarnessParty.Parse("AskToSwitch\r\nSam\r\nSam is watching something else.\r\n\r\nWatch it too\r\n1\r\n"));
		Assert.Same(PartyView.None, HarnessParty.Parse(""));
	}
}
