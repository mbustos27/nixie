using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.Mpv;

/// <summary>One entry of the controls' audio or subtitles menu: a Jellyfin stream index (-1: subtitles off), its name, whether it plays.</summary>
public sealed record MpvTrackChoice(int Index, string Label, bool IsSelected);

/// <summary>What a key over the player does with FluentFin's controls (docs/research/player-controls.md).</summary>
public enum MpvControlsAction
{
	TogglePause,
	SeekBack,
	SeekForward,
	SeekBackLong,
	SeekForwardLong,
	VolumeUp,
	VolumeDown,
	ToggleMute,
	ToggleFullScreen,
	/// <summary>Nixie 1.18: P, the mini player (a small always-on-top window), and back.</summary>
	ToggleMiniPlayer,
	/// <summary>Nixie 1.21: T in the mini player, the next size (Small, Medium, Large, the last custom one); Ctrl+Plus and Ctrl+Minus step it bigger and smaller.</summary>
	CycleMiniSize,
	MiniSizeUp,
	MiniSizeDown,
	Escape,
	Next,
	Previous,
	SkipSegment,
	SeekBackFar,
	SeekForwardFar,
	/// <summary>Home: back to the start.</summary>
	SeekStart,
	ToggleSubtitles,
	CycleSubtitles,
	CycleAudio,
	/// <summary>1.2.0: [ and ], the playback speed a step down or up; Backspace, back to normal.</summary>
	SpeedDown,
	SpeedUp,
	SpeedNormal,
	/// <summary>1.2.0: Z and X, the subtitles 0.1 s earlier or later.</summary>
	SubtitleEarlier,
	SubtitleLater,
	/// <summary>The digits: a tenth of the length each. Keep the ten in order (<see cref="MpvControlsViewModel.PercentOf"/>).</summary>
	Percent0, Percent1, Percent2, Percent3, Percent4, Percent5, Percent6, Percent7, Percent8, Percent9,
	/// <summary>1.6 skip: Shift+S, "Skip a part every episode" (the mark sheet).</summary>
	MarkSkipPart,
	// 1.6 player
	/// <summary>1.6: I, the Playback stats panel open or closed (mpv's own stats key).</summary>
	TogglePlaybackStats,
	/// <summary>Nixie 1.19 (social): W, the Watch together screen.</summary>
	WatchTogether,
	// end 1.6 player
	/// <summary>Nixie 1.22 (timing): Shift+Z and Shift+X, the subtitles a whole second earlier or later (<see cref="SubtitleDelays.CoarseSteps"/>).</summary>
	SubtitleEarlierSecond,
	SubtitleLaterSecond,
}

/// <summary>
/// fluentfin-mpv: the state and the actions of FluentFin's own player controls over the embedded mpv. Fed the backend's
/// events (<see cref="OnEvent"/>), it sends bridge commands through the function it is given; the page drives
/// <see cref="Tick"/> (a few times a second) for auto-hide and the moving position. UI thread only, no timers of its own,
/// so every behaviour can be stepped through in a test with a clock that does not move by itself.
/// </summary>
public sealed partial class MpvControlsViewModel : ObservableObject
{
	/// <summary>The controls hide after this long without input (Jellyfin web, Stremio: 3 s).</summary>
	public static readonly TimeSpan HideAfter = TimeSpan.FromSeconds(3);

	/// <summary>A seek just sent: the position shown stays where it went until the backend reports it there, at most this long.</summary>
	public static readonly TimeSpan SeekSettle = TimeSpan.FromSeconds(2);

	/// <summary>
	/// A volume or mute change just made here: for this long the backend's state does not set them back (a state sent
	/// before the change landed would, say, show 95 between two wheel notches that went 100, 95, 90).
	/// </summary>
	public static readonly TimeSpan AudioSettle = TimeSpan.FromSeconds(1.5);

	public const int SmallSeekSeconds = 5;
	public const int LargeSeekSeconds = 10;
	public const int SkipBackSeconds = 10;

	/// <summary>Shift+Left and Shift+Right, 30 s.</summary>
	public const int SkipForwardSeconds = 30;

	/// <summary>
	/// 1.2.0 (button review P8): the bar's forward button, 10 s, as its back button and as L and J (Netflix's 10 / 10); it
	/// was +30 s, matching no plain key.
	/// </summary>
	public const int ForwardButtonSeconds = 10;
	/// <summary>The default of <see cref="Step"/>.</summary>
	public const int VolumeStep = 5;

	/// <summary>How much a wheel notch or Up/Down changes the volume, 1 to 20 (Settings > Playback, "Volume step").</summary>
	public int Step
	{
		get => field;
		set => field = Math.Clamp(value, 1, 20);
	} = VolumeStep;

	/// <summary>The wheel over the player is volume (Settings > Playback, "Change the volume with the mouse wheel"); off, it does nothing.</summary>
	public bool WheelChangesVolume { get; set; } = true;

	// Nixie 1.13 habits: Settings > Playback's "In the player" switches (Core.Settings.PlayerHabits), each on by default as before

	/// <summary>A double click on the video is full screen. Off: its second click adds nothing (one gesture, one play or pause at most).</summary>
	public bool DoubleClickFullScreen { get; set; } = true;

	/// <summary>A click on the video plays or pauses. Off: it only shows the controls.</summary>
	public bool ClickPauses { get; set; } = true;

	/// <summary>While playing, the bars hide after <see cref="HideDelay"/> without input. Off: they stay up (<see cref="HideControls"/> still hides them: a gamepad's B with the keyboard on them).</summary>
	public bool AutoHide { get; set; } = true;

	/// <summary>How long the bars wait before they hide (<see cref="HideAfter"/> by default), 1 to 60 s.</summary>
	public TimeSpan HideDelay
	{
		get => field;
		set => field = value < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : value > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : value;
	} = HideAfter;

	/// <summary>The mouse pointer hides over the video with the bars. Off: it never hides (and shows again at once when turned off).</summary>
	public bool HideCursorWithControls
	{
		get => field;
		set
		{
			field = value;
			if (!value)
			{
				CursorHidden = false;
			}
		}
	} = true;
	// end 1.13 habits

	private readonly Func<string, JsonObject?, Task> _send;
	private readonly Func<DateTimeOffset> _now;

	private DateTimeOffset _lastActivity;
	private long _reportedPosition;
	private DateTimeOffset _reportedAt;
	private long? _seekTarget;
	private DateTimeOffset _seekAt;
	private bool _scrubbing;
	private int _menusOpen;
	private double _bottomBarFraction;
	private double? _sentInset;
	private bool _announced;
	private int? _pendingVolume;
	private bool _pendingUnmute;
	private bool _volumeInFlight;
	private DateTimeOffset _audioChangedAt;

	/// <param name="send">Sends one bridge command; never throws (the player page's sender logs and swallows).</param>
	/// <param name="now">The clock; the page passes the real one, tests one they move.</param>
	public MpvControlsViewModel(Func<string, JsonObject?, Task> send, Func<DateTimeOffset>? now = null)
	{
		_send = send;
		_now = now ?? (() => DateTimeOffset.Now);
		_lastActivity = _now();
	}

	/// <summary>Set by the page: full screen to a given state (the window, the title bar, the pane, and the backend told).</summary>
	public Action<bool>? SetFullScreen { get; set; }

	/// <summary>Nixie 1.18: set by the page: the mini player on or off (the window's presenter; MiniPlayerSwitch decides).</summary>
	public Action<bool>? SetMini { get; set; }

	/// <summary>Nixie 1.18: the mini player is offered: the composition path with a video shown (the button shows, P works).</summary>
	[ObservableProperty]
	public partial bool MiniOffered { get; set; }

	/// <summary>Nixie 1.18: the window is the mini player now: the bars give way to the mini bar.</summary>
	[ObservableProperty]
	public partial bool IsMini { get; set; }

	/// <summary>Nixie 1.18: the button and P: in when offered, out when it is on. Nothing when it is not offered.</summary>
	public void ToggleMini()
	{
		NotifyActivity();
		// the press flips what the last press asked for, not what the window is yet (a change takes a moment: P, P, P ends on)
		var want = !_miniWanted;
		if (want && !MiniOffered)
		{
			return;
		}

		_miniWanted = want;
		SetMini?.Invoke(want);
	}

	/// <summary>Nixie 1.21: what the mini player's size is now, in words ("Mini player size: Large"), for the size button and Narrator; empty outside the mini player.</summary>
	[ObservableProperty]
	public partial string MiniSizeText { get; set; } = "";

	/// <summary>Nixie 1.21: set by the page: the mini player's size changes (0: the next size; otherwise that many wheel-like steps bigger or smaller).</summary>
	public Action<int>? SetMiniSize { get; set; }

	/// <summary>Nixie 1.21: the size key, the bar's size button and Ctrl with the wheel. Only in the mini player (anywhere else a T is nothing).</summary>
	public void SizeMini(int steps)
	{
		if (!IsMini)
		{
			return;
		}

		NotifyActivity();
		SetMiniSize?.Invoke(steps);
	}

	private bool _miniWanted;

	/// <summary>The page did not take the last ask (not offered here, the page went, full screen came first): the next P asks afresh.</summary>
	public void MiniNotTaken() => _miniWanted = IsMini;

	partial void OnIsMiniChanged(bool value)
	{
		_miniWanted = value;
		if (value && IsStatsOpen)
		{
			SetStatsOpen(false); // 1.21: hidden there, so closed, not left open behind the small picture
		}

		if (value && IsSubtitleToolsOpen)
		{
			SetSubtitleToolsOpen(false); // the same: left open unseen, it took the first Esc
		}

		OnPropertyChanged(nameof(IsCountdownShown));
	}

	/// <summary>Set by the page: Esc, which leaves full screen, or else the page.</summary>
	public Action? Escape { get; set; }

	/// <summary>Set by the page: back (the top bar's arrow).</summary>
	public Action? GoBack { get; set; }

	[ObservableProperty]
	public partial bool IsPaused { get; set; }

	[ObservableProperty]
	public partial bool IsOpening { get; set; } = true;

	[ObservableProperty]
	public partial long PositionTicks { get; set; }

	[ObservableProperty]
	public partial long DurationTicks { get; set; }

	[ObservableProperty]
	public partial string ElapsedText { get; set; } = "0:00";

	[ObservableProperty]
	public partial string RemainingText { get; set; } = "";

	/// <summary>The series, or the film's name.</summary>
	[ObservableProperty]
	public partial string Title { get; set; } = "";

	/// <summary>"S6E4 · Episode title" for an episode, else empty.</summary>
	[ObservableProperty]
	public partial string Subtitle { get; set; } = "";

	[ObservableProperty]
	public partial bool CanPrevious { get; set; }

	[ObservableProperty]
	public partial bool CanNext { get; set; }

	[ObservableProperty]
	public partial int Volume { get; set; } = 100;

	[ObservableProperty]
	public partial bool IsMuted { get; set; }

	/// <summary>The subtitle text size in percent (<see cref="SubtitleSizes"/>): the remembered one, sent when the controls take over.</summary>
	[ObservableProperty]
	public partial int SubtitleSize { get; set; } = SubtitleSizes.Default;

	/// <summary>"120%".</summary>
	public string SubtitleSizeText => SubtitleSizes.Text(SubtitleSize);

	/// <summary>Told the new size (to remember it); null: nothing remembered.</summary>
	public Action<int>? SubtitleSizeChanged { get; set; }

	partial void OnSubtitleSizeChanged(int value) => OnPropertyChanged(nameof(SubtitleSizeText));

	[ObservableProperty]
	public partial bool IsFullScreen { get; set; }

	/// <summary>The top and bottom bars are shown.</summary>
	[ObservableProperty]
	public partial bool ControlsVisible { get; set; } = true;

	/// <summary>The pointer is over the controls (a bar, a menu): they do not hide under it.</summary>
	[ObservableProperty]
	public partial bool PointerOverControls { get; set; }

	/// <summary>
	/// The keyboard is on one of the controls (Tab reached a button or the seek bar): they do not hide under it, or the
	/// focused control would vanish and take the keyboard with it. Set by the view.
	/// </summary>
	[ObservableProperty]
	public partial bool KeyboardInControls { get; set; }

	/// <summary>The mouse pointer is hidden over the video (the controls hid).</summary>
	[ObservableProperty]
	public partial bool CursorHidden { get; set; }

	/// <summary>The current item is a Jellyfin item (not the self-test's file): what is played is known.</summary>
	public string? ItemId { get; private set; }

	/// <summary>Anything of the controls' is on screen (the window they draw in is shown only then).</summary>
	public bool AnythingVisible => ControlsVisible || VolumeIndicatorVisible || IsSkipVisible || IsNextPromptVisible || ToastVisible
		|| IsSuggestionVisible; // 1.6 skip

	partial void OnControlsVisibleChanged(bool value)
	{
		OnPropertyChanged(nameof(AnythingVisible));
		_ = SendInsetIfChanged();
	}

	/// <summary>Mouse movement or a click over the video or the controls: they show, and stay for <see cref="HideDelay"/>.</summary>
	public void NotifyActivity()
	{
		_lastActivity = _now();
		CursorHidden = false;
		ControlsVisible = true;
	}

	/// <summary>
	/// Nixie 1.12.3 (the review of wip/1122-window): the bars hide now, as their own time would hide them (a gamepad's B took the
	/// keyboard off them). Left up, the next B would leave the player and stop the video by surprise; hidden, the next B shows them
	/// first (<see cref="PlayerEscape.ForPad"/>).
	/// </summary>
	public void HideControls()
	{
		ControlsVisible = false;
		CursorHidden = HideCursorWithControls; // Nixie 1.13 habits
	}

	/// <summary>A menu of the controls (audio, subtitles, volume) opened or closed: they do not hide while one is open.</summary>
	public void MenuOpened(bool open)
	{
		_menusOpen = Math.Max(0, _menusOpen + (open ? 1 : -1));
		NotifyActivity();
	}

	// 1.6 integration: the flyouts open (not Cinematic's panel, which holds the bars through MenuOpened too): Escape's first rung
	private int _flyoutsOpen;

	/// <summary>
	/// 1.6 integration: one of the controls' flyouts or menus (Audio and subtitles, Quality, volume, speed, chapters, the skip
	/// mark sheet) opened or closed. It holds the bars as <see cref="MenuOpened"/> does, and while one is open Escape is its
	/// own (<see cref="ClosePanels"/> answers nothing under it). A theme's panel calls <see cref="MenuOpened"/> only.
	/// </summary>
	public void FlyoutOpened(bool open)
	{
		_flyoutsOpen = Math.Max(0, _flyoutsOpen + (open ? 1 : -1));
		MenuOpened(open);
	}

	/// <summary>Why the controls stay up now, whatever the time since the last input; null when nothing holds them.</summary>
	public string? HeldBy => IsPaused ? "paused" : _menusOpen > 0 ? "a menu is open" : PointerOverControls ? "the pointer is on them"
		: KeyboardInControls ? "the keyboard is on them" : _scrubbing ? "seeking" : null;

