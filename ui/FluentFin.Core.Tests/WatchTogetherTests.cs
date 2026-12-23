using System.Net;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social, Watch together): a host and a friend, each with a fake player, over a real loopback link
[Collection("DirectLinkStatics")] // the link's time limits are shortened by the hostile tests: not while these run
public sealed class WatchTogetherTests
{
	private sealed class FakePlayer(string? title = "tmdb:603,imdb:tt0133093") : IWatchPlayer
	{
		private DateTimeOffset _at = DateTimeOffset.UtcNow;
		private TimeSpan _pos;
		public bool Paused { get; set; } = true;
		public double Speed { get; set; } = 1;
		public string? TitleKey { get; } = title;
		public List<string> Log { get; } = [];

		public TimeSpan Position
		{
			get => Paused ? _pos : _pos + (DateTimeOffset.UtcNow - _at) * Speed;
			set { _pos = value; _at = DateTimeOffset.UtcNow; }
		}

		public Task SeekAsync(TimeSpan position) { Log.Add("seek"); Position = position; return Task.CompletedTask; }

		public Task SetPausedAsync(bool paused) { Log.Add(paused ? "pause" : "play"); _pos = Position; _at = DateTimeOffset.UtcNow; Paused = paused; return Task.CompletedTask; }

		public Task SetSpeedAsync(double speed) { Log.Add("speed"); _pos = Position; _at = DateTimeOffset.UtcNow; Speed = speed; return Task.CompletedTask; }
	}

	private static async Task<(WatchTogetherSession Host, WatchTogetherSession Guest, FakePlayer HostPlayer, FakePlayer GuestPlayer)> Party(string? guestTitle = "tmdb:603")
	{
		var host = new WatchTogetherSession(timer: false);
		var invite = host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		var guest = new WatchTogetherSession(timer: false);
		var hp = new FakePlayer();
		var gp = new FakePlayer(guestTitle);
		host.Player = hp;
		guest.Player = gp;
		Assert.Null(await guest.JoinAsync(invite, "Alex", new CancellationTokenSource(TimeSpan.FromSeconds(15)).Token));
		for (var i = 0; i < 100 && host.Status.StartsWith("Waiting"); i++)
		{
			await Task.Delay(50);
		}

		return (host, guest, hp, gp);
	}

	private static async Task Until(Func<bool> done, WatchTogetherSession a, WatchTogetherSession b)
	{
		for (var i = 0; i < 100 && !done(); i++)
		{
			a.Tick();
			b.Tick();
			await Task.Delay(60);
		}
	}

	[Fact]
	public async Task TheFriend_FollowsTheHost_ThroughAJumpAPauseAndAPlay()
	{
		var (host, guest, hp, gp) = await Party();
		using var _h = host;
		using var _g = guest;
		Assert.Equal("Alex is watching with you.", host.Status);
		hp.Position = TimeSpan.FromMinutes(40);
		hp.Paused = false;
		gp.Position = TimeSpan.FromMinutes(5); // far apart
		await Until(() => Math.Abs((gp.Position - hp.Position).TotalSeconds) < 2 && !gp.Paused, host, guest);
		Assert.Contains("seek", gp.Log);
		Assert.InRange((gp.Position - hp.Position).TotalSeconds, -2, 2);
		Assert.False(gp.Paused);

		hp.Paused = true;
		await Until(() => gp.Paused, host, guest);
		Assert.True(gp.Paused);
		Assert.Contains("paused.", guest.Status);
	}

	[Fact]
	public async Task ADifferentTitle_IsSaid_AndNothingIsMoved()
	{
		var (host, guest, hp, gp) = await Party("tmdb:999");
		using var _h = host;
		using var _g = guest;
		hp.Paused = false;
		hp.Position = TimeSpan.FromMinutes(40);
		gp.Position = TimeSpan.FromMinutes(5);
		for (var i = 0; i < 20; i++) { host.Tick(); guest.Tick(); await Task.Delay(40); }
		Assert.Contains("watching something else", guest.Status);
		Assert.Empty(gp.Log);
	}

	[Fact]
	public async Task EveryExit_EndsTheParty_SaysSo_AndIsSafeTwice()
	{
		var (host, guest, _, _) = await Party();
		var changed = 0;
		guest.Changed += () => changed++;
		guest.Leave("Sam switched servers, so the watch party ended.");
		guest.Leave(null);
		Assert.Equal((WatchRole.None, false), (guest.Role, guest.IsActive));
		Assert.Equal("Sam switched servers, so the watch party ended.", guest.Status);
		Assert.True(changed >= 1);
		host.Leave(null);
		Assert.Null(host.InviteCode);
		host.Dispose();
		guest.Dispose();
	}

