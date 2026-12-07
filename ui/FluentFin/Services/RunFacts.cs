using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;

namespace FluentFin.Services;

/// <summary>
/// devlogs (2026-12-06): the facts the run's header (<see cref="Core.RunHeader"/>) reads from the PC itself: the display the window
/// opened on, in its own pixels (the display mode, not the UI's size), and its scale. Never throws: "unknown" instead.
/// </summary>
internal static class RunFacts
{
	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(nint hwnd);

	/// <summary>"2560x1440 at 150%".</summary>
	public static string Display(Microsoft.UI.Xaml.Window window)
	{
		try
		{
			var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
			var area = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary);
			var dpi = GetDpiForWindow(hwnd);
			return area is null
				? "unknown"
				: string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{area.OuterBounds.Width}x{area.OuterBounds.Height} at {(dpi == 0 ? "?" : (dpi * 100 / 96).ToString(System.Globalization.CultureInfo.InvariantCulture))}%");
		}
		catch (Exception)
		{
			return "unknown";
		}
	}
}
