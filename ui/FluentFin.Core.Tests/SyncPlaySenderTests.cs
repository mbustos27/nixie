using FluentFin.Core.Mpv;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.20.1: in a SyncPlay group on mpv, the user's own pause, play and moves reach the group; the group's own never go back.</summary>
public sealed class SyncPlaySenderTests : IDisposable
{
	private readonly List<string> _group = [];
	private readonly MpvControlsViewModel _controls = new((_, _) => Task.CompletedTask);
	private Func<Task> _server = () => Task.CompletedTask;
	private readonly List<Exception> _failed = [];
	private readonly SyncPlaySender _sender;

	public SyncPlaySenderTests()
	{
		_sender = new SyncPlaySender(_controls, p => Tell(p ? "pause" : "play"), at => Tell($"seek {at.TotalSeconds:0}"), _failed.Add);
	}

	public void Dispose() => _sender.Dispose();

	private Task Tell(string what)
	{
		_group.Add(what);
		return _server();
	}

	private static long Ticks(int seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	[Fact]
	public async Task TheUsersPausePlayAndMoves_AreSentToTheGroup()
	{
		var paused = _controls.IsPaused;
		await _controls.TogglePause();
		await _controls.SeekTo(Ticks(600));
		await _controls.TogglePause();
		await _controls.SeekBy(30);
		Assert.Equal([paused ? "play" : "pause", "seek 600", paused ? "pause" : "play", "seek 630"], _group);
	}

	/// <summary>After 1.23.11: a skip is a move too. The group didn't know of it, and the one who skipped was out of step.</summary>
	[Fact]
	public async Task ASkippedIntro_IsAMoveForTheGroup()
	{
		_controls.OnSegments(new BridgeSegments(null, [new BridgeSegment("Intro", 0, Ticks(90), Bridge.SegmentActions.Ask)], 0));
		await _controls.SkipSegment();
		Assert.Equal(["seek 90"], _group);
	}

	[Fact]
	public async Task WhatTheGroupAskedFor_IsNotSentBack()
	{
		var player = new MpvWatchPlayer(_controls, () => null);
		await player.SetPausedAsync(!_controls.IsPaused);
		await player.SeekAsync(TimeSpan.FromSeconds(90));
		await player.SetPausedAsync(!_controls.IsPaused);
		Assert.Empty(_group);
	}

	[Fact]
	public async Task AHeldSeekKey_SendsItsLastPlace_AfterTheRequestInFlight()
	{
		var answer = new TaskCompletionSource();
		_server = () => answer.Task;
		await _controls.SeekTo(Ticks(10));
		await _controls.SeekTo(Ticks(20));
		await _controls.SeekTo(Ticks(30));
		Assert.Equal(["seek 10"], _group);
		_server = () => Task.CompletedTask;
		answer.SetResult();
		Assert.True(SpinWait.SpinUntil(() => _group.Count == 2, 5000));
		Assert.Equal(["seek 10", "seek 30"], _group);
	}

	[Fact]
	public async Task ARefusedRequest_IsSaid_AndTheNextOneStillGoes()
	{
		_server = () => Task.FromException(new InvalidOperationException("refused"));
		await _controls.SeekTo(Ticks(10));
		_server = () => Task.CompletedTask;
		await _controls.SeekTo(Ticks(20));
		Assert.Single(_failed);
		Assert.Equal(["seek 10", "seek 20"], _group);
	}

	[Fact]
	public async Task OnceThePlayerIsLeft_NothingIsSent()
	{
		_sender.Dispose();
		await _controls.TogglePause();
		await _controls.SeekTo(Ticks(10));
		Assert.Empty(_group);
	}
}
