using System.Reactive.Subjects;
using System.Reflection;
using FluentFin.Activation;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.WebSockets;
using FluentFin.Dialogs;
using FluentFin.Dialogs.UserInput;
using FluentFin.Dialogs.ViewModels;
using FluentFin.Dialogs.Views;
using FluentFin.Helpers;
using FluentFin.Core.Mpv;
using FluentFin.Mpv;
using FluentFin.Plugins.Playback_Reporting;
using FluentFin.Services;
using FluentFin.UI.Core;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.ViewModels;
using FluentFin.Views;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReactiveUI.Builder;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Serilog;
using Windows.ApplicationModel;

namespace FluentFin;

public partial class App : Application
{
	public IHost Host { get; private set; } = null!;

	// 1.12.3: the one close, the window's or an app's end alone (the review of wip/1122-small, Minor 6: was a flag here)
	private readonly Services.AppCloseOnce _close = new();

	/// <summary>
	/// Nixie 1.7.3: the app is closing (its window hidden, then closed): what follows a page or the window going away (the
	/// shell's Unloaded, the caption buttons) has nothing to do. Set once, on the UI thread, when the close begins.
	/// </summary>
	public static bool IsClosing { get; private set; }

	// 1.7.3 (verify-package: a close from the player page took 3 to 20 s): when the close began, for the log's durations
	private static readonly System.Diagnostics.Stopwatch s_closing = new();
	// 1.8.1: this window's device slot, claimed at the start (an instance field: a static one touched in the constructor ran
	// App's static initializer early, whose MainWindow needs the host)
	private Task<(int? Slot, long Ms)>? _deviceSlot;

	/// <summary>
	/// 1.23: a <typeparamref name="T"/> made with the app's services and NOT kept by the container (which holds every disposable it
	/// makes until Nixie closes): for a dialog's view model that is made anew for every opening. The caller disposes it.
	/// </summary>
	public static T Make<T>()
		where T : class => Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<T>(((App)Current).Host.Services);

	public static T GetService<T>()
		where T : class
	{
		// Nixie 1.3.0: a theme switch hands the current page's view model to its new view (ViewModelHandoff)
		if (ViewModelHandoff.TryTake(typeof(T), out var handed) && handed is T same)
		{
			return same;
		}

		if ((Current as App)!.Host.Services.GetService(typeof(T)) is not T service)
		{
			throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
		}

		return service;
	}

	public static T GetKeyedService<T>(object key)
	where T : class
	{
		if ((Current as App)!.Host.Services.GetKeyedService<T>(key) is not T service)
		{
			throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
		}

		return service;
	}

	public static WindowEx MainWindow { get; } = new MainWindow();

	public static GlobalCommands Commands { get; } = GetService<GlobalCommands>();

	public static DialogCommands Dialogs { get; } = WireWatchTogether(GetService<DialogCommands>());

	/// <summary>Nixie 1.19 (social, Watch together, Beta): the Details menu, the Friends page, the player's menu and its W key open the same screen.</summary>
	private static DialogCommands WireWatchTogether(DialogCommands commands)
	{
		Core.Social.WatchTogetherViewModel.ShowScreen = () => commands.WatchTogetherCommand.ExecuteAsync(null);
		Core.Social.WatchTogetherViewModel.ShowFor = commands.WatchTogetherFor; // 1.23: from a friend's row, or a title's menu
		// every way out ends a party: a server or user switch (checked each half second), standby, and closing Nixie (the process takes its socket with it)
		var party = GetService<Core.Social.WatchTogetherSession>();
		party.Identity = () => $"{Core.SessionInfo.ServerId}|{Core.SessionInfo.CurrentUser?.Id}";
		party.Punch = GetService<Core.Social.Punch.PunchService>(); // Nixie 1.20: the direct link's switch and STUN list live in Settings; nothing is contacted while it is off
		party.Punch.Log = GetService<ILoggerFactory>().CreateLogger("DirectLink"); // durations only, in a detailed log
		// the optional router port (Settings): closed whenever the party is over, whatever ended it, and at exit; a leftover from a crash is removed now
		var opening = new Core.Social.PortOpening(new Core.Social.MonoNatOpener(), Path.Combine(GetService<KnownFolders>().ApplicationData, "watch-port.json"), () => GetService<Core.Settings.ISettings>().OpenRouterPort);
		Core.Social.PortOpening.Current = opening;
		WireFriendInbox(commands);
		WireWatchFlow(commands, party);
		_ = opening.CleanUpAsync();
		party.Changed += () =>
		{
			if (!party.IsActive)
			{
				opening.CloseInBackground();
			}
		};
		party.InviteSpent += opening.CloseInBackground; // the one friend is in: the listener is shut, so the router's door is too
		AppDomain.CurrentDomain.ProcessExit += (_, _) =>
		{
			party.Leave(null); // 1.20: a punched link sends its goodbye (twice) so the friend's player is told at once, not after 45 s of silence
			opening.Close();
		};
		return commands; // standby: WireWatchFlow's one handler (the party, then the inbox)
	}


	/// <summary>
	/// Nixie 1.23 (one-click invites): the relay is the friend inbox's (on only while the inbox is on), a friend's invite gets its card (never over a
	/// film or the sign-in screen).
	/// </summary>
	private static void WireWatchFlow(DialogCommands commands, Core.Social.WatchTogetherSession party)
	{
		party.Relay = Core.Social.Relay.WatchRelay.FromInbox(GetService<Core.Social.Inbox.FriendInbox>(), GetService<ILocalSettingsService>());
		var flow = GetService<Core.Social.WatchFlow>();
		flow.CanShow = () => Services.FriendLinks.CanTell;
		flow.Said += Core.ItemUserData.Say;
		WireWatchLocks();
		_ = GetService<Core.Social.IWatchParty>(); // 1.23.12: listens from here on; the party's bar says each line on every page, so no notice does
		// standby, in one handler so the order is one thing: the party ends and the word that its invite is off goes out, and only then is the
		// inbox's connection let go (two handlers ran the inbox's first, and a friend's card stayed up while this PC slept); back, it connects again
		// 1.23.2: through PowerEvents. Subscribed here, on the window's thread, the handler was never called on a real standby
		// (SystemEvents called it through WinUI's context, whose Send throws). It runs on SystemEvents' own thread now.
		_ = PowerEvents.Listen(mode =>
		{
			if (mode is Microsoft.Win32.PowerModes.Suspend or Microsoft.Win32.PowerModes.Resume)
			{
				// off this thread, and waited for (a second at most) going to sleep: the party has ended when Windows is told to go on
				_ = flow.Power(mode == Microsoft.Win32.PowerModes.Suspend);
			}
		});

		// 1.23.2: back from sleep by Windows' other word too. The one above comes only when someone is at the PC; this one also
		// when the PC woke by itself (over the network, for a remote desktop). Twice is as once; and WatchFlow's own guard lifts
		// the inbox's hold when neither comes.
		try
		{
			Microsoft.Windows.System.Power.PowerManager.SystemSuspendStatusChanged += (_, _) =>
			{
				if (Microsoft.Windows.System.Power.PowerManager.SystemSuspendStatus
					is Microsoft.Windows.System.Power.SystemSuspendStatus.AutoResume or Microsoft.Windows.System.Power.SystemSuspendStatus.ManualResume)
				{
					_ = flow.Power(sleeps: false);
				}
			};
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// a Windows that can't say: the other word and the guard remain
		}
	}

	private static Core.Social.Locks.WatchLockNews? s_lockNews; // 1.26

	/// <summary>Nixie 1.26 (Watch together lock): the locks listen before the inbox starts (a friend's word with nobody to keep it stays on the relay), and the player asks the gate.</summary>
	private static void WireWatchLocks()
	{
		var locks = GetService<Core.Social.Locks.WatchLocks>();
		Core.Social.Locks.WatchLocks.App = locks;
		Core.Social.Locks.WatchLockGate.App = GetService<Core.Social.Locks.WatchLockGate>();
		locks.Start();
		var names = GetService<Core.Social.SuggestionNames>();
		s_lockNews = new Core.Social.Locks.WatchLockNews(locks, () => Services.FriendLinks.CanTell, () => names.IsOpen, Core.ItemUserData.Say, () => FluentFin.Plugins.Social.Views.FriendsPage.IsShown);
	}

