using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.UI.Core;
using FluentFin.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace FluentFin.Activation;

public class DefaultActivationHandler : ActivationHandler<LaunchActivatedEventArgs>
{
	private readonly INavigationService _navigationService;
	private readonly INavigationService _mainNavigationService;
	private readonly ISettings _settings;
	private readonly IJellyfinAuthenticationService _jellyfinAuthenticationService;
	private readonly ILocalSettingsService _localSettingsService;
	private readonly IPluginManager _pluginManager;
	private readonly IMainWindowViewModel _mainWindow;
	private readonly ILogger<DefaultActivationHandler> _logger;

	public DefaultActivationHandler([FromKeyedServices(NavigationRegions.InitialSetup)] INavigationService navigationService,
									INavigationService mainNavigationService,
									ISettings settings,
									ILocalSettingsService localSettingsService,
									IPluginManager pluginManager,
									IJellyfinAuthenticationService jellyfinAuthenticationService,
									IMainWindowViewModel mainWindow,
									ILogger<DefaultActivationHandler> logger)
	{
		_navigationService = navigationService;
		_mainNavigationService = mainNavigationService;
		_settings = settings;
		_jellyfinAuthenticationService = jellyfinAuthenticationService;
		_localSettingsService = localSettingsService;
		_pluginManager = pluginManager;
		_mainWindow = mainWindow;
		_logger = logger;
		_settings.ListenToChanges();
	}

	protected override bool CanHandleInternal(LaunchActivatedEventArgs args)
	{
		// None of the ActivationHandlers has handled the activation.
		return _navigationService.Frame?.Content == null;
	}

	/// <summary>
	/// 174-sessions (BS-M3): how long the start's sign-in may take before it is given up on and the server list says why. An
	/// address that doesn't answer showed "Signing in to …" for 22 s (Windows' own connection timeout), then nothing.
	/// </summary>
	/// <remarks>The first update after 1.21.1 (redirects): 13 s, not 10: settling the address first may take up to 3 s
	/// (<see cref="Core.ServerAddressSettle.ProbeTime"/>), and a server that needs 8 s must still get in.</remarks>
	internal TimeSpan SignInTimeout { get; set; } = TimeSpan.FromSeconds(13);

	protected async override Task HandleInternalAsync(LaunchActivatedEventArgs args)
	{
		_pluginManager.LoadOptions(_localSettingsService);
		// Requests asks before signing in to an unencrypted Jellyseerr address on a network not remembered for it: the same
		// network facts the server list judges by
		FluentFin.Plugins.Jellyseer.JellyseerClient.Network = FluentFin.Helpers.SavedServerExtensions.NetworkNow;

		// 174-sessions (BS-M1, BS-M2): the sign-in made last, when it is still saved (it was the one server's one saved user, so
		// a second user or server stopped it, and Sign out's saved password signed in again at the next start)
		if (SavedSignIns.ForStart(_settings.Servers) is ({ } server, { } user))
		{
			// fluentfin-mpv (startup-perf, O4): the window is already shown (ActivationService); it says what it waits for
			var name = LoginViewModel.ServerNameOf(server);
			_mainWindow.StartupStatus = $"Signing in to {(string.IsNullOrWhiteSpace(server.DisplayName) ? "the server" : server.DisplayName)}…"; // 1.7.3 (rule 11): it said "your server"
			bool result;
			string? problem = null;
			using var bound = new CancellationTokenSource(SignInTimeout);
			try
			{
				result = await _jellyfinAuthenticationService.Authenticate(server, user, bound.Token);
				problem = _jellyfinAuthenticationService.SavedSignInProblem;
			}
			catch (Exception ex)
			{
				// 174-sessions: no sign-in, and the server list says so (it ended at "Startup failed")
				_logger.LogError(ex, "The sign-in at start failed");
				result = false;
				// 1.13 (clear): the cause when it is known (no answer in time, no connection, the server's own error, its no)
				problem = Core.ViewModels.LoadMessages.StartSignInFailed(ex, bound.IsCancellationRequested, name, SignInTimeout);
			}
			finally
			{
				_mainWindow.StartupStatus = null;
			}

			PerfLog.Startup(_logger, result ? "signed in" : "sign-in failed");
			if (result)
			{
				_navigationService.NavigateTo<ShellViewModel>();

				// fluentfin-mpv: a library id from the jump list, also next to --data-dir <folder>
				var cmdArgs = KnownFolders.WithoutDataDir(Core.StartArguments.Current.Arguments);
				if(cmdArgs.Length == 1 && Guid.TryParse(cmdArgs[0], out var libraryId))
				{
					_mainNavigationService.NavigateTo<LibraryViewModel>(libraryId);
				}
			}
			else if (_jellyfinAuthenticationService.NativeSignInNeeded)
			{
				// 1.11 (silo, S1): a Silo server's saved sign-in with no native session to go on with (a 1.10 one through its layer, or one
				// Silo ended): Silo's own sign-in for it, asked once, with the name and the line
				_navigationService.NavigateTo<SelectServerViewModel>(new SetupNotice(problem ?? JellyfinAuthenticationService.NoLongerWorks(server), server, user.Username) { SiloSignIn = true });
			}
			else if (_jellyfinAuthenticationService.SavedSignInRefused)
			{
				// 174-sessions (BS-M3, BS-M4): refused (its saved password or token forgotten): the server's sign-in page, with the
				// name and the line, so the password is asked once
				_navigationService.NavigateTo<LoginViewModel>(new SetupNotice(problem ?? JellyfinAuthenticationService.NoLongerWorks(server), server, user.Username));
			}
			else
			{
				// 174-signin: a saved sign-in the server refused is said on the server list (it opened without a word); 174-sessions
				// (BS-M3): so is every other reason (no answer, an error), kept for the next start
				_navigationService.NavigateTo<SelectServerViewModel>(problem is { } said ? new SetupNotice(said) : null);
			}
		}
		else
		{
			_navigationService.NavigateTo<SelectServerViewModel>();
		}
	}
}