	/// <summary>The page's heartbeat: auto-hide, and the position moving between the backend's position events.</summary>
	public void Tick()
	{
		var now = _now();
		// Nixie 1.13 habits: only when the bars hide by themselves, after the wait Settings gives, the pointer with them if it says so
		if (AutoHide && ControlsVisible && HeldBy is null && now - _lastActivity >= HideDelay)
		{
			ControlsVisible = false;
			CursorHidden = HideCursorWithControls;
		}

		if (VolumeIndicatorVisible && now >= _volumeIndicatorUntil)
		{
			VolumeIndicatorVisible = false;
		}

		if (ToastVisible && now >= _toastUntil)
		{
			ToastVisible = false;
		}

		TickSuggestion(now); // 1.6 skip

		if (!_scrubbing)
		{
			ShowPosition(CurrentPosition(now));
		}

		TickStill(now); // Nixie 1.15 (still)
		TickStats(); // 1.6 player: the open Playback stats panel asks about once a second
	}

	// Nixie 1.19 (social, Watch together): what a watch party needs of the player (Social/MpvWatchPlayer)
	public long PositionNowTicks => CurrentPosition(_now());

	/// <summary>The backend's last reported position, not moved on since: a stream that has run dry stands still here.</summary>
	public long BackendPositionTicks => _backendPosition;

	/// <summary>An exact pause or play for the party (a no-op when it is already so).</summary>
	public Task SetPausedForWatch(bool paused) => paused == IsPaused ? Task.CompletedTask : SetPaused(paused, PlayPauseSource.Remote);

	/// <summary>A move the party asked for: as <see cref="SeekTo"/>, without <see cref="UserSought"/>.</summary>
	public Task SeekForWatch(long ticks) => Seek(ticks);

	/// <summary>
	/// Nixie 1.20.1: the user's own play or pause (true: paused) and move, once the player has them; never the party's (those come in
	/// through the methods above). A SyncPlay group is told from these (Social/SyncPlaySender).
	/// </summary>
	public event Action<bool>? UserPaused;

	/// <inheritdoc cref="UserPaused"/>
	public event Action<TimeSpan>? UserSought;

	/// <summary>
	/// A pause, play or move asked for by the server's remote control: a person's own, though not pressed here. Called right before the command is sent
	/// (a toggle is read from the state before it), so a party or a group goes along instead of undoing it.
	/// </summary>
	public void RemoteAsked(BridgeCommand command)
	{
		long? to = command.Name switch
		{
			Bridge.Commands.Seek => (long?)command.Args?["positionTicks"],
			Bridge.Commands.SeekRelative when (double?)command.Args?["seconds"] is { } seconds => CurrentPosition(_now()) + TimeSpan.FromSeconds(seconds).Ticks,
			_ => null,
		};
		if (to is { } ticks)
		{
			var target = Clamp(ticks);
			HoldSeek(target);
			OfferAgainIfBackIn(target);
			UserSought?.Invoke(TimeSpan.FromTicks(target));
		}
		else if (PlayPauses.RemoteAsks(command.Name, IsPaused) is { } paused)
		{
			UserPaused?.Invoke(paused);
		}
	}

	/// <summary>A nudge's speed: sent as it is (0.5 to 2), the speed menu's steps and its shown value untouched.</summary>
	public Task SetSpeedForWatch(double speed) => _send(Bridge.Commands.SetSpeed, new System.Text.Json.Nodes.JsonObject { ["speed"] = Math.Round(Math.Clamp(speed, 0.5, 2.0), 3) });
	// end 1.19

	/// <summary>Nixie 1.23: the watch party's chip in the top bar ("Watching with Sam"); empty while there is no party.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasWatchChip))]
	public partial string WatchChip { get; set; } = "";

	public bool HasWatchChip => WatchChip.Length > 0;

	public const string LeaveWatchText = "Leave";
	public const string LeaveWatchName = "Leave the watch party";

	/// <summary>Set by the player page: ends the party (the film goes on).</summary>
	public Action? LeaveWatch { get; set; }

	/// <summary>The watch party's line (who is in, how far apart), in the toast's place for a few seconds.</summary>
	public void ShowWatchLine(string text) => ShowToast(text, TimeSpan.FromSeconds(Math.Clamp(text.Length / 12.0, 4, 12))); // why a party ended can be three sentences

	/// <summary>Where playback is now: the last report, moved on by the time since while playing, or a seek not yet reported.</summary>
	private long CurrentPosition(DateTimeOffset now)
	{
		if (_seekTarget is { } target)
		{
			if (now - _seekAt < SeekSettle)
			{
				return target;
			}

			_seekTarget = null;
		}

		var position = _reportedPosition;
		if (!IsPaused && !IsOpening && _reportedAt != default)
		{
			// 1.2.0: the video's time runs at the playback speed
			position += (long)((now - _reportedAt).Ticks * Speed);
		}

		return DurationTicks > 0 ? Math.Min(position, DurationTicks) : position;
	}

	private void ShowPosition(long ticks)
	{
		PositionTicks = Math.Max(0, ticks);
		ElapsedText = FormatTime(TimeSpan.FromTicks(PositionTicks));
		RemainingText = DurationTicks > 0 ? "-" + FormatTime(TimeSpan.FromTicks(Math.Max(0, DurationTicks - PositionTicks))) : "";
		UpdateNextPrompt();
	}

	// -- backend events ------------------------------------------------------------------------------------------------

	/// <summary>One backend event (on the UI thread).</summary>
	public void OnEvent(BridgeEvent e)
	{
		switch (e.Name)
		{
			case Bridge.Events.State when e.DataAs<BridgeState>() is { } state:
				OnState(state);
				break;
			case Bridge.Events.Position when e.DataAs<BridgePosition>() is { } position:
				OnPosition(position);
				break;
			case Bridge.Events.Item when e.DataAs<BridgeItem>() is { } item:
				OnItem(item);
				break;
			case Bridge.Events.Tracks when e.DataAs<BridgeTracks>() is { } tracks:
				OnTracks(tracks);
				break;
			case Bridge.Events.Segments when e.DataAs<BridgeSegments>() is { } segments:
				OnSegments(segments);
				break;
			case Bridge.Events.Next when e.DataAs<BridgeNext>() is { } next:
				OnNext(next);
				break;
			// Nixie 1.14 (the review's Minor 1): a press held for the rest of an item's queue ends with the item
			case Bridge.Events.Ended:
				_heldMove = 0;
				EndStill(); // Nixie 1.15 (still)
				break;
			// 1.6 skip
			case Bridge.Events.SkipSuggestion when e.DataAs<BridgeSkipSuggestion>() is { } suggestion:
				OnSkipSuggestion(suggestion);
				break;
			// 1.6 player: how the item is served, for the Quality menu
			case Bridge.Events.Stream when e.DataAs<BridgeStream>() is { } stream:
				OnStream(stream);
				break;
			// end 1.6 player
		}
	}

	public void OnState(BridgeState state)
	{
		var now = _now();
		var position = CurrentPosition(now);
		var paused = state.State == Bridge.States.Paused;
		// 1.2.0: no click is cancelled here: a state sampled before a click's own toggle landed would look like another
		// hand's, and a double click puts back the state before its first click with an absolute pause or play anyway
		IsOpening = state.State == Bridge.States.Opening;
		IsPaused = paused;
		if (!_volumeInFlight && now - _audioChangedAt >= AudioSettle)
		{
			Volume = state.Volume;
			IsMuted = state.Muted;
		}

		DropOfferNotOf(state);
		NoteSubtitleStream(state); // 1.21: before the tracks, whose text is this stream's
		OnTrackIndices(state.AudioStreamIndex, state.SubtitleStreamIndex);
		if (state.Queue is { ItemIds.Count: > 0 } queue)
		{
			_queueHasPrevious = queue.Index > 0;
			CanPrevious = _queueHasPrevious || _nextHasPrevious;
			_queueCount = queue.ItemIds.Count;
			if (!_nextKnown)
			{
				// until the item's next event says (an older backend never does)
				CanNext = queue.Index < queue.ItemIds.Count - 1;
			}

			UpdateShowsNext();
		}

		if (state.DurationTicks is long duration && duration > 0)
		{
			DurationTicks = duration;
		}

		// the position moves on from here at the new pace (paused: not at all)
		_reportedPosition = position;
		_reportedAt = now;
		ShowPosition(position);
	}

	public void OnPosition(BridgePosition position)
	{
		var now = _now();
		if (position.DurationTicks is long duration && duration > 0)
		{
			DurationTicks = duration;
		}

		if (_seekTarget is { } target && Math.Abs(position.PositionTicks - target) < TimeSpan.FromSeconds(2).Ticks)
		{
			// the seek has landed
			_seekTarget = null;
		}

		NoteJump(position.PositionTicks); // 1.6 skip
		MaybeOfferLookup(position.PositionTicks); // 1.13 (clear)
		_reportedPosition = position.PositionTicks;
		_backendPosition = position.PositionTicks;
		_reportedAt = now;
		if (!_scrubbing)
		{
			ShowPosition(CurrentPosition(now));
		}
	}

	public void OnItem(BridgeItem item)
	{
		// a new item: a click on the last one's video does not pause this one
		_clicks.Cancel();
		var another = !string.Equals(NormalizeId(item.ItemId), NormalizeId(ItemId), StringComparison.Ordinal);
		var previousItemId = ItemId; // 1.6 skip
		ItemId = item.ItemId;
		(Title, Subtitle) = FormatTitle(item);
		if (item.RunTimeTicks is long runtime && runtime > 0)
		{
			DurationTicks = runtime;
		}

		// a new item: its own segments and next item come with the events that follow this one
		_offered = null;
		_skipped = null;
		if (another)
		{
			// 1.12.3: another item (Next, Previous, a queue's): what the viewer hid was the last one's; back to it later, it shows again
			_hiddenSkips.Clear();
			ResetFrames(); // 1.15: the last item's frames and any refusal go
		}

		UpdateSkip();
		_isEpisode = item.Type == "Episode";
		// Nixie 1.23.1: the Next prompt's words follow what plays ("Next episode", or "Up next" for a film in a queue)
		OnPropertyChanged(nameof(PlaysEpisode));
		OnPropertyChanged(nameof(NextPromptWords));
		OnPropertyChanged(nameof(NextPromptText));
		OnPropertyChanged(nameof(NextPromptName));
		OnPropertyChanged(nameof(CancelNextName));
		StillItemStarted(another); // Nixie 1.15 (still): counted; a prompt for the last item goes
		// 1.6 skip: the sheet is for episodes; another item's toast and last seek go
		OnPropertyChanged(nameof(CanMarkSkipPart));
		if (another)
		{
			ResetSkipRulesForItem(previousItemId);
			ResetLookupOffer(); // 1.13 (clear)
			ResetSubtitleTools(); // 1.21
			OnPropertyChanged(nameof(ItemId)); // 1.20.1: another episode of the same show changes no title: its chapters and ids are read on this
		}

		OnPropertyChanged(nameof(PreviousName));
		OnPropertyChanged(nameof(NextButtonName));
		_nextKnown = false;
		_nextItemId = null;
		_nextHasPrevious = false;
		_nextFollows = false; // 1.13 start
		_heldMove = 0; // Nixie 1.14 (the review's Minor 1): a press held for the rest of the queue (RestComes) was the item before's
		_credits = [];
		NextItemTitle = null;
		_backendPosition = 0;
		_countdownFrom = null; // 1.23.2: this item's own countdown, from where its playback comes into it
		_countdownSeen = -1;
		if (another)
		{
			// 1.2.0: another item: its own countdown. The same item again (a restart for a track change) keeps a cancel,
			// and the backend's auto-play held off with it
			_nextAutoPlay = AutoPlay;
			_countdownCancelled = false;
			_advanceSent = false;
			if (_autoPlayHeldOff)
			{
				// the countdown cancelled for the last item held the backend's auto-play off; this item has the user's choice
				_autoPlayHeldOff = false;
				_ = _send(Bridge.Commands.SetAutoPlay, BridgeCommands.AutoPlay(AutoPlay));
			}
		}
		NextToolTip = NextEpisode;
		UpdateShowsNext();

		// its own tracks come with the tracks event that follows this one
		_audioTracks = [];
		_subtitleTracks = [];
		_tracksKnown = false;
		_audioIndex = null;
		_subtitleIndex = null;
		if (another)
		{
			_lastSubtitle = -1; // 1.22: a track's number means nothing in another title (C turned on whatever had the same one)
		}

		RebuildTrackChoices();

		// a new item starts from its own position, not the last one's
		_seekTarget = null;
		_reportedPosition = 0;
		_reportedAt = default;
		ShowPosition(0);
		NotifyActivity();

		// 1.2.0: a subtitle delay is the item's (mpv keeps it for the next one: docs/BRIDGE.md §4); the speed
		// stays for the queue. The same item again (a restart for a track change) keeps its delay.
		if (another && HasSubtitleTiming)
		{
			SubtitleDelay = 0;
			SubtitleScale = 1; // 1.21: a frame rate is the file's own too
			_ = _send(Bridge.Commands.SetSubtitleDelay, BridgeCommands.SubtitleDelay(0));
		}

		// 1.2.0: the seek bar's thumbnails are the item's own
		if (another)
		{
			Trickplay = null;
			if (item.ItemId is { } id)
			{
				_ = LoadTrickplay(id);
			}
		}
	}

	// -- trickplay thumbnails over the seek bar (1.2.0) -----------------------------------------------------------------

	/// <summary>Set by the page: an item's trickplay tiles, from the server (null: it has none). Null: no thumbnails.</summary>
	public Func<string, Task<TrickplayTiles?>>? TrickplayOf { get; set; }

	/// <summary>Set by the page: the address of one sheet of an item's thumbnails at a width (the server's trickplay image).</summary>
	public Func<string, int, int, Uri?>? TrickplaySheetAt { get; set; }

	/// <summary>The playing item's thumbnails, once known; null while there are none.</summary>
	[ObservableProperty]
	public partial TrickplayTiles? Trickplay { get; set; }

	private async Task LoadTrickplay(string itemId)
	{
		if (TrickplayOf is not { } lookup)
		{
			return;
		}

		try
		{
			var tiles = await lookup(itemId);
			if (string.Equals(NormalizeId(ItemId), NormalizeId(itemId), StringComparison.Ordinal))
			{
				Trickplay = tiles is { IsValid: true } ? tiles : null;
			}
		}
		catch (Exception)
		{
			// the page's lookup logs its own failures: the seek bar shows the time alone
		}
	}

	/// <summary>
	/// The thumbnail for <paramref name="ticks"/> (the pointer over the seek bar, or the thumb while dragged): its sheet's address
	/// and its corner in the sheet, with the tiles' sizes; null without thumbnails.
	/// </summary>
	public (Uri Sheet, int X, int Y, TrickplayTiles Tiles)? PreviewAt(long ticks)
	{
		if (Trickplay is not { } tiles || ItemId is not { } id || TrickplaySheetAt is not { } sheetAt || tiles.Locate(ticks) is not { } at)
		{
			return null;
		}

		return sheetAt(id, tiles.Width, at.Sheet) is { } uri ? (uri, at.X, at.Y, tiles) : null;
	}

	private static string NormalizeId(string? id) => (id ?? "").Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();

	// -- actions --------------------------------------------------------------------------------------------------------

	/// <summary>Play or pause (a key, the button). A click on the video still waiting for its own play/pause does nothing then.</summary>
	public Task TogglePause() => TogglePause(PlayPauseSource.Key);

	/// <summary>Play or pause, asked for by <paramref name="source"/> (the log's word, Nixie 1.12.4).</summary>
	public Task TogglePause(PlayPauseSource source)
	{
		_clicks.Cancel();
		if (source is PlayPauseSource.Key or PlayPauseSource.Gamepad)
		{
			// 1.12.4's review: a key or a gamepad's play or pause between two clicks makes the next click a gesture of its own
			_playPausePress = 0;
		}

		return Toggle(source);
	}

