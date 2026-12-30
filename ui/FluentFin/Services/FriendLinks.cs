using System.Runtime.InteropServices;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.Dialogs;
using FluentFin.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppLifecycle;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.21 (friend inbox): <c>nixie://</c> links. Windows starts Nixie with one (<see cref="StartArguments"/>); if a Nixie with the same data folder
/// runs, it gets the link and this start ends. All a link can do is ask "Add Sam?": nothing else of the command line is read, and nothing is added
/// before the yes. A start without a link is its own window, as before.
/// </summary>
internal static class FriendLinks
{
	private const uint GiveUpMs = 5000;

	private static AppInstance? s_registered;
	private static string? s_key;
	private static readonly HeldLinks s_links = new();
	private static LinkAfterPlayer? s_afterPlayer;
	private static volatile bool s_canTell;

	/// <summary>1.21.1: someone is signed in and no player is open, as of the last change; from any thread.</summary>
	public static bool CanTell => s_canTell;

	private static LinkAfterPlayer AfterPlayer => s_afterPlayer ??= new LinkAfterPlayer(App.GetService<PlayerChrome>(), SignedIn, ItemUserData.Say); // not before the app is built

	/// <summary>In a start by a link: hands it to the Nixie that has this data folder and ends the process; otherwise this one takes the folder's links.</summary>
	public static void HandOver(string dataFolder)
	{
		try
		{
			var current = AppInstance.GetCurrent();
			s_key = KeyOf(dataFolder);
			var instance = AppInstance.FindOrRegisterForKey(s_key);
			if (instance.IsCurrent)
			{
				Listen(instance);
				return;
			}

			if (!StartArguments.Current.OpenedByLink)
			{
				return;
			}

			AllowSetForegroundWindow(instance.ProcessId);
			var given = current.GetActivatedEventArgs();
			if (!Task.Run(() => instance.RedirectActivationToAsync(given).AsTask()).Wait(TimeSpan.FromMilliseconds(GiveUpMs))) // never on this thread: it is the window's
			{
				return; // that Nixie doesn't answer: this one asks
			}
		}
		catch (Exception)
		{
			return; // Windows can't say who runs: this window asks for itself (no log yet)
		}

		Environment.Exit(0);
	}

	/// <summary>One name per data folder, with nothing of its path in it.</summary>
	internal static string KeyOf(string dataFolder) =>
		"nixie-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataFolder)).ToUpperInvariant())))[..24];

	/// <summary>The window is up: this start's own link, and those later starts hand over.</summary>
	public static void Start(DialogCommands dialogs)
	{
		s_links.Open(link => App.MainWindow.DispatcherQueue.TryEnqueue(() => _ = OpenAsync(dialogs, link, true)));
		if (s_registered is null && s_key is { } key)
		{
			_ = Task.Run(() => TakeOverAsync(key));
		}

		if (StartArguments.Current.OpenedByLink)
		{
			_ = OpenAsync(dialogs, StartArguments.Current.Link, false);
		}
	}

	/// <summary>Other starts hand their links here from this moment, long before the window is up: <see cref="s_links"/> keeps them.</summary>
	private static void Listen(AppInstance registered)
	{
		registered.Activated += (_, e) => s_links.Put(StartArguments.LinkIn((e.Data as Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs)?.Arguments));
		s_registered = registered;
	}

	/// <summary>A second window of the same folder: gets the links once the one that had them is gone.</summary>
	private static async Task TakeOverAsync(string key)
	{
		try
		{
			while (!App.IsClosing)
			{
				if (await RegisterOnWindowThreadAsync(key) is not { } has)
				{
					return;
				}

				try
				{
					using var other = System.Diagnostics.Process.GetProcessById((int)has);
					await other.WaitForExitAsync();
				}
				catch (ArgumentException)
				{
					// gone between the two
				}

				await Task.Delay(500);
			}
		}
		catch (Exception ex)
		{
			App.GetService<ILogger<App>>().LogWarning("[inbox] this window can't take friend links: {Error}", ex.GetType().Name); // a link opens its own window
		}
	}