	/// <summary>Nixie 1.21 (friend inbox): its questions and lines in this window, and the connection let go for sleep. It starts in <see cref="OnLaunched"/>, if it is on.</summary>
	private static void WireFriendInbox(DialogCommands commands)
	{
		var inbox = GetService<Core.Social.Inbox.FriendInbox>();
		Core.Social.Inbox.FriendInbox.App = inbox;
		inbox.Names = GetService<Core.Social.SuggestionNames>();
		inbox.CanSay = () => Services.FriendLinks.CanTell; // a request isn't said over a film or on the sign-in screen: it waits (1.21.1)
		Core.Social.Inbox.AddFriendViewModel.ShowScreen = commands.AddFriendAsync;
		Core.Social.SuggestTitleViewModel.ShowScreen = commands.SuggestTitleAsync;
		FluentFin.Plugins.Social.Views.FriendPictures.Draw = Converters.BaseItemDtoConverters.GetImage;
		FluentFin.Plugins.Social.Views.FriendsPage.Dress = Services.FriendsPageDress.Apply;
		var waiting = GetService<Core.Social.FriendsWaiting>();
		void ShowWaiting() => MainWindow.DispatcherQueue.TryEnqueue(() =>
		{
			if (!IsClosing)
			{
				GetService<Core.ViewModels.TopNavigation>().SetCount(typeof(Core.Social.FriendsViewModel).FullName!, waiting.Count);
			}
		});
		waiting.Changed += ShowWaiting;
		ShowWaiting();
		waiting.Refresh();
		// Nixie 1.23 (friend status): follows the inbox from here on: nothing while it is off, stopped with it for sleep, offline and close
		var status = GetService<Core.Social.Sync.FriendPresence>();
		Core.Social.Sync.FriendPresence.App = status;
		// a profile with an age limit never sends a title: asked for each title, and forgotten when another profile signs in or the limits change
		var statusNames = GetService<Core.Social.SuggestionNames>();
		status.MayNameTitles = cancellationToken => statusNames.MaySendTitlesAsync(cancellationToken);
		statusNames.ProfileChanged += status.ProfileChanged;
		statusNames.LimitsChanged += status.ProfileChanged;
		// away when nobody has been at the PC for five minutes, also with Nixie in front: Windows' last input, or Nixie's own (a gamepad)
		status.IdleFor = () =>
		{
			var pc = Services.MemoryTrimmer.IdleFor();
			return Services.UiTrail.SinceLastInput() is { } own && own < pc ? own : pc;
		};
		status.Start();
		inbox.Said += (text, urgent) =>
		{
			if (urgent || !GetService<PlayerChrome>().IsPlayerOpen) // a suggestion doesn't talk over a film: Home's row and Friends have it
			{
				Core.ItemUserData.Say(text);
			}
		};
	}

	public App()
	{
		// Seaglass: a crash here comes before the log exists and WinUI ends the process without a word; leave a note in
		// %TEMP%\Nixie-startup-crash.txt (StartupCrashFile) so it can be told what happened
		try
		{
			Construct();
		}
		catch (Exception ex)
		{
			WriteStartupCrash(ex);
			throw;
		}
	}

	/// <summary>devlogs (2026-12-06): a Debug build (run-dev.ps1's): its log is detailed (<see cref="NixieLogLevel.For"/>).</summary>
#if DEBUG
	internal const bool IsDebugBuild = true;
#else
	internal const bool IsDebugBuild = false;
#endif

	/// <summary>Nixie: the title of the error box a failed start shows.</summary>
	internal const string CouldNotStart = Core.AppIdentity.Name + " could not start";

	/// <summary>Nixie: the start-up crash note's name in %TEMP% (it was Seaglass-startup-crash.txt).</summary>
	internal static string StartupCrashFile => $"{Core.AppIdentity.Name}-startup-crash.txt";

	internal static void WriteStartupCrash(Exception ex)
	{
		try
		{
			File.WriteAllText(Path.Combine(Path.GetTempPath(), StartupCrashFile), $"{DateTime.Now:O}{Environment.NewLine}{ex}");
		}
		catch (Exception)
		{
			// nowhere to say it
		}
	}

	private void Construct()
	{
		// ReactiveUI 23+ must be initialized explicitly before any Rx/ReactiveUI type is touched
		RxAppBuilder.CreateReactiveUIBuilder().WithWinUI().BuildApp();
		InitializeComponent();
		// Seaglass: NIXIE_THEME (SEAGLASS_THEME before 1.2.0; harness screenshots) for the popups too; settable only here, in the constructor
		if (GlassTheme.ForcedApplicationTheme(Core.AppIdentity.ReadEnvironment("THEME")) is { } forced)
		{
			RequestedTheme = forced;
		}

		// fluentfin-mpv: --data-dir <folder> / FLUENTFIN_MPV_DATA_DIR put everything this run writes there (dev and test runs)
		// Nixie: the data folder was %LOCALAPPDATA%\Seaglass (and before that %LOCALAPPDATA%\FluentFinMpv); the newest one is
		// copied (never moved) to %LOCALAPPDATA%\Nixie on the first start. A failed copy leaves no Nixie folder: this run uses the
		// old folder in place, the copy is tried again at the next start, and the user is told once the window is up (_legacyCopyFailed)
		var legacyCopy = Core.KnownFolders.CopyLegacyForStartup(Core.StartArguments.Current.Arguments, Environment.GetEnvironmentVariable);
		var migrationNote = legacyCopy.Note;
		_legacyCopyFailed = legacyCopy.Failed ? legacyCopy.LegacyApp ?? "the old version" : null;
		var knownFolders = StartupFolders(legacyCopy.Failed ? legacyCopy.LegacyRoot : null);
		Services.FriendLinks.HandOver(knownFolders.ApplicationData); // 1.21 (friend inbox): a link goes to the Nixie that runs, and this start ends here
		// 1.5.1 fixes (BH-150-M2): the device id Jellyfin sees is this copy's (its data folder's), not the PC's; 1.6.1: kept in
		// that folder (a new version folder or drive letter is the same device), one per running window of the copy
		Core.InstallDeviceId.UseDataFolder(knownFolders.ApplicationData, UpdateNoticeService.IsMsiInstall());
		// 1.8.1 (the review of BH-175-m4): this window's slot claimed now, off the UI thread: started while the copy's last window
		// sends a film's last reports, it waits for that window's slot (a few seconds at most) here, not in the sign-in
		_deviceSlot = Task.Run(() =>
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			_ = Core.InstallDeviceId.Current;
			return (Core.InstallDeviceId.WindowSlot, watch.ElapsedMilliseconds);
		});