	/// <summary>
	/// 1.23 (the memory review's m7): the party's timer is started after its link, outside the lock. A Leave between the two took a timer that
	/// was not there yet, and the one started just after ticked until Nixie closed.
	/// </summary>
	[Fact]
	public void ATimerStartedJustAfterLeave_IsNotStarted_AndAPartyHasOne()
	{
		using var host = new WatchTogetherSession();
		host.StartTimer(); // no party
		Assert.False(host.HasTimer);

		host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		Assert.True(host.HasTimer);
		host.StartTimer(); // a second start replaces the first: still one
		Assert.True(host.HasTimer);

		host.Leave(null);
		Assert.False(host.HasTimer);
		host.StartTimer(); // the start that lost the race
		Assert.False(host.HasTimer);
	}
	[Fact]
	public async Task LeavingSetsTheReason_ForTheLineThatSaysWhy()
	{
		var host = new WatchTogetherSession(timer: false);
		host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		host.Leave("Standby ended the watch party.");
		Assert.Equal("Standby ended the watch party.", host.Status);
		host.Leave("again");
		Assert.Equal("Standby ended the watch party.", host.Status); // already over: the first reason stands
	}

	[Fact]
	public async Task ASwitchOfServerOrUser_EndsTheParty_OnTheNextStep_AndSaysWhy()
	{
		var who = "server1|alex";
		using var host = new WatchTogetherSession(timer: false) { Identity = () => who };
		host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		host.Tick();
		Assert.True(host.IsActive);
		who = "server2|alex";
		host.Tick();
		Assert.False(host.IsActive);
		Assert.Equal("The watch party ended because you switched server or user.", host.Status);
	}

	[Fact]
	public async Task ABadInvite_IsRefused_WithWords()
	{
		using var guest = new WatchTogetherSession(timer: false);
		Assert.Equal("That isn't a watch invite. Ask your friend to copy it again.", await guest.JoinAsync("nonsense", "Alex"));
		Assert.Equal(WatchRole.None, guest.Role);
	}

	[Fact]
	public void TitleKeys_MatchOnAnySharedId_AndNeverOnNothing()
	{
		Assert.True(WatchTogetherSession.SameTitle("tmdb:603,imdb:tt1", "imdb:tt1"));
		Assert.True(WatchTogetherSession.SameTitle("TMDB:603", "tmdb:603"));
		Assert.False(WatchTogetherSession.SameTitle("tmdb:603", "tmdb:604"));
		Assert.False(WatchTogetherSession.SameTitle(null, "tmdb:603"));
		Assert.False(WatchTogetherSession.SameTitle("", ""));
		Assert.Equal("In sync.", WatchTogetherSession.DriftText("Sam", false, TimeSpan.FromSeconds(0.1)).Split("  ")[0].Replace("Playing with Sam. ", ""));
		Assert.Equal("Sam paused. 2.0 s behind.", WatchTogetherSession.DriftText("Sam", true, TimeSpan.FromSeconds(-2)));
	}
}

// Nixie 1.19 (social, Watch together): the Jellyfin group's commands run on the player, in order, after their waits
public sealed class SyncPlayRunnerTests
{
	private sealed class Rec : IWatchPlayer
	{
		public List<string> Log { get; } = [];
		public TimeSpan Position => TimeSpan.Zero;
		public bool Paused => false;
		public double Speed => 1;
		public string? TitleKey => null;
		public Task SeekAsync(TimeSpan p) { Log.Add($"seek {p.TotalSeconds:0}"); return Task.CompletedTask; }
		public Task SetPausedAsync(bool p) { Log.Add(p ? "pause" : "play"); return Task.CompletedTask; }
		public Task SetSpeedAsync(double s) => Task.CompletedTask;
	}

	private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

