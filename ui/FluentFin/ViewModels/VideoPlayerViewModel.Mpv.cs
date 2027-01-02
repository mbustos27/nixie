using System.Diagnostics;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Converters;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace FluentFin.ViewModels;

/// <summary>
/// The player page with the mpv player: the backend does PlaybackInfo, the stream, track defaults and every report to
/// the server (docs/BRIDGE.md §6), so none of FluentFin's own playback code runs here — no GetMediaUrl, no
/// Playing/Progress/Stop reports, no segments, no SyncPlay. This side asks for playback, forwards remote control,
/// handles fullscreen requests and leaves the page when playback ends.
/// </summary>
public partial class VideoPlayerViewModel
{
	/// <summary>1.10.0: the player's words when the backend's error said none (before: "MPV: " and nothing).</summary>
	public const string CouldNotPlay = "This couldn't be played.";

	public const string PlaybackStopped = "Playback stopped: the player couldn't go on.";

	public const string NotDoneGoesOn = "Something couldn't be done; playback goes on.";

	private readonly CompositeDisposable _mpvDisposables = [];
	private long _mpvGeneration;
	private bool _mpvSawPlayback;
	private bool _mpvLeaving;
	private readonly object _leaveLock = new();
	private string? _mpvLastEndReason;
	private string? _mpvLastError;
	private bool _mpvReachedPlay; // Nixie 1.9.1 (leftovers): a Playing or Paused state came: the "opening" state alone is not a playback
	private string? _mpvStartFailureText; // the message a failed start showed (dismissed when something plays)
	private string? _mpvStateItem; // the item the last active state was for
	private bool _mpvStartFailed; // Nixie 1.9.1 (silo): an error came before anything played

	/// <summary>The app's own controls were chosen but cannot be had on this PC: this page plays with mpv's (1.2.0).</summary>
	private bool _mpvControlsFellBack;

	/// <summary>
	/// 1.2.0: the user's "play the next episode automatically" (Jellyfin's EnableNextEpisodeAutoPlay, Settings > Playback): sent
	/// to the backend before every play (<c>set_auto_play</c>, either controls mode) and the controls' countdown. Tests replace it.
	/// </summary>
	internal Func<bool> PlaysNextItem { get; set; } = FluentFin.Core.Settings.PlaybackPreferences.PlaysNextItem;

	/// <summary>
	/// Nixie 1.22: Silo asks for the signed-in profile's PIN again (<see cref="Core.Services.SiloClient.PinNeeded"/>); null when it
	/// doesn't, and on every other sign-in. Tests replace it.
	/// </summary>
	internal Func<Core.Services.SiloProofRefusal?> PinNeeded { get; set; } = () => siloClient?.PinNeeded;

	/// <summary>1.12.3 play: the profile's Subtitles mode, sent with each play (the backend's kept track choices). Tests replace it.</summary>
	internal Func<string?> SubtitleModeName { get; set; } = FluentFin.Core.Settings.PlaybackPreferences.SubtitleModeName;
	private bool _mpvFocused;

	/// <summary>The items this page asked for (null = any, the self-test): states of other items are not this page's playback.</summary>
	private HashSet<string>? _mpvItems;

	/// <summary>1.10 silo (B3): Silo's own markers for this page's items, on a Silo server with a kept native session; null otherwise.</summary>
	private SiloMarkerFeed? _siloFeed;

	/// <summary>1.10 silo (B3; the review's Minor 6): a save to Silo in flight stops when this page is left. Nixie 1.14: so does the
	/// queue's second ask for a series' episodes (MpvQueue.StartAsync).</summary>
	private CancellationTokenSource _siloSaves = new();

	/// <summary>The page shows the mpv video area instead of FluentFin's own player.</summary>
	[ObservableProperty]
	public partial bool IsMpv { get; set; }

	/// <summary>The video window is shown over the video area (hidden while nothing plays, so messages there can be read).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsMpvStartScreenVisible))]
	[NotifyCanExecuteChangedFor(nameof(LeaveMpvCommand))]
	public partial bool IsMpvVideoVisible { get; set; }

	/// <summary>
	/// fluentfin-mpv: the loading screen (and its Cancel / Go back) is there only while the video is not: under mpv's window
	/// it would still hold the keyboard, take Space or Enter as a click and be read out by Narrator. Nixie 1.12.2 (the black
	/// player page): with Nixie's controls the video is XAML's (no window on top), so the screen stays over it while the start
	/// is under way (<see cref="IsMpvStarting"/>), until the item plays or the start fails: before, the page was black from the
	/// backend's taking the play until its answer, for seconds on a busy PC.
	/// </summary>
	public bool IsMpvStartScreenVisible => !IsMpvVideoVisible || (IsMpvStarting && UsesFluentFinControls);

	/// <summary>Nixie 1.12.2: this page's item played (a Playing or Paused state came); the loading screen never comes back after.</summary>
	private bool _mpvPagePlayed;

	/// <summary>Nixie 1.12.2: the loading screen stays over the video while the start is under way (Nixie's controls, nothing played yet).</summary>
	private bool WaitsOverTheVideo => UsesFluentFinControls && !_mpvPagePlayed;

	/// <summary>Shown in the bar above the video area.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasMpvMessage))]
	public partial string? MpvMessage { get; set; }

	/// <summary>
	/// fluentfin-mpv: the message bar is open. A bool for its binding: x:Bind does not call a function whose argument is null,
	/// so a bar opened by a function of the text stayed open, and empty, once the text was gone.
	/// </summary>
	public bool HasMpvMessage => !string.IsNullOrEmpty(MpvMessage);

	[ObservableProperty]
	public partial bool MpvMessageIsError { get; set; }

	/// <summary>
	/// 1.5.1 fixes (BH-150-M2): the message says the server no longer takes this sign-in (the backend's connect or play was
	/// refused, and the app's own check agreed): its bar has Sign in again.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasMpvAction), nameof(MpvActionText))]
	public partial bool MpvSignInNeeded { get; set; }

	/// <summary>
	/// Nixie 1.22: the message says a play couldn't start because Silo asks for the profile's PIN again: its bar has Enter PIN (nothing
	/// plays, so the prompt can open here). Never set while a video plays: that is a notice, with no button.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasMpvAction), nameof(MpvActionText))]
	public partial bool MpvPinNeeded { get; set; }

	/// <summary>Nixie 1.22: the message bar's one button shows: Sign in again, or Enter PIN.</summary>
	public bool HasMpvAction => MpvSignInNeeded || MpvPinNeeded;

	/// <summary>Nixie 1.22: the message bar's button's words (and its Narrator name).</summary>
	public string MpvActionText => MpvPinNeeded ? Core.Services.SiloPinWords.EnterPinButton : Core.SignInState.ButtonText;

	/// <summary>Nixie 1.22: opens the PIN prompt for the profile in use (the app's one gate). Tests replace it.</summary>
	internal Func<Task<Core.Services.SiloPinAnswer>> AskPin { get; set; } = () => App.GetService<Core.Services.SiloPinGate>().AskNowAsync();

	/// <summary>Nixie 1.22: the message bar's button: Enter PIN when the PIN is what is needed, else Sign in again.</summary>
	[CommunityToolkit.Mvvm.Input.RelayCommand]
	private async Task MpvMessageAction()
	{
		if (!MpvPinNeeded)
		{
			await SignInAgainFromMpv();
			return;
		}

		if (await AskPin() == Core.Services.SiloPinAnswer.Renewed && !_mpvLeaving)
		{
			// the PIN's new proof is in use: back to the page play was pressed on, to play it again (as Sign in again does)
			DismissMpvMessage();
			_ = GoBack?.Invoke() ?? navigationService.GoBack();
		}
	}

	/// <summary>Nixie 1.22: a play that couldn't start because Silo asks for the profile's PIN again: the words, with Enter PIN.</summary>
	private void ShowMpvPinNeeded(Core.Services.SiloProofRefusal pin)
	{
		ShowMpvMessage(Core.Services.SiloPinWords.BeforePlaying(pin.ProfileName), isError: true);
		MpvPinNeeded = true;
	}

	/// <summary>
	/// A brief message while the video plays on (a non-fatal error once playback runs, such as a track or quality change the
	/// backend could not apply, docs/BRIDGE.md §5): shown above the video area, gone after <see cref="MpvNoticeDuration"/>
	/// or when dismissed (<see cref="DismissMpvNotice"/>). Playback is not touched.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasMpvNotice))]
	public partial string? MpvNotice { get; set; }

	/// <summary>fluentfin-mpv: the notice bar is open (as <see cref="HasMpvMessage"/>: it closes when the notice goes).</summary>
	public bool HasMpvNotice => !string.IsNullOrEmpty(MpvNotice);

	/// <summary>How long <see cref="MpvNotice"/> stays up (a newer notice starts the time again).</summary>
	public TimeSpan MpvNoticeDuration { get; set; } = TimeSpan.FromSeconds(8);

	/// <summary>Waits <see cref="MpvNoticeDuration"/> (tests replace it).</summary>
	internal Func<TimeSpan, Task> MpvNoticeDelay { get; set; } = wait => Task.Delay(wait);

	/// <summary>Counts notices shown and dismissed: a notice hides itself only if it is still the one it showed.</summary>
	private int _mpvNotices;