		Host = Microsoft.Extensions.Hosting.Host
		.CreateDefaultBuilder()
		.UseContentRoot(AppContext.BaseDirectory)
		.ConfigureServices((context, services) =>
		{
			// devlogs (2026-12-06): this run's level, decided once (NIXIE_LOG_LEVEL in any build, the Detailed logs switch, a dev
			// build, a data folder of its own), and the log made at it (NixieLogging; Nixie 1.2.0: no token in the log)
			var logDetail = new LogDetail(Environment.GetEnvironmentVariable, IsDebugBuild, knownFolders.IsCustom,
				NixieLogLevel.ReadSwitch(Path.Combine(knownFolders.ApplicationData, Core.KnownFolders.SettingsFileName)));
			services.AddSingleton(logDetail);
			Log.Logger = NixieLogging.CreateLogger(knownFolders.LogFile, logDetail);
			if (migrationNote is not null)
			{
				Log.Information("{Note}", migrationNote);
			}
			services.AddLogging(NixieLogging.OnlyNixiesLog); // 1.7.3 fix round's re-review: not the host's Event Log provider too (unmasked)

			// Default Activation Handler
			services.AddTransient<ActivationHandler<LaunchActivatedEventArgs>, DefaultActivationHandler>();

			// Other Activation Handlers
			services.AddTransient<IActivationHandler, MpvSelfTestActivationHandler>();

			// mpv player: the jellyfin-mpv-shim backend as a child process, drawing into a window of ours (docs/BRIDGE.md)
			services.AddSingleton<MpvVideoHost>();
			services.AddSingleton<IMpvBackendLauncher, WindowsMpvBackendLauncher>();
			// fluentfin-mpv player controls: or into an mpv inside FluentFin, attached to by the backend (Settings, Player controls)
			services.AddSingleton(sp => new MpvCompositionVideo(sp.GetRequiredService<ILogger<MpvCompositionVideo>>(),
				(sp.GetRequiredService<IMpvBackendLauncher>() as WindowsMpvBackendLauncher)?.ConfigDirectory) { LogDetail = logDetail }); // devlogs: mpv's own level
			services.AddSingleton<IMpvVideoSurface, MpvVideoSurfaceChoice>();
			services.AddSingleton<IMpvBackend, MpvBackendHost>();
			// 1.11 (silo, S6): on a native Silo sign-in the backend's server requests come to the UI (docs/BRIDGE.md §7); its playback is
			// S5's SiloPlays, the one SiloClient keeps for the session (wired with the native sign-in), read at each call
			services.AddSingleton(sp => new BridgeServerDispatcher(sp.GetRequiredService<IMpvBackend>(), sp.GetRequiredService<IJellyfinClient>(),
				() => sp.GetRequiredService<Core.Services.SiloClient>().Plays, sp.GetRequiredService<ILogger<BridgeServerDispatcher>>()));
			services.AddSingleton<MpvPlaybackService>();
			services.AddSingleton(sp => new MpvPrewarm(sp.GetRequiredService<IMpvBackend>(), sp.GetRequiredService<ISettings>(), sp.GetRequiredService<ILogger<MpvPrewarm>>())
			{
				PlayerOpen = () => sp.GetRequiredService<PlayerChrome>().IsPlayerOpen, // 1.16 (optimization, stage 0b)
				// play start (124): libmpv loaded and probed off the UI thread once Home's first rows are in (only with Nixie's own controls)
				LibmpvProbe = () => sp.GetRequiredService<ISettings>().MpvPlayerControls == Core.Settings.MpvPlayerControls.FluentFin ? FluentFin.Mpv.Libmpv.Unavailable() ?? "" : null,
			});
			Core.ViewModels.HomeViewModel.RowsIn = static () => GetService<MpvPrewarm>().HomeShown();
			// fluentfin-mpv: the nav pane and search hide while a player page is open (docs/research/ux-review.md V9)
			services.AddSingleton(_ => new PlayerChrome(action => MainWindow.DispatcherQueue.TryEnqueue(() => action())));

			// Services
			services.AddSingleton<IActivationService, ActivationService>();
			// Nixie 1.3.0: the layout themes (Themes\<Id>\), found in this assembly; NIXIE_LAYOUT overrides the saved one for a run
			services.AddSingleton(sp => new ThemeService(sp.GetRequiredService<ILocalSettingsService>(), LayoutThemes.Discover(typeof(App).Assembly), Core.AppIdentity.ReadEnvironment("LAYOUT")));
			services.AddSingleton<ThemeSwitcher>(); // Nixie 1.3.0: a theme switch at run time (Settings, "Choose a look")
			services.AddSingleton<IPageService, PageService>();
			services.AddSingleton<INavigationViewService, NavigationViewService>();
			// 1.2.0 (the top bar): the shell's sections are tabs; the plugins' sections and the pins go there (no rail)
			services.AddSingleton<TopNavigation>();
			services.AddSingleton<INavigationViewServiceCore>(sp => sp.GetRequiredService<TopNavigation>());
			services.AddSingleton<INavigationService, NavigationService>();
			services.AddSingleton((Func<IServiceProvider, INavigationServiceCore>)(sp => sp.GetRequiredService<INavigationService>()));
			services.AddTransient<IContentDialogService, ContentDialogService>();
			services.AddTransient<IContentDialogServiceCore>(sp => sp.GetRequiredService<IContentDialogService>());
			services.AddSingleton<IDeviceProfileFactory, DeviceProfileFactory>();
			// fluentfin-mpv: a run with its own data folder leaves the taskbar's jump list (shell state outside it) alone
			if (knownFolders.IsCustom)
			{
				services.AddSingleton<IJumpListService, NoJumpListService>();
			}
			else
			{
				services.AddSingleton<IJumpListService, JumpListService>();
			}

			services.AddNavigationViewNavigation(NavigationRegions.Settings);
			services.AddFrameNavigation(NavigationRegions.UserEditor);
			services.AddFrameNavigation(NavigationRegions.InitialSetup);
			services.AddNavigationViewNavigation(NavigationRegions.PlaybackReporting);

			// Core Services
			services.AddTransient<LoginViewModel>();
			services.AddSingleton<ILocalSettingsService, LocalSettingsService>();
			services.AddSingleton<IJellyfinAuthenticationService, JellyfinAuthenticationService>();
			// 1.11 (silo, S0): the app's one client is the router: every call goes to JellyfinClient (untouched) or, for a native Silo
			// sign-in, to SiloClient, by the sign-in's kind (docs\SILO-NATIVE.md)
			services.AddSingleton<JellyfinClient>();
			services.AddSingleton<Core.Services.SiloClient>();
			services.AddSingleton<IJellyfinClient>(sp => new Core.Services.ServerClient(sp.GetRequiredService<JellyfinClient>(), sp.GetRequiredService<Core.Services.SiloClient>()));
			services.AddSingleton<ISettings, Settings>();
			services.AddSingleton(knownFolders);
			services.AddSingleton<ITaskBarProgress, TaskBarProgress>();
			services.AddSingleton<Subject<IOutboundWebSocketMessage>>();
			services.AddSingleton<IObservable<IOutboundWebSocketMessage>>(sp => sp.GetRequiredService<Subject<IOutboundWebSocketMessage>>());
			services.AddSingleton<IObserver<IOutboundWebSocketMessage>>(sp => sp.GetRequiredService<Subject<IOutboundWebSocketMessage>>());


			// Commands
			services.AddSingleton<GlobalCommands>();
			services.AddSingleton<DialogCommands>();

			services.AddSingleton<HomeCache>(); // fluentfin-mpv: the last home page, shown at once (HomeViewModel)
			services.AddSingleton<Core.Services.SiloSessions>(); // 1.10 (silo, B0): the kept native Silo session beside the Jellyfin sign-in
			services.AddSingleton<Core.Services.SiloPinGate>(); // 1.22: the one PIN prompt when Silo asks for the profile's PIN again
			services.AddSingleton<Core.Services.SiloMarkers>(); // 1.10 (silo, B3): Silo's own intro, credits, recap and preview markers
			services.AddSingleton<Core.Services.SiloLive>(); // 1.11 (silo, S7): live updates of a native sign-in, from Silo's events socket
			services.AddSingleton<Core.Services.SiloArtKeeper>(); // 1.11 (silo, S9): Silo's signed, expiring pictures in Nixie's own cache
			services.AddSingleton<SeriesEpisodes>(); // 1.2.0: a series' episodes for Play's label, kept (series and season pages)
			services.AddSingleton<RecentPlays>(); // sg-cw: what the mpv player just played, on Home and the item pages at once
			// 1.6 collections: the library index Nixie's collections are built from, and what the user keeps of them (on this PC)
			services.AddSingleton<Core.SmartCollections.LibraryIndex>();
		services.AddSingleton<Core.SmartCollections.SiloNotInterested>(); // 1.10 (silo, B2): Silo's Not interested in the title menu
		services.AddSingleton<Core.Services.UpNextHolds>(); // 1.26
		services.AddSingleton<Core.Services.StartOverNotes>();
		services.AddSingleton<Core.Services.StartOver>();
		services.AddSingleton<Core.Services.HiddenShows>(); // 1.12 (BH-112-M2): the shows each profile hid from Home's two rows, on this PC
			services.AddSingleton<Core.SmartCollections.SmartCollectionStore>();
			services.AddSingleton<Core.SmartCollections.TextPass>(); // 1.9 (stream text): the summaries' pass, behind the index
			services.AddSingleton<Core.SmartCollections.NixieLibraryPresets>();
			// the colpage stream's seams (its LibraryPresets.cs): the presets strip's Nixie entries, and Save as collection
			services.AddSingleton<Core.SmartCollections.NixieLibraryPresetSource>();
			services.AddSingleton<ILibraryPresetSource>(sp => sp.GetRequiredService<Core.SmartCollections.NixieLibraryPresetSource>());
			services.AddSingleton<ISavedFilters>(sp => sp.GetRequiredService<Core.SmartCollections.NixieLibraryPresetSource>());
			services.AddTransient<CollectionsViewModel>();
			// end 1.6 collections
			// 1.7 keyless: the outside sources (Settings > Look up lists online), their cache, and the harness's fake in harness runs
			services.AddSingleton(sp => OutsideHubFactory.Create(sp.GetRequiredService<KnownFolders>(), sp.GetRequiredService<ILocalSettingsService>(),
				sp.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().CreateLogger("Outside")));
			services.AddSingleton(sp => new Core.Outside.OutsideLists(sp.GetRequiredService<Core.Outside.OutsideHub>(), sp.GetRequiredService<ILocalSettingsService>(), publish: true));
			// end 1.7 keyless
			// Nixie 1.19 (social, extras): TVmaze, AniList and MDBList, each off until its switch is on (Settings > Look up lists online)
			services.AddSingleton(sp =>
			{
				var local = sp.GetRequiredService<ILocalSettingsService>();
				var extras = new Core.Outside.ExtrasSettingsViewModel(local);
				var http = Core.Outside.OutsideHub.CreateHttpClient();
				return new Core.Outside.ExtraSources(() => http,
					s => s switch { Core.Outside.ExtraSource.TvMaze => extras.TvMaze, Core.Outside.ExtraSource.AniList => extras.AniList, _ => extras.MdbList },
					extras.ReadKey, () => extras.MdbListList, AppVersion.Current);
			});
			// 1.7 trending: Trakt (the Client ID this build carries; the harness's own in a harness run) and TMDb trending (the
			// user's token, DPAPI), and the collections matched from their lists
			services.AddSingleton<Core.Outside.TmdbToken>();
			services.AddSingleton(sp =>
			{
				var hub = sp.GetRequiredService<Core.Outside.OutsideHub>();
				return new Core.Outside.TrendingSources(hub, sp.GetRequiredService<Core.Outside.TmdbToken>(), Core.Outside.TraktClientId.Current(harness: hub.Routing.IsHarness),
					tmdbAppToken: Core.Outside.TmdbAppToken.Current(harness: hub.Routing.IsHarness));
			});
			services.AddSingleton(sp => new Core.Outside.TrendingCollections(sp.GetRequiredService<Core.Outside.TrendingSources>(), sp.GetRequiredService<Core.SmartCollections.LibraryIndex>(),
				sp.GetRequiredService<HomeCache>()));
			// end 1.7 trending
			// 1.10 trailer (B11): the Trailer button's own lookup on TMDb when the server lists no trailer (a press only), on the
			// outside layer's routing (the harness's fake in a harness run), with Nixie's token (the harness's) or the user's own
			services.AddSingleton(sp =>
			{
				var hub = sp.GetRequiredService<Core.Outside.OutsideHub>();
				var lookup = Core.Outside.TmdbTrailerLookup.Create(hub.Routing, AppVersion.Current, sp.GetRequiredService<ILocalSettingsService>(),
					sp.GetRequiredService<Core.Outside.TmdbToken>(), Core.Outside.TmdbAppToken.Current(harness: hub.Routing.IsHarness));
				var log = sp.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().CreateLogger("Trailer");
				lookup.Noted += note => log.LogInformation("{Note}", note);
				return lookup;
			});
			// end 1.10 trailer

			// Views and ViewModels
			services.AddTransient<ShellViewModel>();
			services.AddSingleton<IMainWindowViewModel, MainViewModel>();
			services.AddSingleton<ITitleBarViewModel, TitleBarViewModel>();
			services.AddTransient<HomeViewModel>();
			services.AddTransient<LibraryViewModel>();
			// 1.6 colpage: the harness's stand-in presets (NIXIE_PRESETS, dev builds under the harness only; HarnessPresetSource)
			if (HarnessPresetSource.FromEnvironment() is { } harnessPresets)
			{
				services.AddSingleton<ILibraryPresetSource>(harnessPresets);
			}
			// end 1.6 colpage
			services.AddTransient<ItemGridViewModel>();
			services.AddTransient<VideoPlayerViewModel>();
			services.AddTransient<MovieViewModel>();
			services.AddTransient<EpisodeViewModel>();
			services.AddTransient<SeriesViewModel>();
			services.AddTransient<SeasonViewModel>();
			services.AddTransient<JellyfinSettingsViewModel>();
			services.AddTransient<SettingsViewModel>();
			services.AddTransient<TrickplayViewModel>();
			services.AddTransient<SelectServerViewModel>();
			services.AddTransient<MediaSegmentsEditorViewModel>();

			// dashboard view models
			services.AddTransient<DashboardViewModel>();
			services.AddTransient<SearchResultsViewModel>(); // Seaglass 1.1.4: the search results page
			services.AddTransient<PersonItemsViewModel>(); // 1.5 search: "With <name>", what a person result opens
			services.AddTransient<GeneralSettingsViewModel>();
			services.AddTransient<UsersViewModel>();
			services.AddTransient<UserEditorViewModel>();
			services.AddTransient<UserProfileEditorViewModel>();
			services.AddTransient<UserAccessEditorViewModel>();
			services.AddTransient<UserParentalControlEditorViewModel>();
			services.AddTransient<UserPasswordEditorViewModel>();
			services.AddTransient<LibrariesSettingsViewModel>();
			services.AddTransient<LibrariesMetadataViewModel>();
			services.AddTransient<LibrariesNfoSettingsViewModel>();
			services.AddTransient<LibrariesDisplayViewModel>();
			services.AddTransient<PlaybackResumeViewModel>();
			services.AddTransient<PlaybackTrickplayViewModel>();
			services.AddTransient<PlaybackTranscodingViewModel>();
			services.AddTransient<ActivitiesViewModel>();
			services.AddTransient<LibrariesLandingPageViewModel>();
			services.AddTransient<CollectionViewModel>(); // Nixie 1.4.0
			services.AddTransient<ScheduledTasksViewModel>();

			// Dialogs
			services.AddDialog<EditMetadataViewModel, EditMetadataDialog>();
			services.AddDialog<EditImagesViewModel, EditImagesDialog>();
			services.AddDialog<EditSubtitlesViewModel, EditSubtitlesDialog>();
			services.AddDialog<IdentifyViewModel, IdentifyDialog>();
			services.AddDialog<MediaInfoViewModel, MediaInfoDialog>();
			services.AddDialog<RefreshMetadataViewModel, RefreshMetadataDialog>();
			services.AddDialog<AccessSchedulePickerViewModel, AccessSchedulePickerDialog>();
			services.AddDialog<AddUserViewModel, AddUserDialog>();
			services.AddDialog<ManageLibraryViewModel, ManageLibraryDialog>();
			services.AddDialog<StringPickerViewModel, StringPickerDialog>();
			services.AddDialog<QuickConnectViewModel, QuickConnectDialog>();
			services.AddDialog<SessionPickerViewModel, SessionPickerDialog>();
			services.AddDialog<SyncPlayGroupPickerViewModel, SyncPlayGroupPickerDialog>();
			services.AddSingleton<Core.Social.WatchTogetherSession>(); // Nixie 1.19 (social): one watch party at a time
			services.AddSingleton(sp => Core.Social.Punch.PunchService.FromSettings(sp.GetRequiredService<Core.Contracts.Services.ILocalSettingsService>())); // Nixie 1.20 (hole punching)
			services.AddDialog<Core.Social.WatchTogetherViewModel, WatchTogetherDialog>();
			// Nixie 1.23.12: a joined invite's title opens on its page, on the window's thread; the party looks up what the friend starts
			services.AddSingleton<Core.Social.IWatchTitles>(sp => new Core.Social.WatchTitles(sp.GetRequiredService<Core.Social.SuggestionNames>(), sp.GetRequiredService<Core.SmartCollections.LibraryIndex>(), sp.GetRequiredService<IJellyfinClient>(),
				dto => MainWindow.DispatcherQueue.TryEnqueue(() =>
				{
					if (!IsClosing)
					{
						Commands.DisplayDto(dto);
					}
				})));
			services.AddSingleton<Core.Social.IWatchParty>(sp =>
			{
#if !NIXIE_RELEASE
				if (Services.HarnessParty.FromEnvironment() is { } harness)
				{
					return harness; // the harness's look at every state of the bar
				}

#endif
				return new Core.Social.WatchParty(sp.GetRequiredService<Core.Social.WatchTogetherSession>(), sp.GetRequiredService<Core.Social.IWatchTitles>(), sp.GetRequiredService<Core.Social.IWatchStarter>(),
					sp.GetRequiredService<ILogger<Core.Social.WatchParty>>());
			});
			// Nixie 1.23.12: what a friend starts is started here by itself, by the app's own play path
			services.AddSingleton<Core.Social.IWatchStarter>(sp =>
			{
				var chrome = sp.GetRequiredService<PlayerChrome>();
				var party = sp.GetRequiredService<Core.Social.WatchTogetherSession>();
				var starter = new Services.PartyStarter(sp.GetRequiredService<INavigationServiceCore>(), () => chrome.IsPlayerOpen,
					() => Services.FriendLinks.SignedInNow, act => MainWindow.DispatcherQueue.TryEnqueue(() =>
					{
						if (!IsClosing)
						{
							act();
						}
					}), () => Core.Social.WatchTogetherViewModel.Playing?.Invoke(), () => party.Player,
					() => Services.TaskbarFlash.Ask(WinRT.Interop.WindowNative.GetWindowHandle(MainWindow)), sp.GetRequiredService<ILoggerFactory>().CreateLogger("WatchParty"))
				{
					CanFollow = () => sp.GetRequiredService<Core.Settings.ISettings>() is { MediaPlayer: MediaPlayerType.Mpv, MpvPlayerControls: Core.Settings.MpvPlayerControls.FluentFin },
					Say = Core.ItemUserData.Say,
				};
				chrome.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(PlayerChrome.IsPlayerOpen) && !chrome.IsPlayerOpen)
					{
						starter.PlayerClosed();
					}
				};
				return starter;
			});
			// Nixie 1.23 (one-click invites): one flow for the app
			services.AddSingleton(sp => new Core.Social.WatchFlow(sp.GetRequiredService<Core.Social.WatchTogetherSession>(), sp.GetRequiredService<Core.Social.SocialStore>(), sp.GetRequiredService<Core.Social.Inbox.FriendInbox>())
			{
				Titles = sp.GetRequiredService<Core.Social.IWatchTitles>(),
			});
			// Nixie 1.26 (Watch together lock): what two friends watch only together, and the gate every play goes through
			services.AddSingleton(sp => new Core.Social.Locks.WatchLocks(new Core.Social.Locks.FileLockStore(Path.Combine(knownFolders.ApplicationData, Core.Social.Locks.FileLockStore.FileName)),
				sp.GetRequiredService<Core.Social.Inbox.FriendInbox>(), () => Core.SessionInfo.CurrentUser?.Id is { } user && Core.SessionInfo.ServerId is { Length: > 0 } server ? $"{server}|{user}" : null,
				log: sp.GetRequiredService<ILoggerFactory>().CreateLogger("WatchLock")));
			services.AddSingleton(sp => new Core.Social.Locks.LockParty(sp.GetRequiredService<Core.Social.WatchTogetherSession>(), sp.GetRequiredService<Core.Social.WatchFlow>()));
			services.AddSingleton(sp => new Core.Social.Locks.WatchLockGate(sp.GetRequiredService<Core.Social.Locks.WatchLocks>(), sp.GetRequiredService<Core.Social.Locks.LockParty>(),
				id => sp.GetRequiredService<IJellyfinClient>().GetItem(id), id => sp.GetRequiredService<Core.SmartCollections.LibraryIndex>().Current?.Entries.FirstOrDefault(e => e.Id == id)?.ToDto(),
				sp.GetRequiredService<ILoggerFactory>().CreateLogger("WatchLock")));
			services.AddSingleton(sp => new Core.Social.SuggestionNames(sp.GetRequiredService<IJellyfinClient>(), sp.GetRequiredService<Core.SmartCollections.LibraryIndex>(),
				sp.GetRequiredService<Core.Services.HomeCache>(), () => sp.GetRequiredService<ITitleBarViewModel>().User)
			{
				LayerLimits = Core.Social.SuggestionNames.LimitsOf(sp.GetRequiredService<Core.Services.SiloSessions>()),
			}); // friends' suggestions under an age limit
			services.AddSingleton(sp => new Core.Social.Inbox.FriendInbox(sp.GetRequiredService<ILocalSettingsService>(), sp.GetRequiredService<Core.Social.SocialStore>(), // Nixie 1.21 (friend inbox)
				Core.Social.Inbox.FileInboxStore.ForApp(knownFolders.ApplicationData), Core.Social.Inbox.FriendInbox.ClaimFile(knownFolders.ApplicationData), sp.GetRequiredService<ILoggerFactory>().CreateLogger("FriendInbox")));
			services.AddSingleton(sp => new Core.Social.Sync.FriendPresence(sp.GetRequiredService<Core.Social.Inbox.FriendInbox>(), // Nixie 1.23 (friend status)
				new Core.Social.Sync.FileStatusStore(Path.Combine(knownFolders.ApplicationData, Core.Social.Sync.FileStatusStore.FileName)),
				sp.GetRequiredService<ILocalSettingsService>(), sp.GetRequiredService<ILoggerFactory>().CreateLogger("FriendStatus")));
			services.AddDialog<Core.Social.Inbox.AddFriendViewModel, AddFriendDialog>();
			services.AddDialog<Core.Social.Inbox.SuggestViewModel, SuggestDialog>();