	// Nixie 1.12.4 (hotfix): one gesture, one play or pause --------------------------------------------------------------

	/// <summary>
	/// Nixie 1.12.4: a line for the log per play or pause (what asked for it, the state asked for), and per click that did
	/// not play or pause again ("[player] ..."). Never a title or a server's name.
	/// </summary>
	public Action<string>? PlayPauseLog { get; set; }

	private readonly PointerPresses _presses = new();

	/// <summary>
	/// The press whose click last played or paused (a click on the video or on Play/Pause; 1.13: or a click on the video that only
	/// showed the controls, "Click the video to pause or play" off); 0: none.
	/// </summary>
	private long _playPausePress;

	/// <summary>
	/// A press of the pointer anywhere on the player, before its click (the view's handler sees the presses the controls handle
	/// too). <paramref name="pointerMicroseconds"/> is the pointer's own time, <paramref name="appMicroseconds"/> the app's
	/// clock as it is handled (<see cref="PressClock"/> picks); the rectangle is the system's double-click one, in the units of
	/// the point.
	/// </summary>
	public void PointerPressed(double x, double y, ulong pointerMicroseconds, long appMicroseconds, double width, double height) =>
		_presses.Press(x, y, pointerMicroseconds, appMicroseconds, DoubleClickTime, width, height);

	/// <summary>
	/// Nixie 1.12.5 (1.12.4's review, Minor): a press by <paramref name="device"/>, the point in pixels at the window's
	/// <paramref name="scale"/>. The mouse keeps the system's double-click rectangle (<paramref name="mouseWidth"/> by
	/// <paramref name="mouseHeight"/> pixels); a finger or a pen gets a double tap's box (<see cref="DoublePressBox"/>), so two quick
	/// taps a few pixels apart on Play/Pause play or pause once, as a double click does. In 1.12.4 they used the mouse's 4 by 4 and
	/// each tap played or paused.
	/// </summary>
	public void PointerPressed(double x, double y, ulong pointerMicroseconds, long appMicroseconds, PressDevice device, double mouseWidth, double mouseHeight, double scale)
	{
		var (width, height) = DoublePressBox.For(device, mouseWidth, mouseHeight, scale);
		_presses.Press(x, y, pointerMicroseconds, appMicroseconds, DoubleClickTime, width, height);
	}

	/// <summary>
	/// The Play/Pause button's click: <paramref name="source"/> is <see cref="PlayPauseSource.Button"/> for the pointer's (a
	/// mouse, a pen, a touch), else the key or gamepad's that clicked it. Nixie 1.12.4: the second click of a double click whose
	/// first click already played or paused (on the button, or on the video under it before the bars came) does it no second
	/// time. In 1.12.3 the two cancelled out: the user's clicks "did nothing" (two toggle_pause back to back, 56 to 344 ms
	/// apart, no full screen). Clicks further apart, or apart on the screen, each play or pause, as Windows counts them.
	/// </summary>
	public Task PlayPauseClicked(PlayPauseSource source)
	{
		if (source == PlayPauseSource.Button && _presses.Doubles is var first && first != 0 && first == _playPausePress)
		{
			NotifyActivity();
			// 1.12.4's review: the gap and its clock, so a real mouse's log shows what the rule saw
			PlayPauseLog?.Invoke(string.Create(CultureInfo.InvariantCulture,
				$"the second click of a double click on Play/Pause, {_presses.Gap.TotalMilliseconds:0} ms after the first ({_presses.Clock}): no second play or pause"));
			return Task.CompletedTask;
		}

		if (source == PlayPauseSource.Button)
		{
			_playPausePress = _presses.Id;
		}

		return TogglePause(source);
	}

	// end 1.12.4

	/// <summary>Pauses or plays, whatever the state shown (an absolute command: <c>pause</c> or <c>unpause</c>).</summary>
	private Task SetPaused(bool paused, PlayPauseSource source)
	{
		NotifyActivity();
		var now = _now();
		_reportedPosition = CurrentPosition(now);
		_reportedAt = now;
		IsPaused = paused;
		PlayPauseLog?.Invoke(PlayPauses.Asked(paused, source));
		var sent = _send(paused ? Bridge.Commands.Pause : Bridge.Commands.Unpause, null);
		if (source != PlayPauseSource.Remote)
		{
			UserPaused?.Invoke(paused);
		}

		return sent;
	}

	private Task Toggle(PlayPauseSource source)
	{
		NotifyActivity();
		// 1.2.0: where it is now, read before the state flips: read after, a play counted the whole pause as played (the
		// time jumped ahead until the backend's next position, and the Next countdown ended at once, seen off-screen)
		var now = _now();
		_reportedPosition = CurrentPosition(now);
		_reportedAt = now;
		IsPaused = !IsPaused;
		PlayPauseLog?.Invoke(PlayPauses.Asked(IsPaused, source));
		var sent = _send(Bridge.Commands.TogglePause, null);
		UserPaused?.Invoke(IsPaused);
		return sent;
	}

	public Task SeekBy(int seconds)
	{
		NotifyActivity();
		var target = Math.Max(0, CurrentPosition(_now()) + TimeSpan.FromSeconds(seconds).Ticks);
		if (DurationTicks > 0)
		{
			target = Math.Min(target, DurationTicks);
		}

		HoldSeek(target);
		OfferAgainIfBackIn(target);
		var sent = _send(Bridge.Commands.SeekRelative, BridgeCommands.SeekRelative(seconds));
		UserSought?.Invoke(TimeSpan.FromTicks(target));
		return sent;
	}

	/// <summary>The seek bar is being dragged: the position follows the thumb, not the backend.</summary>
	public void BeginScrub()
	{
		_scrubbing = true;
		NotifyActivity();
	}

	/// <summary>The thumb moved while dragging: elapsed and remaining follow it (nothing is sent yet).</summary>
	public void Scrub(long ticks)
	{
		NotifyActivity();
		_countdownMoved = true; // 1.23.2
		ShowPosition(Clamp(ticks));
	}

	/// <summary>The thumb was let go (or the bar clicked): one seek, there.</summary>
	public Task SeekTo(long ticks)
	{
		var sent = Seek(ticks);
		UserSought?.Invoke(TimeSpan.FromTicks(Clamp(ticks)));
		return sent;
	}

	private Task Seek(long ticks)
	{
		_scrubbing = false;
		NotifyActivity();
		var target = Clamp(ticks);
		HoldSeek(target);
		OfferAgainIfBackIn(target);
		return _send(Bridge.Commands.Seek, BridgeCommands.Seek(target));
	}

	private long Clamp(long ticks) => Math.Max(0, DurationTicks > 0 ? Math.Min(ticks, DurationTicks) : ticks);

	private void HoldSeek(long target)
	{
		_seekTarget = target;
		_seekAt = _now();
		_countdownMoved = true; // 1.23.2: a seek into the credits starts a full countdown there (CountdownFrom)
		ShowPosition(target);
	}

	public Task Next()
	{
		NotifyActivity();
		if (!CanNext)
		{
			return Task.CompletedTask;
		}

		if (NextUnloaded)
		{
			// Nixie 1.14: the series' episodes couldn't be read: the press says so, and nothing is sent (the backend has no next)
			ShowToast(CouldntLoadNext, NoticeFor);
			return Task.CompletedTask;
		}

		if (RestComing)
		{
			Hold(+1); // Nixie 1.14: sent once the rest of the queue is in (ResolveHeld)
			return Task.CompletedTask;
		}

		// 1.2.0 (review): this item moves on now; the countdown must not send its own next before the new item's
		// `item` event (the backend still has this item until then, and would move on a second time)
		_advanceSent = true;
		MarkUserMoved(); // Nixie 1.15 (still)
		return _send(Bridge.Commands.Next, null);
	}

	public Task Previous()
	{
		NotifyActivity();
		if (!CanPrevious)
		{
			return Task.CompletedTask;
		}

		if (RestComing)
		{
			Hold(-1); // Nixie 1.14: as Next
			return Task.CompletedTask;
		}

		_advanceSent = true;
		MarkUserMoved(); // Nixie 1.15 (still)
		return _send(Bridge.Commands.Previous, null);
	}

	public Task ToggleMute()
	{
		NotifyActivity();
		IsMuted = !IsMuted;
		ShowVolumeIndicator();
		_audioChangedAt = _now();
		// a slider move's unmute still waiting would undo this mute
		_pendingUnmute = false;
		return _send(Bridge.Commands.SetMute, BridgeCommands.Mute(IsMuted));
	}

	/// <summary>
	/// The volume slider moved (0-100). Unmutes, like every player. The slider and the wheel fire fast: one command at a
	/// time, the unmute first and then the latest volume, each sent when the one before has been answered, so the last
	/// value sent is always the newest (a notch made while the unmute was on its way never lands before an older one).
	/// </summary>
	public Task SetVolume(int volume, bool wakeControls = true)
	{
		if (wakeControls)
		{
			NotifyActivity();
		}

		volume = Math.Clamp(volume, 0, 100);
		Volume = volume;
		_audioChangedAt = _now();
		_pendingVolume = volume;
		if (IsMuted && volume > 0)
		{
			IsMuted = false;
			_pendingUnmute = true;
		}

		return SendAudio();
	}

	/// <summary>Unmutes without touching the volume (a step up from a volume FluentFin cannot raise any further).</summary>
	private Task Unmute()
	{
		IsMuted = false;
		_audioChangedAt = _now();
		_pendingUnmute = true;
		return SendAudio();
	}

	/// <summary>Sends what is pending, one command at a time, unless a call before this one is already sending (it sends it too).</summary>
	private async Task SendAudio()
	{
		if (_volumeInFlight)
		{
			return;
		}

		_volumeInFlight = true;
		try
		{
			while (true)
			{
				if (_pendingUnmute)
				{
					_pendingUnmute = false;
					await _send(Bridge.Commands.SetMute, BridgeCommands.Mute(false));
				}
				else if (_pendingVolume is { } next)
				{
					_pendingVolume = null;
					await _send(Bridge.Commands.SetVolume, BridgeCommands.Volume(next));
				}
				else
				{
					break;
				}
			}
		}
		finally
		{
			_volumeInFlight = false;
		}
	}

	/// <summary>
	/// The volume <paramref name="steps"/> times <see cref="Step"/> up (or down), 0 to 100 (the protocol's range). A step up
	/// never lowers it: a volume above 100 (an mpv.conf's) stays, and only a mute is undone.
	/// </summary>
	private Task StepVolume(int steps, bool wakeControls)
	{
		ShowVolumeIndicator();
		if (steps > 0 && Volume >= 100)
		{
			if (wakeControls)
			{
				NotifyActivity();
			}

			return IsMuted ? Unmute() : Task.CompletedTask;
		}

		var volume = Math.Clamp(Volume + steps * Step, 0, 100);
		return volume == Volume && !IsMuted ? Task.CompletedTask : SetVolume(volume, wakeControls);
	}

	// -- clicks on the video (Seaglass 1.1.3) ---------------------------------------------------------------------------

	private VideoClicks _clicks = new(TimeSpan.FromMilliseconds(500));

	/// <summary>The system's double-click time (the view sets it): a click's play/pause waits this long.</summary>
	public TimeSpan DoubleClickTime
	{
		get => _clicks.DoubleClickTime;
		set => _clicks = new VideoClicks(value);
	}

	/// <summary>
	/// A click on the video (not on the controls): the controls show and it plays or pauses at once, as YouTube and Netflix do.
	/// 1.2.0: 1.1.3 waited the double-click time first, so the picture went on for half a second after the click (the
	/// interaction audit, item 8).
	/// </summary>
	public Task VideoClicked()
	{
		NotifyActivity();
		if (!ClickPauses)
		{
			// Nixie 1.13 habits: turned off in Settings, a click on the video only shows the controls (a double click then has nothing
			// to put back); said in the log, so "a click doesn't pause" is told from a click that never came. Its press counts as the
			// gesture's as 1.12.4's one-gesture rule reads it: a second click landing on Play/Pause (the bars it showed came under the
			// pointer) is the same double click and adds no play or pause either (the review of wip/113-habits, Minor 1)
			_playPausePress = _presses.Id;
			PlayPauseLog?.Invoke("a click on the video: no play or pause (Settings: \"Click the video to pause or play\" is off)");
			return Task.CompletedTask;
		}

		_clicks.Clicked(_now(), IsPaused);
		_playPausePress = _presses.Id; // Nixie 1.12.4: a second click on Play/Pause, come under the pointer, adds nothing
		return Toggle(PlayPauseSource.VideoClick);
	}

	/// <summary>
	/// A double click on the video: full screen, and the play state back to what it was before its first click (that click
	/// paused or played at once). Something else that played or paused in between (a key, the button) is left as it is.
	/// </summary>
	public void VideoDoubleClicked()
	{
		if (!DoubleClickFullScreen)
		{
			// Nixie 1.13 habits: turned off in Settings, a double click is one click, as 1.12.4 made a double click on Play/Pause: its
			// first click played or paused (or only showed the controls); the second adds nothing, and full screen stays as it is
			NotifyActivity();
			_clicks.Cancel();
			PlayPauseLog?.Invoke("the second click of a double click on the video: no second play or pause, no full screen (Settings: \"Double-click the video for full screen\" is off)");
			return;
		}

		if (_clicks.DoubleClicked(_now()) is bool pausedBefore)
		{
			_ = SetPaused(pausedBefore, PlayPauseSource.VideoDoubleClick);
		}

		ToggleFullScreen();
	}

	/// <summary>The view goes (the page is left): a double click after this undoes nothing.</summary>
	public void CancelClick() => _clicks.Cancel();

	public void ToggleFullScreen()
	{
		NotifyActivity();
		SetFullScreen?.Invoke(!IsFullScreen);
	}

	// -- Skip intro / Skip credits (the backend's segments) -----------------------------------------------------------

	/// <summary>The segment the backend offers a skip for now (<see cref="BridgeSegments.Offered"/>), null when none.</summary>
	private BridgeSegment? _offered;

	/// <summary>The offer a skip was sent for: the button stays away from it until the backend's offer changes.</summary>
	private BridgeSegment? _skipped;

	/// <summary>The item the offer came with (its segments event's), so a state of another item can drop it.</summary>
	private string? _offerItemId;

	/// <summary>
	/// Nixie 1.12.3 (the owner: "skip intro button needs an x to get rid of it"): the segments whose pill the viewer hid (its X, or
	/// Esc or a gamepad's B over it), by item, type and start (a refined end or source keeps it hidden, as on TV). Hidden for the
	/// rest of that segment, a seek back into it too; the next segment's pill shows. Forgotten when playback ends or another item
	/// plays (<see cref="DropOfferNotOf"/>).
	/// </summary>
	private readonly HashSet<(string Item, string Type, long Start)> _hiddenSkips = [];

	/// <summary>
	/// Settings > Playback, "Show Skip intro and Skip credits": off, the Skip button never shows. S still skips what is on
	/// offer, as S does in FluentFin's built-in players, whose S (KeyboardMediaPlayerController) does not read the setting
	/// either (VideoPlayerViewModel.Skip). Which segments are offered at all is the backend's settings' (ask, always: it
	/// skips them by itself, off: not listed), and reaches here only as its offer (docs/BRIDGE.md §5 segments).
	/// </summary>
	public bool ShowSkipPrompt
	{
		get => field;
		set
		{
			field = value;
			UpdateSkip();
		}
	} = true;

