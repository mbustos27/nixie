using System.Runtime.InteropServices;

namespace FluentFin.Services;

/// <summary>Nixie 1.23.12: the window's taskbar button flashes until the window is in front; the window itself never moves. Nothing when it is in front.</summary>
internal static class TaskbarFlash
{
	private const uint Tray = 0x2, UntilForeground = 0xC;

	[StructLayout(LayoutKind.Sequential)]
	private struct Info
	{
		public uint Size;
		public nint Window;
		public uint Flags, Count, Timeout;
	}

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool FlashWindowEx(ref Info info);

	public static void Ask(nint window)
	{
		if (window == 0 || GetForegroundWindow() == window)
		{
			return;
		}

		var info = new Info { Size = (uint)Marshal.SizeOf<Info>(), Window = window, Flags = Tray | UntilForeground, Count = 3 };
		FlashWindowEx(ref info);
	}
}
