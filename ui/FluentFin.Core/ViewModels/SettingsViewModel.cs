using System.Collections.ObjectModel;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using ReactiveUI;

namespace FluentFin.Core.ViewModels;

/// <summary>fluentfin-mpv: a "Player controls" choice in the Settings list.</summary>
public sealed record MpvPlayerControlsChoice(MpvPlayerControls Controls, string Name)
{
	public override string ToString() => Name;
}

/// <summary>Seaglass: a "Glass" choice in the Settings list.</summary>
public sealed record GlassChoiceItem(GlassChoice Choice, string Name, string Description)
{
	public override string ToString() => Name;
}

/// <summary>A player in the Settings list.</summary>
public sealed record MediaPlayerChoice(MediaPlayerType Type, string Name)
{
	public override string ToString() => Name;
}

/// <summary>fluentfin-mpv: a language in the Playback preferences; an empty code is "Any language".</summary>
public sealed record LanguageChoice(string Code, string Name)
{
	public override string ToString() => Name;
}

/// <summary>fluentfin-mpv: a subtitle mode as jellyfin-web names and explains it.</summary>
public sealed record SubtitleModeChoice(UserConfiguration_SubtitleMode Mode, string Name, string Description)
{
	public override string ToString() => Name;
}

public partial class SettingsViewModel(ISettings settings, IMpvBackend mpvBackend, IJellyfinClient jellyfinClient, Services.HomeCache homeCache, KnownFolders? knownFolders = null, MpvPlaybackService? mpvPlayback = null, ITitleBarViewModel? titleBar = null, IJellyfinAuthenticationService? sessions = null,
	Services.SiloSessions? silo = null, LogDetail? logDetail = null) : ObservableObject, INavigationAware // 1.10 (silo, B0): the kept native Silo session (null: tests); devlogs: this run's log level (null: tests)
{
	private IDisposable? _statusSubscription;

	// fluentfin-mpv: whose preferences the page shows (a save for anyone else is dropped), and the save waiting for the
	// changes to stop (Settings > Playback)
	private Guid? _loadedUserId;
	private bool _showingPreferences;
	private readonly SemaphoreSlim _saving = new(1, 1);
	private CancellationTokenSource? _pendingSave;

	public ObservableCollection<SavedServer> Servers { get; } = settings.Servers;

	public static IReadOnlyList<MediaPlayerChoice> AllMediaPlayers { get; } =
	[
		// Seaglass 1.1.3: the player's name, not the backend's (UX review, Settings)
		new(MediaPlayerType.Mpv, "mpv"),
		new(MediaPlayerType.Vlc, "VLC"),
		new(MediaPlayerType.Flyleaf, "Flyleaf"),
		new(MediaPlayerType.WindowsMediaPlayer, "Windows Media Player"),
	];

	// fluentfin-mpv (release 1.0): only the players this copy can run (the release has no VLC or Flyleaf libraries)
	public static IReadOnlyList<MediaPlayerChoice> MediaPlayers { get; } = OfferedPlayers(MediaPlayerAvailability.ForThisApp);

	public static IReadOnlyList<MediaPlayerChoice> OfferedPlayers(MediaPlayerAvailability players) => [.. AllMediaPlayers.Where(x => players.IsAvailable(x.Type))];

	/// <summary>Seaglass 1.1.3: the Player list is shown only when there is a choice (a copy that can run one player has none).</summary>
	public static bool HasPlayerChoice { get; } = OffersAChoice(MediaPlayerAvailability.ForThisApp);

	/// <summary>Whether <paramref name="players"/> leaves more than one player to choose from.</summary>
	public static bool OffersAChoice(MediaPlayerAvailability players) => OfferedPlayers(players).Count > 1;

	private bool _loadingPlayer;

	public MediaPlayerType MediaPlayerType
	{
		get => field;
		set
		{
			if (SetProperty(ref field, value))
			{
				if (!_loadingPlayer)
				{
					settings.MediaPlayer = value;
					// Seaglass 1.1.4 (interaction audit, item 17): remote control follows at once, not at the next sign-in
					PlayerChanged = jellyfinClient.UpdateCapabilities();
				}
				OnPropertyChanged(nameof(SelectedMediaPlayer));
				OnPropertyChanged(nameof(IsMpvSelected));
				OnPropertyChanged(nameof(IsSyncPlayAvailable));
				OnPropertyChanged(nameof(SyncPlayDescription));
			}
		}
	}

	public MediaPlayerChoice? SelectedMediaPlayer
	{
		get => MediaPlayers.FirstOrDefault(x => x.Type == MediaPlayerType);
		set
		{
			if (value is not null)
			{
				MediaPlayerType = value.Type;
			}
		}
	}

	public bool IsMpvSelected => MediaPlayerType == MediaPlayerType.Mpv;

	// Seaglass 1.1.4 (interaction audit, item 7): "Play the next episode automatically" is shown for every player again (it was
	// hidden with mpv, FollowsAutoPlay): the mpv player sends the user's choice to the backend before every play (set_auto_play)

	// ---- Seaglass 1.1.4 (UX review, prioritised fix 15): Settings > Other devices, from the old profile flyout

	/// <summary>
	/// SyncPlay plays in every player (1.19: the mpv player too, Beta), and only
	/// for an account the server allows it (its policy's SyncPlayAccess). Otherwise its button is disabled and the card says
	/// why rather than vanishing (layout audit, item 18: choosing it used to do nothing at all).
	/// </summary>
	public bool IsSyncPlayAvailable => !OnSilo && SyncPlayAllowed(CurrentUser()); // 1.19: with the mpv player too

	// Nixie 1.23 (settings pass): a native Silo sign-in has no SyncPlay groups (SiloClient lists none and starts none). The card said
	// "join a group or start one" and its button opened an empty picker; now it is off there and names what works instead
	private static bool OnSilo => SessionInfo.Kind == ServerSessionKind.Silo;

	/// <summary>What the SyncPlay card says on a Silo sign-in.</summary>
	public const string SyncPlayOnSilo = "Groups for watching in step. Not available on Silo: use Watch together instead (W in the player, or a title's menu).";

	/// <summary>The signed-in user, whose policy says whether SyncPlay is allowed (tests set it).</summary>
	internal Func<UserDto?> CurrentUser { get; set; } = () => SessionInfo.CurrentUser;

	/// <summary>Whether the server lets this account use SyncPlay (no policy known: assume it does, the server decides).</summary>
	public static bool SyncPlayAllowed(UserDto? user) => user?.Policy?.SyncPlayAccess is not UserPolicy_SyncPlayAccess.None;

	public string SyncPlayDescription =>
		OnSilo ? SyncPlayOnSilo
		: !SyncPlayAllowed(CurrentUser()) ? "Watch in step with other people on this server. Not available on this server: it doesn't allow SyncPlay for your account."
		// review: a join-only account was offered "New group", which did nothing
		: CurrentUser()?.Policy?.SyncPlayAccess == UserPolicy_SyncPlayAccess.JoinGroups ? "Watch in step with other people on this server: join a group. Your account can't start one here."
		: "Watch in step with other people on this server: join a group or start one.";

	/// <summary>
	/// The server's administration (the old Dashboard: users, libraries, playback, activity, scheduled tasks) for an
	/// administrator only, from Settings > Servers and accounts.
	/// </summary>
	public static bool ShowsServerAdministration(UserDto? user) => user?.Policy?.IsAdministrator == true;

	/// <summary>Seaglass: the choices for Settings > Appearance > Glass.</summary>
	public static IReadOnlyList<GlassChoiceItem> GlassChoices { get; } =
	[
		new(GlassChoice.Automatic, "Automatic", "Follows Windows: transparency effects, animation effects and high contrast."),
		new(GlassChoice.Full, "Full", "Frosted glass and motion."),
		new(GlassChoice.Reduced, "Reduced", "Frosted glass, with fades only."),
		new(GlassChoice.Solid, "Solid", "Opaque surfaces, no transparency."),
	];

	/// <summary>Saved on this PC when it changes; the app applies it (FluentFin.Services.GlassSetting) as the page hears the change.</summary>
	public GlassChoice Glass
	{
		get => field;
		set
		{
			if (SetProperty(ref field, value))
			{
				settings.Glass = value;
				OnPropertyChanged(nameof(SelectedGlass));
			}
		}
	}

	public GlassChoiceItem SelectedGlass
	{
		get => GlassChoices.First(x => x.Choice == Glass);
		set
		{
			if (value is not null)
			{
				Glass = value.Choice;
			}
		}
	}

	/// <summary>fluentfin-mpv: the choices for who draws the player controls (docs/research/player-controls.md).</summary>
	public static IReadOnlyList<MpvPlayerControlsChoice> PlayerControlsChoices { get; } =
	[
		new(MpvPlayerControls.FluentFin, AppIdentity.Name),
		new(MpvPlayerControls.Mpv, "mpv"),
	];

	/// <summary>Used from the next playback on (a change restarts the backend then, docs/BRIDGE.md §3 window_locked).</summary>
	public MpvPlayerControls PlayerControls
	{
		get => field;
		set
		{
			if (SetProperty(ref field, value))
			{
				settings.MpvPlayerControls = value;
				OnPropertyChanged(nameof(SelectedPlayerControls));
			}
		}
	}

	public MpvPlayerControlsChoice? SelectedPlayerControls
	{
		get => PlayerControlsChoices.FirstOrDefault(x => x.Controls == PlayerControls);
		set
		{
			if (value is not null)
			{
				PlayerControls = value.Controls;
			}
		}
	}

	/// <summary>The server being told of a picked player (<see cref="IJellyfinClient.UpdateCapabilities"/>); for tests.</summary>
	internal Task PlayerChanged { get; private set; } = Task.CompletedTask;

	/// <summary>
	/// Empty = found automatically; see <see cref="SettingKeys.MpvBackendCommand"/>. Seaglass 1.1.4 (interaction audit, item 17):
	/// a change takes effect at once: an idle backend is shut down, so the next playback starts one with the new command (it
	/// used to wait for the next time the backend started, often the next run of Seaglass).
	/// </summary>
	public string MpvBackendCommand
	{
		get => field;
		set
		{
			if (SetProperty(ref field, value ?? ""))
			{
				var command = field.Trim();
				if (settings.MpvBackendCommand != command)
				{
					settings.MpvBackendCommand = command;
					BackendRestarted = RestartIdleBackendAsync();
				}
			}
		}
	} = "";

	/// <summary>The idle backend's shutdown after a command change (<see cref="MpvBackendCommand"/>); for tests.</summary>
	internal Task BackendRestarted { get; private set; } = Task.CompletedTask;

	/// <summary>Shuts a running backend down when nothing plays; a playing one keeps its command until it next starts. Never throws.</summary>
	private async Task RestartIdleBackendAsync()
	{
		try
		{
			if (mpvBackend.Status.State is MpvBackendState.Running or MpvBackendState.Starting && mpvPlayback?.HasPlayback != true)
			{
				await mpvBackend.ShutdownAsync();
			}
		}
		catch (Exception)
		{
			// the next start uses the new command anyway
		}
	}

	[ObservableProperty]
	public partial string MpvBackendStatus { get; set; } = "";

	// ---- fluentfin-mpv: Settings > Playback (docs/research/ux-review.md T1)

	/// <summary>The server-side preferences: loading, failed with Retry, or shown.</summary>
	public LoadState PlaybackPreferences { get; } = new("your playback preferences");

	public static IReadOnlyList<SubtitleModeChoice> SubtitleModes { get; } =
	[
		new(UserConfiguration_SubtitleMode.Default, "Default", "Subtitles marked default or forced, in your language when there is a choice."),
		new(UserConfiguration_SubtitleMode.Smart, "Smart", "Subtitles in your language when the audio is in another language."),
		new(UserConfiguration_SubtitleMode.Always, "Always", "Subtitles in your language, whatever the audio."),
		new(UserConfiguration_SubtitleMode.OnlyForced, "Only forced", "Only subtitles marked forced (signs, foreign dialogue)."),
		new(UserConfiguration_SubtitleMode.None, "None", "No subtitles unless you turn them on."),
	];

	/// <summary>"Any language" first, then the server's languages by name.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<LanguageChoice> Languages { get; private set; } = [AnyLanguage];

	[ObservableProperty]
	public partial LanguageChoice? AudioLanguage { get; set; }

	[ObservableProperty]
	public partial LanguageChoice? SubtitleLanguage { get; set; }

	[ObservableProperty]
	public partial SubtitleModeChoice? SubtitleMode { get; set; }

	[ObservableProperty]
	public partial bool AutoPlayNextEpisode { get; set; }

	/// <summary>Why the last change did not reach the server (empty: saved).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSaveError))]
	public partial string SaveError { get; private set; } = "";

	public bool HasSaveError => !string.IsNullOrEmpty(SaveError);

	public static LanguageChoice AnyLanguage { get; } = new("", "Any language");

	/// <summary>
	/// How long the preferences must stay unchanged before they are saved: arrowing through a closed list is one save, not
	/// one for each item passed. Leaving the page saves at once.
	/// </summary>
	public TimeSpan SaveDelay { get; set; } = TimeSpan.FromMilliseconds(500);

	// 1.5 fixes
	/// <summary>
	/// Kept on this PC: the switch over <see cref="SettingKeys.LeaveOutRewatching"/>. Home and a show's page follow it on their
	/// next visit: the saved Home page is marked stale (the review's M1: Home served it for up to 5 minutes), so the next visit
	/// asks the server again with the new choice.
	/// </summary>
	public bool IncludeRewatching
	{
		get => !settings.LeaveOutRewatching;
		set
		{
			if (settings.LeaveOutRewatching == value)
			{
				settings.LeaveOutRewatching = !value;
				homeCache?.MarkStale();
				OnPropertyChanged();
			}
		}
	}

	/// <summary>
	/// 1.13 (D1): Kept on this PC: the switch over <see cref="SettingKeys.HomeNewInEachLibrary"/>. Off: Home's "New films" and "New shows";
	/// on: a "New in" row for each library. Home follows it on its next visit (the saved page is marked stale, as above).
	/// </summary>
	public bool NewInEachLibrary
	{
		get => settings.HomeNewInEachLibrary;
		set
		{
			if (settings.HomeNewInEachLibrary != value)
			{
				settings.HomeNewInEachLibrary = value;
				homeCache?.MarkStale();
				OnPropertyChanged();
			}
		}
	}

	/// <summary>1.13 (D1): the switch's words (Settings, under Home's other switches).</summary>
	public const string NewInEachLibraryText = "Home shows one New films and one New shows row. Turn this on for a row of the newest in each library instead. Only on this PC.";

	/// <summary>Kept on this PC: Home's N and C keys (the switch over <see cref="SettingKeys.HomeLetterKeysOff"/>); at once.</summary>
	public bool HomeLetterKeys
	{
		get => !settings.HomeLetterKeysOff;
		set
		{
			if (settings.HomeLetterKeysOff == value)
			{
				settings.HomeLetterKeysOff = !value;
				OnPropertyChanged();
			}
		}
	}
	// END 1.5 fixes

	// devlogs (2026-12-06): Settings > About, "Detailed logs"
	/// <summary>The switch's words (the owner's, 2026-12-06).</summary>
	public const string DetailedLogsText = "Keeps a fuller log on this PC to help track down problems. Nothing is sent anywhere.";

	/// <summary>
	/// Kept on this PC (<see cref="SettingKeys.DetailedLogs"/>). Shown on when saved on, or when <c>NIXIE_LOG_LEVEL</c> asks for detail;
	/// the variable decides then, and the switch can't change it (<see cref="DetailedLogsChangeable"/>). The app's log follows at once;
	/// an idle player starts again with it (as a new backend command does), a playing one at its next start.
	/// </summary>
	public bool DetailedLogs
	{
		get => logDetail?.Current.SetByEnvironment == true ? logDetail.Current.Detailed : settings.DetailedLogs;
		set
		{
			if (!DetailedLogsChangeable || settings.DetailedLogs == value)
			{
				return;
			}

			settings.DetailedLogs = value;
			var before = logDetail?.Current;
			logDetail?.SwitchTo(value);
			if (logDetail is not null && logDetail.Current.Level != before?.Level)
			{
				BackendRestarted = RestartIdleBackendAsync();
			}

			OnPropertyChanged();
		}
	}

	/// <summary>False when <c>NIXIE_LOG_LEVEL</c> decides this run's level.</summary>
	public bool DetailedLogsChangeable => logDetail?.Current.SetByEnvironment != true;

	/// <summary>What the switch adds for a copy that keeps the fuller log whatever it says (a dev build, a test copy).</summary>
	public const string DetailedAnywayText = "This copy of Nixie keeps the fuller log either way.";

	/// <summary>
	/// The switch's description: its words, and why it can't change things when it can't. A copy detailed anyway is a dev build or a
	/// test copy (a data folder of its own): words that fit both (the review's Nit, devlogs).
	/// </summary>
	public string DetailedLogsDescription => logDetail switch
	{
		{ Current.SetByEnvironment: true } => $"{DetailedLogsText} Set on this PC by {NixieLogLevel.Variable}.",
		{ DetailedAnyway: true } => $"{DetailedLogsText} {DetailedAnywayText}",
		_ => DetailedLogsText,
	};
	// end devlogs

	/// <summary>Kept on this PC: see <see cref="SettingKeys.ShowSkipPrompt"/>.</summary>
	public bool ShowSkipPrompt
	{
		get => settings.ShowSkipPrompt;
		set
		{
			if (settings.ShowSkipPrompt != value)
			{
				settings.ShowSkipPrompt = value;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>Nixie 1.15 (bar): kept on this PC, see <see cref="SettingKeys.MakeFramePreviews"/>. Read when a play starts and by the open player.</summary>
	public bool MakeFramePreviews
	{
		get => settings.MakeFramePreviews;
		set
		{
			if (settings.MakeFramePreviews != value)
			{
				settings.MakeFramePreviews = value;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>Kept on this PC: see <see cref="SettingKeys.AskStillWatching"/>. Read when a player page opens.</summary>
	public bool AskStillWatching
	{
		get => settings.AskStillWatching;
		set
		{
			if (settings.AskStillWatching != value)
			{
				settings.AskStillWatching = value;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>Kept on this PC: see <see cref="SettingKeys.LookUpIntrosOnline"/>. Reaches the backend with the next play.</summary>
	public bool LookUpIntrosOnline
	{
		get => settings.LookUpIntrosOnline;
		set
		{
			if (settings.LookUpIntrosOnline != value)
			{
				settings.LookUpIntrosOnline = value;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>Kept on this PC: see <see cref="SettingKeys.OpenRouterPort"/>. Turning it off closes a port that is open now.</summary>
	public bool OpenRouterPort
	{
		get => settings.OpenRouterPort;
		set
		{
			if (settings.OpenRouterPort != value)
			{
				settings.OpenRouterPort = value;
				OnPropertyChanged();
				if (!value)
				{
					Social.PortOpening.Current?.CloseInBackground(); // a switch turned off stops in-flight work too
				}
			}
		}
	}

	/// <summary>Kept on this PC: see <see cref="SettingKeys.LearnIntros"/>. Reaches the backend with the next play.</summary>
	public bool LearnIntros
	{
		get => settings.LearnIntros;
		set
		{
			if (settings.LearnIntros != value)
			{
				settings.LearnIntros = value;
				OnPropertyChanged();
			}
		}
	}

	// 1.6 skip: skip rules (docs/BRIDGE.md §4). "Forget learned intros" became the list's Forget all: the backend keeps
	// the learned intros with the rules now, and is the one that forgets them.

	/// <summary>"Ads and previews the server marks": Off, Show a Skip button, Skip them by itself.</summary>
	public static IReadOnlyList<SkipChoice> AdsAndPreviewsChoices { get; } =
	[
		new("off", "Off"),
		new("ask", "Show a Skip button"),
		new("always", "Skip them by itself"),
	];

	/// <summary>"When a show has a skip rule": Show a Skip button, Skip it by itself.</summary>
	public static IReadOnlyList<SkipChoice> SkipRuleChoices { get; } =
	[
		new("ask", "Show a Skip button"),
		new("always", "Skip it by itself"),
	];

	/// <summary>Kept on this PC: see <see cref="SettingKeys.AdsAndPreviewsAction"/>. Reaches the backend with the next play.</summary>
	public SkipChoice? SelectedAdsAndPreviews
	{
		get => AdsAndPreviewsChoices.FirstOrDefault(x => x.Value == BridgeSkipCommands.SegmentAction(settings.AdsAndPreviewsAction)) ?? AdsAndPreviewsChoices[1];
		set
		{
			if (value is not null && settings.AdsAndPreviewsAction != value.Value)
			{
				settings.AdsAndPreviewsAction = value.Value;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>Kept on this PC: see <see cref="SettingKeys.SkipRuleAction"/>. A rule's own choice wins.</summary>
	public SkipChoice? SelectedSkipRuleAction
	{
		get => SkipRuleChoices.FirstOrDefault(x => x.Value == BridgeSkipCommands.RuleAction(settings.SkipRuleAction)) ?? SkipRuleChoices[0];
		set
		{
			if (value is not null && settings.SkipRuleAction != value.Value)
			{
				settings.SkipRuleAction = value.Value;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>
	/// The "Skip rules" list, read from the backend when its expander opens (<see cref="LoadSkipRulesCommand"/>). 1.23: Find a
	/// setting reads the shows' names from the backend's file instead (<see cref="SkipRulesList.ShowFromFile"/>), so typing starts no backend.
	/// </summary>
	public SkipRulesList SkipRules => field ??= new SkipRulesList(mpvBackend, () =>
		MpvIdentity.FromSession(settings) is { } identity ? (identity.ServerId, identity.UserId) : (null, null),
		() => knownFolders is null ? null : SkipRulesFile.PathIn(knownFolders.ApplicationData));

	[RelayCommand]
	private Task LoadSkipRules() => SkipRules.LoadAsync();

	/// <summary>A row's Forget: one rule or learned intro, or a show with everything of it.</summary>
	[RelayCommand]
	private Task ForgetSkipRule(SkipRuleRow? row) => row is null ? Task.CompletedTask : SkipRules.ForgetAsync(row);

	/// <summary>Forget all, after a yes to <see cref="ForgetAllSkipRulesPrompt"/> (button review A39's rule: nothing goes unasked).</summary>
	[RelayCommand]
	private async Task ForgetAllSkipRules()
	{
		if (!await Asked(ForgetAllSkipRulesPrompt))
		{
			return;
		}

		await SkipRules.ForgetAllAsync();
	}
	// end 1.6 skip

	/// <summary>Kept on this PC: see <see cref="SettingKeys.MouseWheelVolume"/>.</summary>
	public bool MouseWheelVolume
	{
		get => settings.MouseWheelVolume;
		set
		{
			if (settings.MouseWheelVolume != value)
			{
				settings.MouseWheelVolume = value;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>Kept on this PC: see <see cref="SettingKeys.VolumeStep"/>; a double for the NumberBox, saved whole, 1 to 20.</summary>
	public double VolumeStep
	{
		get => settings.VolumeStep;
		set
		{
			var step = double.IsNaN(value) ? settings.VolumeStep : (int)Math.Clamp(Math.Round(value), 1, 20);
			if (settings.VolumeStep != step)
			{
				settings.VolumeStep = step;
			}

			// also when the box held something out of range: it shows the value that was kept
			OnPropertyChanged();
		}
	}

	public Task OnNavigatedFrom()
	{
		_statusSubscription?.Dispose();
		_statusSubscription = null;
		if (silo is not null && _siloWatched)
		{
			silo.Changed -= OnSiloChanged; // 1.10 (silo, the review's Minor 6)
			_siloWatched = false;
		}
		PlaybackPreferences.Reset();

		// a change still waiting for its save goes now
		if (Interlocked.Exchange(ref _pendingSave, null) is { } pending)
		{
			pending.Cancel();
			_ = SavePlaybackPreferences();
		}

		return Task.CompletedTask;
	}

	public async Task OnNavigatedTo(object parameter)
	{
		// fluentfin-mpv (release 1.0): shown, not saved. The effective player can be the fallback for a saved choice this
		// copy cannot run (VLC, Flyleaf in the release), and only a pick may replace the saved one.
		_loadingPlayer = true;
		try
		{
			MediaPlayerType = settings.MediaPlayer;
		}
		finally
		{
			_loadingPlayer = false;
		}
		MpvBackendCommand = settings.MpvBackendCommand;
		PlayerControls = settings.MpvPlayerControls;
		Glass = settings.Glass;

		_statusSubscription?.Dispose();
		_statusSubscription = mpvBackend.StatusChanged
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(status => MpvBackendStatus = status.Describe());

		ShowSilo(); // 1.10 (silo, B0)
		if (silo is not null && !_siloWatched)
		{
			_siloWatched = true;
			silo.Changed += OnSiloChanged; // the review's Minor 6: and off again when the page is left
		}

		_ = ProbeSiloAsync();

		await PlaybackPreferences.RunAsync(LoadPlaybackPreferences);
	}

	// ---- 1.10 (silo, B0): the server's details: its Silo sign-in beside the Jellyfin one

	private bool _siloWatched;

	private void OnSiloChanged(object? sender, EventArgs e) => RxSchedulers.MainThreadScheduler.Schedule(ShowSilo);

	/// <summary>The signed-in server is a Silo server (added at Silo's address, its reads looked like Silo's, or a native session is kept): the Silo card shows.</summary>
	[ObservableProperty]
	public partial bool SiloShown { get; set; }

	/// <summary>A native Silo session is kept beside the Jellyfin sign-in: the card offers Sign out of Silo, else Sign in to Silo too.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SiloSignedOut))]
	public partial bool SiloSignedIn { get; set; }

	public bool SiloSignedOut => !SiloSignedIn && !SiloHeld;

	/// <summary>
	/// 1.22: a Silo session is kept beside the Jellyfin sign-in, and Nixie did not use it: its address isn't encrypted and may
	/// be another device on this network. Nothing of it was sent. The card says so and has the yes (Sign in to Silo here).
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SiloSignedOut))]
	public partial bool SiloHeld { get; set; }

	/// <summary>1.22: the yes was given on this network, which has a name of its own: the card offers Remember this network.</summary>
	[ObservableProperty]
	public partial bool SiloCanRemember { get; set; }

	private bool _siloNetworkRemembered; // this visit: the card says so

	/// <summary>The held card's one sentence.</summary>
	public static string SiloHeldWords(string siloUrl) => $"Silo isn't signed in on this network: its address, {siloUrl}, isn't encrypted.";

	public const string SiloNetworkRemembered = " Silo signs in by itself on this network now.";

	/// <summary>The yes: the kept Silo session is in use from now on, on this network, for this run.</summary>
	[RelayCommand]
	private void SignInToSiloHere()
	{
		silo?.AllowHeld(CurrentKey);
		ShowSilo();
	}

	/// <summary>This network is remembered for the server: the next start here uses the kept Silo session by itself.</summary>
	[RelayCommand]
	private void RememberSiloNetwork()
	{
		_siloNetworkRemembered = silo?.RememberNetwork(CurrentKey) == true || _siloNetworkRemembered;
		ShowSilo();
	}

	/// <summary>What the card says of it (plain: where, and as which profile; never a token).</summary>
	[ObservableProperty]
	public partial string SiloStatus { get; set; } = "";

	/// <summary>Silo's own address the server was added from ("" when not known): the sign-in starts with it.</summary>
	public string SiloAddress => titleBar?.CurrentServer?.SiloUrl ?? "";

	/// <summary>Opens the Silo sign-in (set by the page: a dialog with Silo's address, then its sign-in).</summary>
	public Func<Task>? OpenSiloSignIn { get; set; }

	/// <summary>Sign in to Silo too: a native sign-in kept beside the Jellyfin one, which stays as it is.</summary>
	[RelayCommand]
	private Task SignInToSilo() => OpenSiloSignIn?.Invoke() ?? Task.CompletedTask;

	/// <summary>Sign out of Silo: the native session ends (on Silo and on this PC); the Jellyfin sign-in goes on.</summary>
	[RelayCommand]
	private async Task SignOutOfSilo()
	{
		if (silo is not null)
		{
			await silo.EndNativeAsync();
		}

		ShowSilo();
	}

	/// <summary>
	/// A server added through its Jellyfin layer (no Silo address saved, or 2a from before 1.10) is Silo only by what a detail read shows
	/// (<see cref="Services.ServerKind"/>: Silo's stand-in file paths). Not known yet when Settings opens: one detail read of one title the
	/// index has, once per sign-in (the review's Minor 6: remembered by the run's <see cref="Services.SiloSessions"/>, not by this page,
	/// so Settings opened again asks nothing), so the card can offer "Sign in to Silo too". Never throws.
	/// </summary>
	private async Task ProbeSiloAsync()
	{
		try
		{
			var key = CurrentKey;
			if (silo is null || SiloShown || titleBar?.User is null || SessionInfo.Kind == ServerSessionKind.Silo || silo.Probed(key)
				|| SmartCollectionServices.Index?.Current?.Entries.FirstOrDefault(x => x.Kind == SmartCollections.IndexKind.Movie) is not { } film
				|| !silo.MarkProbed(key))
			{
				return;
			}

			await jellyfinClient.GetItem(film.Id);
			ShowSilo();
		}
		catch (Exception)
		{
			// the card stays as it was
		}
	}

	/// <summary>The account key of the sign-in in use (<see cref="Services.HomeCache.FileKey"/>).</summary>
	private string CurrentKey => Services.HomeCache.FileKey(jellyfinClient.BaseUrl, jellyfinClient.UserId);

	public void ShowSilo()
	{
		var described = silo?.Describe(CurrentKey);
		SiloSignedIn = described is not null;
		var heldAt = described is null ? silo?.HeldAddress(CurrentKey) : null;
		SiloHeld = heldAt is not null;
		SiloCanRemember = described is not null && silo?.CanRememberNetwork(CurrentKey) == true;
		// 1.11 (silo, S1): not on a native Silo sign-in: it is the sign-in itself (the card is for a Jellyfin sign-in's Silo extras)
		SiloShown = silo is not null && titleBar?.User is not null && SessionInfo.Kind != ServerSessionKind.Silo
			&& (described is not null || heldAt is not null || SiloAddress.Length > 0 || Services.ServerKind.IsSilo(jellyfinClient.BaseUrl));
		SiloStatus = heldAt is not null ? SiloHeldWords(heldAt) : SiloWords(described) + (described is not null && _siloNetworkRemembered ? SiloNetworkRemembered : "");
		OnPropertyChanged(nameof(SiloAddress));
	}

	/// <summary>The Silo card's words: where Nixie is signed in to Silo and as which profile, or what signing in does.</summary>
	public static string SiloWords((string SiloUrl, string? ProfileName, bool Remembered)? described) => described switch
	{
		{ } d => $"Signed in to Silo at {HostOf(d.SiloUrl)}{(d.ProfileName is { Length: > 0 } p ? $" as {p}" : "")}. Its keywords, critics' scores and box sets fill in Collections."
			+ (d.Remembered ? "" : " This Silo sign-in isn't kept for the next start."),
		null => $"Signing in to Silo itself lets {AppIdentity.Name} read its keywords, critics' scores and box sets for Collections. The Jellyfin sign-in stays as it is.",
	};

	private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Authority : url;
	// end 1.10

	/// <summary>
	/// fluentfin-mpv: the user's playback preferences as the server keeps them (the same ones jellyfin-web shows). They
	/// reach every player: the server picks each item's default audio and subtitle tracks from them, and the MPV backend
	/// plays those defaults when no rule of its own applies.
	/// </summary>
	private async Task<LoadOutcome> LoadPlaybackPreferences()
	{
		if (SiloProfile is { } siloProfile)
		{
			return await LoadSiloPreferences(siloProfile); // 1.21: this PC's choices over the Silo profile's (SettingsViewModel.Silo.cs)
		}

		ShowSiloSources(null);
		var userTask = jellyfinClient.GetCurrentUser();
		var culturesTask = jellyfinClient.GetCultures();
		var user = await userTask;
		if (user?.Configuration is not { } configuration)
		{
			return LoadMessages.CouldNotLoad("your playback preferences");
		}

		ShowPreferences(user.Id, configuration, await LanguagesOf(culturesTask));
		return LoadOutcome.Loaded;
	}

	private static async Task<List<LanguageChoice>> LanguagesOf(Task<List<CultureDto>> culturesTask)
	{
		List<CultureDto> cultures;
		try
		{
			cultures = await culturesTask ?? [];
		}
		catch (Exception)
		{
			// the list of languages is a nicety: the saved ones are still shown
			cultures = [];
		}

		return cultures
			.Where(x => !string.IsNullOrEmpty(x.ThreeLetterISOLanguageName) && !string.IsNullOrEmpty(x.DisplayName))
			.GroupBy(x => x.ThreeLetterISOLanguageName!, StringComparer.OrdinalIgnoreCase)
			.Select(x => new LanguageChoice(x.Key, x.First().DisplayName!))
			.OrderBy(x => x.Name, StringComparer.CurrentCulture)
			.ToList();
	}

	private void ShowPreferences(Guid? userId, UserConfiguration configuration, List<LanguageChoice> languages)
	{
		_showingPreferences = false;
		try
		{
			_loadedUserId = userId;
			Languages = [AnyLanguage, .. languages, .. Missing(languages, configuration.AudioLanguagePreference, configuration.SubtitleLanguagePreference)];
			AudioLanguage = Find(configuration.AudioLanguagePreference);
			SubtitleLanguage = Find(configuration.SubtitleLanguagePreference);
			SubtitleMode = SubtitleModes.FirstOrDefault(x => x.Mode == configuration.SubtitleMode) ?? SubtitleModes[0];
			AutoPlayNextEpisode = configuration.EnableNextEpisodeAutoPlay ?? true;
			SaveError = "";
		}
		finally
		{
			_showingPreferences = true;
		}
	}

	/// <summary>A saved language the server's list lacks is kept, under its code, rather than lost on the next save.</summary>
	private static IEnumerable<LanguageChoice> Missing(List<LanguageChoice> known, params string?[] codes) => codes
		.Where(code => !string.IsNullOrEmpty(code) && !known.Any(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)))
		.Distinct(StringComparer.OrdinalIgnoreCase)
		.Select(code => new LanguageChoice(code!, code!));

	private LanguageChoice Find(string? code) =>
		Languages.FirstOrDefault(x => string.Equals(x.Code, code ?? "", StringComparison.OrdinalIgnoreCase)) ?? AnyLanguage;

	// a list that empties its selection (its items replaced) is not a choice: only a picked value is saved
	partial void OnAudioLanguageChanged(LanguageChoice? value) => SaveIfPicked(value);

	partial void OnSubtitleLanguageChanged(LanguageChoice? value) => SaveIfPicked(value);

	partial void OnSubtitleModeChanged(SubtitleModeChoice? value) => SaveIfPicked(value);

	private void SaveIfPicked(object? value)
	{
		if (value is not null)
		{
			SaveSoon();
		}
	}

	partial void OnAutoPlayNextEpisodeChanged(bool value) => SaveSoon();

	/// <summary>Saves once the preferences have stayed unchanged for <see cref="SaveDelay"/> (each change restarts the wait).</summary>
	private void SaveSoon()
	{
		if (!_showingPreferences || _loadedUserId is null)
		{
			return;
		}

		if (_siloPage is not null)
		{
			_ = SavePlaybackPreferences(); // 1.21: kept on this PC, so nothing to spare a server: at once
			return;
		}

		var pending = new CancellationTokenSource();
		Interlocked.Exchange(ref _pendingSave, pending)?.Cancel();
		_ = SaveAfterDelay(pending);
	}

	private async Task SaveAfterDelay(CancellationTokenSource pending)
	{
		try
		{
			await Task.Delay(SaveDelay, pending.Token);
		}
		catch (OperationCanceledException)
		{
			return;
		}

		if (Interlocked.CompareExchange(ref _pendingSave, null, pending) == pending)
		{
			await SavePlaybackPreferences();
		}
	}

	/// <summary>1.6.1 (BH-151-m2): Playback preferences' failed Save, in words that name an ended sign-in.</summary>
	internal static string ChangeDidNotReach() => LoadMessages.ActionFailed($"Your change didn't reach {LoadMessages.ServerName()}",
		$"Your change didn't reach {LoadMessages.ServerName()}. Check this PC's connection, then try again."); // 1.7.3 (rule 11): it said "Check that the server is running"

	/// <summary>
	/// fluentfin-mpv: saves this page's four fields into the user's configuration as the server has it now, read just
	/// before (as jellyfin-web does): a change made elsewhere while the page was open is kept, not undone by an old copy.
	/// Only for the user the page was loaded for: after a switch of user the save is dropped. One save at a time, each with
	/// the latest values. A failure is said on the page with Try again; the values stay as picked. The session's copy is
	/// updated, so FluentFin's own players follow at once.
	/// </summary>
	[RelayCommand]
	private async Task SavePlaybackPreferences()
	{
		if (!_showingPreferences || _loadedUserId is not { } loadedUser)
		{
			return;
		}

		if (_siloPage is not null || SiloProfile is not null)
		{
			await SaveOnThisPc(); // 1.21: nothing goes to Silo until Save to Silo profile
			return;
		}

		await _saving.WaitAsync();
		try
		{
			var fresh = await jellyfinClient.GetCurrentUser();
			if (fresh?.Configuration is not { } configuration || fresh.Id is not { } userId)
			{
				SaveError = ChangeDidNotReach();
				return;
			}

			if (userId != loadedUser)
			{
				// signed in as someone else since the page was loaded: these were the other user's preferences
				SaveError = "";
				return;
			}

			// 1.12.3 play: the Subtitles mode and the preferred subtitle language as the server had them, to tell a change of either
			var modeBefore = configuration.SubtitleMode ?? UserConfiguration_SubtitleMode.Default;
			var subtitleLanguageBefore = configuration.SubtitleLanguagePreference ?? "";
			configuration.AudioLanguagePreference = AudioLanguage?.Code ?? "";
			configuration.SubtitleLanguagePreference = SubtitleLanguage?.Code ?? "";
			configuration.SubtitleMode = SubtitleMode?.Mode ?? UserConfiguration_SubtitleMode.Default;
			configuration.EnableNextEpisodeAutoPlay = AutoPlayNextEpisode;

			if (await jellyfinClient.SaveUserConfiguration(userId, configuration))
			{
				SaveError = "";
				if (SessionInfo.CurrentUser is { } user && user.Id == userId)
				{
					user.Configuration = configuration;
				}

				// 1.12.3 play (the review): a new preferred subtitle language is a change of what Settings says too
				var subtitlesChanged = configuration.SubtitleMode != modeBefore
					|| !string.Equals(configuration.SubtitleLanguagePreference ?? "", subtitleLanguageBefore, StringComparison.OrdinalIgnoreCase);
				if (subtitlesChanged && MpvIdentity.FromSession(settings) is { } identity && identity.UserId == userId.ToString("N"))
				{
					// 1.12.3 play: Settings still means what it says: the subtitles kept on or off in the player go
					_ = KeptTrackChoices.ForgetSubtitlesAsync(mpvBackend, identity.ServerId, identity.UserId);
				}
			}
			else
			{
				SaveError = ChangeDidNotReach();
			}
		}
		finally
		{
			_saving.Release();
		}
	}

	/// <summary>
	/// Seaglass 1.1.3 (UX review, prioritised fix 2): asks before a saved server or sign-in goes; set by the page (a dialog
	/// whose default button is Cancel). Without it nothing is removed.
	/// </summary>
	public Func<ConfirmPrompt, Task<bool>>? Confirm { get; set; }

	private async Task<bool> Asked(ConfirmPrompt prompt) => Confirm is { } confirm && await confirm(prompt);

	private static string Named(SavedServer server) =>
		!string.IsNullOrWhiteSpace(server.DisplayName) ? server.DisplayName.Trim()
		: !string.IsNullOrWhiteSpace(server.PublicUrl) ? server.PublicUrl.Trim()
		: "this server";

	/// <summary>
	/// What Remove server asks: the server is named, and what goes (on this PC only). 174-sessions (BS-m2): the server signed
	/// in to (<paramref name="inUse"/>) says that Nixie signs out of it first.
	/// </summary>
	public static ConfirmPrompt RemoveServerPrompt(SavedServer server, bool inUse = false) => new(
		$"Remove {Named(server)}?",
		(inUse ? $"{AppIdentity.Name} signs you out of it, then forgets" : $"{AppIdentity.Name} forgets") + server.Users.Count switch
		{
			0 => " this server. Nothing changes on the server; sign in to add it again.",
			1 => $" this server and the sign-in saved for {server.Users[0].Username}, with its saved home page. Nothing changes on the server; sign in to add it again.",
			var n => $" this server and its {n} saved sign-ins, with their saved home pages. Nothing changes on the server; sign in to add it again.",
		},
		"Remove");

	/// <summary>174-sessions (BS-m2): the server Nixie is signed in to now.</summary>
	private bool InUse(SavedServer server) =>
		titleBar is { User: not null, CurrentServer: { } current } &&
		(ReferenceEquals(current, server) || (server.Id.Length > 0 && current.Id == server.Id));

	/// <summary>What Remove asks for one saved sign-in: the user and the server are named.</summary>
	public static ConfirmPrompt RemoveUserPrompt(SavedServer server, SavedUser user) => new(
		$"Remove {user.Username} from {Named(server)}?",
		$"{AppIdentity.Name} forgets the sign-in saved for {user.Username} on this PC, with its saved home page. The account on the server is not changed.",
		"Remove");

	/// <summary>1.6 skip: what the skip rules' "Forget all" asks.</summary>
	public static ConfirmPrompt ForgetAllSkipRulesPrompt { get; } = new(
		"Forget all skip rules?",
		"Every part you set to skip, and every intro learned from your skips, stops being skipped on this PC. The player learns again from your next skips.",
		"Forget all");

	/// <summary>
	/// Seaglass 1.1.3: the accessible name of a saved sign-in's button; 1.1.4 (button review A48): "Remove sign-in", as it
	/// reads ("Remove the sign-in for alice").
	/// </summary>
	public static string RemoveUserLabel(string username) => $"Remove the sign-in for {username}";

	/// <summary>Seaglass 1.1.3: the accessible name of a saved server's Remove button ("Remove server Home").</summary>
	public static string RemoveServerLabel(string displayName) => string.IsNullOrWhiteSpace(displayName) ? "Remove server" : $"Remove server {displayName.Trim()}";

	// fluentfin-mpv: a saved login that goes takes its saved home page (watch history) with it (HomeCache.ForgetLogin)
	// Seaglass 1.1.3: only after the user said yes to RemoveServerPrompt
	// 174-sessions (BS-m2): the server signed in to is signed out of first (Nixie stayed signed in to a server it no longer
	// listed, and the next start showed none)
	[RelayCommand]
	private async Task DeleteServer(SavedServer server)
	{
		var inUse = InUse(server);
		if (!await Asked(RemoveServerPrompt(server, inUse)))
		{
			return;
		}

		// 1.7.5 (the bug hunt): the sessions kept on the server for its saved sign-ins (Switch user keeps a Quick Connect one alive),
		// but the one in use, which Sign out below ends; once forgotten here, nothing could end them.
		// 1.16.1 (hunt BH-1219-m1): the server goes from the list first and they are ended after, each up to 5 s on a slow or offline server
		var users = server.Users.ToList();
		var current = inUse ? titleBar?.User?.Name : null;
		Servers.Remove(server);
		settings.ForgetKeptChoices(server); // 1.16.1 (hunt BH-1219-m2)
		if (sessions is not null)
		{
			await sessions.EndKeptSessions(server, users.Where(x => !SavedSignIns.SameUserName(x.Username, current)).ToList());
		}

		try
		{
			if (silo is not null)
			{
				await silo.ForgetServerAsync(server); // 1.10 (silo, B0): and every kept native Silo session of it (the one in use too)
			}
		}
		finally
		{
			// 1.22 (the review's Major 1): the yes to its home address on this network goes with it, after the sessions above
			// were judged by it (as the server list's Remove does)
			ServerAddressChoice.Forget(ServerAddressChoice.KeyOf(server));
		}

		foreach (var user in users)
		{
			await homeCache.ForgetLogin(server.Id, user.Username);
		}

		if (inUse && InUse(server))
		{
			await titleBar!.Logout();
		}
	}

	/// <summary>
	/// fluentfin-mpv: Delete User on a saved server: the saved login goes, and the home page saved for it. Seaglass 1.1.3: only
	/// after the user said yes to <see cref="RemoveUserPrompt"/>; true when it went.
	/// </summary>
	public async Task<bool> RemoveSavedUser(SavedServer server, SavedUser user)
	{
		if (!await Asked(RemoveUserPrompt(server, user)))
		{
			return false;
		}

		// 1.7.5 (the bug hunt): first end the session kept on the server for this sign-in (Switch user keeps a Quick Connect one
		// alive), unless it is the one in use; once forgotten here, nothing could end it
		if (sessions is not null && !(InUse(server) && SavedSignIns.SameUserName(user.Username, titleBar?.User?.Name)))
		{
			await sessions.EndKeptSessions(server, [user]);
		}

		if (silo is not null)
		{
			await silo.ForgetUserAsync(server, user); // 1.10 (silo, B0): its kept native session goes with it (the one in use stays for the run)
		}

		SavedSignIns.ForgetName(server, user.Username); // 174-sessions (the review's m3): the sign-in page opened with the name, ticked
		server.Users.Remove(user);                       // (its change saves the server list, the name's with it)
		await homeCache.ForgetLogin(server.Id, user.Username);
		return true;
	}

	// ---- Seaglass 1.1.3: Settings > About (UX review, prioritised fixes 1, 6 and 9)

	/// <summary>"Seaglass 1.1.3", the first line of About.</summary>
	public static string AboutTitle { get; } = AboutTitleFor(AppVersion.Current);

	public static string AboutTitleFor(string version) => $"{AppIdentity.Name} {version}";

	/// <summary>This project on GitHub: Contribute.</summary>
	public const string ContributeUrl = Updates.UpdateSource.RepositoryUrl;

	/// <summary>The bug form with nothing filled in (1.15: <see cref="Services.ReportProblemLink.Build"/> fills it); where a copy that can't read its facts goes.</summary>
	public const string ReportProblemUrl = ContributeUrl + "/issues/new?template=bug.yml";

	/// <summary>The GNU GPL 3.0, as this project ships it.</summary>
	public const string LicenseUrl = ContributeUrl + "/blob/main/LICENSE";

	/// <summary>The two projects Seaglass is built from (docs/UPSTREAM.md).</summary>
	public const string FluentFinUrl = "https://github.com/insomniachi/FluentFin";

	public const string ShimUrl = "https://github.com/jellyfin/jellyfin-mpv-shim";

	// for the page's HyperlinkButtons (x:Bind does not turn a string into a Uri)
	public static Uri LicenseUri { get; } = new(LicenseUrl);

	public static Uri FluentFinUri { get; } = new(FluentFinUrl);

	public static Uri ShimUri { get; } = new(ShimUrl);
}