	/// <summary>The Skip button shows: a segment is on offer, not skipped yet, and the setting allows it. Also while the bars are hidden.</summary>
	[ObservableProperty]
	public partial bool IsSkipVisible { get; set; }

	/// <summary>The Skip button's text and accessible name: "Skip intro", "Skip credits" (<see cref="SkipTextFor"/>).</summary>
	[ObservableProperty]
	public partial string SkipText { get; set; } = SkipTextFor("Intro");

	/// <summary>
	/// Nixie 1.13 (clear): the pill's words with how long the part is: "Skip intro (0:45)". The Narrator name stays <see cref="SkipText"/>,
	/// with the length in <see cref="SkipLengthName"/> ("45 seconds") as its help text. Just <see cref="SkipText"/> when the length isn't known.
	/// </summary>
	[ObservableProperty]
	public partial string SkipPillText { get; set; } = SkipTextFor("Intro");

	/// <summary>Nixie 1.13 (clear): the offered part's length for Narrator ("45 seconds", "1 minute 30 seconds"); "" when not known.</summary>
	[ObservableProperty]
	public partial string SkipLengthName { get; set; } = "";

	/// <summary>Where the offered skip came from, as a quiet tooltip line ("from chapters"); null for the server's own.</summary>
	[ObservableProperty]
	public partial string? SkipSourceNote { get; set; }

	partial void OnIsSkipVisibleChanged(bool value) => OnPropertyChanged(nameof(AnythingVisible));

	/// <summary>
	/// The <c>segments</c> event (docs/BRIDGE.md §5): the backend's offer follows the position at its own sampling (about
	/// every 0.5 s), so the button shows for as long as the offer lasts, whatever the bars do.
	/// </summary>
	public void OnSegments(BridgeSegments segments)
	{
		if (!IsThisItem(segments.ItemId))
		{
			return;
		}

		NoteSkips(segments); // 1.13 (clear): an item with skip times gets no lookup offer
		var offered = segments.Offered;
		if (offered is null || offered != _skipped)
		{
			// the skipped offer is over (or another one came): the next one shows
			_skipped = null;
		}

		_offered = offered;
		_offerItemId = segments.ItemId ?? ItemId;
		UpdateSkip();

		// 1.2.0: where the credits start, for the Next pill
		_credits = CreditsWithPreviews(Spans("Outro"), Spans("Preview"));
		List<(long, long)> Spans(string type) => [.. (segments.Segments ?? []).Where(x => x.Type == type).Select(x => (x.StartTicks, x.EndTicks))];
		UpdateNextPrompt();
	}

	/// <summary>
	/// The Skip button or S: <c>skip_segment</c> for the segment on offer (the backend seeks to its end). The button goes at
	/// once and the time shows the segment's end; nothing on offer (or already skipped), nothing is sent.
	/// </summary>
	public Task SkipSegment()
	{
		NotifyActivity();
		if (_offered is not { } segment || segment == _skipped)
		{
			return Task.CompletedTask;
		}

		_skipped = segment;
		UpdateSkip();
		var end = Clamp(segment.EndTicks);
		HoldSeek(end);
		var sent = _send(Bridge.Commands.SkipSegment, null);
		UserSought?.Invoke(TimeSpan.FromTicks(end)); // a move like any other: a party or a SyncPlay group would undo it otherwise
		return sent;
	}

	/// <summary>
	/// Nixie 1.12.3: the Skip pill's X (and Esc or a gamepad's B while the pill has the keyboard): the pill goes for the rest of its
	/// segment, and nothing is skipped or sent. A seek back into the segment keeps it hidden; the next segment (the credits, the next
	/// episode's intro) shows its own. S still skips what is on offer, as with Settings' switch off. False when no pill shows.
	/// </summary>
	public bool HideSkip()
	{
		if (!IsSkipVisible || _offered is not { } segment)
		{
			return false;
		}

		_hiddenSkips.Add(HiddenKey(segment));
		UpdateSkip();
		return true;
	}

	/// <summary>The Skip pill's X, for Narrator: "Hide Skip intro".</summary>
	public static string HideSkipNameFor(string skipText) => $"Hide {skipText}";

	private (string Item, string Type, long Start) HiddenKey(BridgeSegment segment) =>
		((_offerItemId ?? ItemId ?? "").ToLowerInvariant(), segment.Type, segment.StartTicks);

	/// <summary>
	/// A seek of the user's back into a segment that was skipped: its skip is offered again. The backend's offer may never
	/// have left it (its sampling, about every 0.5 s, can miss the time at the segment's end between a skip and a quick
	/// seek back), so waiting for the offer to change would leave the button away, and S doing nothing, for the segment.
	/// </summary>
	private void OfferAgainIfBackIn(long target)
	{
		if (_skipped is { } skipped && target >= skipped.StartTicks && target < skipped.EndTicks)
		{
			_skipped = null;
			UpdateSkip();
		}
	}

	/// <summary>
	/// The offer ends with its item. The backend drops it at <c>ended</c> without a <c>segments</c> event (and the controls do
	/// not get <c>ended</c>), so a state that is no longer playback, or that names another item (the next one opening), drops
	/// it here. Not every opening: the backend writes a new item's segments before that tick's state, so an opening of the
	/// offer's own item keeps it (an intro from 0:00).
	/// </summary>
	private void DropOfferNotOf(BridgeState state)
	{
		if (_offered is null && _skipped is null && _hiddenSkips.Count == 0)
		{
			return;
		}

		var otherItem = state.ItemId is { } id && _offerItemId is { } offerItem && !string.Equals(id, offerItem, StringComparison.OrdinalIgnoreCase);
		if (!state.IsActive || otherItem)
		{
			_offered = null;
			_skipped = null;
			_hiddenSkips.Clear(); // 1.12.3: what the viewer hid goes with its item
			UpdateSkip();
		}
	}

	private void UpdateSkip()
	{
		if (_offered is { } offered)
		{
			SkipText = offered.IsExtra ? SkipExtraText : SkipTextFor(offered.Type); // 1.6 skip: IsExtra
			SkipSourceNote = offered.SourceNote;
			// 1.13 (clear): how long the part is, to its end within the video
			var length = SkipLength(offered.StartTicks, Clamp(offered.EndTicks));
			SkipPillText = SkipPillTextFor(SkipText, length);
			SkipLengthName = length is { } known ? LengthName(known) : "";
		}

		IsSkipVisible = ShowSkipPrompt && _offered is { } shown && shown != _skipped && !_hiddenSkips.Contains(HiddenKey(shown))
			&& !(shown.Type == "Outro" && IsNextPromptVisible);
	}

	/// <summary>1.6 skip: a show's skip rule over a part that is not the intro or the credits.</summary>
	public const string SkipExtraText = "Skip extra";

	/// <summary>
	/// Nixie 1.13 (clear): a part's length from its start to its end (already within the video), whole seconds; null when there is
	/// none to say (an end at or before the start, under a second, or longer than 3 hours: not a real part).
	/// </summary>
	public static TimeSpan? SkipLength(long startTicks, long endTicks)
	{
		var seconds = (endTicks - Math.Max(0, startTicks)) / TimeSpan.TicksPerSecond;
		return seconds is >= 1 and <= 3 * 3600 ? TimeSpan.FromSeconds(seconds) : null;
	}

	/// <summary>Nixie 1.13 (clear): "Skip intro (0:45)", "Skip credits (1:02:05)"; the words alone with no length.</summary>
	public static string SkipPillTextFor(string skipText, TimeSpan? length) => length is { } known
		? $"{skipText} ({(known.TotalHours >= 1 ? known.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture) : known.ToString(@"m\:ss", System.Globalization.CultureInfo.InvariantCulture))})"
		: skipText;