	/// <summary>The process that has the folder's links; null once it is this one, or when Nixie closes. On the window's thread, as <see cref="Stop"/>: given up on another thread than took it, the Windows App SDK ends the process (0xC0000409).</summary>
	private static Task<uint?> RegisterOnWindowThreadAsync(string key)
	{
		var done = new TaskCompletionSource<uint?>(TaskCreationOptions.RunContinuationsAsynchronously);
		if (!App.MainWindow.DispatcherQueue.TryEnqueue(() =>
		{
			try
			{
				var instance = App.IsClosing ? null : AppInstance.FindOrRegisterForKey(key);
				if (instance is { IsCurrent: true })
				{
					Listen(instance);
				}

				done.SetResult(instance is { IsCurrent: false } ? instance.ProcessId : null);
			}
			catch (Exception ex)
			{
				done.SetException(ex);
			}
		}))
		{
			done.SetResult(null);
		}

		return done.Task;
	}

	public static void Stop()
	{
		try
		{
			s_registered?.UnregisterKey();
		}
		catch (COMException)
		{
		}

		s_registered = null;
	}

	private static async Task OpenAsync(DialogCommands dialogs, string? link, bool toFront)
	{
		if (App.IsClosing)
		{
			return;
		}

		try
		{
			if (toFront)
			{
				if (App.MainWindow.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } minimized)
				{
					minimized.Restore();
				}

				App.MainWindow.Activate();
				SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
			}

			await AfterPlayer.Ask(() => AskAsync(dialogs, link));
		}
		catch (Exception ex)
		{
			App.GetService<ILogger<App>>().LogWarning("[inbox] a friend link could not be shown: {Error}", ex.GetType().Name);
		}
	}

	/// <summary>1.21.1: follows what decides whether a question or a line has a place: the player, the page in the window, the sign-in. Once, on the window's thread.</summary>
	public static void Follow(Action look)
	{
		void Look() => App.MainWindow.DispatcherQueue.TryEnqueue(() => // after the change is through: the page is in the window then
		{
			if (!App.IsClosing)
			{
				s_canTell = AfterPlayer.IsClear;
				look();
				_ = AfterPlayer.Look();
			}
		});

		App.GetService<PlayerChrome>().PropertyChanged += (_, _) => Look();
		App.GetService<ITitleBarViewModel>().PropertyChanged += (_, e) =>
		{
			if (e.PropertyName is nameof(TitleBarViewModel.User) or nameof(TitleBarViewModel.IsSigningOut))
			{
				Look();
			}
		};
		App.GetKeyedService<INavigationService>(NavigationRegions.InitialSetup).PageChanged += (_, _) => Look();
		Look();
	}

	/// <summary>The user whose pages the window shows; null on the sign-in screen and while signing out or switching.</summary>
	/// <summary>Nixie 1.23.12: somebody is signed in and the pages are up. The window's thread only.</summary>
	internal static bool SignedInNow => SignedIn() is not null;

	private static string? SignedIn() =>
		App.GetService<ITitleBarViewModel>() is TitleBarViewModel { IsSigningOut: false, User: { } user } title
		&& App.GetKeyedService<INavigationService>(NavigationRegions.InitialSetup).Frame?.Content is Views.ShellPage
			? $"{title.CurrentServer?.Id}|{user.Id}|{user.Name}" : null;

	private static async Task AskAsync(DialogCommands dialogs, string? link)
	{
		try
		{
			if (!App.IsClosing && await dialogs.AddFriendAsync(App.GetService<FriendInbox>().Ask(link)) is { } said)
			{
				ItemUserData.Say(said);
			}
		}
		catch (Exception ex)
		{
			App.GetService<ILogger<App>>().LogWarning("[inbox] a friend link could not be opened: {Error}", ex.GetType().Name);
			ItemUserData.Say("Nixie couldn't open that link. Copy it, and paste it on the Friends page.");
		}
	}

	[DllImport("user32.dll")]
	private static extern bool AllowSetForegroundWindow(uint processId);

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hwnd);
}