	// 1.12.3 play: the backend reopens a stream that went silent (docs/BRIDGE.md §5 `reconnecting`): a short note each time,
	// and after the third the backend's stream_lost words, kept until closed, replaced or playback moves on by itself
	/// <summary>1.12.3 play: the note for the first reopen in a row.</summary>
	internal const string ReconnectingText = "The stream stopped. Reconnecting…";

	/// <summary>1.12.3 play: the stream_lost words when the backend sends none.</summary>
	internal const string StreamLostText = "The stream stopped, and opening it again didn't bring it back. Check this PC's connection, then play it again.";

	/// <summary>1.12.3 play: playback moves on: this many position events in a row (about 2 s of playing at the backend's 0.45 s), each a little later than the one before.</summary>
	private const int MovedOnSteps = 4;

	/// <summary>1.12.3 play: a step longer than this is a seek, not playback moving.</summary>
	private static readonly long MaxPlayStepTicks = TimeSpan.FromSeconds(5).Ticks;

	private string? _mpvReconnectNote;
	private string? _mpvStreamLostWords;
	private long? _mpvLastPositionTicks;
	private int _mpvPlaySteps;
	// end 1.12.3 play

	/// <summary>
	/// fluentfin-mpv player controls: FluentFin draws the controls over an mpv inside FluentFin (Settings, Player controls:
	/// FluentFin, and libmpv is there), decided when the page opens. Otherwise mpv's own controls in its own window.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsMpvStartScreenVisible))]
	[NotifyCanExecuteChangedFor(nameof(LeaveMpvCommand))]
	public partial bool UsesFluentFinControls { get; set; }

	/// <summary>fluentfin-mpv player controls: the controls' state and actions while <see cref="UsesFluentFinControls"/>.</summary>
	[ObservableProperty]
	public partial MpvControlsViewModel? MpvControls { get; set; }

	/// <summary>Whether FluentFin's controls are chosen and can be had (tests replace it). Null whyNot: not chosen, or fine. Null: the real choice.</summary>
	internal Func<(bool Use, string? WhyNot)>? FluentFinControlsChoice { get; set; }

	/// <summary>Why libmpv cannot be used, null when it can: the real probe of the libmpv next to FluentFin (tests probe another file).</summary>
	internal Func<string?> LibmpvUnavailable { get; set; } = FluentFin.Mpv.Libmpv.Unavailable;

	/// <summary>Home's probe of libmpv, under way or done (tests give a slow one); never faults.</summary>
	internal Func<Task> LibmpvProbe { get; set; } = FluentFin.Controls.PlayIntent.Probe;

	/// <summary>1.26.1: see <see cref="FirstControlsTurn"/> (tests give a slow one).</summary>
	internal Func<Task> ControlsTurn { get; set; } = FirstControlsTurn;

	private static bool s_controlsMade;