	[Fact]
	public async Task AnUnpauseInTheFuture_WaitsThenPlays_AndSendsReady()
	{
		var rec = new Rec();
		var waits = new List<TimeSpan>();
		SyncPlayReady? sent = null;
		using var runner = new SyncPlayRunner(rec, () => Task.FromResult(Now), r => { sent = r; return Task.CompletedTask; }, (d, _) => { waits.Add(d); return Task.CompletedTask; });
		await runner.HandleAsync(new(SyncPlayKind.Unpause, Now.AddMilliseconds(800), TimeSpan.FromSeconds(60).Ticks, Now));
		Assert.Equal(["pause", "seek 60", "play"], rec.Log);
		Assert.Equal([TimeSpan.FromMilliseconds(800)], waits);
		Assert.Equal(new SyncPlayReady(true, TimeSpan.FromSeconds(60)), sent);
	}

	[Fact]
	public async Task APause_PausesThenRestsOnTheGroupsPosition()
	{
		var rec = new Rec();
		using var runner = new SyncPlayRunner(rec, () => Task.FromResult(Now), _ => Task.CompletedTask, (_, _) => Task.CompletedTask);
		await runner.HandleAsync(new(SyncPlayKind.Pause, Now, TimeSpan.FromSeconds(12).Ticks, Now));
		Assert.Equal(["pause", "seek 12"], rec.Log);
	}

	[Fact]
	public async Task ANewerCommand_CancelsTheOlderOnesWait_SoOnlyTheNewOneRuns()
	{
		var rec = new Rec();
		var gate = new TaskCompletionSource();
		using var runner = new SyncPlayRunner(rec, () => Task.FromResult(Now), _ => Task.CompletedTask, async (d, c) => { if (d > TimeSpan.FromSeconds(1)) { await Task.Delay(Timeout.Infinite, c); } });
		var first = runner.HandleAsync(new(SyncPlayKind.Unpause, Now.AddSeconds(5), 0, Now));
		await Task.Delay(50);
		await runner.HandleAsync(new(SyncPlayKind.Pause, Now.AddSeconds(1), TimeSpan.FromSeconds(3).Ticks, Now.AddSeconds(1)));
		await first;
		Assert.DoesNotContain("play", rec.Log);
		Assert.Contains("pause", rec.Log);
	}

	[Fact]
	public async Task AStop_RaisesStopped_AndTheSameCommandTwiceRunsOnce()
	{
		var rec = new Rec();
		var stopped = 0;
		using var runner = new SyncPlayRunner(rec, () => Task.FromResult(Now), _ => Task.CompletedTask, (_, _) => Task.CompletedTask);
		runner.Stopped += () => stopped++;
		var stop = new SyncPlayCommand(SyncPlayKind.Stop, Now, 0, Now);
		await runner.HandleAsync(stop);
		await runner.HandleAsync(stop);
		Assert.Equal(1, stopped);
	}
}

// Nixie 1.19 (social, Watch together, Beta): the ways in
public sealed class WatchTogetherEntryTests
{
	private static Jellyfin.Sdk.Generated.Models.BaseItemDto Dto(Jellyfin.Sdk.Generated.Models.BaseItemDto_Type type) => new() { Id = Guid.NewGuid(), Type = type, Name = "x" };

	[Theory]
	[InlineData(Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Movie, true, true)]
	[InlineData(Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Episode, true, true)]
	[InlineData(Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Series, true, false)]
	[InlineData(Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Movie, false, false)]
	public void TheDetailsMenu_OffersIt_OnAFilmOrAnEpisode_AndSaysBeta(Jellyfin.Sdk.Generated.Models.BaseItemDto_Type type, bool friends, bool offered)
	{
		var entries = ItemMenu.For(Dto(type), null, true, false, friends: friends).SelectMany(g => g).Where(e => e.Command == ItemMenuCommand.WatchTogether).ToList();
		Assert.Equal(offered, entries.Count == 1);
		if (offered)
		{
			Assert.Equal("Watch together (Beta)", entries[0].Text);
		}
	}

	[Fact]
	public void TheWKey_OpensIt_OnceNotRepeated_AndNothingElseUsesW()
	{
		Assert.Equal(Mpv.MpvControlsAction.WatchTogether, Mpv.MpvControlsViewModel.ActionFor(0x57, false, false, false));
		Assert.Null(Mpv.MpvControlsViewModel.ActionFor(0x57, true, false, false));
		Assert.Null(Mpv.MpvControlsViewModel.ActionFor(0x57, false, true, false));
		Assert.False(Mpv.PlayerKeyRouter.Repeats(Mpv.MpvControlsAction.WatchTogether)); // a held W opens one screen, not twenty
	}
}
