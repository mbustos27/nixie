using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Controls;
using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Dialogs;
using FluentFin.Plugins.Jellyseer;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace FluentFin.Views.JellyfinSettings;

public sealed partial class SettingsPage : Page
{
	public SettingsViewModel ViewModel { get; } = App.GetService<SettingsViewModel>();

	// ---- Nixie 1.13 (qol #14): Find a setting ----------------------------------------------------------------------------------

	private readonly Controls.SettingsFindFilter _find;

	private void FindBox_TextChanged(object sender, TextChangedEventArgs e) => ShowFound(announce: true);

	// the page showed or hid a setting itself (Windows Media Player picked, the playback preferences loaded): the words narrow it again,
	// and the count and "No settings match" follow (the review of the qol stream, Minor 2); Narrator isn't told again
	private void Find_PageChanged(object? sender, EventArgs e)
	{
		if (SettingsFind.Words(FindBox.Text).Count > 0)
		{
			ShowFound(announce: false);
		}
	}

	// Nixie 1.23 (the settings pass's review, M1): the skip rules are read from the mpv player only when their list opens, so the
	// find had none to look in and a rule's show said "No settings match". The first words typed read the shows (once a page, and
	// only where the page shows the list: not with Windows Media Player).
	// The second review's Major: from the backend's own file, read-only (SkipRulesList.ShowFromFile), never by asking the backend:
	// that started it at the first word typed, and it then ran until sign-out or exit (1.16: an idle Home carries no backend).
	// The backend is asked when the person opens the list themselves (OnSkipRulesExpanded) or forgets a row, as before.
	private bool _findReadSkipRules;

	private void ReadSkipRulesForFind()
	{
		if (_findReadSkipRules || !Controls.SettingsFindFilter.ShownByPage(SkipRulesExpander))
		{
			return;
		}

		// done only once the file was read: a read that failed (the backend was saving just then) is tried again at the next word typed.
		// Open, the list has the backend's own answer already
		_findReadSkipRules = SkipRulesExpander.IsExpanded || ViewModel.SkipRules.ReadForFind();
	}

	// the skip rules' rows came or went (read for the find, or the backend's answer after the list was opened): the words narrow
	// again. The second review's Major: a named handler, given while the page is shown and taken back when it leaves
	// (HookViewModel): as a lambda added at the first word typed and never removed, it kept every Settings page typed in alive
	private void OnSkipRulesRowsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => _find.Changed();