	/// <summary>Nixie 1.13 (clear): a length as Narrator should say it: "45 seconds", "1 minute 30 seconds", "1 hour 2 minutes".</summary>
	public static string LengthName(TimeSpan length)
	{
		static string Part(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
		var parts = new List<string>(3);
		if (length.Hours + (length.Days * 24) is > 0 and var hours)
		{
			parts.Add(Part(hours, "hour"));
		}

		if (length.Minutes > 0)
		{
			parts.Add(Part(length.Minutes, "minute"));
		}

		if (length.Seconds > 0 && parts.Count < 2)
		{
			parts.Add(Part(length.Seconds, "second"));
		}

		return string.Join(' ', parts);
	}

	/// <summary>The Skip button's words for a Jellyfin segment type, in FluentFin's sentence case ("Skip credits" for an outro).</summary>
	public static string SkipTextFor(string? type) => type switch
	{
		"Outro" => "Skip credits",
		"Commercial" => "Skip commercial",
		"Preview" => "Skip preview",
		"Recap" => "Skip recap",
		_ => "Skip intro",
	};

	/// <summary>An event about <paramref name="itemId"/> is about the item playing now (or no item is known yet).</summary>
	private bool IsThisItem(string? itemId) => ItemId is null || itemId is null || string.Equals(itemId, ItemId, StringComparison.OrdinalIgnoreCase);

	// -- Next episode (the backend's next event) ------------------------------------------------------------------------

	private const string NextEpisode = "Next episode";

	/// <summary>Nixie 1.14: the Next button's words when the series' episodes couldn't be read (<see cref="NextCouldntLoad"/>).</summary>
	public const string CouldntLoadNext = "Couldn't load the next episode";

	/// <summary>Nixie 1.14: how long a press of Next says <see cref="CouldntLoadNext"/> where the speed shows.</summary>
	public static readonly TimeSpan NoticeFor = TimeSpan.FromSeconds(3);

	// Nixie 1.14: the item whose series' episodes couldn't be read (asked twice), as the page said (NextCouldntLoad)
	private string? _nextUnloadedFor;

	/// <summary>Nixie 1.14: Next is on only to say the series' episodes couldn't be read: no next item, no pill, no countdown.</summary>
	private bool NextUnloaded => _nextUnloadedFor is not null && _nextItemId is null && !_nextFollows
		&& string.Equals(NormalizeId(_nextUnloadedFor), NormalizeId(ItemId), StringComparison.Ordinal);

	/// <summary>
	/// Nixie 1.14 (1.13's known issue: an episode started at once whose series' episodes couldn't be read played with no Next, and
	/// they were never read again): the page asked for them twice and couldn't read them, for <paramref name="itemId"/>. Its Next stays
	/// on and says why: named "Couldn't load the next episode", and a press says it where the speed shows. Called before the page hands
	/// the episode alone to the backend; its <c>next</c> event (no next item, nothing coming) then shows it.
	/// </summary>
	public void NextCouldntLoad(string itemId)
	{
		_nextUnloadedFor = itemId;
		if (NextUnloaded)
		{
			CanNext = true;
			NextToolTip = CouldntLoadNext;
			UpdateNextPrompt();
		}
	}

	/// <summary>Nixie 1.14: what a press of Next says while it waits for the series' episodes (<see cref="RestComes"/>).</summary>
	public const string LoadingNext = "Loading the next episode…";

	/// <summary>Nixie 1.14: as <see cref="LoadingNext"/>, for Previous.</summary>
	public const string LoadingPrevious = "Loading the previous episode…";

	// Nixie 1.14: the item whose rest of the queue the page is still reading (RestComes), and a press held for it: +1 Next, -1 Previous
	private string? _restComingFor;
	private int _heldMove;
	private BridgeNext? _lastNext;

	/// <summary>
	/// Nixie 1.14: the rest of this item's queue is still coming: the backend says so (<c>queueFollows</c>) for at most 20 s, the page
	/// for as long as it reads the series' episodes (<see cref="RestComes"/>), which on a long show can be longer.
	/// </summary>
	private bool RestComing => _nextFollows
		|| (_restComingFor is not null && string.Equals(NormalizeId(_restComingFor), NormalizeId(ItemId), StringComparison.Ordinal));

	/// <summary>
	/// Nixie 1.14 (1.13's known issue: a Next pressed early on a long show waited 20 s in the backend, holding its audio and subtitle
	/// switches behind it, then did nothing): the page reads the rest of <paramref name="itemId"/>'s queue. Until it is in (the
	/// <c>next</c> event names a neighbour) or the page says it won't be (<see cref="RestEnded"/>), Next and Previous stay on, and a
	/// press is held here, saying <see cref="LoadingNext"/>, and sent once the rest is in, or says why it can't be.
	/// </summary>
	public void RestComes(string itemId) => _restComingFor = itemId;

	/// <summary>
	/// Nixie 1.14: the page's read of <paramref name="itemId"/>'s queue ended. <paramref name="queued"/>: the backend took more than the
	/// item, and its <c>next</c> event naming the neighbours ends the wait; otherwise it ends now: a held press goes or says why.
	/// </summary>
	public void RestEnded(string itemId, bool queued)
	{
		if (queued || _restComingFor is null || !string.Equals(NormalizeId(_restComingFor), NormalizeId(itemId), StringComparison.Ordinal))
		{
			return;
		}

		_restComingFor = null;
		if (_lastNext is { } last && IsThisItem(last.ItemId))
		{
			OnNext(last); // Next and Previous as the backend's last word has them, now nothing else is coming
		}
		else
		{
			ResolveHeld();
		}
	}

	private void Hold(int move)
	{
		_heldMove = move;
		ShowToast(move > 0 ? LoadingNext : LoadingPrevious, NoticeFor);
	}

	/// <summary>Nixie 1.14: a press held while the rest of the queue came (<see cref="RestComes"/>), sent once it is in, or said why not.</summary>
	private void ResolveHeld()
	{
		if (_heldMove == 0 || RestComing)
		{
			return;
		}

		var move = _heldMove;
		_heldMove = 0;
		if (_nextAutoPlay && DurationTicks > 0 && DurationTicks - PositionTicks <= BackendAdvanceMargin.Ticks)
		{
			// Nixie 1.14 (the review's Minor 1): the item is at its end and the backend plays the next by itself, from the same rest:
			// a Next sent now would reach it after that, and skip an episode
			return;
		}

		if (move > 0 ? _nextItemId is not null : CanPrevious)
		{
			_advanceSent = true;
			MarkUserMoved(); // Nixie 1.15 (still)
			_ = _send(move > 0 ? Bridge.Commands.Next : Bridge.Commands.Previous, null);
			return;
		}

		ShowToast(move < 0 ? "No previous episode" : NextUnloaded ? CouldntLoadNext : "No next episode", NoticeFor);
	}

	private bool _nextKnown;

	/// <summary>
	/// Nixie 1.13 (start): the <c>next</c> event's <c>queueFollows</c>: the rest of the queue is still coming, so Next is on
	/// but no next item is known yet; the pill and its countdown wait for one (an episode resumed in its last seconds must not
	/// count down to a next that may not be there).
	/// </summary>
	private bool _nextFollows;
	private string? _nextItemId;
	private bool _isEpisode;
	private int _queueCount;

	/// <summary>
	/// Set by the page: the title of an item by its id (the <c>next</c> event carries ids only, docs/BRIDGE.md §5), for the
	/// Next button's tooltip. Null or a null answer: the tooltip stays "Next episode".
	/// </summary>
	public Func<string, Task<string?>>? NameItem { get; set; }

	/// <summary>The Next button is there: an episode, or a queue of more than one item (it may be disabled, <see cref="CanNext"/>).</summary>
	[ObservableProperty]
	public partial bool ShowsNext { get; set; }

	/// <summary>"Next: S1E2 · Second" once the next item's name is known; "Next episode" before, "No next episode" at the end of the queue.</summary>
	[ObservableProperty]
	public partial string NextToolTip { get; set; } = NextEpisode;

	private void UpdateShowsNext() => ShowsNext = CanNext || _isEpisode || _queueCount > 1;

	partial void OnCanNextChanged(bool value)
	{
		UpdateShowsNext();
		UpdateNextPrompt();
	}

	partial void OnShowsNextChanged(bool value) => UpdateNextPrompt();

	/// <summary>
	/// The <c>next</c> event: what <c>next</c> would play from this item. It enables the Next button (the queue in the
	/// state only until this event came) and names the item in its tooltip.
	/// </summary>
	public void OnNext(BridgeNext next)
	{
		if (!IsThisItem(next.ItemId))
		{
			return;
		}

		_nextKnown = true;
		_nextAutoPlay = next.AutoPlay;
		// Nixie 1.13 (start): while the rest of the queue is still coming, Next and Previous stay on: a press waits for it in
		// the backend (docs/BRIDGE.md §5), and the event comes again, with the neighbours, once it is in
		_nextFollows = next.QueueFollows;
		_lastNext = next;
		if (!next.QueueFollows && (next.NextItemId ?? next.PreviousItemId) is not null)
		{
			_restComingFor = null; // Nixie 1.14: the rest is in
		}

		_nextItemId = next.NextItemId is null ? null : _nextItemId; // 1.14: NextUnloaded reads it below
		var unloaded = next.NextItemId is null && NextUnloaded;
		// Nixie 1.14: on also while the page still reads the rest after the backend's wait for it ended (RestComes)
		var coming = RestComing;
		CanNext = next.NextItemId is not null || coming || unloaded;
		_nextHasPrevious = next.PreviousItemId is not null || coming;
		CanPrevious = _queueHasPrevious || _nextHasPrevious;
		UpdateNextPrompt(); // the pill waits for a next item that is known
		var named = next.NextItemId is not null && next.NextItemId == _nextItemId && NextToolTip != NextEpisode;
		_nextItemId = next.NextItemId;
		ResolveHeld(); // Nixie 1.14: a press held for the rest goes now it is in
		// the same next item, named already (1.13: none at all still sets its words, which queueFollows changes)
		if (named)
		{
			return;
		}

		NextItemTitle = null;
		NextToolTip = unloaded ? CouldntLoadNext : next.NextItemId is null && !coming ? "No next episode" : NextEpisode;
		if (next.NextItemId is { } id)
		{
			_ = NameNext(id);
		}
	}

	private async Task NameNext(string id)
	{
		if (NameItem is not { } name)
		{
			return;
		}

		string? title;
		try
		{
			title = await name(id);
		}
		catch (Exception)
		{
			// the page's lookup logs its own failures: the tooltip just stays unnamed
			return;
		}

		if (_nextItemId == id && !string.IsNullOrWhiteSpace(title))
		{
			NextItemTitle = title.Trim();
			NextToolTip = $"Next: {title.Trim()}";
		}
	}

	/// <summary>How the Next button's tooltip names an item: "S1E2 · Second" for an episode (as the top bar's second line), else its name.</summary>
	public static string NextTitle(BridgeItem item)
	{
		var (title, subtitle) = FormatTitle(item);
		return subtitle.Length > 0 ? subtitle : title;
	}

	// -- the Next pill near the end (1.2.0) ------------------------------------------------------------------

	private bool _queueHasPrevious;
	private bool _nextHasPrevious;

	/// <summary>Where the item's credits are (its <c>Outro</c> segments, from the server, the file's chapters or online).</summary>
	private IReadOnlyList<(long Start, long End)> _credits = [];

	private IEnumerable<long> CreditsStarts => _credits.Select(x => x.Start);

	/// <summary>
	/// The Next pill shows: there is a next item and the position is near the end (<see cref="NextPromptAt"/>). Also while
	/// the bars are hidden, as the Skip pill: it is the prompt for what comes next. In 1.1.0 it showed with the bars from
	/// the first seconds of an episode (UX review, the player).
	/// </summary>
	[ObservableProperty]
	public partial bool IsNextPromptVisible { get; set; }

	partial void OnIsNextPromptVisibleChanged(bool value)
	{
		OnPropertyChanged(nameof(AnythingVisible));
		OnPropertyChanged(nameof(ShowsNextPill)); // Nixie 1.15 (still)
		// 1.2.0: over the credits the Next prompt is the one button: "Skip credits" gives way to it
		UpdateSkip();
	}

	/// <summary>The next item's name ("S1E2 · Second") once known, for the prompt's second line; null before.</summary>
	[ObservableProperty]
	public partial string? NextItemTitle { get; set; }

	// -- auto-play and the countdown (1.2.0) -----------------------------------------------------------------------------

	/// <summary>How long the countdown to the next item runs.</summary>
	public const int CountdownSeconds = 10;

	/// <summary>
	/// The user's choice (Jellyfin's "play the next episode automatically", set by the page; sent to the backend before every
	/// play as <c>set_auto_play</c>): the next item starts by itself, after the countdown. Off: the prompt is a plain
	/// "Next episode" and playback ends with the item.
	/// </summary>
	public bool AutoPlay
	{
		get => field;
		set
		{
			field = value;
			_nextAutoPlay = value;
			UpdateNextPrompt();
		}
	} = true;

	/// <summary>The backend plays the next item by itself at this one's end (the <c>next</c> event's <c>autoPlay</c>).</summary>
	private bool _nextAutoPlay = true;

	/// <summary>The user cancelled this item's countdown: no countdown, and the backend's auto-play is held off until another item.</summary>
	private bool _countdownCancelled;

	/// <summary>Nixie 1.13 (qol #2): this item's countdown was stopped (Keep watching, Esc or a gamepad's B); false again with another item.</summary>
	public bool CountdownStopped => _countdownCancelled;

	/// <summary>The cancel sent <c>set_auto_play false</c>: the user's choice goes back when another item starts.</summary>
	private bool _autoPlayHeldOff;

	/// <summary>The countdown's own <c>next</c> went for this item.</summary>
	private bool _advanceSent;

	/// <summary>The position the backend last reported (a <c>position</c> event), never an extrapolation.</summary>
	private long _backendPosition;

	/// <summary>Seconds left before the next item starts, while the countdown runs; null otherwise.</summary>
	[ObservableProperty]
	public partial int? NextCountdown { get; set; }

	/// <summary>How much of the countdown has run, 0 to 1 (the prompt's bar).</summary>
	[ObservableProperty]
	public partial double NextCountdownProgress { get; set; }

	/// <summary>The countdown runs (the prompt says "Next episode in 8" and has Cancel). Changes only when it starts or stops.</summary>
	[ObservableProperty]
	public partial bool IsCountingDown { get; set; }

	/// <summary>
	/// Nixie 1.21: the countdown runs where the viewer sees it. The mini player hides the prompt, so Esc and a gamepad's B leave the mini
	/// player there instead of stopping a countdown nobody sees; back in full it shows, and the next press stops it.
	/// </summary>
	public bool IsCountdownShown => IsCountingDown && !IsMini;

	/// <summary>
	/// Nixie 1.23.1: what plays is an episode. The Next prompt says "Next episode" only then: a film in a queue (a collection or
	/// a playlist played through) said "Next episode in 8" before another film.
	/// </summary>
	public bool PlaysEpisode => _isEpisode;

	/// <summary>The prompt's words without a count: "Next episode" in a run of episodes, else "Up next".</summary>
	public string NextPromptWords => _isEpisode ? NextEpisode : "Up next";

	/// <summary>The prompt's first line: "Next episode in 8", or "Next episode" ("Up next in 8", "Up next" when what plays is not an episode).</summary>
	public string NextPromptText => NextCountdown is int seconds
		? string.Create(CultureInfo.InvariantCulture, $"{NextPromptWords} in {seconds}")
		: NextPromptWords;

	/// <summary>
	/// The prompt's accessible name (button review P21): its visible text first, as WCAG 2.5.3 asks, so voice control finds
	/// it by what it says ("Next episode in 8: S1E2 · Title").
	/// </summary>
	public string NextPromptName => NextItemTitle is { } title ? $"{NextPromptText}: {title}" : NextPromptText;

	/// <summary>
	/// The countdown's other button (button review P20, 1.2.0): it does not cancel anything the viewer asked for, it keeps
	/// this item on. "Watch credits" while the countdown runs in marked end credits, else "Keep watching".
	/// </summary>
	public string CancelNextText => CreditsToTheEnd(DurationTicks, _credits) is long credits && PositionTicks >= credits
		? "Watch credits"
		: "Keep watching";

	/// <summary>Its name and tooltip: the label, then what it does.</summary>
	public string CancelNextName => $"{CancelNextText}: {(_isEpisode ? "the next episode" : "what is up next")} won't start by itself";

	partial void OnNextCountdownChanged(int? value)
	{
		// the view announces the start once (IsCountingDown), not each second
		IsCountingDown = value is not null;
		OnPropertyChanged(nameof(NextPromptText));
		OnPropertyChanged(nameof(NextPromptName));
	}

	partial void OnIsCountingDownChanged(bool value)
	{
		OnPropertyChanged(nameof(IsCountdownShown));
		OnPropertyChanged(nameof(CancelNextText));
		OnPropertyChanged(nameof(CancelNextName));
	}

	partial void OnNextItemTitleChanged(string? value)
	{
		OnPropertyChanged(nameof(NextPromptName));
		OnPropertyChanged(nameof(NextButtonName));
	}

	/// <summary>The transport's Previous (button review P5): "Previous episode" in a run of episodes, else "Previous".</summary>
	public string PreviousName => _isEpisode ? "Previous episode" : "Previous";

	/// <summary>The transport's Next (button review P9): "Next episode: S1E2 · Title" once the next is named.</summary>
	public string NextButtonName => (_isEpisode ? "Next episode" : "Next") + (NextItemTitle is { } title ? $": {title}" : "");

	/// <summary>
	/// The countdown's span in ticks: when an Outro marks the credits, from their start for <see cref="CountdownSeconds"/>
	/// (then the controls play the next item: the rest of the credits is skipped, as Netflix does); else the last
	/// <see cref="CountdownSeconds"/> of the item, to its end, where the backend plays the next one itself. Never past the end.
	/// </summary>
	public static (long Start, long End) CountdownSpan(long durationTicks, IEnumerable<long>? creditsStarts = null)
	{
		var length = TimeSpan.FromSeconds(CountdownSeconds).Ticks;
		return CreditsStart(durationTicks, creditsStarts) is long credits
			? (credits, Math.Min(credits + length, durationTicks))
			: (Math.Max(0, durationTicks - length), durationTicks);
	}

	/// <summary>
	/// Nixie 1.26.1: credits that end at least this long before the item does have a scene after them. Less is a studio's logo or
	/// a marker that ends a little early. Longer than <see cref="CountdownSeconds"/>, so the end's own countdown never runs in them.
	/// </summary>
	public static readonly TimeSpan SceneAfterCredits = TimeSpan.FromSeconds(15);

	/// <summary>
	/// Nixie 1.26.1: the credits, each to the end of the marked preview that follows it ("next time"): that is no scene to wait for. A preview
	/// with no credits before it makes none.
	/// </summary>
	public static IReadOnlyList<(long Start, long End)> CreditsWithPreviews(IEnumerable<(long Start, long End)> credits, IReadOnlyList<(long Start, long End)> previews) =>
		[.. credits.Select(x =>
		{
			var end = previews.OrderBy(y => y.Start).Aggregate(x.End, (at, y) => y.Start >= x.Start && y.Start - at < SceneAfterCredits.Ticks ? Math.Max(at, y.End) : at);
			return (x.Start, end);
		})];

	/// <summary>
	/// Nixie 1.26.1: where the credits that run to the item's end start: the countdown's credits. Credits with a scene after them
	/// (<see cref="SceneAfterCredits"/>) are not: the next item started ten seconds into them, and the scene was never seen. Null: no
	/// such credits, so the countdown is the item's last seconds, as with none marked. Credits, a scene, and credits again: the last ones.
	/// </summary>
	public static long? CreditsToTheEnd(long durationTicks, IEnumerable<(long Start, long End)> credits)
	{
		var start = durationTicks;
		foreach (var part in credits.Where(x => CreditsStart(durationTicks, [x.Start]) is not null).OrderByDescending(x => x.End))
		{
			if (start - part.End >= SceneAfterCredits.Ticks)
			{
				break;
			}

			start = Math.Min(start, part.Start);
		}

		return start < durationTicks ? start : null;
	}

	/// <summary>
	/// The countdown's own <c>next</c> goes only when the backend's last reported position (it reports about every 0.5 s while
	/// playing) is this close to the countdown's end: the time between reports is extrapolated, and a wrong guess must never
	/// start the next item early.
	/// </summary>
	public static readonly TimeSpan ReportedPositionMargin = TimeSpan.FromSeconds(1.5);

	/// <summary>Closer than this to the end, the backend's own auto-play starts the next item: the countdown sends nothing (never two).</summary>
	public static readonly TimeSpan BackendAdvanceMargin = TimeSpan.FromSeconds(2);

	/// <summary>
	/// The prompt's Cancel: no countdown for this item, and the backend's auto-play off until another item starts (playback
	/// then ends with this one, or the user plays the next with the prompt). Nothing to cancel: nothing sent.
	/// </summary>
	public Task CancelNextCountdown()
	{
		NotifyActivity();
		if (_countdownCancelled || !IsNextPromptVisible)
		{
			return Task.CompletedTask;
		}

		_countdownCancelled = true;
		UpdateNextPrompt();
		if (!_nextAutoPlay)
		{
			return Task.CompletedTask;
		}

		_autoPlayHeldOff = true;
		_nextAutoPlay = false;
		return _send(Bridge.Commands.SetAutoPlay, BridgeCommands.AutoPlay(false));
	}

	/// <summary>
	/// Nixie 1.23.2: where this item's countdown counts from. Its span's start when playback played into it; the position
	/// playback landed on when it came there any other way (a resume, a seek, credits marked after the fact). Null: no
	/// countdown runs.
	/// </summary>
	private long? _countdownFrom;

	/// <summary>The position the countdown last saw for this item; -1 before the first.</summary>
	private long _countdownSeen = -1;

	/// <summary>The position about to be shown is where the user moved it (a seek, the seek bar's thumb).</summary>
	private bool _countdownMoved;

	/// <summary>
	/// Nixie 1.23.2: a move between two looks at the position is playing, not a jump, when it is no further forward than
	/// this at normal speed (the heartbeat and the backend's reports are well under a second apart) and no further back
	/// than <see cref="PlayedStepBack"/> (a report correcting the time guessed since the last one).
	/// </summary>
	public static readonly TimeSpan PlayedStep = TimeSpan.FromSeconds(3);

	public static readonly TimeSpan PlayedStepBack = TimeSpan.FromSeconds(2);

	/// <summary>
	/// Nixie 1.23.2: where a countdown counts from. Before, it always counted from its span's start, so an episode resumed
	/// or moved more than ten seconds into its marked credits had a countdown that was already over, and the next episode
	/// started at once. Now only playing across the start counts from the start: landing inside (the first position of a
	/// resume, a seek, credits that are marked when playback is already in them) starts a full countdown where it landed,
	/// and so does a move by the user or a jump forward while one runs. A countdown that runs is not started again by the
	/// position going back inside it with no move of the user's (a stall the backend's report corrects, by however much):
	/// it goes on from where it began. <paramref name="running"/> is the countdown that runs (null: none),
	/// <paramref name="seen"/> the position of the last look (-1: none, or the user moved it), <paramref name="position"/>
	/// at or after <paramref name="start"/>.
	/// </summary>
	public static long CountdownFrom(long? running, long seen, long position, long start, double speed)
	{
		var forward = position - seen > (long)(PlayedStep.Ticks * Math.Max(1, speed));
		if (running is long from)
		{
			// the user's move, a jump forward, or back to before where this countdown began: a full one from here
			return seen < 0 || forward || position < from ? position : Math.Max(from, start);
		}

		var played = seen >= 0 && !forward && seen - position <= PlayedStepBack.Ticks;
		return played && seen < start ? start : position;
	}

	private void UpdateCountdown()
	{
		var seen = _countdownMoved ? -1 : _countdownSeen; // a seek or a drag is never playing into the span
		_countdownMoved = false;
		_countdownSeen = PositionTicks;
		if (!IsNextPromptVisible || !_nextAutoPlay || _countdownCancelled || DurationTicks <= 0)
		{
			_countdownFrom = null;
			NextCountdown = null;
			NextCountdownProgress = 0;
			return;
		}

		var (start, _) = CountdownSpan(DurationTicks, CreditsToTheEnd(DurationTicks, _credits) is long credits ? [credits] : null);
		if (PositionTicks < start)
		{
			_countdownFrom = null;
			NextCountdown = null;
			NextCountdownProgress = 0;
			return;
		}

		// 1.23.2: the span runs from where playback came into it (CountdownFrom), never past the end
		start = CountdownFrom(_countdownFrom, seen, PositionTicks, start, Speed);
		_countdownFrom = start;
		var end = Math.Min(start + TimeSpan.FromSeconds(CountdownSeconds).Ticks, DurationTicks);
		var left = Math.Max(0, end - PositionTicks);
		NextCountdown = (int)Math.Ceiling(left / (double)TimeSpan.TicksPerSecond / Math.Max(Speed, PlaybackSpeeds.Minimum));
		NextCountdownProgress = end > start ? Math.Clamp(1 - left / (double)(end - start), 0, 1) : 1;
		if (left == 0 && !_advanceSent && !IsPaused && DurationTicks - end > BackendAdvanceMargin.Ticks
			&& end - _backendPosition <= ReportedPositionMargin.Ticks)
		{
			// the credits' countdown ran out well before the end: the controls play the next item (the backend would only at the end)
			_advanceSent = true;
			_ = _send(Bridge.Commands.Next, null);
		}
	}

	/// <summary>The Next pill's lead when the item marks no credits, by its length, as Jellyfin's web player: 30 s under 40 min.</summary>
	public static TimeSpan NextPromptLead(long durationTicks) =>
		TimeSpan.FromSeconds(durationTicks >= TimeSpan.FromMinutes(50).Ticks ? 40 : durationTicks >= TimeSpan.FromMinutes(40).Ticks ? 35 : 30);

	/// <summary>
	/// When the Next pill comes, in ticks: where the credits start when a segment marks them in the second half of the item
	/// (an earlier "Outro" is not the end credits), else <see cref="NextPromptLead"/> before the end, at most the last quarter
	/// of a short item. Never (<see cref="long.MaxValue"/>) while the length is not known.
	/// </summary>
	public static long NextPromptAt(long durationTicks, IEnumerable<long>? creditsStarts = null)
	{
		if (durationTicks <= 0)
		{
			return long.MaxValue;
		}

		return CreditsStart(durationTicks, creditsStarts) ?? durationTicks - Math.Min(NextPromptLead(durationTicks).Ticks, durationTicks / 4);
	}

	/// <summary>Where the end credits start: the earliest Outro in the second half of the item; null when none marks them.</summary>
	public static long? CreditsStart(long durationTicks, IEnumerable<long>? creditsStarts)
	{
		var credits = (creditsStarts ?? []).Where(x => durationTicks > 0 && x >= durationTicks / 2 && x < durationTicks).DefaultIfEmpty(long.MaxValue).Min();
		return credits == long.MaxValue ? null : credits;
	}

	private void UpdateNextPrompt()
	{
		var showNext = ShowsNext && CanNext && !RestComing && !NextUnloaded && PositionTicks >= NextPromptAt(DurationTicks, CreditsStarts);
		MayAskStill(showNext); // Nixie 1.15 (still): the question takes the pill's place, so it is up before the pill is
		IsNextPromptVisible = showNext;
		UpdateStill();
		UpdateCountdown();
	}

	// -- playback speed and subtitle delay (1.2.0) -------------------------------------------------------------

	/// <summary>
	/// The playback speed (<see cref="PlaybackSpeeds"/>), 1 normal. Kept for the queue this page plays (mpv keeps it from one
	/// item to the next) and normal again on the next player page (<see cref="SendControls"/>): a speed suits what is being
	/// watched (a lecture, a series binged at 1.25x), and a film opened later must not start fast. Not saved.
	/// </summary>
	[ObservableProperty]
	public partial double Speed { get; set; } = PlaybackSpeeds.Normal;

	/// <summary>"1.5×".</summary>
	public string SpeedText => PlaybackSpeeds.Text(Speed);

	/// <summary>The speed is not normal: the bar's speed button shows it.</summary>
	public bool IsSpeedChanged => !PlaybackSpeeds.IsNormal(Speed);

	partial void OnSpeedChanged(double value)
	{
		OnPropertyChanged(nameof(SpeedText));
		OnPropertyChanged(nameof(IsSpeedChanged));
	}

	/// <summary>
	/// The subtitle delay in seconds (<see cref="SubtitleDelays"/>; positive: later). The item's own: 0 again when another
	/// item starts (<see cref="OnItem"/>) and on the next player page. Not saved.
	/// </summary>
	[ObservableProperty]
	public partial double SubtitleDelay { get; set; }

	/// <summary>"+0.3 s".</summary>
	public string SubtitleDelayText => SubtitleDelays.Text(SubtitleDelay);

	partial void OnSubtitleDelayChanged(double value)
	{
		OnPropertyChanged(nameof(SubtitleDelayText));
		OnPropertyChanged(nameof(HasSubtitleTiming)); // 1.21
		OnPropertyChanged(nameof(SubtitleTimingText));
	}

	/// <summary>
	/// The speed menu's pick, or a key's step (<paramref name="announce"/>: the change is shown and said, the bars may be
	/// hidden). The position moves on at the new speed from where it is now. The same speed again: nothing is sent.
	/// </summary>
	public Task SetSpeed(double speed, bool announce = false)
	{
		NotifyActivity();
		var value = PlaybackSpeeds.Clamp(speed);
		if (announce)
		{
			ShowToast(PlaybackSpeeds.IsNormal(value) ? "Normal speed" : $"Speed {PlaybackSpeeds.Text(value)}");
		}

		if (value == Speed)
		{
			return Task.CompletedTask;
		}

		var now = _now();
		_reportedPosition = CurrentPosition(now);
		_reportedAt = now;
		Speed = value;
		return _send(Bridge.Commands.SetSpeed, BridgeCommands.Speed(value));
	}

	/// <summary>The subtitles menu's delay buttons, or a key (<paramref name="announce"/> as <see cref="SetSpeed"/>).</summary>
	public Task SetSubtitleDelay(double seconds, bool announce = false)
	{
		NotifyActivity();
		var value = SubtitleDelays.Clamp(seconds);
		if (announce)
		{
			ShowToast(SubtitleDelays.Notice(value)); // 1.22 (timing): one set of words, and "(the most)" at a limit
		}

		if (value == SubtitleDelay)
		{
			return Task.CompletedTask;
		}

		return SetTiming(SubtitleScale, value); // 1.21: a frame-rate correction stays under the viewer's own steps
	}

	/// <summary><paramref name="steps"/> tenths of a second later (negative: earlier).</summary>
	public Task StepSubtitleDelay(int steps, bool announce = false) => SetSubtitleDelay(SubtitleDelay + steps * SubtitleDelays.Step, announce);

	// -- the indicator for a key's speed or delay (1.2.0) -------------------------------------------------------

	/// <summary>How long the indicator stays after the last change.</summary>
	public static readonly TimeSpan ToastFor = TimeSpan.FromSeconds(1.5);

	private DateTimeOffset _toastUntil;

	/// <summary>A short line where the volume indicator shows ("Speed 1.5×", "Subtitles 0.3 s later"), also while the bars are hidden.</summary>
	[ObservableProperty]
	public partial bool ToastVisible { get; set; }

	[ObservableProperty]
	public partial string ToastText { get; set; } = "";

	partial void OnToastVisibleChanged(bool value) => OnPropertyChanged(nameof(AnythingVisible));

	/// <summary>Shows <paramref name="text"/> for <see cref="ToastFor"/> in the volume indicator's place (it goes).</summary>
	private void ShowToast(string text, TimeSpan? @for = null)
	{
		ToastText = text;
		_toastUntil = _now() + (@for ?? ToastFor);
		VolumeIndicatorVisible = false;
		ToastVisible = true;
	}

	// -- audio and subtitle tracks -------------------------------------------------------------------------------------

	private IReadOnlyList<BridgeTrack> _audioTracks = [];
	private IReadOnlyList<BridgeTrack> _subtitleTracks = [];
	private int? _audioIndex;
	private int? _subtitleIndex;
	private bool _tracksKnown; // 1.22: the item's tracks event came (none before it is not "this title has none")

	/// <summary>The audio menu: one entry per track of the item, the one playing selected.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<MpvTrackChoice> AudioChoices { get; set; } = [];

	/// <summary>The subtitles menu: "Off", then one entry per track, the one showing selected.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<MpvTrackChoice> SubtitleChoices { get; set; } = [];

	/// <summary>There is something to choose between (two audio tracks or more).</summary>
	public bool HasAudioChoice => AudioChoices.Count > 1;

	/// <summary>There is a subtitle track to turn on or off.</summary>
	public bool HasSubtitleChoice => SubtitleChoices.Count > 1;

	/// <summary>1.2.0: the one "Audio and subtitles" button has something to offer (it stays, disabled, when not).</summary>
	public bool HasTrackChoice => HasAudioChoice || HasSubtitleChoice || CanFindSubtitles; // 1.21: or subtitles to look for

	partial void OnAudioChoicesChanged(IReadOnlyList<MpvTrackChoice> value)
	{
		OnPropertyChanged(nameof(HasAudioChoice));
		OnPropertyChanged(nameof(HasTrackChoice));
	}

	/// <summary>Nixie 1.22: a subtitle track shows now: the bar's Audio and subtitles button is filled, and says "on" to a screen reader.</summary>
	public bool SubtitlesOn => SubtitleChoices.Any(c => c is { Index: >= 0, IsSelected: true });

	/// <summary>
	/// The subtitles in the words a key says them, for the bar's button: "Subtitles: English", "Subtitles: off"; "" when the
	/// title has none to show.
	/// </summary>
	public string SubtitlesState => !HasSubtitleChoice ? ""
		: SubtitleChoices.FirstOrDefault(c => c is { Index: >= 0, IsSelected: true }) is { } showing ? SubtitlesNotice(showing.Label)
		: SubtitlesOffNotice;

	partial void OnSubtitleChoicesChanged(IReadOnlyList<MpvTrackChoice> value)
	{
		OnPropertyChanged(nameof(SubtitlesOn));
		OnPropertyChanged(nameof(SubtitlesState));
		OnPropertyChanged(nameof(HasSubtitleChoice));
		OnPropertyChanged(nameof(HasSubtitleTools)); // 1.21
		OnPropertyChanged(nameof(HasTrackChoice));
	}

	/// <summary>The <c>tracks</c> event: the item's streams, by Jellyfin index (docs/BRIDGE.md §5).</summary>
	public void OnTracks(BridgeTracks tracks)
	{
		_audioTracks = tracks.Audio ?? [];
		_subtitleTracks = tracks.Subtitle ?? [];
		_tracksKnown = true;
		RebuildTrackChoices();
	}

	/// <summary>Which streams play now (the <c>state</c>'s indices); null is "not known", -1 subtitles off.</summary>
	private void OnTrackIndices(int? audio, int? subtitle)
	{
		if (audio == _audioIndex && subtitle == _subtitleIndex)
		{
			return;
		}

		_audioIndex = audio;
		_subtitleIndex = subtitle;
		RebuildTrackChoices();
	}

	private void RebuildTrackChoices()
	{
		// 1.22: a menu's labels are told apart as a list ("English", "English (CC)", "English (External)", a number at worst)
		var audio = AudioLabels(_audioTracks);
		var subtitles = SubtitleLabels(_subtitleTracks);
		AudioChoices = [.. _audioTracks.Select((t, i) => new MpvTrackChoice(t.Index, audio[i], t.Index == _audioIndex))];
		SubtitleChoices = _subtitleTracks.Count == 0
			? []
			: [new MpvTrackChoice(-1, "Off", _subtitleIndex is null or -1), .. _subtitleTracks.Select((t, i) => new MpvTrackChoice(t.Index, subtitles[i], t.Index == _subtitleIndex))];
		NoteSubtitleTrack(); // 1.21
	}

	/// <summary>The digit keys: a tenth of the length per digit (0 is the start). Nothing is sent until the length is known.</summary>
	public Task SeekToPercent(int tenths)
	{
		NotifyActivity();
		return tenths is >= 0 and <= 9 && (tenths == 0 || DurationTicks > 0) ? SeekTo(DurationTicks / 10 * tenths) : Task.CompletedTask;
	}

	/// <summary>Which digit a Percent action is.</summary>
	public static int PercentOf(MpvControlsAction action) => action - MpvControlsAction.Percent0;

	// the track that showed last in this title (a key's, the menu's or the start's), for C to go back to; -1: none yet
	private int _lastSubtitle = -1;

	/// <summary>
	/// Nixie 1.22: the profile's subtitle language ("eng", "ja", "" or null for none), read when C is pressed: what Settings &gt;
	/// Audio and subtitles shows, on Jellyfin and on Silo (this PC's own choice included: SiloClient keeps the session's copy).
	/// </summary>
	public Func<string?> PreferredSubtitleLanguage { get; set; } = () => SessionInfo.CurrentUser?.Configuration?.SubtitleLanguagePreference;

	/// <summary>Nixie 1.22: what a subtitle or audio key says where the volume indicator shows (the menus show their own check mark).</summary>
	public const string NoSubtitlesNotice = "This title has no subtitles";

	/// <summary>Subtitles turned off.</summary>
	public const string SubtitlesOffNotice = "Subtitles: off";

	/// <summary>
	/// A track marked forced turned off, with nothing else to show: the backend keeps the forced lines off for the profile's
	/// later titles too (backend/docs/track-selection.md section 9), so the line says so once.
	/// </summary>
	public const string SubtitlesOffForcedNotice = "Subtitles: off, foreign-language lines too";

	/// <summary>"Subtitles: English", "Subtitles: English (CC)": the track by the menu's own label.</summary>
	public static string SubtitlesNotice(string label) => $"Subtitles: {label}";

	/// <summary>"Audio: Japanese (5.1)"; with one track, that it is the only one (B changes nothing).</summary>
	public static string AudioNotice(string label, bool only = false) => only ? $"Audio: {label}, the only track" : $"Audio: {label}";

	/// <summary>V: the next subtitle choice (off, then each track, then off again), named on screen. With none, it says so.</summary>
	public Task CycleSubtitles()
	{
		if (!HasSubtitleChoice)
		{
			return NoSubtitles();
		}

		return CycleTo(SubtitleChoices, index => SetSubtitle(index, announce: true));
	}

	/// <summary>B: the next audio track, named on screen. With one, it names it and says it is the only one.</summary>
	public Task CycleAudio()
	{
		if (AudioChoices is [var only])
		{
			NotifyActivity();
			ShowToast(AudioNotice(only.Label, only: true));
			return Task.CompletedTask;
		}

		return CycleTo(AudioChoices, index => SetAudio(index, announce: true));
	}

	// a subtitle key in a title with no subtitle track: said once its tracks are known (before, nothing is)
	private Task NoSubtitles()
	{
		if (_tracksKnown)
		{
			NotifyActivity();
			ShowToast(NoSubtitlesNotice);
		}

		return Task.CompletedTask;
	}

	/// <summary>
	/// C: subtitles off if showing, else on. On is the track that showed last in this title; with none, the one a start would
	/// pick for the profile (<see cref="SubtitleStartRule.TurnOn"/>: the profile's language first, never the file's first track
	/// for being first; until 1.21 it was). Nixie 1.22: while a forced track shows (only the foreign lines, or signs and songs)
	/// and the title has the whole dialogue, C turns that on instead of turning the forced lines off: the viewer sees no
	/// subtitles and asks for them, and a forced track turned off is kept off for the profile's later titles
	/// (backend/docs/track-selection.md section 9). The next press is off.
	/// </summary>
	public Task ToggleSubtitles()
	{
		if (!HasSubtitleChoice)
		{
			return NoSubtitles();
		}

		var facts = SubtitleFactsNow();
		var wanted = SubtitleStartRule.Code(PreferredSubtitleLanguage());
		var heard = HeardLanguage();
		var current = _subtitleIndex ?? -1;
		if (current >= 0)
		{
			return SetSubtitle(SubtitleStartRule.WholeInsteadOf(current, wanted, heard, facts) is { } whole ? LastOr(whole, facts) : -1, announce: true);
		}

		var back = facts.Any(x => x.Index == _lastSubtitle) ? _lastSubtitle : SubtitleStartRule.TurnOn(wanted, heard, facts) ?? -1;
		return SetSubtitle(SubtitleStartRule.WholeInsteadOf(back, wanted, heard, facts) is { } better ? LastOr(better, facts) : back, announce: true);
	}

	// the whole track that showed last in this title, when it is in the rule's language, over the rule's (never another language's
	// in place of the forced lines: SubtitleStartRule.WholeInsteadOf)
	private int LastOr(int whole, IReadOnlyList<SubtitleFacts> facts)
	{
		var language = facts.First(x => x.Index == whole).Language;
		return facts.Any(x => x.Index == _lastSubtitle && !x.Forced && x.Language == language) ? _lastSubtitle : whole;
	}

	private IReadOnlyList<SubtitleFacts> SubtitleFactsNow() =>
		[.. _subtitleTracks.Select(t => new SubtitleFacts(t.Index, SubtitleStartRule.Code(t.Language), TrackLabels.IsPartial(t.IsForced == true, t.StreamTitle), t.IsDefault, IsPicture(t.Codec)))];

	// the language of the audio that plays: the track playing, else the one marked default, else the first
	private string HeardLanguage() =>
		SubtitleStartRule.Code((_audioTracks.FirstOrDefault(t => t.Index == _audioIndex) ?? _audioTracks.FirstOrDefault(t => t.IsDefault) ?? _audioTracks.FirstOrDefault())?.Language);

	private Task CycleTo(IReadOnlyList<MpvTrackChoice> choices, Func<int, Task> pick)
	{
		NotifyActivity();
		if (choices.Count < 2)
		{
			return Task.CompletedTask;
		}

		var at = -1;
		for (var i = 0; i < choices.Count; i++)
		{
			if (choices[i].IsSelected)
			{
				at = i;
				break;
			}
		}

		return pick(choices[(at + 1) % choices.Count].Index);
	}

	/// <summary>
	/// The audio menu's pick (a Jellyfin stream index). The one playing already: nothing is sent. A key's
	/// (<paramref name="announce"/>): the track is named on screen, as <see cref="SetSpeed"/>.
	/// </summary>
	public Task SetAudio(int index, bool announce = false)
	{
		NotifyActivity();
		if (announce && AudioChoices.FirstOrDefault(c => c.Index == index) is { } named)
		{
			ShowToast(AudioNotice(named.Label));
		}

		if (index == _audioIndex)
		{
			return Task.CompletedTask;
		}

		_audioIndex = index;
		RebuildTrackChoices();
		return _send(Bridge.Commands.SetAudio, BridgeCommands.Index(index));
	}

	/// <summary>The subtitles menu's Text size slider: the new size (snapped to 50..200 in 10s) now, remembered, and sent.</summary>
	public Task SetSubtitleSize(int percent)
	{
		NotifyActivity();
		var size = SubtitleSizes.Clamp(percent);
		if (size == SubtitleSize)
		{
			return Task.CompletedTask;
		}

		SubtitleSize = size;
		SubtitleSizeChanged?.Invoke(size);
		return _send(Bridge.Commands.SetSubtitleSize, BridgeCommands.SubtitleSize(size));
	}

	/// <summary>
	/// The subtitles menu's pick: a Jellyfin stream index, or -1 for off. A key's (<paramref name="announce"/>): what shows
	/// now is named on screen, as <see cref="SetSpeed"/>.
	/// </summary>
	public Task SetSubtitle(int index, bool announce = false)
	{
		NotifyActivity();
		var current = _subtitleIndex ?? -1;
		if (announce)
		{
			ShowToast(SubtitleNoticeFor(index, current));
		}

		if (index == current)
		{
			return Task.CompletedTask;
		}

		if (current >= 0)
		{
			_lastSubtitle = current; // 1.22: C goes back to what showed last, whoever turned it off (the menu's Off too)
		}

		_subtitleIndex = index;
		RebuildTrackChoices();
		return _send(Bridge.Commands.SetSubtitle, BridgeCommands.Index(index));
	}

	// what a key's subtitle change says: the track's label, or off (and, from a track marked forced, that the forced lines go too)
	private string SubtitleNoticeFor(int index, int from)
	{
		if (index >= 0)
		{
			return SubtitlesNotice(SubtitleChoices.FirstOrDefault(c => c.Index == index)?.Label ?? TrackLabels.Name(new TrackFacts(false)));
		}

		return _subtitleTracks.Any(t => t.Index == from && t.IsForced == true) ? SubtitlesOffForcedNotice : SubtitlesOffNotice;
	}

	/// <summary>
	/// An audio track's name, as the title's own page names it (<see cref="TrackLabels"/>): "English", "Japanese (5.1)",
	/// "English – Director's Commentary". Nixie 1.22: until 1.21 the player showed the server's display title, with the codec
	/// ("English - Dolby Digital - 5.1 - Default"), so one track had two names in the app.
	/// </summary>
	public static string AudioLabel(BridgeTrack track) => TrackLabels.Name(Facts(track, audio: true));

	/// <summary>A subtitle track's name, as <see cref="AudioLabel"/>: "English", "English (CC)", "Spanish (Forced)", "English – Signs &amp; Songs".</summary>
	public static string SubtitleLabel(BridgeTrack track) => TrackLabels.Name(Facts(track, audio: false));

	/// <summary>A menu's labels, each different from the others (<see cref="TrackLabels.Labels(IReadOnlyList{TrackFacts})"/>).</summary>
	public static IReadOnlyList<string> AudioLabels(IReadOnlyList<BridgeTrack> tracks) => TrackLabels.Labels([.. tracks.Select(t => Facts(t, audio: true))]);

	/// <summary>The subtitle menu's labels, without its Off.</summary>
	public static IReadOnlyList<string> SubtitleLabels(IReadOnlyList<BridgeTrack> tracks) => TrackLabels.Labels([.. tracks.Select(t => Facts(t, audio: false))]);

	// the stream's own title ("Commentary", "Signs & Songs") is the one a person wrote; the server's display title is codec words
	private static TrackFacts Facts(BridgeTrack track, bool audio) =>
		new(audio, track.Language, null, track.StreamTitle, track.Channels, track.IsForced == true, track.IsHearingImpaired == true, External: track.IsExternal);

	/// <summary>"eng" or "en" as the language's English name; the code itself when .NET does not know it.</summary>
	public static string LanguageName(string code)
	{
		try
		{
			var culture = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
				.FirstOrDefault(c => string.Equals(c.ThreeLetterISOLanguageName, code, StringComparison.OrdinalIgnoreCase)
					|| string.Equals(c.TwoLetterISOLanguageName, code, StringComparison.OrdinalIgnoreCase));
			return culture is null || string.IsNullOrEmpty(culture.Name) ? code : culture.EnglishName;
		}
		catch (CultureNotFoundException)
		{
			return code;
		}
	}

	// -- mouse wheel: volume -------------------------------------------------------------------------------------------

	/// <summary>How long the volume indicator stays after the last wheel notch.</summary>
	public static readonly TimeSpan VolumeIndicatorFor = TimeSpan.FromSeconds(1.5);

	/// <summary>One wheel notch, as Windows counts it (WHEEL_DELTA).</summary>
	public const int WheelNotch = 120;

	/// <summary>
	/// Seaglass 1.1.3: part of a notch (a smooth wheel's or a touchpad's) is kept this long for the next turn the same way;
	/// after it, or when the wheel turns the other way, it is dropped (a reversal never spends its first part undoing it).
	/// </summary>
	public static readonly TimeSpan WheelRemainderFor = TimeSpan.FromSeconds(1.5);

	private DateTimeOffset _volumeIndicatorUntil;
	private int _wheelRemainder;
	private DateTimeOffset _lastWheel;

	/// <summary>The brief volume indicator a wheel turn shows, also while the bars are hidden.</summary>
	[ObservableProperty]
	public partial bool VolumeIndicatorVisible { get; set; }

	partial void OnVolumeIndicatorVisibleChanged(bool value) => OnPropertyChanged(nameof(AnythingVisible));

	/// <summary>"Volume 45 %", or "Muted".</summary>
	public string VolumeText => IsMuted ? "Muted" : string.Create(CultureInfo.InvariantCulture, $"{Volume} %");

	/// <summary>How much of the indicator's bar is filled, 0 to 1: nothing while muted.</summary>
	public double VolumeFraction => IsMuted ? 0 : Math.Clamp(Volume, 0, 100) / 100.0;

	partial void OnVolumeChanged(int value)
	{
		OnPropertyChanged(nameof(VolumeText));
		OnPropertyChanged(nameof(VolumeFraction));
	}

	partial void OnIsMutedChanged(bool value)
	{
		OnPropertyChanged(nameof(VolumeText));
		OnPropertyChanged(nameof(VolumeFraction));
	}

	/// <summary>Shows the indicator for <see cref="VolumeIndicatorFor"/> more (the wheel, the volume keys and the mute key all do).</summary>
	private void ShowVolumeIndicator()
	{
		_volumeIndicatorUntil = _now() + VolumeIndicatorFor;
		ToastVisible = false;
		VolumeIndicatorVisible = true;
	}

	/// <summary>
	/// The mouse wheel turned over the video or the controls (<paramref name="delta"/> in Windows' units, 120 a notch, up
	/// positive): the volume goes up or down <see cref="Step"/> a notch, 0 to 100 (up never lowers one above 100), and the
	/// indicator shows. It never seeks and never scrolls anything; fine-grained wheels add up until they make a notch (the
	/// part left over is dropped when the wheel turns back or after <see cref="WheelRemainderFor"/>). It does not wake the
	/// bars: the indicator is enough, and the picture stays clear.
	/// </summary>
	public Task Wheel(int delta)
	{
		if (!WheelChangesVolume)
		{
			// turned off in Settings: the wheel does nothing over the player (it still never seeks)
			return Task.CompletedTask;
		}

		var now = _now();
		if (now - _lastWheel >= WheelRemainderFor || (delta != 0 && Math.Sign(delta) == -Math.Sign(_wheelRemainder)))
		{
			_wheelRemainder = 0;
		}

		_lastWheel = now;
		_wheelRemainder += delta;
		var notches = _wheelRemainder / WheelNotch;
		_wheelRemainder -= notches * WheelNotch;
		ShowVolumeIndicator();
		if (notches == 0)
		{
			return Task.CompletedTask;
		}

		return StepVolume(notches, wakeControls: false);
	}

	// -- subtitles keep clear of the bottom bar ------------------------------------------------------------------------

	/// <summary>
	/// The view measured its bottom bar: this share of the video's height. While the controls show, the backend keeps the
	/// subtitles above it (<c>set_controls</c>, docs/BRIDGE.md §4).
	/// </summary>
	public Task SetBottomBarFraction(double fraction)
	{
		_bottomBarFraction = double.IsFinite(fraction) ? Math.Clamp(fraction, 0, BridgeCommands.MaxSubtitleInset) : 0;
		return SendInsetIfChanged();
	}

	/// <summary>
	/// Tells the backend FluentFin draws the controls (and where the subtitles go), now and on every change after: the
	/// page calls it once its playback was taken. Before that nothing is sent (no backend may be running yet).
	/// </summary>
	public Task SendControls()
	{
		_announced = true;
		// the remembered text size goes with it: applied at every playback start
		var size = _send(Bridge.Commands.SetSubtitleSize, BridgeCommands.SubtitleSize(SubtitleSize));
		// 1.2.0: and this page's speed and delay (normal and none at its start), whatever mpv kept from the page before
		var speed = _send(Bridge.Commands.SetSpeed, BridgeCommands.Speed(Speed));
		var delay = _send(Bridge.Commands.SetSubtitleDelay, BridgeCommands.SubtitleDelay(SubtitleDelay, SubtitleScale));
		return Task.WhenAll(size, speed, delay, SendInsetIfChanged(force: true));
	}

	private Task SendInsetIfChanged(bool force = false)
	{
		if (!_announced)
		{
			return Task.CompletedTask;
		}

		var inset = BridgeCommands.RoundInset(ControlsVisible ? _bottomBarFraction : 0);
		if (!force && _sentInset == inset)
		{
			return Task.CompletedTask;
		}

		_sentInset = inset;
		return _send(Bridge.Commands.SetControls, BridgeCommands.Controls(ui: true, inset));
	}

	// -- keyboard -------------------------------------------------------------------------------------------------------

	/// <summary>
	/// A key pressed over the player (the page or the controls window). True when it is one of the player's keys and was
	/// handled. The whole map is in docs/SHORTCUTS.md (and <see cref="Shortcuts.ShortcutCatalog"/>): Space/K play-pause,
	/// Left/Right 5 s (Ctrl: 10 s, Shift: 30 s), J/L 10 s, digits and Home seek, Up/Down volume, M mute, C/V subtitles, B audio,
	/// F/F11 full screen, Shift+N/Shift+P next/previous, S skips the segment on offer, [ and ] the speed (Backspace normal),
	/// Z and X the subtitle delay, Esc.
	/// </summary>
	public bool HandleKey(int virtualKey, bool control = false, bool shift = false, bool alt = false)
	{
		if (ActionFor(virtualKey, control, shift, alt) is not { } action)
		{
			return false;
		}

		_ = RunKey(action);
		return true;
	}

	/// <summary>Nixie 1.3.1: an action the page's key router chose (<see cref="PlayerKeyRouter"/>): the controls show and it is done.</summary>
	public Task RunKey(MpvControlsAction action) => RunKey(action, gamepad: false);

	/// <summary>Nixie 1.12.4: the same, from a gamepad's button when <paramref name="gamepad"/> (the log says which).</summary>
	public Task RunKey(MpvControlsAction action, bool gamepad)
	{
		NotifyActivity();
		return action == MpvControlsAction.TogglePause ? TogglePause(gamepad ? PlayPauseSource.Gamepad : PlayPauseSource.Key) : Run(action);
	}

	/// <summary>
	/// Nixie 1.3.1: a theme's own panel over the player (Cinematic's tabs panel) listens and closes when asked
	/// (<see cref="ClosePanels"/>), marking the request handled.
	/// </summary>
	public event EventHandler<System.ComponentModel.HandledEventArgs>? ClosePanelsRequested;

	/// <summary>
	/// Escape, before the page's own rule (leave full screen; in a window, show the controls). Nixie 1.6: one thing per press,
	/// the innermost first (docs/SHORTCUTS.md, Esc): an open menu or flyout, then the Playback stats panel, then a theme's open
	/// panel (Cinematic's tabs panel), and only when none of those is open is "Skip this every episode?" answered Not now, so
	/// Escape never answers the question while a panel the viewer is looking at is open. True when this press was taken here;
	/// false when nothing was open (the page's own Escape goes on).
	/// </summary>
	public bool ClosePanels()
	{
		// 1.6 integration: an open menu or flyout (Audio and subtitles, Quality, volume, speed, chapters, the skip mark sheet)
		// closes itself on Escape; should the press reach here as well, nothing under the menu answers it. Not _menusOpen:
		// Cinematic's panel holds the bars through it, and is the third rung (the keys matrix caught Esc dead under it)
		if (_flyoutsOpen > 0)
		{
			return true;
		}

		// 1.21: the mini player hides every panel and the question below: a press there never closes or answers one unseen
		if (IsMini)
		{
			return false;
		}

		// 1.6 player: the Playback stats panel
		if (IsStatsOpen)
		{
			SetStatsOpen(false);
			return true;
		}
		// end 1.6 player

		// 1.21: the Subtitle tools, which share its place
		if (IsSubtitleToolsOpen)
		{
			SetSubtitleToolsOpen(false);
			return true;
		}

		var request = new System.ComponentModel.HandledEventArgs();
		ClosePanelsRequested?.Invoke(this, request);
		if (request.Handled)
		{
			return true;
		}

		// 1.6 skip: "Skip this every episode?" is answered Not now, last of all (1.6 integration: after the panels)
		return DismissSuggestion();
	}

	public Task Run(MpvControlsAction action)
	{
		switch (action)
		{
			case MpvControlsAction.TogglePause: return TogglePause();
			case MpvControlsAction.SeekBack: return SeekBy(-SmallSeekSeconds);
			case MpvControlsAction.SeekForward: return SeekBy(SmallSeekSeconds);
			case MpvControlsAction.SeekBackLong: return SeekBy(-LargeSeekSeconds);
			case MpvControlsAction.SeekForwardLong: return SeekBy(LargeSeekSeconds);
			case MpvControlsAction.VolumeUp: return StepVolume(1, wakeControls: true);
			case MpvControlsAction.VolumeDown: return StepVolume(-1, wakeControls: true);
			case MpvControlsAction.ToggleMute: return ToggleMute();
			case MpvControlsAction.ToggleFullScreen: ToggleFullScreen(); return Task.CompletedTask;
			case MpvControlsAction.ToggleMiniPlayer: ToggleMini(); return Task.CompletedTask;
			case MpvControlsAction.CycleMiniSize: SizeMini(0); return Task.CompletedTask;
			case MpvControlsAction.MiniSizeUp: SizeMini(1); return Task.CompletedTask;
			case MpvControlsAction.MiniSizeDown: SizeMini(-1); return Task.CompletedTask;
			case MpvControlsAction.Escape: Escape?.Invoke(); return Task.CompletedTask;
			case MpvControlsAction.Next: return Next();
			case MpvControlsAction.Previous: return Previous();
			case MpvControlsAction.SkipSegment: return SkipSegment();
			case MpvControlsAction.SeekBackFar: return SeekBy(-SkipForwardSeconds);
			case MpvControlsAction.SeekForwardFar: return SeekBy(SkipForwardSeconds);
			case MpvControlsAction.SeekStart: return SeekToPercent(0);
			case MpvControlsAction.ToggleSubtitles: return ToggleSubtitles();
			case MpvControlsAction.CycleSubtitles: return CycleSubtitles();
			case MpvControlsAction.CycleAudio: return CycleAudio();
			case MpvControlsAction.SpeedDown: return SetSpeed(PlaybackSpeeds.Slower(Speed), announce: true);
			case MpvControlsAction.SpeedUp: return SetSpeed(PlaybackSpeeds.Faster(Speed), announce: true);
			case MpvControlsAction.SpeedNormal: return SetSpeed(PlaybackSpeeds.Normal, announce: true);
			case MpvControlsAction.SubtitleEarlier: return StepSubtitleDelay(-1, announce: true);
			case MpvControlsAction.SubtitleLater: return StepSubtitleDelay(1, announce: true);
			case MpvControlsAction.SubtitleEarlierSecond: return StepSubtitleDelay(-SubtitleDelays.CoarseSteps, announce: true); // 1.22 (timing)
			case MpvControlsAction.SubtitleLaterSecond: return StepSubtitleDelay(SubtitleDelays.CoarseSteps, announce: true);
			case >= MpvControlsAction.Percent0 and <= MpvControlsAction.Percent9: return SeekToPercent(PercentOf(action));
			case MpvControlsAction.MarkSkipPart: OpenSkipSheet(); return Task.CompletedTask; // 1.6 skip
			case MpvControlsAction.TogglePlaybackStats: ToggleStats(); return Task.CompletedTask; // 1.6 player
			case MpvControlsAction.WatchTogether: return Social.WatchTogetherViewModel.ShowScreen?.Invoke() ?? Task.CompletedTask; // 1.19 (social)
			default: return Task.CompletedTask;
		}
	}

	/// <summary>Win32 virtual-key codes (the values of Windows.System.VirtualKey).</summary>
	public static class Keys
	{
		public const int Enter = 0x0D, Escape = 0x1B, Space = 0x20, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28;
		public const int Home = 0x24, D0 = 0x30, D9 = 0x39, Numpad0 = 0x60, Numpad9 = 0x69;
		public const int B = 0x42, C = 0x43, V = 0x56, F11 = 0x7A;
		public const int F = 0x46, J = 0x4A, K = 0x4B, L = 0x4C, M = 0x4D, N = 0x4E, P = 0x50, S = 0x53, T = 0x54;
		/// <summary>Nixie 1.21: Ctrl+Plus and Ctrl+Minus (the main and the number pad's keys): the mini player's size, a step.</summary>
		public const int OemPlus = 0xBB, OemMinus = 0xBD, NumpadAdd = 0x6B, NumpadSubtract = 0x6D;
		public const int MediaNext = 0xB0, MediaPrevious = 0xB1, MediaPlayPause = 0xB3;
		/// <summary>1.2.0: Backspace, Z, X, and the "[" and "]" keys (VK_OEM_4, VK_OEM_6 on a US layout): mpv's own keys for them.</summary>
		public const int Back = 0x08, X = 0x58, Z = 0x5A, OpenBracket = 0xDB, CloseBracket = 0xDD;
		/// <summary>1.6 player: I, the Playback stats (mpv's own stats key).</summary>
		public const int I = 0x49, W = 0x57;
		/// <summary>Nixie 1.12.3: a gamepad's shoulders and triggers (WinUI hands them on as themselves).</summary>
		public const int GamepadRightShoulder = 0xC7, GamepadLeftShoulder = 0xC8, GamepadLeftTrigger = 0xC9, GamepadRightTrigger = 0xCA;
		/// <summary>Nixie 1.22: a gamepad's X (VK_GAMEPAD_X), in the player the subtitles on or off, as C.</summary>
		public const int GamepadX = 0xC5;
	}

	/// <summary>The key map (pure): which action a key and its modifiers mean, null for none of the player's.</summary>
	public static MpvControlsAction? ActionFor(int virtualKey, bool control, bool shift, bool alt)
	{
		if (alt)
		{
			// 1.2.0 (the interaction audit, item 17): Alt+Enter is full screen, as in the classic Windows players; nothing else with Alt
			return virtualKey == Keys.Enter && !control && !shift ? MpvControlsAction.ToggleFullScreen : null;
		}

		return virtualKey switch
		{
			Keys.Space or Keys.K or Keys.MediaPlayPause when !control && !shift => MpvControlsAction.TogglePause,
			// the bar's -10 s is J and Ctrl+Left, its +10 s L and Ctrl+Right; Shift+Left and Shift+Right are 30 s
			Keys.Left when shift => control ? null : MpvControlsAction.SeekBackFar,
			Keys.Right when shift => control ? null : MpvControlsAction.SeekForwardFar,
			Keys.Left => control ? MpvControlsAction.SeekBackLong : MpvControlsAction.SeekBack,
			Keys.Right => control ? MpvControlsAction.SeekForwardLong : MpvControlsAction.SeekForward,
			Keys.Home when !control && !shift => MpvControlsAction.SeekStart,
			>= Keys.D0 and <= Keys.D9 when !control && !shift => MpvControlsAction.Percent0 + (virtualKey - Keys.D0),
			>= Keys.Numpad0 and <= Keys.Numpad9 when !control && !shift => MpvControlsAction.Percent0 + (virtualKey - Keys.Numpad0),
			Keys.C when !control && !shift => MpvControlsAction.ToggleSubtitles,
			Keys.V when !control && !shift => MpvControlsAction.CycleSubtitles,
			Keys.B when !control && !shift => MpvControlsAction.CycleAudio,
			Keys.J when !control && !shift => MpvControlsAction.SeekBackLong,
			Keys.L when !control && !shift => MpvControlsAction.SeekForwardLong,
			Keys.Up when !control && !shift => MpvControlsAction.VolumeUp,
			Keys.Down when !control && !shift => MpvControlsAction.VolumeDown,
			Keys.M when !control && !shift => MpvControlsAction.ToggleMute,
			Keys.F when !control && !shift => MpvControlsAction.ToggleFullScreen,
			Keys.F11 when !control && !shift => MpvControlsAction.ToggleFullScreen,
			// Nixie 1.18: P, the mini player (Shift+P is Previous)
			Keys.P when !control && !shift => MpvControlsAction.ToggleMiniPlayer,
			// Nixie 1.21: the mini player's size (S is Skip, so T): the next size; Ctrl+Plus and Ctrl+Minus a step (nothing outside the mini player)
			Keys.T when !control && !shift => MpvControlsAction.CycleMiniSize,
			Keys.OemPlus or Keys.NumpadAdd when control => MpvControlsAction.MiniSizeUp,
			Keys.OemMinus or Keys.NumpadSubtract when control => MpvControlsAction.MiniSizeDown,
			// the backend's own key for its Skip (docs/BRIDGE.md §4 skip_segment); nothing on offer, nothing is sent
			Keys.S when !control && !shift => MpvControlsAction.SkipSegment,
			// 1.6 skip: Shift+S, skip a part in every episode of the show (the mark sheet)
			Keys.S when shift && !control => MpvControlsAction.MarkSkipPart,
			Keys.N when shift && !control => MpvControlsAction.Next,
			Keys.P when shift && !control => MpvControlsAction.Previous,
			Keys.MediaNext => MpvControlsAction.Next,
			Keys.MediaPrevious => MpvControlsAction.Previous,
			Keys.Escape when !control && !shift => MpvControlsAction.Escape,
			// 1.2.0: mpv's own keys for the speed and the subtitle delay, so they are the same in mpv's controls
			Keys.OpenBracket when !control && !shift => MpvControlsAction.SpeedDown,
			Keys.CloseBracket when !control && !shift => MpvControlsAction.SpeedUp,
			Keys.Back when !control && !shift => MpvControlsAction.SpeedNormal,
			Keys.Z when !control && !shift => MpvControlsAction.SubtitleEarlier,
			Keys.X when !control && !shift => MpvControlsAction.SubtitleLater,
			// Nixie 1.22 (timing): with Shift, the same move a whole second (as Shift makes a seek bigger)
			Keys.Z when shift && !control => MpvControlsAction.SubtitleEarlierSecond,
			Keys.X when shift && !control => MpvControlsAction.SubtitleLaterSecond,
			Keys.I when !control && !shift => MpvControlsAction.TogglePlaybackStats, // 1.6 player
			Keys.W when !control && !shift => MpvControlsAction.WatchTogether, // 1.19 (social)
			// Nixie 1.12.3 (the window hunt's W-M3): the D-pad moves on the bars now (PlayerKeyRouter.BarPad), so a gamepad seeks with
			// its shoulders (10 s, as J and L) and changes the volume with its triggers
			Keys.GamepadLeftShoulder when !control && !shift => MpvControlsAction.SeekBackLong,
			Keys.GamepadRightShoulder when !control && !shift => MpvControlsAction.SeekForwardLong,
			Keys.GamepadLeftTrigger when !control && !shift => MpvControlsAction.VolumeDown,
			Keys.GamepadRightTrigger when !control && !shift => MpvControlsAction.VolumeUp,
			// Nixie 1.22: a gamepad's X is C, the same action (it took 14 presses through the menu); never in a menu or list
			// (PlayerKeyRouter.Route), and outside the player X stays a notice's Undo (UndoNotices)
			Keys.GamepadX when !control && !shift => MpvControlsAction.ToggleSubtitles,
			_ => null,
		};
	}

	// -- text -----------------------------------------------------------------------------------------------------------

	/// <summary>"1:02:03", or "4:05" under an hour.</summary>
	public static string FormatTime(TimeSpan value)
	{
		if (value < TimeSpan.Zero)
		{
			value = TimeSpan.Zero;
		}

		return value.TotalHours >= 1
			? string.Create(CultureInfo.InvariantCulture, $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}")
			: string.Create(CultureInfo.InvariantCulture, $"{value.Minutes}:{value.Seconds:00}");
	}

	/// <summary>
	/// The title line: an episode is its series, then "S6 E4 · Episode title" (the episode's name left out when it is empty
	/// or only repeats the series); anything else is its own name. 1.2.0 merge: the number is ItemLabels.EpisodeCode's, the
	/// one format the app writes ("S6 E4"; it was "S6E4" here).
	/// </summary>
	public static (string Title, string Subtitle) FormatTitle(BridgeItem item)
	{
		var name = item.Name?.Trim() ?? "";
		if (item.Type != "Episode" || string.IsNullOrWhiteSpace(item.SeriesName))
		{
			return (name, "");
		}

		var series = item.SeriesName.Trim();
		var number = ItemLabels.EpisodeCode(item.SeasonNumber, item.EpisodeNumber);
		var episodeName = name.Length == 0 || string.Equals(name, series, StringComparison.OrdinalIgnoreCase) ? "" : name;
		var subtitle = (number, episodeName) switch
		{
			("", "") => "",
			("", _) => episodeName,
			(_, "") => number,
			_ => $"{number} · {episodeName}",
		};
		return (series, subtitle);
	}
}
