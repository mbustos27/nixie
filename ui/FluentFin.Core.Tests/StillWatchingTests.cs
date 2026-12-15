using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.15 (Seek and sleep): "Still watching?" after 3 episodes or 2.5 hours with no press.</summary>
public sealed class StillWatchingTests
{
	private static readonly DateTimeOffset Start = new(2026, 12, 15, 21, 0, 0, TimeSpan.Zero);

	[Fact]
	public void ThreeEpisodesByThemselves_Ask_OnTheFourth()
	{
		var s = new StillWatching(Start);
		Assert.False(s.ItemStarted(Start, another: true, isEpisode: true));   // the one the viewer started
		Assert.False(s.ItemStarted(Start.AddMinutes(25), true, true));        // 1 by itself
		Assert.False(s.ItemStarted(Start.AddMinutes(50), true, true));        // 2
		Assert.True(s.ItemStarted(Start.AddMinutes(75), true, true));         // 3: ask
		Assert.True(s.Asking);
	}

	[Fact]
	public void APress_StartsTheCountOver()
	{
		var s = new StillWatching(Start);
		s.ItemStarted(Start, true, true);
		s.ItemStarted(Start.AddMinutes(25), true, true);
		s.ItemStarted(Start.AddMinutes(50), true, true);
		s.Press(Start.AddMinutes(60));
		Assert.False(s.ItemStarted(Start.AddMinutes(75), true, true)); // the press came during this one: it is the viewer's
		Assert.False(s.ItemStarted(Start.AddMinutes(100), true, true));
		Assert.False(s.ItemStarted(Start.AddMinutes(125), true, true));
		Assert.True(s.ItemStarted(Start.AddMinutes(150), true, true));
	}

	[Fact]
	public void TwoAndAHalfHoursWithNoPress_Ask_OnceUntilAPress()
	{
		var s = new StillWatching(Start);
		Assert.False(s.Due(Start.AddHours(2.4)));
		Assert.True(s.Due(Start.AddHours(2.5)));
		Assert.False(s.Due(Start.AddHours(2.6))); // asked once
		s.Press(Start.AddHours(2.7));
		Assert.False(s.Due(Start.AddHours(5.1)));
		Assert.True(s.Due(Start.AddHours(5.2)));
	}

	[Fact]
	public void AFilm_EndsTheRunOfEpisodes_AndTheSameItemIsNotCounted()
	{
		var s = new StillWatching(Start);
		s.ItemStarted(Start, true, true);
		s.ItemStarted(Start.AddMinutes(25), true, true);
		s.ItemStarted(Start.AddMinutes(50), true, false);                     // a film: the run starts over
		Assert.False(s.ItemStarted(Start.AddMinutes(60), true, true));
		Assert.False(s.ItemStarted(Start.AddMinutes(61), another: false, isEpisode: true)); // a restart of the same item
	}

	// the view model: pauses, asks, answers ----------------------------------------------------------------------------------

	private DateTimeOffset _now = Start;
	private readonly List<string> _sent = [];

	private MpvControlsViewModel Vm(bool enabled = true) => new((c, _) => { _sent.Add(c); return Task.CompletedTask; }, () => _now) { StillWatchingEnabled = enabled };

	private static BridgeItem Episode(int n) => new() { ItemId = $"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee{n}", Name = $"E{n}", Type = "Episode", SeriesName = "Show", SeasonNumber = 1, EpisodeNumber = n };

	[Fact]
	public async Task TheFourthEpisodeByItself_PausesAndAsks_KeepWatchingPlaysOn()
	{
		var vm = Vm();
		for (var n = 1; n <= 4; n++)
		{
			_now += TimeSpan.FromMinutes(25);
			vm.OnItem(Episode(n));
		}

		Assert.True(vm.IsStillWatchingVisible);
		Assert.True(vm.IsPaused);
		Assert.Contains(Bridge.Commands.Pause, _sent);

		await vm.KeepWatching();
		Assert.False(vm.IsStillWatchingVisible);
		Assert.False(vm.IsPaused);
		Assert.Equal(Bridge.Commands.Unpause, _sent[^1]);
	}

	[Fact]
	public async Task SwitchOff_NeverAsks()
	{
		var vm = Vm(enabled: false);
		for (var n = 1; n <= 6; n++)
		{
			_now += TimeSpan.FromHours(1);
			vm.OnItem(Episode(n));
			vm.OnPosition(new BridgePosition(0, TimeSpan.FromMinutes(25).Ticks));
		}

		Assert.False(vm.IsStillWatchingVisible);
		await vm.KeepWatching(); // nothing to answer: no command
		Assert.Empty(_sent);
	}

	[Fact]
	public void StopLeavesThePlayer()
	{
		var vm = Vm();
		var left = 0;
		vm.GoBack = () => left++;
		for (var n = 1; n <= 4; n++)
		{
			vm.OnItem(Episode(n));
		}

		vm.StopWatching();
		Assert.Equal(1, left);
		Assert.False(vm.IsStillWatchingVisible);
	}

	[Fact]
	public void TheSwitch_IsKeptAndOnByDefault()
	{
		Assert.True(PlayerHabits.Default.StillWatching);
		Assert.False((PlayerHabits.Default with { StillWatching = false }).StillWatching);
	}
}