	/// <summary>
	/// 1.26.1: a run's first player page and then its first controls are each read and compiled then, 150 and 75 ms of the
	/// window's thread, one after the other. Before the first controls the window takes what waits for it and draws the page.
	/// </summary>
	private static Task FirstControlsTurn()
	{
		if (s_controlsMade || SynchronizationContext.Current is not Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext
			|| Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread() is not { } queue)
		{
			return Task.CompletedTask;
		}

		s_controlsMade = true;
		var turn = new TaskCompletionSource();
		return queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, turn.SetResult) ? turn.Task : Task.CompletedTask;
	}

	/// <summary>The same answer the video surface gives the backend at connect (<see cref="FluentFin.Mpv.MpvVideoSurfaceChoice"/>).</summary>
	private (bool Use, string? WhyNot) ChooseControls()
	{
		if (FluentFinControlsChoice is { } choice)
		{
			return choice();
		}

		var use = FluentFin.Mpv.MpvVideoSurfaceChoice.UsesFluentFinControls(settings, LibmpvUnavailable, out var whyNot);
		return (use, whyNot);
	}

	/// <summary>This page's play was taken by the backend: item, track and position events are its own from here.</summary>
	private bool _mpvPlayAccepted;

	/// <summary>Shown in the video area while the video window is hidden.</summary>
	[ObservableProperty]
	public partial string MpvStatusText { get; set; } = "";

	/// <summary>
	/// fluentfin-mpv: the start is under way (queue, backend, connect, play): the page shows its loading screen with
	/// <see cref="MpvStatusText"/> as the step and a Cancel (docs/research/ux-review.md V10). False once the backend took the
	/// play (mpv's window covers the area from then on), when the start fails, and when the page is left. Nixie 1.12.2: with
	/// Nixie's controls, false only once the item plays (<see cref="IsMpvStartScreenVisible"/>).
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(MpvLeaveText))]
	[NotifyPropertyChangedFor(nameof(IsMpvStartScreenVisible))]
	[NotifyCanExecuteChangedFor(nameof(LeaveMpvCommand))]
	public partial bool IsMpvStarting { get; set; }

	/// <summary>What is being started, as the loading screen names it (empty when not known, e.g. a remote play).</summary>
	[ObservableProperty]
	public partial string MpvStartingTitle { get; set; } = "";

	/// <summary>Under the title: "S1:E4 - Episode" for an episode, the year for a movie.</summary>
	[ObservableProperty]
	public partial string MpvStartingSubtitle { get; set; } = "";

	/// <summary>The item the loading screen takes its backdrop from (null: none).</summary>
	[ObservableProperty]
	public partial BaseItemDto? MpvStartingItem { get; set; }

	/// <summary>The loading screen's button: Cancel while starting, Go back once it has stopped (an error, a crash).</summary>
	public string MpvLeaveText => IsMpvStarting ? "Cancel" : "Go back";

	/// <summary>Set by the page: full screen on/off the way the other players do it (presenter, title bar; the pane is PlayerChrome's).</summary>
	public Action<bool>? SetFullScreen { get; set; }

	/// <summary>Nixie 1.18: set by the page: the mini player on or off (the window's presenter).</summary>
	public Action<bool>? SetMini { get; set; }

	/// <summary>Nixie 1.21: set by the page: the mini player's size changes (0: the next size; otherwise steps bigger or smaller).</summary>
	public Action<int>? SetMiniSize { get; set; }

	/// <summary>Nixie 1.18: set by the page: the window is the mini player now (the next episode's controls start in it).</summary>
	public Func<bool>? IsMiniNow { get; set; }

	/// <summary>Set by the page: whether the window is full screen now (its presenter).</summary>
	public Func<bool>? IsFullScreen { get; set; }

	/// <summary>Set by the page: hands the keyboard to mpv once it plays.</summary>
	public Action? FocusVideo { get; set; }

	/// <summary>
	/// Set by the page: goes back with the navigation service of the frame the page is on (the self-test's page sits on the
	/// window's root frame, not the shell's). False when there is nothing to go back to. Unset: the shell's service.
	/// </summary>
	public Func<bool>? GoBack { get; set; }

	internal long MpvGeneration => _mpvGeneration;

	/// <summary>Nixie 1.13 (start): the last play's hand-over of the rest of its queue (<c>set_queue</c>), for the tests; never faults.</summary>
	internal Task RestOfQueueHandedOver { get; private set; } = Task.CompletedTask;

	/// <summary>Takes over OnNavigatedTo when the mpv player is selected (or for the self-test). False = not mpv.</summary>
	private async Task<bool> OnNavigatedToMpv(object parameter)
	{
		if (parameter is not MpvSelfTestRequest && MediaPlayerType != MediaPlayerType.Mpv)
		{
			return false;
		}

		MediaPlayerType = MediaPlayerType.Mpv;
		IsMpv = true;
		_mpvReachedPlay = false; // 1.9.1 leftovers: a new play (this page) starts with no failure and no playback behind it
		_mpvPagePlayed = false; // 1.12.2
		_mpvStartFailed = false;
		_mpvStartFailureText = null;
		_mpvStateItem = null;
		ShowStarting(parameter);
		// until this page's play is known, every active state belongs to the page before (null = any: the self-test only)
		_mpvItems = parameter is MpvSelfTestRequest ? null : new HashSet<string>(StringComparer.Ordinal);
		var generation = _mpvGeneration = mpvPlayback.Begin("a player page opened");
		// play start (124, review m1): a Play in Home's first second finds libmpv still being probed on the thread pool. The
		// choice below reads that same answer and would block this thread until it is in: wait for it without blocking. The
		// start screen is up already; a page left meanwhile does nothing more
		var probe = LibmpvProbe();
		if (!probe.IsCompleted)
		{
			var waited = Stopwatch.StartNew();
			if (parameter is not MpvSelfTestRequest)
			{
				FluentFin.Controls.PlayIntent.Say(); // the backend's start runs beside this wait too
			}

			try
			{
				await probe;
			}
			catch (Exception)
			{
				// it never faults; if it did, the choice below asks itself
			}

			logger.LogInformation("[perf] the player page waited {Ms} ms for Home's probe of libmpv, off the UI thread", waited.ElapsedMilliseconds);
			if (_mpvLeaving || !mpvPlayback.IsCurrent(generation))
			{
				return true;
			}
		}

		// fluentfin-mpv player controls: the same answer the video surface gives the backend at connect
		var (useFluentFinControls, whyNot) = ChooseControls();
		if (useFluentFinControls && ControlsTurn() is { IsCompleted: false } turn)
		{
			if (parameter is not MpvSelfTestRequest)
			{
				FluentFin.Controls.PlayIntent.Say(); // as above: the backend's start runs beside it
			}

			await turn;
			if (_mpvLeaving || !mpvPlayback.IsCurrent(generation))
			{
				return true;
			}
		}

		UsesFluentFinControls = useFluentFinControls;
		_siloFeed = parameter is MpvSelfTestRequest ? null : CreateSiloFeed(generation); // 1.10 silo (B3)
		if (_siloSaves.IsCancellationRequested)
		{
			_siloSaves = new(); // a page played again after a leave
		}
		MpvControls = useFluentFinControls ? CreateMpvControls(generation) : null;
		_mpvControlsFellBack = whyNot is not null;
		if (whyNot is not null)
		{
			// 1.2.0: the app's name, not upstream's
			ShowMpvNotice($"Nixie's player controls can't be used here ({whyNot}), so mpv's controls are used.");
		}
		logger.LogInformation("Player page opened with the mpv player (generation {Generation}): {Request}", generation, DescribeMpvParameter(parameter));
		if (parameter is not MpvSelfTestRequest)
		{
			// play start (124): a cold Play (no item page before it, nothing started ahead from Home): the backend's start begins
			// now, while this page reads what it plays, not after that read. Nothing when it is started already
			FluentFin.Controls.PlayIntent.Say();
		}
		SubscribeMpv(generation);
		var opened = Stopwatch.StartNew();
		MpvStartStep? step = null;
		void OnStep(MpvStartStep next)
		{
			step = next;
			if (!_mpvLeaving)
			{
				MpvStatusText = StepText(next);
			}
		}

		try
		{
			switch (parameter)
			{
				case MpvSelfTestRequest selfTest:
					if (await mpvPlayback.PlayFileAsync(generation, selfTest, IsFullScreen?.Invoke() ?? false, onStep: OnStep, controls: ControlsCommand()))
					{
						OnMpvPlayAccepted();
					}
					return true;

			}

			// Nixie 1.19 (social, Watch together, Beta): a SyncPlay group's queue plays its item here (VideoPlayerViewModel.Watch.cs)
			if (parameter is PlayQueueUpdate queued)
			{
				if (await SyncPlayItem(queued) is not { Id: not null } queuedItem)
				{
					ShowMpvMessage("Nothing to play.", isError: false);
					return true;
				}

				parameter = queuedItem;
			}

			BridgePlayRequest? request = null;
			Task<MpvQueueRest>? rest = null; // 1.13 start: the rest of an episode's queue, read beside its play
			if (parameter is BridgePlayRequest remote)
			{
				request = remote;
				rest = _lockRest is { } reading ? RestOfListAsync(reading) : null; // 1.26.1
			}
			else if (parameter is QueuePlayRequest queue)
			{
				request = queue.Queue; // 1.5 qacheck: a playlist's queue, built by its page
			}
			else if (parameter is BaseItemDto { Id: not null } or PlaybackRequest { Dto.Id: not null })
			{
				OnStep(MpvStartStep.LoadingQueue);
				var start = parameter is PlaybackRequest picked
					? await LoadMpvQueue(generation, picked.Dto, picked.Selection, picked.FromBeginning)
					: await LoadMpvQueue(generation, (BaseItemDto)parameter, null);
				request = start?.First;
				rest = start?.Rest;
			}

			if (request is null)
			{
				// Nixie 1.22: the queue's read was refused because Silo asks for the profile's PIN again: that, not "Nothing to play."
				if (PinNeeded() is { } pin)
				{
					ShowMpvPinNeeded(pin);
					return true;
				}

				ShowMpvMessage("Nothing to play.", isError: false);
				return true;
			}

			if (MpvIdentity.FromSession(settings) is not { } identity)
			{
				ShowMpvMessage("Not logged in to a server.", isError: true);
				return true;
			}

			_mpvItems = new HashSet<string>(request.ItemIds.Select(NormalizeId), StringComparer.Ordinal);
			request = request with { SubtitleMode = SubtitleModeName() }; // 1.12.3 play
			// 1.6 player: Settings' default quality at home and away goes before the play (set_quality_defaults)
			mpvPlayback.QualityDefaults = Core.Settings.PlayerQualitySettings.DefaultsCommand(settings);
			// Nixie 1.17 (memory limiter): Settings' memory limit and video buffer, as a budget and a cache ceiling the backend scales mpv's cache to
			mpvPlayback.MemoryBudgetCommand = Core.MemoryBudget.Command(Core.MemoryBudget.Current(settings.MemoryLimit), Core.MemoryBudget.CacheMb(settings.PlayerCache));
			// 1.6 skip: SkipOptions() (the skip rules' settings with the intro ones)
			if (await mpvPlayback.PlayAsync(generation, identity, request, IsFullScreen?.Invoke() ?? false, onStep: OnStep, controls: ControlsCommand(), skipOptions: SkipOptions(), autoPlay: PlaysNextItem()))
			{
				logger.LogInformation("Sent play to the mpv backend {Ms} ms after the player page opened (generation {Generation})", opened.ElapsedMilliseconds, generation);
				OnMpvPlayAccepted();
				if (rest is not null && request.StartItemId is { } first)
				{
					RestOfQueueHandedOver = HandOverRestOfQueue(generation, rest, first, opened);
				}
			}
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// as text, redacted: a failure's message may quote a request (docs/BRIDGE.md §1: no token in any log)
			logger.LogError("MPV playback could not start (step: {Step}, generation {Generation}): {Error}", step?.ToString() ?? "play", generation, BridgeRedaction.Redact(ex.ToString()));
			// 1.5.1 fixes (BH-150-M2): a refused token (the queue's request, or the backend's connect) asks for a new sign-in
			if (!await ShowMpvSignInIfEnded(ex is BridgeCommandException { Code: "auth_failed" }))
			{
				// Nixie 1.22: a start refused because Silo asks for the profile's PIN again says that
				if (PinNeeded() is { } pin)
				{
					ShowMpvPinNeeded(pin);
				}
				else
				{
					ShowMpvMessage(StartFailureMessage(step, ex, _mpvControlsFellBack || NixieControlsCantHelp(ex)), isError: true);
				}
			}
		}

		return true;
	}

	/// <summary>
	/// fluentfin-mpv: the queue for an item page's play button, from one request to the server (<see cref="MpvQueue"/>), not
	/// FluentFin's playlist, which asks for each season in turn. Playlist stays empty: the mpv page shows none of it (mpv's
	/// OSC is the player UI).
	/// </summary>
	private async Task<MpvQueueStart?> LoadMpvQueue(long generation, BaseItemDto item, PlaybackSelection? selection, bool fromBeginning = false)
	{
		var watch = Stopwatch.StartNew();
		// Nixie 1.13 (start): an episode goes out alone at once, the rest of its queue after (MpvQueue.StartAsync)
		// Nixie 1.14 (the review's Minor 3): the page's leave token (cancelled as it is left) stops the list's second ask
		var start = await MpvQueue.StartAsync(JellyfinClient, item, selection, fromBeginning, left: _siloSaves.Token);
		var request = start?.First;
		logger.LogInformation("Queue for {Type} {ItemId} (generation {Generation}): {Count} item(s) from index {Index}{Rest}, loaded in {Ms} ms",
			item.Type, item.Id, generation, request?.ItemIds.Count ?? 0, request?.StartIndex,
			start?.Rest is null ? "" : ", the rest of the queue on its way", watch.ElapsedMilliseconds);
		return start;
	}

	/// <summary>
	/// Nixie 1.13 (start): the rest of an episode's queue, once read, to the player (<c>set_queue</c>, docs/BRIDGE.md §4), whose
	/// Next, Previous, auto-play and Up next then work as before; a Next pressed before it came waits for it in the backend. The
	/// items are this page's from then on (a state of the next episode is its playback). Sent also when the rest couldn't be
	/// read (the episode alone), which ends the backend's wait. Not for a page that was left. Never throws. Nixie 1.14: the controls
	/// hold a Next or Previous pressed before it is in, and send it then (<see cref="MpvControlsViewModel.RestComes"/>), so the backend's
	/// play worker never waits for it, however long a long show's episodes take.
	/// </summary>
	private async Task HandOverRestOfQueue(long generation, Task<MpvQueueRest> restTask, string first, Stopwatch opened)
	{
		var controls = MpvControls;
		controls?.RestComes(first);
		var queued = false;
		try
		{
			var rest = await restTask;
			logger.LogInformation("[perf] play (generation {Generation}): the rest of the queue, {Count} item(s) with the first at index {Index}, read by {Ms} ms after the player page opened{Problem}",
				generation, rest.ItemIds.Count, rest.Index, opened.ElapsedMilliseconds, rest.Problem is null ? "" : $" ({rest.Problem}: it plays alone)");
			if (_mpvLeaving || !mpvPlayback.IsCurrent(generation))
			{
				return;
			}

			if (!string.Equals(NormalizeId(rest.ItemIds[rest.Index]), NormalizeId(first), StringComparison.Ordinal))
			{
				logger.LogWarning("The rest of the queue (generation {Generation}) is not around the item played; not sent", generation);
				return;
			}

			// before the backend has them: a state of the next episode is this page's. A new set, not added to: the event
			// handlers read it on another thread
			if (_mpvItems is { } items)
			{
				_mpvItems = new HashSet<string>(items.Concat(rest.ItemIds.Select(NormalizeId)), StringComparer.Ordinal);
			}

			if (rest.Unloaded)
			{
				MpvControls?.NextCouldntLoad(first); // Nixie 1.14: Next says the episodes couldn't be read (asked twice)
			}

			if (!await SendMpvChecked(generation, Bridge.Commands.SetQueue, BridgeCommands.SetQueue(rest.ItemIds, rest.Index)))
			{
				logger.LogInformation("The rest of the queue (generation {Generation}) was not taken by the mpv backend", generation);
			}
			else
			{
				queued = rest.ItemIds.Count > 1; // the backend's next event with the neighbours ends the controls' wait
			}
		}
		catch (Exception ex)
		{
			logger.LogWarning("The rest of the queue (generation {Generation}) could not be handed over: {Error}", generation, BridgeRedaction.Redact(ex.Message));
		}
		finally
		{
			controls?.RestEnded(first, queued); // Nixie 1.14: a press held for it goes, or says why
		}
	}

	/// <summary>Shown in the video area while the page waits (plain words: docs/research/ux-review.md V10).</summary>
	internal static string StepText(MpvStartStep step) => step switch
	{
		MpvStartStep.LoadingQueue => "Loading the queue…",
		MpvStartStep.StartingBackend => "Starting the player…",
		MpvStartStep.Connecting => "Connecting to the server…",
		_ => "Starting playback…",
	};

	/// <summary>fluentfin-mpv: the loading screen names what the page was opened for, from what it already has (no request).</summary>
	private void ShowStarting(object? parameter)
	{
		var item = parameter switch
		{
			PlaybackRequest picked => picked.Dto,
			BaseItemDto dto => dto,
			QueuePlayRequest queue => queue.First, // 1.5 qacheck: a playlist's first item
			_ => null,
		};

		MpvStartingItem = item;
		(MpvStartingTitle, MpvStartingSubtitle) = parameter switch
		{
			MpvSelfTestRequest selfTest => (selfTest.Title ?? "", ""),
			_ when item is null => ("", ""),
			_ when item.Type is BaseItemDto_Type.Season => (item.SeriesName ?? "", item.Name ?? ""),
			_ when item.Type is BaseItemDto_Type.Series => (item.Name ?? "", ""),
			_ => (item.GetCardTitle(), item.GetCardSubtitle()),
		};
		IsMpvStarting = true;
	}

	/// <summary>
	/// fluentfin-mpv: the loading screen's Cancel (Go back once the start has stopped): leaves the page the way Back does, so
	/// the page's leave stops whatever the start got to (a start whose page is gone goes no further: MpvPlaybackService).
	/// With nothing to go back to, the start is stopped here and the page says so.
	/// </summary>
	[CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(IsMpvStartScreenVisible))]
	private async Task LeaveMpv()
	{
		logger.LogInformation("Player page (generation {Generation}): {Button} pressed", _mpvGeneration, IsMpvStarting ? "Cancel" : "Go back");
		if (GoBack?.Invoke() ?? navigationService.GoBack())
		{
			return;
		}

		await OnNavigatedFromMpv("the start was cancelled with nothing to go back to");
		IsMpvStarting = false;
		MpvStatusText = "Playback cancelled";
	}

	/// <summary>
	/// 1.12.3 (the feature review): no mpv for mpv's controls, which were chosen, on a PC where libmpv can't be loaded either:
	/// "Switch to Nixie's controls" would be no help there, as after a fallback. Asked only for that refusal.
	/// </summary>
	private bool NixieControlsCantHelp(Exception ex)
	{
		if (MpvNotFoundMessage.For(ex) is null)
		{
			return false;
		}

		try
		{
			return LibmpvUnavailable() is not null;
		}
		catch (Exception probe)
		{
			logger.LogDebug("Player page: libmpv's probe failed: {Error}", probe.Message);
			return false;
		}
	}

	/// <summary>What the page shows when a start fails: which step, then why (never a token: redacted).</summary>
	private static string StartFailureMessage(MpvStartStep? step, Exception ex, bool controlsFellBack)
	{
		if (MpvNotFoundMessage.For(ex, controlsFellBack) is { } plain)
		{
			return plain; // fluentfin-mpv (release 1.0): no mpv for mpv's controls, said plainly
		}

		var why = BridgeRedaction.Redact(ex.Message);
		return step switch
		{
			MpvStartStep.LoadingQueue => $"Loading the queue failed: {why}",
			MpvStartStep.StartingBackend => $"Starting mpv failed: {why}",
			MpvStartStep.Connecting => $"Connecting failed: {why}",
			_ => ex is BridgeException ? why : $"Playback couldn't start: {why}", // 1.10.0: no "MPV" in the words shown
		};
	}

	/// <summary>For the log: what the page was opened for, by type and id (no names, no URLs).</summary>
	private static string DescribeMpvParameter(object? parameter) => parameter switch
	{
		MpvSelfTestRequest => "the self-test",
		PlayQueueUpdate => "a SyncPlay group's queue",
		BridgePlayRequest remote => $"a remote play of {remote.ItemIds.Count} item(s) from index {remote.StartIndex}",
		QueuePlayRequest queue => $"a page's queue of {queue.Queue.ItemIds.Count} item(s) from index {queue.Queue.StartIndex}, {queue.First.Type} {queue.First.Id:N} first",
		PlaybackRequest picked => $"{picked.Dto.Type} {picked.Dto.Id:N}{(picked.Selection is null ? "" : " with streams picked on its page")}{(picked.FromBeginning ? " from the beginning" : "")}",
		BaseItemDto item => $"{item.Type} {item.Id:N}",
		null => "nothing",
		_ => parameter.GetType().Name,
	};

	private void SubscribeMpv(long generation)
	{
		var backend = mpvPlayback.Backend;

		backend.Events
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(e => OnMpvEvent(generation, e))
			.DisposeWith(_mpvDisposables);

		backend.StatusChanged
			.Skip(1)
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(status => OnMpvStatus(generation, status))
			.DisposeWith(_mpvDisposables);

		// FluentFin owns the session websocket, remote control goes to the backend
		webSocketMessages
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(async message => await OnMpvRemoteControl(generation, message))
			.DisposeWith(_mpvDisposables);
	}

	internal void OnMpvPlayAccepted()
	{
		if (_mpvLeaving)
		{
			// 1.23: the play's answer came after Back. Leaving did its one cleanup already: started here, the watch party's and friend
			// status's hooks were never taken back, this view model stayed alive, and friends could go on reading "Watching"
			return;
		}

		_mpvPlayAccepted = true;
		StartWatch(); // Nixie 1.19 (social)
		StartStatus(); // Nixie 1.23 (friend status)

		// fluentfin-mpv player controls: from here the controls tell the backend where their bar is (set_controls went
		// before the play already, so mpv's own controls never showed)
		_ = MpvControls?.SendControls();

		// Nixie 1.9.1 (silo): the backend's error for this start (no version can play; over the stream limit) can arrive before the
		// play's own answer: the video window is not shown over the words it hid it for. (Any error before anything played sets
		// this, a refused report too: the item may still play, and its "playing" state shows the window, so this only waits for it.)
		if (_mpvStartFailed)
		{
			return;
		}

		// shown before mpv creates its window, so mpv's window gets the final size from the start
		IsMpvVideoVisible = true;
		if (WaitsOverTheVideo)
		{
			// Nixie 1.12.2 (the black player page): the loading screen (its title, "Starting playback…", Cancel) stays over the
			// video until the item plays or the start fails; it was black here until the backend's answer
			return;
		}

		IsMpvStarting = false;
		MpvStatusText = "";
	}

	internal void OnMpvEvent(long generation, BridgeEvent e)
	{
		if (_mpvLeaving || !mpvPlayback.IsCurrent(generation))
		{
			return;
		}

		try
		{
			// fluentfin-mpv player controls: what they show (the state is passed on by OnMpvState, for this page's playback only);
			// segments and next: the Skip button and the Next button's state (docs/BRIDGE.md §5); 1.6 skip: skip_suggestion, the
			// "Skip this every episode?" toast
			if (MpvControls is { } controls && _mpvPlayAccepted
				&& e.Name is Bridge.Events.Position or Bridge.Events.Item or Bridge.Events.Tracks or Bridge.Events.Segments or Bridge.Events.Next
					or Bridge.Events.SkipSuggestion)
			{
				controls.OnEvent(e);
			}

			// 1.6 player: how the item is served (the Quality menu); a quality the server won't convert for this account is said in
			// its own words (not "MPV: ..."), and the item plays on
			if (MpvControls is { } served && _mpvPlayAccepted && e.Name == Bridge.Events.Stream)
			{
				served.OnEvent(e);
			}

			if (e.Name == Bridge.Events.Error && e.DataAs<BridgeError>() is { Code: QualityChoices.NotAllowed, Fatal: false } refused && _mpvSawPlayback)
			{
				ShowMpvNotice(string.IsNullOrWhiteSpace(refused.Message) ? QualityChoices.RefusedText : BridgeRedaction.Redact(refused.Message));
				return;
			}
			// end 1.6 player

			switch (e.Name)
			{
				case Bridge.Events.State when e.DataAs<BridgeState>() is { } state:
					OnMpvState(state);
					break;

				case Bridge.Events.Ended when e.DataAs<BridgeEnded>() is { } ended:
					_mpvLastEndReason = ended.Reason;
					break;

				// 1.12.3 play: the reopen of a silent stream
				case Bridge.Events.Position when e.DataAs<BridgePosition>() is { } position:
					OnMpvPosition(position.PositionTicks);
					_ = SendSyncPlayReadyOnLoad(position.PositionTicks); // Nixie 1.19 (social)
					break;

				case Bridge.Events.Reconnecting when e.DataAs<BridgeReconnecting>() is { } reconnecting:
					OnMpvReconnecting(reconnecting);
					break;

				case Bridge.Events.Error when e.DataAs<BridgeError>() is { Code: Bridge.StreamLost, Fatal: false } lost && _mpvReachedPlay:
					// the video stays where it stopped: the words stay until closed, replaced or playback moves on by itself
					_mpvLastError = BridgeRedaction.Redact(lost.Message);
					_mpvReconnectNote = null;
					_mpvPlaySteps = 0;
					ShowMpvMessage(string.IsNullOrWhiteSpace(_mpvLastError) ? StreamLostText : _mpvLastError, isError: true);
					_mpvStreamLostWords = MpvMessage;
					break;
				// end 1.12.3 play

				case Bridge.Events.Error when e.DataAs<BridgeError>() is { } error:
					_mpvLastError = BridgeRedaction.Redact(error.Message);
					// Nixie 1.22: the refusal was Silo asking for the profile's PIN again (the UI's own Silo session noted it while it
					// carried the backend's call out): said so, in place of "The server refused this playback's report" or a start's
					// "couldn't be played". Nothing opens over the video; the PIN is asked for once the player is left
					if (error.Code == "auth_failed" && PinNeeded() is { } pinAsked)
					{
						_mpvLastError = error.Fatal || !_mpvReachedPlay
							? Core.Services.SiloPinWords.BeforePlaying(pinAsked.ProfileName)
							: Core.Services.SiloPinWords.WhilePlaying(pinAsked.ProfileName);
					}

					if (error.Fatal || !_mpvReachedPlay)
					{
						// Nixie 1.9.1 (silo): the video window was shown when the play was accepted (OnMpvPlayAccepted); a start
						// that failed before anything played left it up, and a native window draws over the XAML message bar:
						// the viewer saw black with no words (PlaybackUnavailable, NoCompatibleStream)
						// 1.10.0: in Nixie's own words, no "MPV:" before them (the backend host's log has the code and the words)
						if (!_mpvReachedPlay)
						{
							// (1.9.1 leftovers: the backend's "opening" state comes first and shows the window, so _mpvSawPlayback is
							// true by now; only a state that played counts. The error was shown as a brief notice, the window stayed.)
							FailStart(string.IsNullOrWhiteSpace(_mpvLastError) ? CouldNotPlay : _mpvLastError);
							MpvPinNeeded = error.Code == "auth_failed" && PinNeeded() is not null; // 1.22: with Enter PIN (nothing plays)
						}
						else
						{
							ShowMpvMessage(string.IsNullOrWhiteSpace(_mpvLastError) ? PlaybackStopped : _mpvLastError, isError: true);
							_mpvStartFailureText = null;
						}
					}
					else
					{
						// the item plays on (a track or quality change that could not be applied, or 1.6.1: a progress report the
						// server refused): said briefly, nothing stops
						ShowMpvNotice(string.IsNullOrWhiteSpace(_mpvLastError) ? NotDoneGoesOn : _mpvLastError);
					}

					if (error.Code == "auth_failed")
					{
						// 1.5.1 fixes (BH-150-M2): the server refused the backend's request: if it no longer takes the token, say so.
						// 1.6.1 (BH-151-m8): after the backend's own words, so the sign-in message takes their place whenever the
						// check ends (one answered at once was overwritten by them, its Sign in again gone)
						_ = ShowMpvSignInIfEnded(refusedByBackend: true);
					}
					break;

				case Bridge.Events.FullscreenRequest when e.DataAs<BridgeFullscreenRequest>() is { } request:
					_ = OnMpvFullscreenRequest(generation, request.Fullscreen);
					break;
			}
		}
		catch (System.Text.Json.JsonException ex)
		{
			logger.LogWarning("Unreadable {Event} event from the mpv backend: {Message}", e.Name, ex.Message);
		}
	}

	/// <summary>
	/// 1.12.3 play: the backend reopens this page's item, its stream silent (docs/BRIDGE.md §5 <c>reconnecting</c>): a short note
	/// (<see cref="MpvNoticeDuration"/>, or less once playback moves on). Not before anything played: the loading screen says it.
	/// </summary>
	private void OnMpvReconnecting(BridgeReconnecting reconnecting)
	{
		if (!_mpvReachedPlay || !IsThisPagesItem(reconnecting.ItemId))
		{
			return;
		}

		logger.LogInformation("Player page (generation {Generation}): the backend reopens the item, its stream silent ({Attempt} of {Of})", _mpvGeneration, reconnecting.Attempt, reconnecting.Of);
		_mpvPlaySteps = 0;
		var note = ReconnectingNote(reconnecting);
		ShowMpvNotice(note);
		_mpvReconnectNote = note;
	}

	/// <summary>1.12.3 play: "Reconnecting" in the words of the attempt.</summary>
	internal static string ReconnectingNote(BridgeReconnecting reconnecting) =>
		reconnecting.Attempt > 1 && reconnecting.Of >= reconnecting.Attempt
			? $"The stream stopped again. Reconnecting ({reconnecting.Attempt} of {reconnecting.Of})…"
			: ReconnectingText;

	/// <summary>
	/// 1.12.3 play: playback moved on by itself (<see cref="MovedOnSteps"/> position events in a row, each a little later; a seek
	/// starts the count again): the reconnect note and the stream_lost words are over.
	/// </summary>
	private void OnMpvPosition(long ticks)
	{
		var step = _mpvLastPositionTicks is { } last ? ticks - last : 0;
		_mpvLastPositionTicks = ticks;
		_mpvPlaySteps = step > 0 && step <= MaxPlayStepTicks ? _mpvPlaySteps + 1 : 0;
		if (_mpvPlaySteps < MovedOnSteps)
		{
			return;
		}

		if (_mpvReconnectNote is { } note)
		{
			_mpvReconnectNote = null;
			if (MpvNotice == note)
			{
				DismissMpvNotice();
			}
		}

		if (_mpvStreamLostWords is { } lost)
		{
			_mpvStreamLostWords = null;
			if (MpvMessage == lost)
			{
				DismissMpvMessage();
			}
		}
	}

	/// <summary>Nixie 1.12.2: a start that failed before anything played: its words, the video hidden, the loading screen's Go back.</summary>
	private void FailStart(string words)
	{
		_mpvStartFailed = true;
		IsMpvVideoVisible = false;
		ShowMpvMessage(words, isError: true);
		_mpvStartFailureText = MpvMessage;
	}

	/// <summary>Nixie 1.12.2: a state's item is one this page asked for (any, for the self-test); an unnamed one is not.</summary>
	private bool IsThisPagesItem(string? itemId) =>
		_mpvItems is null || (itemId is not null && _mpvItems.Contains(NormalizeId(itemId)));

	/// <summary>Nixie 1.12.2 (the review's Major 1): a state's item is not the one the page last saw opening or playing.</summary>
	private bool IsAnotherItemThanPlayed(string? itemId) =>
		itemId is not null && _mpvStateItem is not null && !string.Equals(NormalizeId(itemId), _mpvStateItem, StringComparison.Ordinal);

	/// <summary>The start failure is over (something is opening or playing): its flag and, if it is still the one up, its message.</summary>
	private void ClearStartFailure()
	{
		if (!_mpvStartFailed)
		{
			return;
		}

		_mpvStartFailed = false;
		if (_mpvStartFailureText is not null && MpvMessage == _mpvStartFailureText)
		{
			DismissMpvMessage();
		}

		_mpvStartFailureText = null;
	}

	private void OnMpvState(BridgeState state)
	{
		if (state.IsActive)
		{
			if (_mpvItems is not null && (state.ItemId is null || !_mpvItems.Contains(NormalizeId(state.ItemId))))
			{
				// still the playback of the page before this one, until the backend has taken this page's play
				return;
			}

			// 1.9.1 leftovers: "opening" is a new item's start (the backend says it before any error of that item): after a failed start,
			// or for another item than the last (next episode, queue advance), it is a new attempt: its own "reached play" and no
			// old failure words, so its own failure is a start failure again, not a notice under the video window
			if (state.State == Bridge.States.Opening && (_mpvStartFailed || (state.ItemId is not null && _mpvStateItem is not null && !string.Equals(NormalizeId(state.ItemId), _mpvStateItem, StringComparison.Ordinal))))
			{
				_mpvReachedPlay = false;
				ClearStartFailure();
			}

			_mpvStateItem = state.ItemId is null ? null : NormalizeId(state.ItemId);
			_mpvSawPlayback = true;
			_siloFeed?.OnState(state); // 1.10 silo (B3): an item or version not read yet: Silo's markers, in the background
			if (state.State is Bridge.States.Playing or Bridge.States.Paused)
			{
				_mpvReachedPlay = true;
				_mpvPagePlayed = true;
				ClearStartFailure(); // an earlier failure's words are stale once something plays (a refused first report, say)
			}

			_lockState = state.State;
			IsMpvVideoVisible = !LockHidesVideo; // 1.26 (Watch together lock)
			MpvControls?.OnState(state);
			LookAtLock();
			if (WaitsOverTheVideo)
			{
				// Nixie 1.12.2: still opening; the loading screen stays (and comes back for a new attempt after a failed start)
				MpvStatusText = StepText(MpvStartStep.Playing);
				IsMpvStarting = true;
			}
			else
			{
				IsMpvStarting = false;
				MpvStatusText = "";
			}

			// once the item has started: a pause queued while opening goes from opening straight to paused
			if (!_mpvFocused && state.State is Bridge.States.Playing or Bridge.States.Paused)
			{
				_mpvFocused = true;
				FocusVideo?.Invoke();
			}
			return;
		}

		if (state.State == Bridge.States.Error && !_mpvStartFailed && IsThisPagesItem(state.ItemId)
			&& (!_mpvReachedPlay || IsAnotherItemThanPlayed(state.ItemId)))
		{
			// Nixie 1.12.2 (the black player page; docs/BRIDGE.md §5): the backend's word that this page's start failed, with
			// nothing played. Its error event said so first, but an "opening" sampled before it could follow it on a busy PC
			// and take the words away (a new attempt, as far as anyone could tell): the page sat black. Said again here.
			// The review's Major 1: also a next episode that failed before it opened (ended, error, then this, no "opening"
			// for it): the episode before it had played, so its error was only an 8-second notice over a black page
			logger.LogInformation("Player page (generation {Generation}): the backend's state is error for an item that never played: the start failed", _mpvGeneration);
			FailStart(string.IsNullOrWhiteSpace(_mpvLastError) ? CouldNotPlay : _mpvLastError);
			return;
		}

		if (state.State == Bridge.States.Error && !_mpvStartFailed && IsThisPagesItem(state.ItemId))
		{
			// Nixie 1.21.1 (docs/BRIDGE.md §5): the item this page played has failed and nothing is loaded any more (its stream
			// broke partway, or a new stream for a quality, track or seek change, or a reconnect, would not load). Its error
			// event was only an 8-second notice ("the item plays on"), and the words that stay waited for "idle", which never
			// comes: the backend's state stays "error" until the next play or stop. The page sat black with the controls up,
			// Play doing nothing. Now the words stay, the video is hidden and Go back is offered, as for a start that failed;
			// an "opening" after it (a new attempt) takes them away again
			logger.LogInformation("Player page (generation {Generation}): the backend's state is error for the item that played: playback failed", _mpvGeneration);
			FailStart(string.IsNullOrWhiteSpace(_mpvLastError) ? PlaybackStopped : _mpvLastError);
			return;
		}

		if (state.State == Bridge.States.Idle && _mpvSawPlayback)
		{
			_mpvSawPlayback = false;
			_mpvReachedPlay = false;
			if (_mpvStartFailed)
			{
				return; // a start that failed: its words stay, nothing "ended"
			}

			OnMpvPlaybackFinished();
		}
	}

	/// <summary>The last item ended or playback was stopped (mpv's stop key, a remote Stop): back to where play was pressed.</summary>
	private void OnMpvPlaybackFinished()
	{
		IsMpvVideoVisible = false;

		if (MpvControls is { IsStillPromptVisible: true } asking)
		{
			// Nixie 1.15 (still): the episode ended under the question (the pause missed it): the answer is Stop
			asking.StopWatching();
			return;
		}

		if (_mpvLastEndReason == "error")
		{
			ShowMpvMessage(string.IsNullOrEmpty(_mpvLastError) ? "Playback failed." : $"Playback failed: {_mpvLastError}", isError: true);
			return;
		}

		if (!(GoBack?.Invoke() ?? navigationService.GoBack()))
		{
			IsMpvStarting = false; // 1.12.2: an item that ended before it played no longer waits (the loading screen's ring)
			MpvStatusText = "Playback ended";
		}
	}

	/// <summary>
	/// Nixie 1.15 (still): "Still watching?" was answered Stop (or not answered): playback ends here, nothing more is played, and
	/// the page goes to the next episode's page (back to the page that played this one first, so the player is not on its way back).
	/// </summary>
	internal void OnStillStopped(string? nextItemId)
	{
		logger.LogInformation("Player page (generation {Generation}): still watching? ended playback", _mpvGeneration);
		var wentBack = GoBack?.Invoke() ?? navigationService.GoBack();
		if (nextItemId is not null && Guid.TryParse(nextItemId, out var id))
		{
			FluentFin.Core.Services.NavigationServiceExtensions.NavigateTo<FluentFin.Core.ViewModels.EpisodeViewModel>(navigationService, new BaseItemDto { Id = id, Type = BaseItemDto_Type.Episode });
		}
		else if (!wentBack)
		{
			// no page to go back to, and nowhere to go on: the page stays, but the server must still hear where the film stopped
			// (the controls' own Stop is replaced by this hook): the same single stop the page's leave sends
			IsMpvStarting = false;
			MpvStatusText = "Playback ended";
			_ = OnNavigatedFromMpv("still watching? ended playback with no page to go back to");
		}
	}

	internal void OnMpvStatus(long generation, MpvBackendStatus status)
	{
		if (_mpvLeaving || !mpvPlayback.IsCurrent(generation))
		{
			return;
		}

		if (status.State is MpvBackendState.Crashed)
		{
			_mpvSawPlayback = false;
			_mpvReachedPlay = false;
			IsMpvVideoVisible = false;
			ShowMpvMessage($"{status.LastError}. It starts again with the next playback.", isError: true);
		}
	}

	private async Task OnMpvFullscreenRequest(long generation, bool fullScreen)
	{
		SetFullScreen?.Invoke(fullScreen);
		await SendMpv(generation, Bridge.Commands.SetFullscreen, BridgeCommands.Fullscreen(fullScreen));
	}

	/// <summary>The page left or entered full screen on its own (Escape): tell the backend for its OSC button.</summary>
	public Task OnFullScreenChanged(bool fullScreen)
	{
		if (!IsMpv)
		{
			return Task.CompletedTask;
		}

		if (MpvControls is { } controls)
		{
			controls.IsFullScreen = fullScreen;
		}

		return SendMpv(_mpvGeneration, Bridge.Commands.SetFullscreen, BridgeCommands.Fullscreen(fullScreen));
	}

	/// <summary>
	/// The page is being left (called before <see cref="OnNavigatedFrom"/>, while this page is still the current one): a
	/// full-screen window is restored and the backend told, so neither carries full screen into what comes next.
	/// </summary>
	public Task LeaveFullScreen()
	{
		if (!IsMpv || IsFullScreen?.Invoke() != true)
		{
			return Task.CompletedTask;
		}

		// tools\ui-harness\selftest-gate.ps1 reads this line
		logger.LogInformation("Leaving the player page in full screen: restoring the window, sending set_fullscreen false to the mpv backend");
		SetFullScreen?.Invoke(false);
		if (MpvControls is { } controls)
		{
			controls.IsFullScreen = false;
		}

		return SendMpv(_mpvGeneration, Bridge.Commands.SetFullscreen, BridgeCommands.Fullscreen(false));
	}

	internal async Task OnMpvRemoteControl(long generation, IOutboundWebSocketMessage message)
	{
		if (!_mpvLeaving && HandleSyncPlayMessage(message))
		{
			return; // Nixie 1.19 (social): a group's command, run by the SyncPlay runner, not forwarded as remote control
		}

		BridgeCommand? command;
		try
		{
			command = _mpvLeaving ? null : MpvRemoteControl.Translate(message, mpvPlayback.Backend.LastState);
		}
		catch (Exception ex)
		{
			// called from an async void subscriber: nothing may escape
			logger.LogWarning(ex, "Unreadable remote control message {Message}", message.GetType().Name);
			return;
		}

		if (command is null)
		{
			return;
		}

		logger.LogInformation("Remote control: {Command}", command.Name);
		// Nixie 1.12.4 (hotfix): the play or pause line, as for the player's own (the state a toggle asks is the backend's last, flipped)
		if (PlayPauses.RemoteAsks(command.Name, mpvPlayback.Backend.LastState is { } last ? last.State == Bridge.States.Paused : null) is { } paused)
		{
			logger.LogInformation("[player] {What}", PlayPauses.Asked(paused, PlayPauseSource.Remote));
		}
		else if (command.Name == Bridge.Commands.TogglePause)
		{
			logger.LogInformation("[player] {What}", "play or pause asked by remote");
		}

		MpvControls?.RemoteAsked(command); // 1.24: a person's own, for a watch party or a group: it goes along instead of undoing it
		await SendMpv(generation, command.Name, command.Args);
	}

	// 1.6 skip
	/// <summary>
	/// 1.6 skip: Settings > Playback's skip settings, sent before every play (docs/BRIDGE.md §4 set_skip_options): the two
	/// switches, what the server's ads and previews do, and what a skip rule with no choice of its own does.
	/// </summary>
	private System.Text.Json.Nodes.JsonObject SkipOptions() =>
		BridgeSkipCommands.SkipOptions(settings.LookUpIntrosOnline, settings.LearnIntros, settings.AdsAndPreviewsAction, settings.SkipRuleAction);

	/// <summary>1.6 skip: <see cref="SendMpv"/> that says whether the backend took the command. Never throws.</summary>
	private async Task<bool> SendMpvChecked(long generation, string command, System.Text.Json.Nodes.JsonObject? args)
	{
		try
		{
			return await mpvPlayback.SendIfCurrentAsync(generation, command, args);
		}
		catch (BridgeException ex)
		{
			logger.LogWarning("'{Command}' was not taken by the mpv backend: {Message}", command, ex.Message);
			return false;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "'{Command}' could not be sent to the mpv backend", command);
			return false;
		}
	}
	// end 1.6 skip

	/// <summary>Never throws: its callers are event handlers and async void subscribers.</summary>
	private async Task SendMpv(long generation, string command, System.Text.Json.Nodes.JsonObject? args)
	{
		try
		{
			await mpvPlayback.SendIfCurrentAsync(generation, command, args);
		}
		catch (BridgeException ex)
		{
			logger.LogWarning("'{Command}' was not taken by the mpv backend: {Message}", command, ex.Message);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "'{Command}' could not be sent to the mpv backend", command);
		}
	}

	/// <summary>
	/// Takes over OnNavigatedFrom for the mpv player: stop (the backend reports it). Once: a page that was already left (its
	/// removal without a navigation, <see cref="OnPageRemoved"/>, or a sign-out, which stopped its playback first) sends
	/// nothing more. <paramref name="reason"/> goes to the log with the generation. False = not mpv.
	/// </summary>
	private async Task<bool> OnNavigatedFromMpv(string reason = "the player page was left by a navigation")
	{
		return (await LeaveMpv(reason)).IsMpv;
	}

	/// <summary>The one leave: (is it mpv, was this call the one that left). Check-and-set under a lock: a SyncPlay Stop (a socket's thread) and a user's Back (the UI's) arriving together stop once.</summary>
	private async Task<(bool IsMpv, bool First)> LeaveMpv(string reason)
	{
		if (!IsMpv)
		{
			return (false, false);
		}

		lock (_leaveLock) // Nixie 1.19 (social)
		{
			if (_mpvLeaving)
			{
				logger.LogInformation("Player page (generation {Generation}): {Reason}, but it was already left; nothing more to stop", _mpvGeneration, reason);
				return (true, false);
			}

			_mpvLeaving = true;
		}

		logger.LogInformation("Player page (generation {Generation}): {Reason}", _mpvGeneration, reason);
		StopWatch(); // Nixie 1.19 (social)
		StopStatus(); // Nixie 1.23 (friend status)
		LeaveLock(); // 1.26 (Watch together lock)
		_mpvDisposables.Dispose();
		_siloSaves.Cancel(); // 1.10 silo (B3): a save to Silo in flight goes no further
		IsMpvVideoVisible = false;
		IsMpvStarting = false;
		await mpvPlayback.StopAsync(_mpvGeneration, reason);
		return (true, true);
	}

	/// <summary>
	/// fluentfin-mpv: the page was taken out of the window (its Unloaded, looked at again once layout settled). Only its own
	/// frame's navigations tell it it was left (<paramref name="navigatedFrom"/>); a navigation of the window's root frame
	/// (Log out, Switch user) takes the shell away with every page on it and tells only the shell. Removed without being
	/// navigated from and not back in the window (<paramref name="loadedAgain"/>: a move within the window unloads and loads
	/// again) is a leave like any other: the playback stops, once (docs/BRIDGE.md §6). True when it was taken as a leave.
	/// </summary>
	public async Task<bool> OnPageRemoved(bool navigatedFrom, bool loadedAgain)
	{
		if (!navigatedFrom && !loadedAgain && LeaveLock())
		{
			return true; // 1.26 (Watch together lock): a held page, taken away by a sign-out: nothing had started
		}

		if (navigatedFrom || loadedAgain || !IsMpv || _mpvLeaving)
		{
			return false;
		}

		logger.LogInformation("The player page (generation {Generation}) was removed from the window without being navigated from; leaving it (its mpv playback stops)", _mpvGeneration);
		homeCache.MarkStale(); // fluentfin-mpv: as any leave (OnNavigatedFrom)
		await LeaveFullScreen();
		await OnNavigatedFromMpv("the player page was removed from the window without a navigation");
		return true;
	}

	/// <summary>
	/// fluentfin-mpv player controls: the controls for this page's playback. They send through the page's generation (a
	/// newer page's backend is never driven by an old page's controls); full screen, Escape and back are the page's.
	/// </summary>
	private MpvControlsViewModel CreateMpvControls(long generation) => WithSubtitleTools(ApplyHabits(new((command, args) => SendMpv(generation, command, args))
	{
		// Settings > Playback: the same wheel, step and Skip button as FluentFin's own players
		WheelChangesVolume = settings.MouseWheelVolume,
		Step = settings.VolumeStep,
		SubtitleSize = settings.SubtitleSize,
		SubtitleSizeChanged = size => settings.SubtitleSize = size,
		ShowSkipPrompt = settings.ShowSkipPrompt,
		// Nixie 1.15 (bar): Settings > Playback, "Make previews when the server has none"
		MakeFramePreviews = settings.MakeFramePreviews,
		AutoPlay = PlaysNextItem(),
		AskStillWatching = settings.AskStillWatching, // Nixie 1.15 (still)
		StillStopped = OnStillStopped,
		StillLog = what => logger.LogInformation("Player page (generation {Generation}): still watching? {What}", generation, what), // counts and seconds only
		NameItem = NameMpvItem,
		TrickplayOf = TrickplayOfMpvItem,
		// 1.6 skip: the mark sheet's default, and answers that know whether the backend took them
		SkipRuleAction = settings.SkipRuleAction,
		Request = (command, args) => SendMpvChecked(generation, command, args),
		// 1.10 silo (B3): after a Yes, the offer to save the skip to Silo too, where this profile may
		SiloOfferFor = OfferSiloSkip,
		SaveToSilo = SaveSiloSkip,
		// Nixie 1.13 (clear): the online intro lookup offered once, on an episode with no intro times (MpvControlsViewModel.LookupOffer)
		LookupOfferWanted = () => !settings.LookUpIntrosOnline
			&& Core.Hints.OnceHints.MayOffer(App.GetService<Core.Contracts.Services.ILocalSettingsService>(), Core.Hints.OnceHints.IntroLookupOffer),
		LookupOfferAnswered = yes =>
		{
			Core.Hints.OnceHints.Seen(App.GetService<Core.Contracts.Services.ILocalSettingsService>(), Core.Hints.OnceHints.IntroLookupOffer);
			if (yes)
			{
				settings.LookUpIntrosOnline = true;
			}
		},
		TrickplaySheetAt = (itemId, width, sheet) => Guid.TryParse(itemId, out var id) ? JellyfinClient.GetTrickplayImage(new BaseItemDto { Id = id }, sheet, width) : null,
		IsFullScreen = IsFullScreen?.Invoke() ?? false,
		// Nixie 1.18: the mini player is offered on the composition path only (FluentFin's controls); a next episode's controls start in it
		MiniOffered = true,
		IsMini = IsMiniNow?.Invoke() ?? false,
		// 1.6 player: the Playback stats (Settings' button; get_stats answered through this page's generation)
		ShowStatsButton = settings.ShowPlaybackStatsButton,
		Query = (command, args) => mpvPlayback.QueryIfCurrentAsync(generation, command, args),
		AppVersionText = Core.AppVersion.Current,
		// end 1.6 player
		// Nixie 1.12.4 (hotfix): a line per play or pause, what asked for it and the state asked for (no titles, no names)
		PlayPauseLog = text => logger.LogInformation("[player] {What}", text),
		SetFullScreen = fullScreen =>
		{
			SetFullScreen?.Invoke(fullScreen);
			_ = OnFullScreenChanged(fullScreen);
		},
		SetMini = mini => SetMini?.Invoke(mini),
		SetMiniSize = steps => SetMiniSize?.Invoke(steps), // Nixie 1.21
		GoBack = () =>
		{
			if (!(GoBack?.Invoke() ?? navigationService.GoBack()))
			{
				logger.LogInformation("Back from the player controls: nothing to go back to");
			}
		},
	}));

	/// <summary>
	/// Nixie 1.13 habits: Settings &gt; Playback's "In the player" switches on the new controls (each on when nothing is kept), and
	/// the ones turned off said once in the log, so a report of "a click doesn't pause" or "the bars never hide" shows the switch.
	/// </summary>
	private MpvControlsViewModel ApplyHabits(MpvControlsViewModel controls)
	{
		var habits = settings.PlayerHabits ?? Core.Settings.PlayerHabits.Default;
		controls.DoubleClickFullScreen = habits.DoubleClickFullScreen;
		controls.ClickPauses = habits.ClickPauses;
		controls.AutoHide = habits.HideControls;
		controls.HideDelay = habits.HideAfter;
		controls.HideCursorWithControls = habits.HideCursor;
		var off = new[]
		{
			habits.DoubleClickFullScreen ? null : "double-click for full screen",
			habits.ClickPauses ? null : "click to pause",
			settings.MouseWheelVolume ? null : "the wheel for the volume",
			habits.HideControls ? null : "the bars hiding by themselves",
			habits.HideCursor ? null : "the pointer hiding with the bars",
		}.OfType<string>().ToList();
		if (off.Count > 0 || habits.HideControlsAfterSeconds != Core.Settings.PlayerHabits.DefaultHideSeconds)
		{
			logger.LogInformation("[player] habits: {Off}; the bars wait {Seconds} s", off.Count > 0 ? "off: " + string.Join(", ", off) : "all on", habits.HideControlsAfterSeconds);
		}

		return controls;
	}

	// ---- 1.10 silo (B3): Silo's own markers ----

	/// <summary>
	/// The page's feed of Silo's markers (<see cref="SiloMarkerFeed"/>), when the server is Silo and its native session is kept for
	/// this server and user; null otherwise (a real Jellyfin: its media segments path stays as it is).
	/// </summary>
	private SiloMarkerFeed? CreateSiloFeed(long generation)
	{
		if (siloMarkers is null || string.IsNullOrEmpty(JellyfinClient.BaseUrl) || JellyfinClient.UserId == Guid.Empty)
		{
			return null;
		}

		var key = Core.Services.HomeCache.FileKey(JellyfinClient.BaseUrl, JellyfinClient.UserId);
		return siloMarkers.IsSilo(key)
			? new SiloMarkerFeed(siloMarkers, key, JellyfinClient.GetItem, (command, args) => mpvPlayback.SendIfCurrentAsync(generation, command, args), logger)
			: null;
	}

	/// <summary>The offer to save a skip the viewer said Yes to back to Silo; null when there is none to make. Never throws.</summary>
	private Task<Core.Services.SiloSkipOffer?> OfferSiloSkip(BridgeSkipSuggestion suggestion) =>
		_siloFeed is { } feed && siloMarkers is { } markers && feed.SeasonOf(suggestion.ItemId) is var (season, seasonId)
			? markers.OfferAsync(feed.Key, suggestion, feed.MarkersOf(suggestion.ItemId), seasonId, season)
			: Task.FromResult<Core.Services.SiloSkipOffer?>(null);

	/// <summary>
	/// The viewer's Save to Silo: the episode files of the season playing (the Jellyfin layer's paths), written one at a time; stopped
	/// when the page is left; the toast's words.
	/// </summary>
	private async Task<string> SaveSiloSkip(Core.Services.SiloSkipOffer offer)
	{
		if (siloMarkers is null)
		{
			return "Couldn't save to Silo just now. It's still skipped on this PC.";
		}

		var result = await siloMarkers.SaveAsync(offer, async (series, season, cancellationToken) =>
			await JellyfinClient.GetSeasonEpisodeFiles(series, season, cancellationToken) is { } episodes ? Core.Services.SiloMarkers.Files(episodes, season) : null,
			_siloSaves.Token);
		return result.Words;
	}

	/// <summary>
	/// fluentfin-mpv player controls: an item's title for the Next button's tooltip, from the server (the <c>next</c> event
	/// carries ids only). Null when it cannot be had; never throws.
	/// </summary>
	private async Task<string?> NameMpvItem(string itemId)
	{
		if (!Guid.TryParse(itemId, out var id))
		{
			return null;
		}

		// the next item's name in the app's one episode format, "Series · S1 E2 · Second" (MpvControlsViewModel.FormatTitle, whose
		// number is ItemLabels.EpisodeCode's; the 1.2.0 merge: it wrote "S1E2")
		try
		{
			return await JellyfinClient.GetItem(id) is { } dto
				? MpvControlsViewModel.NextTitle(new BridgeItem(itemId, dto.Name, dto.Type?.ToString(), dto.SeriesName, dto.ParentIndexNumber, dto.IndexNumber))
				: null;
		}
		catch (Exception ex)
		{
			logger.LogInformation("The next item {ItemId} could not be named for the Next button: {Error}", itemId, BridgeRedaction.Redact(ex.Message));
			return null;
		}
	}

	/// <summary>
	/// 1.2.0: an item's trickplay thumbnails for the seek bar, from its <c>Trickplay</c> field (docs/BRIDGE.md §6: with the
	/// app's controls the UI asks the server itself). Null when it has none or cannot be had; never throws.
	/// </summary>
	private async Task<TrickplayTiles?> TrickplayOfMpvItem(string itemId)
	{
		if (!Guid.TryParse(itemId, out var id))
		{
			return null;
		}

		try
		{
			var tiles = TrickplayTiles.FromAdditionalData((await JellyfinClient.GetItem(id))?.Trickplay?.AdditionalData, itemId);
			logger.LogInformation("Trickplay for {ItemId}: {Tiles}", itemId, tiles?.ToString() ?? "none");
			return tiles;
		}
		catch (Exception ex)
		{
			logger.LogInformation("The trickplay thumbnails of {ItemId} could not be had: {Error}", itemId, BridgeRedaction.Redact(ex.Message));
			return null;
		}
	}

	/// <summary><c>set_controls</c> for the start (before <c>play</c>): FluentFin's controls, nothing under them yet. Null: mpv's.</summary>
	private System.Text.Json.Nodes.JsonObject? ControlsCommand() => MpvControls is null ? null : BridgeCommands.Controls(ui: true, 0);

	/// <summary>fluentfin-mpv player controls: the in-process mpv ended by itself (the page heard it from the video).</summary>
	public void OnMpvCoreLost()
	{
		if (_mpvLeaving)
		{
			return;
		}

		_mpvSawPlayback = false;
		_mpvReachedPlay = false;
		IsMpvVideoVisible = false;
		ShowMpvMessage("mpv ended. It starts again with the next playback.", isError: true);
	}

	private static string NormalizeId(string id) => id.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();

	/// <summary>
	/// 1.5.1 fixes (BH-150-M2): when the server no longer takes this sign-in, the message bar says so, with Sign in again, and
	/// true. <paramref name="refusedByBackend"/>: the backend was refused (<c>auth_failed</c>: a 401 or a 403 to its request), so
	/// the app asks the server once itself (<see cref="Core.Services.SignInWatch"/> decides); a 403 alone ends nothing.
	/// </summary>
	private async Task<bool> ShowMpvSignInIfEnded(bool refusedByBackend)
	{
		if (refusedByBackend && !Core.SignInState.Ended)
		{
			await JellyfinClient.GetCurrentUser();
		}

		if (!Core.SignInState.Ended || _mpvLeaving)
		{
			return false;
		}

		ShowMpvMessage($"{Core.SignInState.Title()}. {Core.SignInState.Message()}", isError: true);
		MpvSignInNeeded = true;
		return true;
	}

	/// <summary>1.5.1 fixes (BH-150-M2): the message bar's Sign in again: the app's sign-in (the pages' button does the same).</summary>
	[CommunityToolkit.Mvvm.Input.RelayCommand]
	private async Task SignInAgainFromMpv()
	{
		if (Core.SignInState.SignInAgain is { } signIn)
		{
			await signIn();
		}

		if (!Core.SignInState.Ended)
		{
			// signed in again in place (the saved sign-in): back to the page play was pressed on, to play it again
			DismissMpvMessage();
			_ = GoBack?.Invoke() ?? navigationService.GoBack();
		}
	}

	private void ShowMpvMessage(string message, bool isError)
	{
		MpvSignInNeeded = false;
		MpvPinNeeded = false;
		IsMpvStarting = false;
		MpvStatusText = "";
		MpvMessageIsError = isError;
		MpvMessage = message;

		// the message says what happened since: a notice about the playback before it is stale
		DismissMpvNotice();
	}

	/// <summary>Shows <see cref="MpvNotice"/> and hides it again after <see cref="MpvNoticeDuration"/> unless a newer one took its place.</summary>
	private void ShowMpvNotice(string notice)
	{
		var shown = Interlocked.Increment(ref _mpvNotices);
		MpvNotice = notice;
		_ = HideMpvNoticeLater(shown);
	}

	private async Task HideMpvNoticeLater(int shown)
	{
		// back on the page's thread (the events arrive on the UI thread)
		await MpvNoticeDelay(MpvNoticeDuration);
		if (Volatile.Read(ref _mpvNotices) == shown)
		{
			MpvNotice = null;
		}
	}

	/// <summary>The message bar's close button: gone now, and the next message opens the bar again, even with the same text.</summary>
	public void DismissMpvMessage()
	{
		MpvSignInNeeded = false;
		MpvPinNeeded = false;
		MpvMessage = null;
	}

	/// <summary>The notice's close button (or a message that replaces it): gone now, and the next notice shows even with the same text.</summary>
	public void DismissMpvNotice()
	{
		Interlocked.Increment(ref _mpvNotices);
		MpvNotice = null;
	}
}