			// Pickers
			services.AddTransient<IUserInput<AccessSchedule>, AccessScheduleUserInput>();
			services.AddKeyedTransient<IUserInput<string>, LibraryNewNameInput>(UserInputs.LibraryNewName);
			services.AddKeyedTransient<IUserInput<string>, SendMessageToSessionInput>(UserInputs.MessageToSession);
			services.AddSingleton<Core.Admin.ServerPower>(); // Nixie 1.2.0 (admin): a restart outlives the dashboard page
			services.AddTransient<IServerFolderPicker, ServerFolderInput>();

			services.AddTransient<ShellPage>();

			services.AddTransient<IPluginManager, PluginManager>();
			Assembly[] assemblies = [typeof(PlaybackReportingPlugin).Assembly];
			foreach (var assembly in assemblies)
			{
				var plugins = assembly.GetTypes()
					.Where(t => t.IsAssignableTo(typeof(IPlugin)) && !t.IsAbstract);

				foreach (var type in plugins)
				{
					var plugin = (IPlugin)Activator.CreateInstance(type)!;
					services.AddSingleton(plugin);
					plugin.ConfigureServices(services);
				}
			}

			// Configuration
			// fluentfin-mpv: no WindowsUpdateService (deleted). It downloaded upstream FluentFin's latest installer from GitHub on
			// start and offered to run it, which would replace this build (and its mpv player) with upstream's. The app's own,
			// opt-in notice (Settings > Check for updates) only ever names this repository's releases: Core/Updates.
			services.AddSingleton<UpdateNoticeService>();
			services.AddHostedService(sp => sp.GetRequiredService<UpdateNoticeService>());
			services.AddHostedService<WebSocketMessageHandler>();
		}).
		Build();

		UnhandledException += App_UnhandledException;
		AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
	}

	// fluentfin-mpv: a --data-dir with no folder or a mistyped one stops the start (the default folder would take a test run's
	// data), and so does a data folder that cannot be made, with a message instead of a crash before any window
	// an instance field: setting a static one in the constructor ran App's static initializer (which creates MainWindow, which asks
	// for services) before the host existed, and every start crashed (1.1.0 verify)
	// Nixie: the app whose data folder could not be copied ("Seaglass", "FluentFin MPV"), null when nothing failed
	private string? _legacyCopyFailed;

	/// <summary>Nixie: the message shown once the window is up when the old data folder could not be copied (title, text).</summary>
	internal static (string Title, string Text) LegacyCopyFailedMessage(string oldApp) =>
		($"{Core.AppIdentity.Name} could not copy your data",
		 $"{Core.AppIdentity.Name} couldn't copy the data from {oldApp}, so it is using that folder in place for now. Nothing is lost; it will try the copy again the next time it starts.");

	private static Core.KnownFolders StartupFolders(string? useInstead)
	{
		if (Core.KnownFolders.TryForStartup(Core.StartArguments.Current.Arguments, Environment.GetEnvironmentVariable, out var error,
			useInstead is null ? null : () => useInstead) is { } folders)
		{
			return folders;
		}

		NativeMethods.ShowError(CouldNotStart, error ?? "The data folder could not be used.");
		Environment.Exit(2);
		throw new InvalidOperationException(error);
	}

	private static Core.LastRun? s_run; // 1.25.3: how this run ends, for the next one's log

	private void CurrentDomain_UnhandledException(object sender, System.UnhandledExceptionEventArgs e)
	{
		s_run?.Ending("ended by an error (the lines before)");
		NativeMethods.AllowSleep();
		GetService<ILogger<App>>().LogError($"{e.ExceptionObject}");
		Services.CrashTrail.Log("the process's unhandled exception", e.ExceptionObject as Exception); // 1.7.5 (fx3): with the last UI action
	}

	private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
	{
		GetService<ILogger<App>>().LogError(e.Exception, "Unhandled exception");
		// 1.7.5 (fx3; 1.7.3's Drive-in crash): XAML's own message (a stowed error's text), the HRESULT and the last UI action
		Services.CrashTrail.Log("XAML's unhandled exception", e.Exception, e.Message);
		e.Handled = true;
	}

	/// <summary>
	/// devlogs (2026-12-06): the run's header, first in the log (<see cref="Core.RunHeader"/>): the version and build, the log level and
	/// why, Windows, the display and the themes. Never a path, server or name; never stops the start.
	/// </summary>
	private void WriteRunHeader()
	{
		var log = GetService<ILogger<App>>();
		try
		{
			log.LogInformation("{Header}", Core.RunHeader.Line(AppVersion.Current, IsDebugBuild, AppVersion.IsReleasePackage, GetService<LogDetail>().Current,
				GetService<Core.KnownFolders>().IsCustom, Environment.OSVersion.Version, Services.RunFacts.Display(MainWindow),
				GetService<ThemeService>().Chosen.ToString(), $"{RequestedTheme}, glass {GetService<ISettings>().Glass}"));
		}
		catch (Exception ex)
		{
			log.LogWarning(ex, "[run] the run's header could not be written");
		}
	}

	protected async override void OnLaunched(LaunchActivatedEventArgs args)
	{
		try
		{
			PerfLog.Startup(GetService<ILogger<App>>(), "launched");
			WriteRunHeader(); // devlogs (2026-12-06)
			s_run = Core.LastRun.Begin(GetService<Core.KnownFolders>().ApplicationData, GetService<ILogger<App>>()); // 1.25.3
			AppDomain.CurrentDomain.ProcessExit += (_, _) => s_run.Ending("closed");
			Core.NetworkLog.Start(GetService<ILogger<App>>());
			Core.Services.ServerRequestLog.Log = GetService<ILoggerFactory>().CreateLogger("ServerRequest"); // devlogs: each server request, in a detailed log
			// 1.8.1 (the review of BH-175-m4): which device the server sees this window as (0: the copy's own), and how long the
			// claim took (a window started during the copy's last close waits for its slot)
			var slotLog = GetService<ILogger<App>>();
			_ = _deviceSlot?.ContinueWith(t => slotLog.LogInformation("[device] this window is the copy's device slot {Slot}, claimed in {Ms} ms",
				t.Result.Slot?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none", t.Result.Ms), CancellationToken.None,
				TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
			// Nixie 1.4.0 (bug hunt M3): what threw on the UI thread is in the log before a crash can end the app
			Services.FirstChanceTrail.Start();
			Services.CrashTrail.ListenForUnhandledErrors(GetService<ILogger<App>>()); // 1.7.5 (fx3)
			// 1.5 season: pictures 6 at a time, not WinINet's 2 (a season's stills came 0.4 to 0.9 s after its rows)
			Services.ImageDownloads.AllowMoreAtOnce(GetService<ILogger<App>>());
			// Nixie 1.4.0 (bug hunt m4): every theme's library page gives its load's focus by the app's one arrival rule
			Core.ViewModels.LibraryViewModel.LoadFocusYields = Services.ArrivalFocus.LibraryYields;
			// 1.5.1 fixes (BH-150-M2): every page's Sign in again, once the server no longer takes this sign-in
			Core.SignInState.SignInAgain = () => ((ViewModels.TitleBarViewModel)GetService<ITitleBarViewModel>()).SignInAgain(GetService<IJellyfinAuthenticationService>());
			// Nixie 1.22: a page that says the profile needs its PIN again: its button opens the PIN prompt, and once the PIN is entered
			// every such page loads again in place (no navigation, no new shell)
			Core.ViewModels.LoadState.EnterPin = async () => await GetService<Core.Services.SiloPinGate>().AskNowAsync() != Core.Services.SiloPinAnswer.NotShown;
			GetService<Core.Services.SiloPinGate>().Renewed += (_, _) => _ = Core.ViewModels.LoadState.ReloadPinLockedAsync();
			await Host.StartAsync();

			Locator.SetServiceProvider(Host.Services);
			// 1.11 (silo, S9): Silo's pictures by their stable address, signed again when they expire (Silo's side of ServerImages only)
			Core.ServerImages.Keeper = GetService<Core.Services.SiloArtKeeper>();
			// 1.6 collections: the Collection page (colpage's view model) reads the index and the saved collections through these
			Core.ViewModels.SmartCollectionServices.Index = GetService<Core.SmartCollections.LibraryIndex>();
			Core.ViewModels.SmartCollectionServices.Store = GetService<Core.SmartCollections.SmartCollectionStore>();
			Core.ViewModels.SmartCollectionServices.Settings = GetService<ILocalSettingsService>();
			Core.SmartCollections.SiloNotInterested.App = GetService<Core.SmartCollections.SiloNotInterested>(); // 1.10 (silo, B2): the title menu's Not interested
			// 1.12 (silo, B4): a rating Silo has now (sent, or brought by the Journal's sync) is in Made by Nixie at once (for the app's life)
			_ = Core.SmartCollections.RatedTitles.Follow(GetService<Core.Journal.JournalService>(), GetService<Core.SmartCollections.LibraryIndex>());
			Core.Services.Watchlists.App = GetService<IJellyfinClient>(); // 1.12 (Silo extras, B6): the watchlist of the sign-in in use (none on Jellyfin)
			Core.Services.UpNextHolds.App = GetService<Core.Services.UpNextHolds>(); // 1.26: the episode Next up has for a show started over, on Silo
			Core.Services.StartOver.App = GetService<Core.Services.StartOver>(); // 1.26: the show's and the season's menu start it over
			Core.Services.HiddenShows.App = GetService<Core.Services.HiddenShows>(); // 1.12 (BH-112-M2): a hidden show's menu shows it again
			// 1.9 (the ui stream; wire's review, Minor 9): every 1.8.1 kind off keeps Made by Nixie off: the categories go off too,
			// once, before anything reads the kinds (the summaries' pass below, the index, the pages)
			Core.SmartCollections.CollectionSettings.Migrate(GetService<ILocalSettingsService>(), GetService<ILogger<App>>());
			// 1.9 (stream text): the summaries' pass follows the index from its first load (it runs after Home's first Made by Nixie
			// row). Home isn't marked stale by what it finds: Home's build makes no category (wire's review, Minor 3)
			Core.SmartCollections.TextPass.App = GetService<Core.SmartCollections.TextPass>();
			// end 1.9 (stream text)
			GetService<Core.SmartCollections.NixieLibraryPresets>(); // listening to the index from the start: the presets are ready when a library opens
			GetService<Core.Services.SiloLive>(); // 1.11 (silo, S7): following the sign-in from the start: a native one gets Silo's live updates
			// 1.11 (silo, S10): a native sign-in's plays on the built-in players: their device profiles, and the one selected in Settings
			GetService<Core.Services.SiloClient>().UseBuiltInPlayers(GetService<IDeviceProfileFactory>(), () => Core.Services.SiloClient.BuiltInPlayerOf(GetService<ISettings>().MediaPlayer));
			Core.SmartCollections.SmartCollectionCatalog.Log = GetService<Microsoft.Extensions.Logging.ILoggerFactory>().CreateLogger(typeof(Core.SmartCollections.SmartCollectionCatalog)); // 1.7.2: a kind that couldn't be made
			// 1.7 keyless: the outside lists (each source's cache; what is stale is fetched, for the sources turned on). When they
			// change, Home builds its Made by Nixie rows again
			Core.Outside.OutsideLists.App = GetService<Core.Outside.OutsideLists>();
			Core.Outside.OutsideLists.App.Failed += ex => GetService<ILogger<App>>().LogWarning(ex, "[outside] the lists could not be refreshed");
			Core.Outside.OutsideListsSnapshot.SharedChanged += _ => GetService<HomeCache>().MarkStale();
			_ = Task.Run(async () =>
			{
				try
				{
					await Task.Delay(TimeSpan.FromSeconds(10));
					await Core.Outside.OutsideLists.App.RefreshAsync();
				}
				catch (Exception ex)
				{
					GetService<ILogger<App>>().LogWarning(ex, "[outside] the lists could not be refreshed");
				}
			});
			// end 1.7 keyless
			Core.Outside.TrendingServices.Collections = GetService<Core.Outside.TrendingCollections>(); // 1.7 trending: Home and Collections read it

			// Nixie 1.4.0 (the bug hunt's m5): an item Nixie has no page for says so, instead of nothing happening
			Commands.CannotOpen += (_, e) => _ = GetService<IContentDialogService>().ShowMessage(e.Title, e.Message);

			base.OnLaunched(args);

			// 1.12 (the 1.12 bug hunt's m9, the gate in Editorial): the window's notice listens from the start, not from the first card or
			// item hero made (Editorial's Home has neither: a film taken off the watchlist from its row said nothing and offered no Undo)
			FluentFin.Controls.UndoToast.Listen();

			MainWindow.AppWindow.Closing += AppWindow_Closing;
			// 1.12.3 logs: Windows ending the session (a shutdown, a restart, a sign-out) mid-play: the stop and its place first, once
			// 1.12.3 (the logs review's Minor 1): an installer's Restart Manager (an app's end alone) then gets the app closed, the window's way
			Services.SessionEndWatch.Start(MainWindow, () =>
			{
				s_run?.Ending("closed as Windows ended the session, or an installer asked");
				return CloseReportsOnce.RunAsync();
			}, GetService<ILogger<App>>(),
				closeApp: () => MainWindow.DispatcherQueue.TryEnqueue(CloseForSessionEnd));
			Services.BackgroundPauseWatch.Start(MainWindow, GetService<ILogger<App>>()); // 1.9 (stream text, rule 5): standby, display off, minimised
			Services.MemoryTrimmer.Start(MainWindow.DispatcherQueue, GetService<PlayerChrome>(), GetService<ILogger<App>>(), () => MemoryBudget.Current(GetService<ISettings>().MemoryLimit)); // 1.16 (optimization, stage 0): memory back when nobody is there

			// a hung mpv window would freeze our input too (the queues of the two processes are attached)
			GetService<MpvVideoHost>().Unresponsive += reason => GetService<IMpvBackend>().Kill(reason);

			// sg-cw: listening before the first play (it follows the backend's events)
			GetService<RecentPlays>();
			// 1.11 (silo, S6): answering the backend's server calls, from before the first connect (its own get_user is one)
			GetService<BridgeServerDispatcher>().Start();

			// Seaglass: the saved Glass choice, and the glass brushes following GlassMode
			GlassSetting.Apply(GetService<ISettings>());
			// 1.6 collections: Settings > Collections > "Tidy collection names" (on by default)
			Core.SmartCollections.CollectionSettings.Apply(GetService<ILocalSettingsService>());
			// Nixie 1.13 (clear): TMDb's and Wikidata's public lists on by default (an older install's untouched off too, once), and the
			// once-only hints on Home (a new install's "Getting around")
			Core.Outside.OutsideDefaults.Apply(GetService<ILocalSettingsService>(), Core.Outside.OutsideCache.For(GetService<KnownFolders>()));
			Core.Hints.OnceHints.Start(GetService<ILocalSettingsService>());
			// Nixie 1.3.0: the layout theme's dictionary in App.xaml's slot, before the first page (the sign-in's backdrop is the theme's)
			ThemeResources.Attach(GetService<ThemeService>(), GetService<ILogger<App>>());
			// the harness's light-theme screenshots (NIXIE_THEME=Light|Dark, or SEAGLASS_THEME); unset, the app follows Windows
			if (Enum.TryParse<ElementTheme>(Core.AppIdentity.ReadEnvironment("THEME"), true, out var forcedTheme) && forcedTheme != ElementTheme.Default)
			{
				GlassTheme.SetAppTheme(MainWindow, forcedTheme); // 1.2.0: the caption buttons too (the layout audit's #17)
			}

			GlassTheme.Attach((FrameworkElement)MainWindow.Content);
			// 1.7.5 (fx3): the last things done in the window, said with the crash trail's lines (kinds only, no titles)
			Services.UiTrail.Attach(MainWindow.Content);
			Services.UiTrail.Log = GetService<ILoggerFactory>().CreateLogger("UiInput"); // devlogs: and each input that acts, in a detailed log
			GetService<INavigationService>().Navigated += (_, e) => Services.UiTrail.NotePage(e.SourcePageType, e.Parameter); // 1.12.3: and its item's kind
			// devlogs: each page shown, by its type and its parameter's (never the parameter: an id, a title)
			var navigationLog = GetService<ILogger<INavigationService>>();
			GetService<INavigationService>().Navigated += (_, e) =>
				navigationLog.LogDebug("[nav] {Page} ({Parameter}, {Mode})", e.SourcePageType?.Name ?? "none", e.Parameter?.GetType().Name ?? "no parameter", e.NavigationMode.ToString());
			// devlogs (the owner: "freezing randomly"): the UI thread watched in every run; a wait of a second or more is said
			Services.FreezeWatchHost.Start(MainWindow, GetService<ILoggerFactory>().CreateLogger("FreezeWatch"), GetService<IMpvBackend>());
			NixieTheme.Attach();
			// 1.13: Settings > Appearance > Accent color, the active layout theme's choice, before the first page; follows theme switches
			AccentTheme.Attach(GetService<ThemeService>(), GetService<ILocalSettingsService>(), GetService<ILogger<App>>());
			// 1.14: Settings > Appearance > Palette, the active layout theme's pick, before the first page; follows theme switches
			PaletteTheme.Attach(GetService<ThemeService>(), GetService<ILocalSettingsService>(), GetService<ILogger<App>>());
			// 1.13 brand: the window's icon (and the taskbar button while Nixie runs) glows in the accent, from the saved copy at a start
			Services.AppTube.Attach(MainWindow, GetService<Core.KnownFolders>(), GetService<ILogger<App>>());
			TitleTint.Attach();

			// fluentfin-mpv (startup-perf, O5): no Flyleaf engine here; it starts with the first Flyleaf player (FlyleafEngine)
			await GetService<IActivationService>().ActivateAsync(args);

			// Nixie 1.21 (friend inbox): off, nothing happens here; on, it connects behind the first page. Then the link this start was opened with
			var inbox = GetService<Core.Social.Inbox.FriendInbox>();
			inbox.FollowNetwork();
			_ = inbox.StartAsync();
			// 1.23 (friend status): in front or behind, for Online and Away and for how often the relay is asked
			MainWindow.Activated += (_, e) => Core.Social.Sync.FriendPresence.App?.Active(e.WindowActivationState != WindowActivationState.Deactivated);
			var watchFlow = GetService<Core.Social.WatchFlow>();
			Controls.WatchInviteCard.Listen(watchFlow, Dialogs); // 1.23: a friend's invite, with Join and Not now
			((MainWindow)MainWindow).FollowParty(GetService<Core.Social.IWatchParty>(), GetService<PlayerChrome>()); // 1.23.12: the party's bar, on every page
			Services.FriendLinks.Follow(() =>
			{
				inbox.SayWhoAsks(); // 1.21.1: what waited for the player to close, or for a sign-in
				watchFlow.Look(); // 1.23: and a friend's watch invite
				s_lockNews?.Look(); // 1.26: and what friends said about what is watched together
			});
			Services.FriendLinks.Start(Dialogs);

			if (_legacyCopyFailed is { } oldApp)
			{
				var (title, text) = LegacyCopyFailedMessage(oldApp);
				_ = GetService<IContentDialogService>().ShowMessage(title, text);
			}
		}
		catch (Exception ex)
		{
			// App_UnhandledException marks errors handled, so a failed launch would otherwise leave a process with no window
			GetService<ILogger<App>>().LogCritical(ex, "Startup failed");
			NativeMethods.ShowError(CouldNotStart, ex.Message);
			Exit();
		}
	}

	private static bool IsPackaged()
	{
		try
		{
			_ = Package.Current;
			return true;
		}
		catch
		{
			return false;
		}
	}

	private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
	{
		if (_close.IsClosing)
		{
			return;
		}

		// Nixie 1.12.3 (the window hunt's W-M1): its size, place, maximised state and monitor kept for the next start, while it shows
		Services.WindowPlacementKeeper.SaveNow();

		// the process exits as soon as the window closes, so finish reporting first and close again afterwards
		args.Cancel = true;
		if (_close.Start(() => CloseAsync(sender)) is { } closing)
		{
			await closing;
		}
	}

	/// <summary>
	/// 1.12.3 (the logs review's Minor 1): Windows' Restart Manager (an installer replacing Nixie's files) sent <c>WM_ENDSESSION</c> with
	/// <c>ENDSESSION_CLOSEAPP</c>. The session goes on, so nothing ends the process: Nixie closes as its window's close does (the stop
	/// that message ran is the same one, done already). Queued behind the message, on the window's thread.
	/// </summary>
	private async void CloseForSessionEnd()
	{
		if (_close.Start(() => CloseAsync(MainWindow.AppWindow)) is { } closing)
		{
			await closing;
		}
	}

	/// <summary>
	/// Nixie 1.12.5: a close the app asks for itself ("Restart to update", UpdateNoticeService.CloseForUpdate) runs the window's
	/// own clean close, as the close button does. Window.Close() never raises AppWindow.Closing (only a close the system asks
	/// for does): the restart skipped all of it, so a film playing lost its Stopped report (the server never heard where it
	/// stopped), and the teardown, not marked as closing, crashed (0xC000027B). On the UI thread; once (a second call does nothing).
	/// The 1.12.5 merge: the one close of 1.12.3's <see cref="Services.AppCloseOnce"/> (shared with the window's own close and
	/// Restart Manager's), after the window's place is kept, as AppWindow_Closing does (1.12.3's W-M1).
	/// </summary>
	public static void CloseCleanly()
	{
		if (Current is App app && !app._close.IsClosing)
		{
			Services.WindowPlacementKeeper.SaveNow();
			app.CloseForApp();
		}
	}

	private async void CloseForApp()
	{
		if (_close.Start(() => CloseAsync(MainWindow.AppWindow)) is { } closing)
		{
			await closing;
		}
	}

	// the one close (AppCloseOnce runs it once)
	private async Task CloseAsync(AppWindow sender)
	{
		IsClosing = true;
		s_closing.Start();
		Services.FriendLinks.Stop(); // 1.21: a link opened from here on starts its own Nixie
		var log = GetService<ILogger<App>>();
		try
		{
			// fluentfin-mpv: gone for the user at once; the mpv backend may need ~10 s for its final report (docs/BRIDGE.md §3)
			sender.Hide();
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
		{
		}

		try
		{
			// 1.12.3 logs: once, with Windows ending the session if that asked first (SessionEndWatch)
			await CloseReportsOnce.RunAsync();
			log.LogInformation("[close] the reports and the backend: done after {Ms} ms", s_closing.ElapsedMilliseconds);
			// fluentfin-mpv player controls: the in-process mpv after the backend that used it (bounded)
			GetService<MpvCompositionVideo>().Dispose();
			await GetService<Core.Services.StartOver>().CloseAsync(TimeSpan.FromSeconds(5)); // 1.26: an Undo being sent; the rest of it is in its note
			// 1.11 (silo, S7; the review's Minor 3): Silo's events socket gets its normal close with the app (bounded, 3 s)
			await GetService<Core.Services.SiloLive>().CloseAsync();
			await GetService<Core.Services.SiloClient>().SettingsWrittenAsync(TimeSpan.FromSeconds(5)); // 1.21: a Silo setting changed just before
			// the order matters: the invite is taken back, then friends are told "offline", and only then is the inbox (which carries both) closed
			await GetService<Core.Social.WatchFlow>().CloseAsync(); // 1.23: an invite that is out is taken back, and a party left, while the inbox can still say so (2 s at most)
			await GetService<Core.Social.Sync.FriendPresence>().DisposeAsync(); // 1.23 (friend status): a goodbye to the friends who see it (bounded, 2 s)
			await GetService<Core.Social.Inbox.FriendInbox>().DisposeAsync(); // 1.21 (friend inbox): its socket's close, and what was read is kept
			await Host.StopAsync();
			GetService<Core.Services.SiloArtKeeper>().Dispose(); // 1.11 (silo, S9): the saved pictures' list written (at most 2 s)
			log.LogInformation("[close] the app's services: stopped after {Ms} ms", s_closing.ElapsedMilliseconds);
		}
		finally
		{
			// 1.7.5 (the review's Minor): nothing of the watching may keep the window from closing (a throw here left a hidden
			// process): each part on its own, the close itself whatever they did
			Services.CloseWatch? watch = null;
			try
			{
				Core.WindowLife.Gone(); // 1.26.1: no card, row or page is told of anything from here on
				WatchExit(log);
				// 1.7.5 (g4): one close waited 25 s in here with nothing said; now it says each step and, while it lasts, the last
				watch = WatchWindowClose(log);
			}
			catch (Exception ex)
			{
				log.LogWarning(ex, "[close] the close's watch could not be set up; the window closes all the same");
			}

			try
			{
				MainWindow.Close();
			}
			finally
			{
				watch?.Dispose();
			}

			log.LogInformation("[close] the window: closed after {Ms} ms", s_closing.ElapsedMilliseconds);
		}
	}

	/// <summary>
	/// The close's stop: what plays stopped and reported, once (docs/BRIDGE.md §3, "Windows ending the session"), whoever asks first:
	/// the window's close or Windows ending the session (<see cref="Services.SessionEndWatch"/>). On the thread pool (the session's end
	/// holds the UI thread while it waits).
	/// </summary>
	private static CloseReports CloseReportsOnce => s_closeReports ??= new CloseReports(async () =>
	{
		var log = GetService<ILogger<App>>();
		// fluentfin-mpv (startup-perf): no pre-warm of the mpv backend from now on; one in flight gives way to the close
		GetService<MpvPrewarm>().Cancel($"{Core.AppIdentity.Name} is closing");

		// fluentfin-mpv: upstream's stop report (bounded: a hung server must not keep a hidden FluentFin alive) and, side by
		// side, the mpv backend's shutdown and any crash report FluentFin is sending for it. Before the window goes, so the
		// backend's mpv window is gone before ours is destroyed.
		// 1.11 (silo, S10): and a native Silo sign-in's plays still open after the backend's stop, stopped (bounded) before the app goes
		var silo = GetService<Core.Services.SiloClient>();
		var plays = GetService<Core.Services.RecentPlays>();
		plays.Closing(); // 1.26.1: the backend's shutdown says no other way that the play stopped
		await CloseSequence.RunAsync(GetService<IJellyfinClient>(), GetService<MpvPlaybackService>(), log,
			stopSiloPlays: () => Task.WhenAll(silo.StopPlaysAsync(), plays.PlacesAsync())); // 1.26.1: and a short play's place on Jellyfin
	});

	private static CloseReports? s_closeReports; // UI thread only (the close and the session's end both run there)

	/// <summary>
	/// 1.7.5 (g4): the window's close, watched (<see cref="Services.CloseWatch"/>): the page it closes on, the window's Closed
	/// handlers done (this one is added last, so it runs after the others) and its content unloaded.
	/// </summary>
	private static Services.CloseWatch WatchWindowClose(Microsoft.Extensions.Logging.ILogger log)
	{
		// 1.7.5 (the review's Minor): the page's name is read inside a try (the frame may be going already)
		string page;
		try
		{
			page = (GetService<INavigationService>() as NavigationService)?.Frame?.Content?.GetType().Name ?? "no page";
		}
		catch (Exception ex)
		{
			page = $"a page that could not be read ({ex.GetType().Name})";
		}

		var watch = new Services.CloseWatch(log, s_closing, $"closing the window on {page}");
		try
		{
			MainWindow.Closed += (_, _) => watch.Step = "the window's Closed handlers: done";
			if (MainWindow.Content is FrameworkElement content)
			{
				content.Unloaded += (_, _) => watch.Step = "the window's content: unloaded";
			}
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
		{
			// the window is going already: the watch's own lines still say how long it took
		}

		return watch;
	}

	/// <summary>
	/// Nixie 1.7.3 (rule 10): the close's last parts in the log, as durations from the moment it began: the UI thread's queue
	/// shutting down and done (the window's pages taken away), and the process's exit (after every foreground thread).
	/// </summary>
	private static void WatchExit(Microsoft.Extensions.Logging.ILogger log)
	{
		void Said(string what) => log.LogInformation("[close] {What} after {Ms} ms", what, s_closing.ElapsedMilliseconds);
		try
		{
			var queue = MainWindow.DispatcherQueue;
			queue.ShutdownStarting += (_, _) => Said("the UI thread's queue: shutting down");
			queue.ShutdownCompleted += (_, _) => Said("the UI thread's queue: done");
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
		{
			// the queue has gone already: the exit's line below still comes
		}

		AppDomain.CurrentDomain.ProcessExit += (_, _) =>
		{
			Said("the process: exiting");
			Log.CloseAndFlush();
		};
	}
}
