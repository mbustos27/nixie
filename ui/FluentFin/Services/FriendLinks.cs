using System.Runtime.InteropServices;
using FluentFin.Core;
using FluentFin.Core.Social.Inbox;
using FluentFin.Dialogs;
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

	/// <summary>In a start by a link: hands it to the Nixie that has this data folder and ends the process; otherwise this one takes the folder's links.</summary>
	public static void HandOver(string dataFolder)
	{
		try
		{
			var current = AppInstance.GetCurrent();
			var instance = AppInstance.FindOrRegisterForKey(KeyOf(dataFolder));
			if (instance.IsCurrent)
			{
				s_registered = instance;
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
		if (s_registered is { } registered)
		{
			registered.Activated += (_, e) =>
			{
				var link = (e.Data as Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs)?.Arguments;
				App.MainWindow.DispatcherQueue.TryEnqueue(() => _ = OpenAsync(dialogs, StartArguments.LinkIn(link), true));
			};
		}

		if (StartArguments.Current.OpenedByLink)
		{
			_ = OpenAsync(dialogs, StartArguments.Current.Link, false);
		}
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

			if (await dialogs.AddFriendAsync(App.GetService<FriendInbox>().Ask(link)) is { } said)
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