	private void ShowFound(bool announce)
	{
		var query = FindBox.Text;
		if (SettingsFind.Words(query).Count > 0)
		{
			ReadSkipRulesForFind();
		}
		var count = _find.Apply(query);
		var nothing = count == 0 && SettingsFind.Words(query).Count > 0;
		FindNothing.Text = nothing ? SettingsFind.NothingFound(query) : "";
		FindNothing.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;
		if (announce && SettingsFind.Words(query).Count > 0 && Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(FindBox) is { } peer)
		{
			// Narrator hears how many settings are left as the list narrows
			peer.RaiseNotificationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationKind.ActionCompleted,
				Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationProcessing.ImportantMostRecent, SettingsFind.Found(count, query), "SettingsFind");
		}
	}

	// Esc (and a gamepad's B) in the box with words in it: the box empties and every setting shows (the next Esc or B leaves as before)
	private void FindBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (e.Key is VirtualKey.Escape or VirtualKey.GamepadB && FindBox.Text.Length > 0)
		{
			FindBox.Text = "";
			e.Handled = true;
		}
	}

	// 1.10 (silo): one of the Silo card's buttons was pressed: the keyboard goes to the one that takes its place
	private bool _siloButtonPressed;

	/// <summary>1.2.0 merge (the library stream's setting, kept on this PC): Home leaves out Continue Watching items not played for a while.</summary>
	public ContinueWatchingSettingViewModel ContinueWatching { get; } = new(App.GetService<Core.Contracts.Services.ILocalSettingsService>());

	/// <summary>Nixie 1.21: Settings &gt; Playback &gt; Mini player size (Small, Medium, Large or Remember last), on this PC only.</summary>
	public Core.Mpv.MiniPlayerSizeSettingViewModel MiniSize { get; } = new(App.GetService<Core.Contracts.Services.ILocalSettingsService>());

	/// <summary>1.13 (clear): Settings &gt; Appearance &gt; Notices: the kinds turned off from a notice, and "Show them again".</summary>
	public Core.Hints.NoticeSettingsViewModel Notices { get; } = new(App.GetService<Core.Contracts.Services.ILocalSettingsService>());

	/// <summary>1.6 collections: Settings &gt; Collections (tidy names, Home's Made by Nixie rows, each kind), on this PC.</summary>
	public Core.SmartCollections.CollectionsSettingsViewModel CollectionsSettings { get; } =
		new(App.GetService<Core.Contracts.Services.ILocalSettingsService>(), App.GetService<Core.Services.HomeCache>());

	// 1.7 keyless
	/// <summary>1.7: Settings &gt; Look up lists online: TMDb's export files and Wikidata, each off until turned on.</summary>
	public Core.Outside.OutsideSourcesSettingsViewModel OutsideSources { get; } =
		new(App.GetService<Core.Outside.OutsideHub>(), Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread() is { } queue ? a => queue.TryEnqueue(() => a()) : null,
			App.GetService<Core.Contracts.Services.ILocalSettingsService>());
	// end 1.7 keyless

	// 1.7 trending
	/// <summary>1.7: Settings &gt; Look up lists online, stream T's part: Trakt and TMDb trending, and the TMDb token field.</summary>
	public Core.Outside.TrendingSourcesSettingsViewModel TrendingSources { get; } =
		new(App.GetService<Core.Outside.TrendingSources>(), App.GetService<Core.Outside.TmdbToken>(),
			Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread() is { } queue ? a => queue.TryEnqueue(() => a()) : null);
	// end 1.7 trending

	// Nixie 1.19 (social, extras)
	/// <summary>1.19: Settings &gt; Look up lists online, the three extras (TVmaze, AniList, MDBList), each off until turned on.</summary>
	public Core.Outside.ExtrasSettingsViewModel Extras { get; } = new(App.GetService<Core.Contracts.Services.ILocalSettingsService>(), App.GetService<Core.Outside.ExtraSources>());
	// end 1.19

	// Nixie 1.20 (hole punching)
	/// <summary>1.20: Settings &gt; Watch together &gt; Direct link (advanced): off until turned on; the STUN servers; "Test my connection".</summary>
	public Core.Social.Punch.DirectLinkSettingsViewModel DirectLink { get; } =
		new(App.GetService<Core.Contracts.Services.ILocalSettingsService>(), App.GetService<Core.Social.Punch.PunchService>(), App.GetService<Core.Social.WatchTogetherSession>());
	// end 1.20

	/// <summary>Settings &gt; Other devices &gt; Friends: the one switch, the same as on the Friends page.</summary>
	public Core.Social.FriendsSwitchViewModel FriendsSwitch { get; } = new(App.GetService<Core.Social.FriendsSwitch>(), App.GetService<Core.Social.Inbox.FriendInbox>());

	/// <summary>Nixie 1.21 (friend inbox): under it: how the connection is going, and the way on when the key can't be read.</summary>
	public Core.Social.Inbox.FriendInboxSettingsViewModel FriendInbox { get; } = new(App.GetService<Core.Social.Inbox.FriendInbox>());

	// 1.10 trailer (B11)
	/// <summary>1.10: Settings &gt; Playback, "Look up trailers on TMDb" (on by default; a press only) and its "What is sent" card.</summary>
	public Core.Outside.TrailerLookupSettingsViewModel TrailerLookup { get; } = new(App.GetService<Core.Outside.TmdbTrailerLookup>());
	// end 1.10 trailer

	/// <summary>Nixie 1.3.0: Settings &gt; Appearance &gt; Theme: a choice applies at once (ThemeSwitcher) and is saved on this PC.
	/// Nixie 1.14.5: it follows the theme only while the page is shown (<see cref="HookViewModel"/>).</summary>
	public FluentFin.ViewModels.ThemePickerViewModel ThemePicker { get; } =
		new(App.GetService<FluentFin.Services.ThemeService>(), id => App.GetService<FluentFin.Services.ThemeSwitcher>().SwitchAsync(id), attach: false);

	/// <summary>Nixie 1.13: Settings &gt; Appearance &gt; Accent color: a pick applies at once and is saved for the theme shown (AccentTheme).</summary>
	public FluentFin.ViewModels.AccentPickerViewModel AccentPicker { get; } = new();

	/// <summary>Nixie 1.14: Settings &gt; Appearance &gt; Palette: a pick applies at once and is saved for the theme shown (PaletteTheme).</summary>
	public FluentFin.ViewModels.PalettePickerViewModel PalettePicker { get; } = new();

	public SettingsPage()
	{
		InitializeComponent();
		// Nixie 1.23: a text box the keyboard has left never moves the page (Controls\CaretScroll). Tab from the Volume step box to the switch
		// under it scrolled the switch into view, and then the box pulled the page back to itself, with the keyboard under the window's edge
		Controls.CaretScroll.Attach(SettingsColumn);
		// Nixie 1.13 (qol #14): Find a setting, over the groups as the page shows them now (and as a later stream adds them)
		_find = new Controls.SettingsFindFilter(SettingsGroups);
		_find.PageChanged += Find_PageChanged;
		// leaving the page: every setting shows again next time (a word left in the box would hide most of them, unseen)
		Unloaded += (_, _) => FindBox.Text = "";

		// 1.13: the accent picker follows the accent (a theme switch shows that theme's choice) while the page is shown
		Loaded += (_, _) => AccentPicker.Attach();
		Unloaded += (_, _) => AccentPicker.Detach();
		// 1.14: the palette picker the same way (a theme switch lists that theme's palettes)
		Loaded += (_, _) => PalettePicker.Attach();
		Unloaded += (_, _) => PalettePicker.Detach();
		// 1.13 brand: About's logo, the tube in the accent shown, live
		Loaded += (_, _) =>
		{
			FluentFin.Services.AppTube.Changed -= OnTubeChanged;
			FluentFin.Services.AppTube.Changed += OnTubeChanged;
			ShowAboutTube();
		};
		Unloaded += (_, _) => FluentFin.Services.AppTube.Changed -= OnTubeChanged;

		// Nixie 1.3.0: the active theme's options block: an element as it is, anything else drawn by the theme's ThemeOptionsTemplate
		ShowThemeOptions();
		// (1.14.5: its picker follows the theme only while the page is shown: HookViewModel)

		// 1.7 keyless: the status lines follow the sources only while the page is shown
		Loaded += (_, _) => OutsideSources.Attach();
		Unloaded += (_, _) => OutsideSources.Detach();
		// end 1.7 keyless
		// 1.7 trending: the same for Trakt and TMDb trending
		Loaded += (_, _) => TrendingSources.Attach();
		Unloaded += (_, _) => TrendingSources.Detach();
		// 1.21 (friend inbox): and its connection
		Loaded += (_, _) => FriendInbox.Attach();
		Unloaded += (_, _) => FriendInbox.Detach();
		Loaded += (_, _) => FriendsSwitch.Attach();
		Unloaded += (_, _) => FriendsSwitch.Detach();
		// end 1.7 trending

		// 1.14.1 (BH-1141-M2): what the view model calls back on the page (a Glass pick, removing asks first, Silo's sign-in and the
		// keyboard after it) is handed to it only while the page is shown. XAML holds the view model by a plain COM reference (a
		// collection can't see through it), so a view model holding the page kept every Settings page left alive: 21 to 50 MB a visit.
		// 1.14.5 (the leak review's Minor): from the first Loaded on, not from here: a page a fast second click replaced before it was
		// shown gets no Unloaded, and so kept its hooks, and the view model or the app's ThemeService the page.
		Loaded += (_, _) => HookViewModel();
		// (an Unloaded that comes after the page was shown again, as WinUI can send them, leaves the page hooked)
		Unloaded += (_, _) =>
		{
			if (!IsLoaded)
			{
				UnhookViewModel();
			}
		};
		// pressed (by any input): the Click comes before the command runs, so the keyboard follows only a press of these buttons
		SiloSignInButton.Click += (_, _) => _siloButtonPressed = true;
		SiloSignOutButton.Click += (_, _) => _siloButtonPressed = true;
		SiloSignInHereButton.Click += (_, _) => _siloButtonPressed = true; // 1.22: the yes hides it: the keyboard goes to Sign out of Silo
		SiloRememberNetworkButton.Click += (_, _) => DispatcherQueue.TryEnqueue(() => SiloSignOutButton.Focus(FocusState.Keyboard)); // (it hides itself)
	}

	// 1.14.1 (BH-1141-M2): the page's hooks in the view model, set while it is shown (again on each show: setting twice is the same)
	private void HookViewModel()
	{
		// Seaglass: a Glass pick takes effect at once (it is saved by the view model)
		ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
		ViewModel.PropertyChanged += OnViewModelPropertyChanged;
		// Seaglass 1.1.3: removing a saved server or sign-in asks first, naming it; Cancel is the default button
		ViewModel.Confirm = ConfirmAsync;
		// 1.10 (silo, the review's nit): signing in or out of Silo hides the button the keyboard was on: it goes to the one in its place
		ViewModel.PropertyChanged -= OnSiloSignedInChanged;
		ViewModel.PropertyChanged += OnSiloSignedInChanged;
		// 1.10 (silo, B0): Sign in to Silo too: the native sign-in, kept beside the Jellyfin one in use
		ViewModel.OpenSiloSignIn = OpenSiloSignInAsync;
		// Nixie 1.3.0 / 1.14.5: the theme picker follows the theme (the app's ThemeService holds it meanwhile) and shows the active
		// theme's options block (a switch made while the page wasn't shown is caught up on here)
		ThemePicker.PropertyChanged -= OnThemePickerChanged;
		ThemePicker.PropertyChanged += OnThemePickerChanged;
		ThemePicker.Attach();
		// 1.22 (accessibility, SE-1): "Test my connection" writes its result into the card's description, which is no line of its own.
		// 1.22.1: hooked here, not in the constructor: XAML holds this view model too (its commands), and a handler holding the page
		// kept every Settings page left alive (1.22.0: 4 pages after 4 visits, 24 to 37 MB a visit).
		DirectLink.PropertyChanged -= OnDirectLinkChanged;
		DirectLink.PropertyChanged += OnDirectLinkChanged;
		FriendInbox.PropertyChanged -= OnFriendInboxChanged;
		FriendInbox.PropertyChanged += OnFriendInboxChanged;
		OpenAdvancedForANewKey();
		// 1.23: the skip rules' rows, for Find a setting (OnSkipRulesRowsChanged)
		ViewModel.SkipRules.Rows.CollectionChanged -= OnSkipRulesRowsChanged;
		ViewModel.SkipRules.Rows.CollectionChanged += OnSkipRulesRowsChanged;
	}

	// the page left: the view model holds nothing of it (Confirm and OpenSiloSignIn unset do nothing: SettingsViewModel.Asked, SignInToSilo),
	// and ThemeService nothing of its picker
	private void UnhookViewModel()
	{
		ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
		ViewModel.PropertyChanged -= OnSiloSignedInChanged;
		ViewModel.Confirm = null;
		ViewModel.OpenSiloSignIn = null;
		ThemePicker.PropertyChanged -= OnThemePickerChanged;
		ThemePicker.Detach();
		DirectLink.PropertyChanged -= OnDirectLinkChanged;
		FriendInbox.PropertyChanged -= OnFriendInboxChanged;
		ViewModel.SkipRules.Rows.CollectionChanged -= OnSkipRulesRowsChanged;
	}

	private void OnFriendInboxChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(FriendInbox.NeedsNewKey))
		{
			OpenAdvancedForANewKey();
		}
	}

	/// <summary>Make a new key is in Friends, advanced: opened when it is needed. Not a binding: each word from the connection would shut what the person opened.</summary>
	private void OpenAdvancedForANewKey()
	{
		if (FriendInbox.NeedsNewKey)
		{
			FriendsAdvancedExpander.IsExpanded = true;
		}
	}

	private void OnDirectLinkChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(DirectLink.Result))
		{
			FluentFin.UI.Core.Live.Say(TestConnectionCard, DirectLink.Result, "NixieDirectLinkTest");
		}
	}

	private Task<bool> ConfirmAsync(ConfirmPrompt prompt) => ConfirmDialog.AskAsync(XamlRoot, prompt);

	private void OnSiloSignedInChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(SettingsViewModel.SiloSignedIn))
		{
			return;
		}

		if (_siloButtonPressed)
		{
			_siloButtonPressed = false;
			DispatcherQueue.TryEnqueue(() => (ViewModel.SiloSignedIn ? SiloSignOutButton : SiloSignInButton).Focus(FocusState.Keyboard));
		}
	}

	private async Task OpenSiloSignInAsync()
	{
		var client = App.GetService<Core.Contracts.Services.IJellyfinClient>();
		var silo = App.GetService<Core.Services.SiloSessions>();
		var signIn = App.GetService<Core.Contracts.Services.IJellyfinAuthenticationService>().CurrentSignIn;
		var server = App.GetService<Core.ViewModels.ITitleBarViewModel>().CurrentServer;
		// kept with exactly this sign-in's saved entry, and only when that sign-in was kept (the review's Major 1, Minor 3); at a Silo
		// whose Jellyfin address is this server's, or the one this server was added from (Minor 9); as the Jellyfin user's own account
		// and profile (B2's review: the server's name for the user, "name#profile" or the account's)
		var jellyfinUser = Core.SessionInfo.CurrentUser?.Name is { Length: > 0 } serverName ? serverName : signIn?.Name;
		await SiloSignInDialog.ShowAsync(XamlRoot, ViewModel.SiloAddress, jellyfinUser,
			kept => silo.KeepAsync(client.BaseUrl, client.UserId, kept, signIn?.Name, signIn?.Kept == true, server),
			(address, info) => Core.Services.SiloSessions.IsSameServer(client.BaseUrl, server, address, info),
			silo.Budget(Core.Services.HomeCache.FileKey(client.BaseUrl, client.UserId)),
			App.GetService<Microsoft.Extensions.Logging.ILogger<FluentFin.ViewModels.SiloSignInViewModel>>());
		ViewModel.ShowSilo();
		_siloButtonPressed = false; // cancelled: nothing changed, the dialog gave the keyboard back
	}

	private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(SettingsViewModel.Glass))
		{
			FluentFin.Services.GlassSetting.Apply(ViewModel.Glass);
		}
	}

	private void OnThemePickerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(FluentFin.ViewModels.ThemePickerViewModel.OptionsBlock))
		{
			ShowThemeOptions();
		}
	}

	// 1.13 brand: About's logo (its card's header icon, 20 epx), the drawn size that covers it at the window's scale
	private void OnTubeChanged(object? sender, EventArgs e) => ShowAboutTube();

	private void ShowAboutTube()
	{
		var size = FluentFin.Services.AppTube.SizeFor(20, XamlRoot?.RasterizationScale ?? 1);
		if (FluentFin.Services.AppTube.Picture(size) is { } picture)
		{
			AboutTube.Source = picture;
		}
	}

	private void ShowThemeOptions() =>
		ThemeOptions.ContentTemplate = ThemePicker.OptionsBlock is UIElement or null ? null : FluentFin.Services.ThemeResources.Find(FluentFin.Themes.ThemeContract.OptionsTemplateKey) as DataTemplate;

	private void OnKeyboardShortcutsClick(object sender, RoutedEventArgs e) => FluentFin.Services.WindowShortcuts.ShowHelp(XamlRoot);

	// 1.5 updater: Check now and every step of an update are in Controls\UpdateSettingsPanel

	// fluentfin-mpv: where the next settings live, so changing them here is no surprise elsewhere
	public string ServerPreferencesCaption() => ServerPreferencesCaptionFor(SessionInfo.Kind, LoadMessages.ServerName());

	/// <summary>Nixie 1.21: a setting's sentence with where its value comes from after it (none on a Jellyfin server).</summary>
	public string WithSource(string? description, string? source) => WithSourceFor(description, source);

	public string AutoPlayDescriptionWith(string? source) => WithSourceFor(AutoPlayDescription(), source);

	internal static string WithSourceFor(string? description, string? source) => string.Join(' ', new[] { description, source }.Where(x => !string.IsNullOrEmpty(x)));

	// 1.11 (silo, S1): no word of Jellyfin on the Silo path. 1.21: this PC's choices over the Silo profile's (the card below says which)
	internal static string ServerPreferencesCaptionFor(ServerSessionKind kind, string serverName) => kind == ServerSessionKind.Silo
		? "Your choice on this PC comes first, then your Silo profile's, then Nixie's default. They choose each item's default audio and subtitles in every player."
		: $"Saved to your account on {serverName}, so other Jellyfin apps use them too. They choose each item's default audio and subtitles in every player.";

	/// <summary>
	/// 1.11 (silo, S1): the auto-play card's line: a Jellyfin account keeps it for its other apps too; a native Silo sign-in keeps it on this PC
	/// (no word of Jellyfin on the Silo path).
	/// </summary>
	public string AutoPlayDescription() => AutoPlayDescriptionFor(SessionInfo.Kind);

	// Nixie 1.13 (qol #2): the switch is named as the player names its countdown ("Next episode in 8"), and says what Off does
	internal static string AutoPlayDescriptionFor(ServerSessionKind kind) => kind == ServerSessionKind.Silo
		? AutoPlayDescriptionWords
		: AutoPlayDescriptionWords + " Other Jellyfin apps follow this too.";

	/// <summary>Nixie 1.13 (qol #2): what the countdown switch does, on every server.</summary>
	internal const string AutoPlayDescriptionWords = "At the end of an episode, the next one plays after a 10-second countdown that Keep watching or Esc stops. Off: it waits for you.";

	/// <summary>Seaglass 1.1.3: the Player list only when this copy can run more than one player.</summary>
	public bool HasPlayerChoice => SettingsViewModel.HasPlayerChoice;

	// ---- Seaglass 1.1.3: Settings > Integrations > Jellyseerr (it left the rail); the page it opens asks for the address when there is none

	public string JellyseerrDescription { get; } = JellyseerrEntry.Description(JellyseerOptions.Current, SessionInfo.ServerId);

	public string JellyseerrAction { get; } = JellyseerrEntry.ActionText(JellyseerOptions.Current, SessionInfo.ServerId);

	public string JellyseerrButtonName => $"{JellyseerrAction} {JellyseerrEntry.Name}";

	private void OnJellyseerrClick(object sender, RoutedEventArgs e) => App.GetService<INavigationService>().NavigateTo(JellyseerrEntry.PageKey);

	// ---- Seaglass 1.1.4: Settings > Servers and accounts > Server administration (the account menu's old Dashboard), administrators only

	public bool ShowsServerAdministration => SettingsViewModel.ShowsServerAdministration(SessionInfo.CurrentUser);

	private void OnServerAdministrationClick(object sender, RoutedEventArgs e) =>
		App.GetService<INavigationService>().NavigateTo(typeof(JellyfinSettingsViewModel).FullName!, new object());

	// ---- Seaglass 1.1.3: Settings > About; the cards are buttons, so Enter and Space open the links as a click does

	// Nixie 1.15 (report): the bug form with this copy's facts filled in (ReportProblemLink); nothing is sent, the person submits it in the browser.
	// Nixie 1.15.2: the card is off while the form is being made (a double click opened two tabs), and the server's version is waited for 1.5 s at most.
	private bool _reportOpening;

	private async void OnReportProblemClick(object sender, RoutedEventArgs e)
	{
		if (_reportOpening)
		{
			return;
		}

		_reportOpening = true;
		ReportProblemCard.IsEnabled = false;
		try
		{
			var url = ReportProblemLink.BlankUrl;
			try
			{
				url = ReportProblemLink.Build(await ReadReportFactsAsync());
			}
			catch (Exception ex)
			{
				Serilog.Log.Warning(ex, "Report a problem: the facts couldn't be read; the form opens empty");
			}

			await Launcher.LaunchUriAsync(new Uri(url));
		}
		finally
		{
			ReportProblemCard.IsEnabled = true;
			_reportOpening = false;
		}
	}

	private async Task<ReportFacts> ReadReportFactsAsync()
	{
		var themes = App.GetService<FluentFin.Services.ThemeService>();
		var colors = FluentFin.Services.GlassMode.IsHighContrast ? ColorMode.HighContrast : ActualTheme == ElementTheme.Light ? ColorMode.Light : ColorMode.Dark;
		var silo = SessionInfo.Kind == ServerSessionKind.Silo;
		string? serverVersion = null;
		if (!silo && !string.IsNullOrEmpty(SessionInfo.BaseUrl))
		{
			// the server's public answer (the number only); 1.5 s at most, and the field stays empty when it doesn't answer
			var baseUrl = SessionInfo.BaseUrl;
			serverVersion = await FluentFin.Core.Services.ReportFactsWait.WithinAsync<string>(
				async token => (await FluentFin.Services.JellyfinAuthenticationService.GetPublicInfo(baseUrl, token)).Info?.Version,
				FluentFin.Core.Services.ReportFactsWait.Limit);
		}

		return new ReportFacts(AppVersion.Current, themes.ActiveId?.ToString(), colors, ViewModel.Glass, Environment.OSVersion.Version.Build, serverVersion, silo,
			ReportProblemLink.InstallOf(AppVersion.IsReleasePackage, FluentFin.Services.UpdateNoticeService.IsMsiInstall()));
	}

	// Nixie 1.15 (report): "Save a log for this report": the recent lines, anonymised, in a file; the folder opens with it selected
	// Nixie 1.15.2: the log is read and scrubbed off the UI thread (a day's detailed log is many megabytes), and one save runs at a time
	private bool _logSaving;

	private async void OnSaveReportLogClick(object sender, RoutedEventArgs e)
	{
		if (_logSaving)
		{
			return;
		}

		_logSaving = true;
		SaveReportLogCard.IsEnabled = false;
		try
		{
			var folders = App.GetService<KnownFolders>();
			var servers = App.GetService<ILocalSettingsService>().ReadSetting(SettingKeys.Servers);
			var scrub = new ReportLogScrub(
				servers.Select(s => ((IEnumerable<string?>)[s.PublicUrl, s.LocalUrl, SessionInfo.BaseUrl], (string?)s.DisplayName)),
				servers.SelectMany(s => s.Users.Select(u => (string?)u.Username)).Append(Environment.UserName).Append(Environment.MachineName));
			var version = AppVersion.Current;
			var path = await Task.Run(() => ReportLog.Save(version, folders.Logs, Path.Combine(folders.ApplicationData, ReportLog.FolderName), scrub, DateTimeOffset.Now));
			SaveReportLogCard.Description = $"Saved as {Path.GetFileName(path)}. Its folder is open: drag the file into the form's Log lines box.";
			// the harness's run (a private desktop) opens no Explorer window: the file is what it checks
			if (Environment.GetEnvironmentVariable(FluentFin.Services.GlassActivity.AlwaysActiveVariable) != "1" || AppVersion.IsReleasePackage)
			{
				System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"", UseShellExecute = true });
			}
		}
		catch (Exception ex)
		{
			Serilog.Log.Warning(ex, "Report a problem: the log couldn't be saved");
			SaveReportLogCard.Description = "Nixie couldn't save the log. Use Report a problem without it, or restart Nixie and try again.";
		}
		finally
		{
			SaveReportLogCard.IsEnabled = true;
			_logSaving = false;
		}
	}

	private async void OnContributeClick(object sender, RoutedEventArgs e) => await Launcher.LaunchUriAsync(new Uri(SettingsViewModel.ContributeUrl));

	// ---- 1.6 skip: Settings > Playback > Skip rules, read from the backend when the list opens

	// 1.23 (the second review's Major): by the person's hand only. Opened by Find a setting (a show's name typed), the list shows
	// the shows read from the backend's file, and the backend is not started for it
	private void OnSkipRulesExpanded(object sender, EventArgs e)
	{
		if (_find?.IsSetting == true)
		{
			return;
		}

		_ = ViewModel.LoadSkipRulesCommand.ExecuteAsync(null);
	}

	private async void OnForgetSkipRuleClick(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement { Tag: FluentFin.Core.Mpv.SkipRuleRow row })
		{
			await ViewModel.ForgetSkipRuleCommand.ExecuteAsync(row);
		}
	}
	// ---- end 1.6 skip

	private async void RemoveUser(object sender, RoutedEventArgs e)
	{
		if (sender is not FrameworkElement button)
		{
			return;
		}

		if (button.Tag is not SavedUser user)
		{
			return;
		}

		if (button.FindAscendant<SettingsExpander>() is not { } expander)
		{
			return;
		}

		if (expander.Tag is not SavedServer server)
		{
			return;
		}

		// fluentfin-mpv: with the home page saved for that login (never throws); Seaglass 1.1.3: after a yes (RemoveUserPrompt)
		await ViewModel.RemoveSavedUser(server, user);
	}
}
