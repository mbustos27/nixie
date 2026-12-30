using FluentFin.Core.Mpv;
using FluentFin.Core.Social;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;
using FluentFin.Core;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): the player page's side of a watch party, with the mpv player. Two kinds: a Jellyfin SyncPlay
/// group on this server (the group's commands run on mpv through <see cref="SyncPlayRunner"/>), and the direct link
/// (<see cref="WatchTogetherSession"/>, which the page only gives the player to). The page never reports playback for either: the backend
/// still is the one reporter (docs/BRIDGE.md §6); a SyncPlay Ready is a group signal, not a playback report.
/// </summary>
public partial class VideoPlayerViewModel
{
	private SyncPlayRunner? _syncRunner;
	private SyncPlaySender? _syncSender;
	private PlayQueueUpdate? _syncQueue;
	private bool _syncReadyPending;
	private MpvWatchPlayer? _watchPlayer;
	private WatchTogetherSession? _watchSession;
	private WatchPlayerLine? _watchLine;
	private Services.PartyPlayerLines? _partyLines;
	private WatchTitle? _watchTitle;
	private CancellationTokenSource? _pingLoop;

	/// <summary>The group's start time is set from the slowest member's ping; a member that never reports one makes it wait a long default (seen on 10.11.11: a minute). Every 5 s while in the group.</summary>
	private async Task PingTheGroup(CancellationToken cancel)
	{
		try
		{
			while (!cancel.IsCancellationRequested)
			{
				var sw = System.Diagnostics.Stopwatch.StartNew();
				await JellyfinClient.SyncTime();
				await JellyfinClient.SignalPingForSyncPlay((long)Math.Max(1, sw.Elapsed.TotalMilliseconds / 2));
				await Task.Delay(TimeSpan.FromSeconds(5), cancel);
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			logger.LogWarning("SyncPlay: the ping loop ended: {Message}", ex.Message);
		}
	}

	/// <summary>The direct-link party, or null where the app has none (a test host).</summary>
	internal static Func<WatchTogetherSession?> WatchSessionOf { get; set; } = () =>
	{
		try
		{
			return Locator.GetService<WatchTogetherSession>();
		}
		catch (ArgumentException)
		{
			return null;
		}
	};

	/// <summary>The party's lines, or null where the app has none (a test host).</summary>
	internal static Func<IWatchParty?> PartyOf { get; set; } = () =>
	{
		try
		{
			return Locator.GetService<IWatchParty>();
		}
		catch (ArgumentException)
		{
			return null;
		}
	};

	/// <summary>The queue's playing item, as the page plays it. Null when the queue has none.</summary>
	private async Task<BaseItemDto?> SyncPlayItem(PlayQueueUpdate queue)
	{
		_syncQueue = queue;
		if (queue.PlayingItemIndex is not >= 0 || queue.Playlist is not { } list || queue.PlayingItemIndex >= list.Count || list[queue.PlayingItemIndex.Value].ItemId is not { } id)
		{
			return null;
		}

		return await JellyfinClient.GetItem(id);
	}

	/// <summary>Called once the play was accepted: the party gets this player; a SyncPlay group gets its runner.</summary>
	private void StartWatch()
	{
		WatchStarts++;
		_syncReadyPending = _syncQueue is not null; // Ready is a group signal: sent with or without Nixie's controls
		if (_syncQueue is not null && _pingLoop is null)
		{
			_pingLoop = new CancellationTokenSource();
			_ = PingTheGroup(_pingLoop.Token);
		}

		if (MpvControls is not { } controls)
		{
			return;
		}

		_watchTitle?.Dispose();
		var title = _watchTitle = new WatchTitle(controls, id => JellyfinClient.GetItem(id), // 1.20.1: follows the player's item, which comes after this
			ex => logger.LogWarning("The watch party couldn't read the title's ids: {Kind}", ex.GetType().Name)); // the kind only: a message can hold the server's address
		_watchPlayer = new MpvWatchPlayer(controls, title); // a new one per accepted play: how the party knows a play from the next episode
		if (_syncQueue is not null && _syncRunner is null)
		{
			_syncRunner = new SyncPlayRunner(_watchPlayer, JellyfinClient.SyncTime, ready => SendSyncPlayReady(ready.IsPlaying, ready.Position));
			_syncRunner.Stopped += () => _ = LeaveBecauseTheGroupStopped();
			// 1.20.1: the user's own pause, play and moves go to the group (the client sends none once the group is left)
			_syncSender = new SyncPlaySender(controls, paused => paused ? JellyfinClient.SignalPauseForSyncPlay() : JellyfinClient.SignalUnpauseForSyncPlay(),
				JellyfinClient.SignalSeekForSyncPlay, ex => logger.LogWarning("SyncPlay: the group wasn't told: {Message}", ex.Message));
		}

		if (WatchSessionOf() is { } session)
		{
			_watchSession = session;
			session.Player = _watchPlayer;
			_watchLine?.Dispose();
			// the party's events come from a socket's thread: the controls change on the page's
			_partyLines?.Dispose();
			_partyLines = PartyOf() is { } party // 1.23.12: who paused, who waits, why it ended; the raw status (with how far apart, each second) isn't said over the film
				? new Services.PartyPlayerLines(party, line => ReactiveUI.RxSchedulers.MainThreadScheduler.Schedule(line, (_, text) => { MpvControls?.ShowWatchLine(text); return System.Reactive.Disposables.Disposable.Empty; }))
				: null;
			_watchLine = new WatchPlayerLine(session, _ => { },
				// 1.23: the top bar's chip ("Watching with Sam") and its Leave, which ends the party and lets the film go on
				chip => ReactiveUI.RxSchedulers.MainThreadScheduler.Schedule(chip, (_, text) =>
				{
					if (MpvControls is { } bar)
					{
						bar.WatchChip = text;
					}

					return System.Reactive.Disposables.Disposable.Empty;
				}));
			controls.LeaveWatch = () => session.Leave(null);
			_watchPlaying = () => MpvControls?.ItemId;
			WatchTogetherViewModel.Playing = _watchPlaying; // an invite made from the player names the title that plays
		}
	}

	private Func<string?>? _watchPlaying; // what this page gave WatchTogetherViewModel.Playing

	/// <summary>How many times the party's and the group's hooks were started for this page: once per accepted play, and never after it was left.</summary>
	internal int WatchStarts { get; private set; }

	/// <summary>The player page is left (every way out: Back, Esc, the item ending, a server switch): the party loses this player, a SyncPlay runner ends.</summary>
	private void StopWatch()
	{
		_watchLine?.Dispose();
		_watchLine = null;
		_partyLines?.Dispose();
		_partyLines = null;
		if (ReferenceEquals(WatchTogetherViewModel.Playing, _watchPlaying))
		{
			WatchTogetherViewModel.Playing = null; // (only its own: the player page that came after this one has set its own by now)
		}

		_watchPlaying = null;
		if (_watchSession is { } session && ReferenceEquals(session.Player, _watchPlayer))
		{
			session.Player = null;
		}

		_watchSession = null;
		_watchPlayer = null;
		_watchTitle?.Dispose();
		_watchTitle = null;
		_pingLoop?.Cancel();
		_pingLoop = null;
		_syncSender?.Dispose();
		_syncSender = null;
		_syncRunner?.Dispose();
		_syncRunner = null;
		_syncReadyPending = false;
	}

	/// <summary>The first position of an item says it loaded: tell the group Ready (once), as the other players do when their media loads.</summary>
	private async Task SendSyncPlayReadyOnLoad(long positionTicks)
	{
		if (!_syncReadyPending || _syncQueue is null)
		{
			return;
		}

		_syncReadyPending = false;
		await SendSyncPlayReady(MpvControls?.IsPaused == false, TimeSpan.FromTicks(positionTicks));
	}

	private async Task SendSyncPlayReady(bool isPlaying, TimeSpan position)
	{
		if (_syncQueue is not { Playlist: { } list } queue)
		{
			return;
		}

		try
		{
			await JellyfinClient.SignalReadyForSyncPlay(new ReadyRequestDto
			{
				When = TimeProvider.System.GetUtcNow(),
				IsPlaying = isPlaying,
				PlaylistItemId = list[queue.PlayingItemIndex ?? 0].PlaylistItemId,
				PositionTicks = position.Ticks,
			});
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogWarning("SyncPlay: Ready was not taken by the server: {Message}", ex.Message);
		}
	}

	internal async Task LeaveBecauseTheGroupStopped()
	{
		logger.LogInformation("SyncPlay: the group stopped playback; leaving the player page");
		var (_, first) = await LeaveMpv("the SyncPlay group stopped playback");
		if (first)
		{
			GoBack?.Invoke(); // when the user's Back (or another way out) got there first, the page is already going: no second Back
		}
	}

	/// <summary>A SyncPlay group's command (the group's, on this server): run on mpv. True when it was one (the remote-control path then leaves it alone).</summary>
	private bool HandleSyncPlayMessage(IOutboundWebSocketMessage message)
	{
		if (message is not SyncPlayCommandMessage { Data: { When: { } when, PositionTicks: { } ticks, Command: { } kind } data })
		{
			return false;
		}

		if (_syncRunner is { } runner)
		{
			var mapped = kind switch
			{
				SendCommand_Command.Pause => SyncPlayKind.Pause,
				SendCommand_Command.Unpause => SyncPlayKind.Unpause,
				SendCommand_Command.Seek => SyncPlayKind.Seek,
				_ => SyncPlayKind.Stop,
			};
			_ = runner.HandleAsync(new SyncPlayCommand(mapped, when, ticks, data.EmittedAt ?? when));
		}

		return true;
	}
}
