using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.Views;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.DependencyInjection;

namespace FluentFin.ViewModels;

public partial class TitleBarViewModel : ObservableObject, ITitleBarViewModel
{
	private readonly INavigationService _navigationService;
	private readonly INavigationService _setupNavigationService;
	private readonly INavigationViewService _navigationViewService;
	private readonly IJellyfinClient _jellyfinClient;
	private readonly MpvPlaybackService _mpvPlayback;

	// Seaglass 1.1.4: whether the player page shows a Back of its own (null: it does; tests)
	private readonly ISettings? _settings;

	// 1.10 (silo, B0): the kept native Silo session goes with the Jellyfin sign-in (null: tests)
	private readonly Core.Services.SiloSessions? _silo;

	// 1.11 (silo, S10): a native sign-in's open plays are stopped before its token goes (null: tests)
	private readonly Core.Services.SiloClient? _siloClient;

	// Nixie 1.22: the PIN prompt never opens over a video: it is told which page shows (null: tests)
	private readonly Core.Services.SiloPinGate? _pinGate;

	public TitleBarViewModel(INavigationService navigationService,
							 [FromKeyedServices(NavigationRegions.InitialSetup)] INavigationService setupNavigationService,
							 INavigationViewService navigationViewService,
							 IJellyfinClient jellyfinClient,
							 MpvPlaybackService mpvPlayback,
							 ISettings? settings = null,
							 Core.Services.SiloSessions? silo = null,
							 Core.Services.SiloClient? siloClient = null,
							 Core.Services.SiloPinGate? pinGate = null)
	{
		_pinGate = pinGate;
		_silo = silo;
		_siloClient = siloClient;
		_navigationService = navigationService;
		_setupNavigationService = setupNavigationService;
		_navigationViewService = navigationViewService;
		_jellyfinClient = jellyfinClient;
		_mpvPlayback = mpvPlayback;
		_settings = settings;

		navigationService.Navigated += NavigationService_Navigated;
	}

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string Version { get; set; } = Core.AppVersion.Current;

	[ObservableProperty]
	public partial bool CanGoBack { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsBackButtonShown))]
	[NotifyPropertyChangedFor(nameof(IsAccountShown))]
	[NotifyPropertyChangedFor(nameof(IsSearchShown))]
	[NotifyPropertyChangedFor(nameof(IsNavigationShown))]
	[NotifyPropertyChangedFor(nameof(IsProfileSwitchShown))]
	[NotifyPropertyChangedFor(nameof(IsWatchHistoryShown))]
	public partial UserDto? User { get; set; }

	/// <summary>Nixie 1.13 (silo2, #14): the Account menu's Watch history: on a native Silo sign-in only (Silo keeps the history).</summary>
	public bool IsWatchHistoryShown => User is not null && IsNativeSilo;

	/// <summary>Nixie 1.13 (silo2, #14): Account &gt; Watch history: the profile's history on Silo, with Remove on each card.</summary>
	[RelayCommand]
	private void OpenWatchHistory()
	{
		if (SiloHistory.Of(_jellyfinClient) is { } history)
		{
			_navigationService.NavigateTo<ItemGridViewModel>(WatchHistoryGrid.Request(history));
		}
	}

	// ---- Nixie 1.11 (silo, S1): a native Silo sign-in's profiles ("Who's watching") and its own sign-in

	/// <summary>The Account menu's Switch profile: on a native Silo sign-in only (the account's profiles, no new sign-in).</summary>
	public bool IsProfileSwitchShown => User is not null && IsNativeSilo;

	/// <summary>The sign-in in use is a native Silo one (Silo's own API; its profiles, its own sign-in page).</summary>
	private bool IsNativeSilo => IsNativeSignIn && _silo?.IsNative(CurrentKey) == true;

	/// <summary>
	/// The review's Major 2: the sign-in in use is a native Silo one, by its kind, whether its session is still alive or Silo ended it
	/// (a refused refresh forgets the session before the pages offer Sign in again): its own sign-in page, its saved name.
	/// </summary>
	private bool IsNativeSignIn => SessionInfo.Kind == ServerSessionKind.Silo;

	// the review's Major 2: the native sign-in's saved name, kept from when it came in (the session it is read from can end first)
	private string? _nativeSavedName;

	private string CurrentKey => HomeCache.FileKey(_jellyfinClient.BaseUrl ?? "", _jellyfinClient.UserId);

	/// <summary>
	/// The name the sign-in in use is saved under: a native Silo sign-in's saved entry (the account's, as the layer named the profile's user),
	/// which is not the profile's name the title bar shows; else the user's name, as before.
	/// </summary>
	private string? SavedNameInUse() => !IsNativeSignIn ? User?.Name
		: _silo?.NativeOf(CurrentKey)?.SavedName is { Length: > 0 } saved ? saved
		: _nativeSavedName is { Length: > 0 } kept ? kept
		: User?.Name;

	/// <summary>
	/// Nixie 1.22 (the review of S1, Minor 2): the Account menu's Enter PIN: shown while Silo asks for the PIN of the profile in use, on
	/// either kind of Silo sign-in. A "Sign in to Silo too" session beside a Jellyfin sign-in has no Switch profile, so it had no way
	/// to enter the PIN once the prompt was closed. Read when the menu opens and when a page shows (<see cref="RefreshPinNeeded"/>).
	/// </summary>
	[ObservableProperty]
	public partial bool IsEnterPinShown { get; private set; }

	/// <summary>Reads whether Silo asks for the PIN now (the Account menu is opening; a page was shown). On the UI thread.</summary>
	public void RefreshPinNeeded() => IsEnterPinShown = User is not null && _pinGate is not null && _silo?.ProofRefusalNow() is not null;

	/// <summary>Account &gt; Enter PIN: the PIN prompt, asked for by the person (it opens whatever was closed before).</summary>
	[RelayCommand]
	private async Task EnterPin()
	{
		if (_pinGate is { } gate)
		{
			await gate.AskNowAsync();
		}

		RefreshPinNeeded();
	}

	/// <summary>Shows "Who's watching" (set by the title bar control): the profile picked, its PIN checked; null for none.</summary>
	public Func<SiloProfilePickerViewModel, Task<SiloProfilePick?>>? ChooseProfile { get; set; }

	/// <summary>The auth service (the app's; tests give their own): it depends on this view model, so it is asked for when needed.</summary>
	internal Func<IJellyfinAuthenticationService> Authentication { get; set; } = () => App.GetService<IJellyfinAuthenticationService>();

	/// <summary>
	/// Account > Switch profile: "Who's watching", then the native sign-in acts as the profile picked (no new sign-in): what plays stops and is
	/// reported first, the shell opens again for the profile (its Home, its files). Cancel, or the profile in use, changes nothing; a switch
	/// that fails leaves the shell as it was.
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanSignOut))]
	private async Task SwitchProfile()
	{
		if (IsSigningOut || ChooseProfile is not { } choose || _silo is null || !IsNativeSilo)
		{
			return;
		}

		using var picker = new SiloProfilePickerViewModel(_silo, CurrentKey, _silo.NativeOf(CurrentKey)?.ProfileId); // 1.22: disposed (it listens to the sessions)
		if (await choose(picker) is not { } pick)
		{
			return;
		}

		IsSigningOut = true;
		try
		{
			SignOutStatus = _mpvPlayback.HasPlayback ? "Stopping playback…" : "Switching profile…";
			await _mpvPlayback.StopForSignOutAsync();
			await StopSiloPlaysAsync(); // 1.11 (S10): this profile's open native plays, stopped as this profile (bounded)
			SignOutStatus = "Switching profile…";
			// the new profile's shell replaces this one (its frame lets go of this profile's pages, as the sign-in's SigningIn does); a switch
			// that fails leaves this shell as it is, never a released one with nothing in its place
			if (!await Authentication().SwitchSiloProfile(pick.Profile, pick.ProfileToken))
			{
				Serilog.Log.Warning("Switch profile: the native sign-in wasn't there to switch");
			}
		}
		catch (Exception ex)
		{
			Serilog.Log.Warning(ex, "Switch profile failed");
		}
		finally
		{
			SignOutStatus = "";
			IsSigningOut = false;
		}
	}

	/// <summary>
	/// Seaglass 1.1.4 (layout audit, item 20): the title bar's subtitle: nothing on a release (the version is in Settings >
	/// About), "Preview" on a test build (a version with a pre-release part, "1.1.4-beta.1").
	/// </summary>
	public string Subtitle { get; } = SubtitleFor(Core.AppVersion.Current);

	public static string SubtitleFor(string version) => version.Contains('-', StringComparison.Ordinal) ? "Preview" : "";

	/// <summary>
	/// The whole title bar: hidden in full screen (the player page sets it), whatever page is shown. Independent of
	/// <see cref="IsPlayerPageShown"/>: full screen in and out leaves Back and Account as the page wants them.
	/// </summary>
	[ObservableProperty]
	public partial bool IsVisible { get; set; } = true;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ServerName))]
	public partial SavedServer? CurrentServer { get; set; }

	/// <summary>Seaglass 1.1.4: the signed-in server's name, under the user's in the Account menu.</summary>
	public string ServerName => ServerNameOf(CurrentServer);

	/// <summary>A saved server's name as the Account menu shows it: its name, else its address.</summary>
	public static string ServerNameOf(SavedServer? server) =>
		!string.IsNullOrWhiteSpace(server?.DisplayName) ? server.DisplayName.Trim() : server?.PublicUrl ?? "";

	// ---- Seaglass 1.1.4 (UX review, prioritised fix 5): the title bar while the player page is shown

	/// <summary>
	/// The shell's frame shows the player page: set from the frame's navigation by the page's type
	/// (<see cref="OnPageShown"/>), never by the player's own files.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsBackButtonShown))]
	[NotifyPropertyChangedFor(nameof(IsAccountShown))]
	[NotifyPropertyChangedFor(nameof(IsSearchShown))]
	[NotifyPropertyChangedFor(nameof(IsNavigationShown))]
	public partial bool IsPlayerPageShown { get; private set; }

	/// <summary>
	/// The search box: signed in and not on the player page. Seaglass 1.1.4 (layout audit, item 12): a property, so signing out
	/// hides it (x:Bind does not call a function again when its argument becomes null: the box stayed after a sign-out).
	/// </summary>
	public bool IsSearchShown => User is not null && !IsPlayerPageShown;

	/// <summary>1.2.0 (the top bar): the section tabs: signed in and not on the player page (its own bar is the way out).</summary>
	public bool IsNavigationShown => User is not null && !IsPlayerPageShown;

	/// <summary>1.2.0: the wordmark's text until the glass stream's AppWordmark takes its place.</summary>
	public string AppName { get; } = Core.AppIdentity.Name;

	/// <summary>
	/// 1.2.0: the page shown starts under the bar (Controls.TopBar.ExtendsUnder: a hero's artwork): the bar shows a dark scrim
	/// with light text instead of its glass. Set by the shell.
	/// </summary>
	[ObservableProperty]
	public partial bool IsContentUnderBar { get; set; }

	/// <summary>
	/// 1.23.6 (the overlap hunt's CL-1): the page shown has scrolled away from its top, so what passes under the bar is the page's
	/// text and cards, not a hero's artwork (Controls.TopBarChrome.IsPageScrolled). Set by the shell, false on every new page.
	/// </summary>
	[ObservableProperty]
	public partial bool IsPageScrolled { get; set; }

	/// <summary>
	/// The title bar's Back: signed in, and not on a player page that has a Back of its own (Nixie's player controls do;
	/// mpv's own controls and the other players have none, so there it stays).
	/// </summary>
	public bool IsBackButtonShown => User is not null && !(IsPlayerPageShown && PlayerHasItsOwnBack());

	/// <summary>The Account button: signed in, and never over the player (a Sign out over a playing video is a hazard).</summary>
	public bool IsAccountShown => User is not null && !IsPlayerPageShown;

	/// <summary>
	/// The shell's frame now shows a page of <paramref name="pageType"/> (null: none, the shell went: Sign out and Switch user
	/// take it away with whatever page it showed). A navigation that fails never gets here, so nothing stays hidden.
	/// </summary>
	public void OnPageShown(Type? pageType, object? parameter = null)
	{
		IsPlayerPageShown = pageType == typeof(VideoPlayerPage);
		// Nixie 1.22: over the player (its full screen, mini player and Cinematic are this page too) no PIN prompt opens by itself; one
		// that waited opens now that another page shows
		_pinGate?.OverVideo(IsPlayerPageShown);
		RefreshPinNeeded(); // 1.22 (Minor 2): the Account menu's Enter PIN

		// Seaglass 1.1.4 (interaction audit, item 2): the query stays only on its results page; any other page clears it.
		// Review: a results page shows its own query (Back from "the" to "quiet" left "the" in the box), and leaving for any
		// other page drops the search too: its list, and an answer still on its way (SearchReset, GlobalSearchBoxBehavior).
		if (pageType == typeof(SearchResultsPage))
		{
			if (parameter is string query)
			{
				// 1.8.1: another search's results drop the search in the box too, its list and an answer on its way (Back or Forward
				// to the same query's results: SteppedBackOrForward, the review)
				if (!string.Equals(query, SearchText, StringComparison.Ordinal))
				{
					SearchReset?.Invoke(this, EventArgs.Empty);
				}

				SearchText = query;
			}
		}
		else
		{
			SearchText = "";
			SearchReset?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>
	/// Seaglass 1.1.4 (review): the search is over: a page other than its results was shown, or the user signed out (the title
	/// bar outlives the session: user B must not see user A's suggestions). The search box drops its list and any answer due.
	/// </summary>
	public event EventHandler? SearchReset;

	/// <summary>
	/// 1.8.1 (the review): Back or Forward is showing a page (before <see cref="OnPageShown"/>): the search in the box is dropped,
	/// its list and an answer on its way, whatever the page; Back to the same query's results left the list open over them.
	/// </summary>
	public void SteppedBackOrForward() => SearchReset?.Invoke(this, EventArgs.Empty);

	partial void OnUserChanged(UserDto? value)
	{
		if (value is null)
		{
			SearchText = "";
			SearchReset?.Invoke(this, EventArgs.Empty);
			return;
		}

		// 1.11 (silo, S1; the review's Major 2): a native sign-in's saved name, while its session is there to say it
		_nativeSavedName = IsNativeSignIn ? _silo?.NativeOf(CurrentKey)?.SavedName : null;
	}

	/// <summary>Seaglass 1.1.4: the title bar's search box's text (two-way), cleared by <see cref="OnPageShown"/>.</summary>
	[ObservableProperty]
	public partial string SearchText { get; set; } = "";

	/// <summary>Why libmpv cannot be used, null when it can: the real probe (tests probe nothing), as the player page asks it.</summary>
	internal Func<string?> LibmpvUnavailable { get; set; } = FluentFin.Mpv.Libmpv.Unavailable;

	/// <summary>
	/// The player page shows a Back of its own: the mpv player with Nixie's controls (the same choice the page makes when
	/// it opens, <see cref="FluentFin.Mpv.MpvVideoSurfaceChoice.UsesFluentFinControls(ISettings, out string?)"/>).
	/// </summary>
	private bool PlayerHasItsOwnBack() =>
		_settings is null || (_settings.MediaPlayer == MediaPlayerType.Mpv && FluentFin.Mpv.MpvVideoSurfaceChoice.UsesFluentFinControls(_settings, LibmpvUnavailable, out _));

	// fluentfin-mpv: the name messages use for the server (LoadMessages.ServerName)
	partial void OnCurrentServerChanged(SavedServer? value) => Core.SessionInfo.ServerName = value?.DisplayName;

	public void TogglePane()
	{
		_navigationViewService.TogglePane();
	}

	public void GoBack()
	{
		_navigationService.GoBack();
	}

	// fluentfin-mpv: a sign-out in progress (Sign out or Switch user), shown in the title bar; both commands wait for it
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(LogoutCommand))]
	[NotifyCanExecuteChangedFor(nameof(SwitchUserCommand))]
	[NotifyCanExecuteChangedFor(nameof(SwitchProfileCommand))]
	public partial bool IsSigningOut { get; set; }

	/// <summary>fluentfin-mpv: what the sign-out in progress waits for, next to its progress ring.</summary>
	[ObservableProperty]
	public partial string SignOutStatus { get; set; } = "";

	private bool CanSignOut() => !IsSigningOut;

	/// <summary>
	/// Sign out: the server list next. 174-sessions (BS-M1): the saved sign-in of this user goes too (its password or token;
	/// the name stays for the sign-in page): it stayed, and the next start signed in again with it.
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanSignOut))]
	public Task Logout() => SignOut(notice => _setupNavigationService.NavigateTo<SelectServerViewModel>(notice), forgetPassword: true);

	/// <summary>
	/// Switch user: this server's sign-in page next. A saved password stays (a saved Quick Connect token goes with the session).
	/// 174-sessions: the page opens with no name (it is for someone else; the saved ones are in its list).
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanSignOut))]
	public Task SwitchUser() => IsNativeSignIn
		// 1.11 (silo, S1): Silo's own sign-in for this server, empty (it is for someone else; the kept one stays for switching back)
		? SignOut(notice => _setupNavigationService.NavigateTo<SelectServerViewModel>((notice ?? new SetupNotice("")) with { Server = CurrentServer, Username = "", SiloSignIn = true }), switchUser: true)
		: SignOut(notice => _setupNavigationService.NavigateTo<LoginViewModel>((notice ?? new SetupNotice("")) with { Server = CurrentServer, Username = "" }), switchUser: true);

	/// <summary>174-signin: Sign out's one line when the saved Quick Connect sign-in couldn't be removed from this PC.</summary>
	public static string ForgetFailedNotice =>
		$"Signed out, but {AppIdentity.Name} couldn't remove the saved sign-in from this PC. It's removed at the next start.";

	/// <summary>
	/// 174-sessions: the same for a saved password (Sign out): the server still takes it, so the next start would sign in with
	/// it again.
	/// </summary>
	public static string ForgetPasswordFailedNotice =>
		$"Signed out, but {AppIdentity.Name} couldn't remove the saved password from this PC, so the next start may sign in with it again.";

	/// <summary>
	/// 1.5.1 fixes (BH-150-M2): every page's (and the player's) Sign in again, once the server no longer takes this sign-in
	/// (<see cref="SignInState"/>). A saved sign-in (a user name and a protected password) signs in again in place, as at a
	/// start, and the page loads again; one the server refuses, or none (Quick Connect), goes to the server's sign-in page the
	/// way Switch user does (what plays is stopped, this session's saved Home forgotten). True when signed in again in place.
	/// </summary>
	public async Task<bool> SignInAgain(IJellyfinAuthenticationService authentication)
	{
		if (IsSigningOut)
		{
			return false;
		}

		SetupNotice? why = null;
		var native = IsNativeSignIn; // the review's Major 2: also once Silo ended the session (a refused refresh)
		var name = SavedNameInUse(); // 174-sessions: the sign-in page opens with this user's name (1.11: a native sign-in's saved name)
		// 1.11 (silo, S1): a native sign-in goes on with its kept session when it is saved (its refresh may have failed for a moment)
		var again = native ? SavedSignIns.Saved(CurrentServer, name) : SessionInfo.CurrentUserCrendentials is { Password.Length: > 0 } password ? password : null;
		if (CurrentServer is { } server && again is { } saved)
		{
			IsSigningOut = true;
			SignOutStatus = $"Signing in to {ServerName} again…";
			try
			{
				if (await authentication.Authenticate(server, saved))
				{
					return true;
				}

				// 174-sessions (BS-M3, BS-M4): the sign-in page says why, with the name (a refused password is forgotten, so this
				// is its one try: the next press, or the next start, sends nothing)
				if (authentication.SavedSignInProblem is { Length: > 0 } problem)
				{
					why = new SetupNotice(problem, server, saved.Username) { SiloSignIn = native };
				}
			}
			catch (Exception)
			{
				// the sign-in page says why, next
			}
			finally
			{
				SignOutStatus = "";
				IsSigningOut = false;
			}
		}

		if (native)
		{
			// 1.11 (silo, S1): Silo's own sign-in for this server, with the name and why
			await SignOut(notice => _setupNavigationService.NavigateTo<SelectServerViewModel>((notice ?? why ?? new SetupNotice(Services.JellyfinAuthenticationService.NoLongerWorks(CurrentServer!))) with { Server = CurrentServer, Username = why?.Username ?? name, SiloSignIn = true }));
			return false;
		}

		await SignOut(notice => _setupNavigationService.NavigateTo<LoginViewModel>((notice ?? why ?? new SetupNotice("")) with { Server = CurrentServer, Username = why?.Username ?? name }));
		return false;
	}

	/// <summary>1.11 (silo, S10): the native Silo plays still open, stopped (<see cref="Core.Services.SiloClient.StopPlaysAsync"/>, bounded; never throws).</summary>
	private Task StopSiloPlaysAsync() => _siloClient?.StopPlaysAsync() ?? Task.CompletedTask;

	/// <summary>
	/// fluentfin-mpv: Sign out and Switch user. The mpv playback stops and is reported before the page goes and the token is
	/// revoked (bounded, <see cref="MpvPlaybackService.StopForSignOutAsync"/>), which is shown meanwhile. One at a time: both
	/// commands are disabled until it is done, and one invoked anyway (back to back, before the first got that far) does nothing.
	/// </summary>
	private async Task SignOut(Action<SetupNotice?> navigate, bool forgetPassword = false, bool switchUser = false)
	{
		if (IsSigningOut)
		{
			return;
		}

		IsSigningOut = true;
		try
		{
			SignOutStatus = _mpvPlayback.HasPlayback ? "Stopping playback…" : "Signing out…";
			await _mpvPlayback.StopForSignOutAsync();
			// 1.11 (silo, S10): a native Silo sign-in's plays still open (a built-in player's, one the backend left) are stopped while the
			// session's token is good: Silo would end them 45 s later at an older spot (bounded; nothing on a Jellyfin sign-in)
			await StopSiloPlaysAsync();
			SignOutStatus = "Signing out…";
			var nativeKept = IsNativeSilo && _silo?.NativeOf(CurrentKey) is { Remembered: true };
			var signedOut = SavedNameInUse(); // 1.11 (silo, S1): a native sign-in's saved entry is named for the account, not the profile shown
			User = null;
			// 1.7.5 (the basics gate; decided as a basics bug): Switch user keeps the leaving user's saved sign-in. A remembered
			// Quick Connect sign-in is its token: it stays saved and its session stays on the server (no Logout), so switching
			// back signs in with it at once, with no new code (1.7.4 ended it here and forgot it). Only Sign out forgets a saved
			// sign-in and ends its session; a token the server refuses is still forgotten when it is used (401).
			// 1.11 (silo, S1): and a kept native Silo session: Switch user leaves it kept (on this PC and on Silo) for switching back
			var keepSession = switchUser && (SavedSignIns.WithToken(CurrentServer, signedOut) is not null || nativeKept);
			// 174-signin: Sign out ends the token on the server next, so a saved sign-in goes with it.
			// A settings file that can't be written must not stop the sign-out halfway (no page change, the token alive on the
			// server): the sign-out goes on and says it in one line; the next start removes the refused token.
			// 174-sessions (BS-M1): Sign out forgets a saved password too (the name stays for the sign-in page)
			SetupNotice? notice = null;
			var password = forgetPassword && CurrentServer?.Users.Any(x => x.Token.Length == 0 && x.Password.Length > 0 &&
				string.Equals(x.Username.Trim(), signedOut?.Trim(), StringComparison.OrdinalIgnoreCase)) == true;
			try
			{
				if (forgetPassword)
				{
					SessionInfo.CurrentUserCrendentials = null!; // nothing of it in memory either (Sign in again, Jellyseerr)
					if (_silo is not null)
					{
						await _silo.ForgetUsersAsync(CurrentServer, signedOut); // 1.10 (silo, the review's Minor 4): native sessions saved with it ended first
					}

					SavedSignIns.Forget(CurrentServer, signedOut);
				}
				else if (!keepSession && !(CurrentServer is { } refusedAt && FluentFin.Helpers.SavedServerExtensions.SignInIsAway(refusedAt)))
				{
					// (1.22, the review's Minor 3: not away from home: there the refusal may be another device's at the server's
					// home address, and it must not make Nixie forget a saved sign-in)
					// Sign in again: the server refused this session, so a saved Quick Connect token of it is dead (174-signin)
					if (_silo is not null)
					{
						await _silo.ForgetUsersAsync(CurrentServer, signedOut, tokenOnly: true); // 1.10 (silo, the review's Minor 4)
					}

					SavedSignIns.ForgetToken(CurrentServer, signedOut);
				}
			}
			catch (Exception ex)
			{
				Serilog.Log.Warning(ex, "Sign out: the saved sign-in could not be removed from the settings");
				notice = new SetupNotice(password ? ForgetPasswordFailedNotice : ForgetFailedNotice);
			}

			// 1.10 (silo, B0): the native session goes with the Jellyfin one: Sign out ends it on Silo and forgets it (both sessions
			// cleared); Switch user and Sign in again keep a remembered one for its user (one kept for the run only is ended)
			if (_silo is { } silo)
			{
				await (forgetPassword ? silo.SignOutAsync() : silo.LeaveAsync());
			}

			navigate(notice);
			// 1.7.5 (the review's Major): the shell went with this page change: its frame is let go, so nothing (a cast, a remote
			// command still arriving) navigates or plays in it; and a kept session stops in this app (its websocket closes:
			// no Play On, no cast reaching it) while it stays on the server for the saved sign-in
			_navigationService.Release();
			if (keepSession)
			{
				_jellyfinClient.LeaveSession();
			}
			else
			{
				await _jellyfinClient.Logout();
			}
		}
		finally
		{
			SignOutStatus = "";
			IsSigningOut = false;
		}
	}


	/// <summary>
	/// Seaglass 1.1.4 (UX review, prioritised fix 15): the Account menu's Settings. Sync Play, Quick Connect and Play On live
	/// there now, and the server's administration (for administrators); the menu's Dashboard went.
	/// </summary>
	[RelayCommand]
	private void GoToSettings()
	{
		_navigationService.NavigateTo<SettingsViewModel>();
	}

	private void NavigationService_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
	{
		CanGoBack = _navigationService.CanGoBack;
	}

}
