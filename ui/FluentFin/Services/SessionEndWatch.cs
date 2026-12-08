using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace FluentFin.Services;

/// <summary>
/// 1.12.3 logs (docs/BRIDGE.md §3, "Windows ending the session"): when Windows shuts down, restarts or signs the user out while
/// a video plays or is paused, the stop and its place reach the server before the app goes. On 6 Dec Windows ended the backend
/// first (exit code 0x40010004) and the stop never reached Silo: the spot was the last progress report's, before the pause.
/// <list type="bullet">
/// <item>The app asks Windows to end it before the other apps (<see cref="ShutdownLevel"/>); the backend asks to go last.</item>
/// <item><c>WM_QUERYENDSESSION</c> is only logged: another app may still cancel, and a cancelled shutdown finds the video where it
/// was.</item>
/// <item><c>WM_ENDSESSION</c> with the session really ending runs the close's stop (once, whoever asks first: the window's close
/// shares it) and holds the message until it is done, for at most <see cref="Bound"/> (Windows shows its "apps still closing"
/// screen after 5 s, and the process may end any time after the message returns). The wait dispatches the messages other
/// threads send this one (mpv's window is a child of this one), and nothing else.</item>
/// </list>
/// </summary>
internal static unsafe partial class SessionEndWatch
{
	public const uint WM_QUERYENDSESSION = 0x0011;
	public const uint WM_ENDSESSION = 0x0016;
	public const uint ENDSESSION_CLOSEAPP = 0x00000001;
	public const uint ENDSESSION_CRITICAL = 0x40000000;
	public const uint ENDSESSION_LOGOFF = 0x80000000;

	/// <summary>The app's place in Windows' shutdown order: the first an app may ask for (0x300 to 0x3FF is the apps' "end first").</summary>
	public const uint ShutdownLevel = 0x3FF;

	/// <summary>How long <c>WM_ENDSESSION</c> is held at most for the stop and its place: inside Windows' 5 s.</summary>
	public static readonly TimeSpan Bound = TimeSpan.FromSeconds(4);

	private const nuint SubclassId = 0x4E495845; // "NIXE"
	private const uint QS_SENDMESSAGE = 0x0040;
	private const uint PM_NOREMOVE = 0x0000;
	private const uint PM_QS_SENDMESSAGE = QS_SENDMESSAGE << 16;

	/// <summary>
	/// 1.12.3 (the logs review's Minor 4): the wait also wakes for a sent message already in the queue that something looked at
	/// (a peek, <c>GetQueueStatus</c>) without dispatching it; with no flags it waited only for a new one, and the sender waited out the bound.
	/// </summary>
	internal const uint MWMO_INPUTAVAILABLE = 0x0004;

	private const uint WAIT_OBJECT_0 = 0;
	private const uint WAIT_FAILED = 0xFFFFFFFF;

	private static Handler? s_main;

	/// <summary>
	/// What the window does with Windows' session messages. <paramref name="stop"/> is the close's stop, started on the thread pool by
	/// its owner (it must never need this thread: this thread waits for it). <paramref name="closeApp"/> (1.12.3, the logs review's Minor 1)
	/// closes the app the way its window's close does, queued behind this message: asked when the end is an app's alone
	/// (<see cref="ENDSESSION_CLOSEAPP"/>: an installer's Restart Manager), after the stop.
	/// </summary>
	internal sealed class Handler(Func<Task> stop, ILogger? log, TimeSpan bound, Action? closeApp = null)
	{
		private int _ended;
		private int _closes;

		/// <summary>How many times the session's end ran the stop (once at most).</summary>
		public int Stops => Volatile.Read(ref _ended);

		/// <summary>How many times an app's end (<see cref="ENDSESSION_CLOSEAPP"/>) asked the app to close.</summary>
		public int Closes => Volatile.Read(ref _closes);

		/// <summary>Never throws: it runs inside the window's procedure.</summary>
		public void OnMessage(uint message, nint wParam, nint lParam)
		{
			try
			{
				switch (message)
				{
					case WM_QUERYENDSESSION:
						log?.LogInformation("[session] Windows asks whether {Kind} may go ahead; the play stops only once it does", Kind(lParam));
						break;
					case WM_ENDSESSION when wParam == 0:
						log?.LogInformation("[session] {Kind} was cancelled; what plays goes on", Kind(lParam));
						break;
					case WM_ENDSESSION:
						Ending(lParam);
						break;
				}
			}
			catch (Exception ex)
			{
				log?.LogWarning(ex, "[session] Windows' session message {Message} could not be handled", message);
			}
		}

		private void Ending(nint lParam)
		{
			// 1.12.3 (the logs review's Minor 1): an app's end alone (an installer's Restart Manager) ends no session: Windows doesn't end the
			// process after this message, it waits for the app to close. The stop ran, the backend was shut down and the device slot freed,
			// but the window stayed, black, and its later close got the finished stop back (no shutdown, no Stopped). So it closes now.
			var appOnly = (unchecked((uint)lParam) & ENDSESSION_CLOSEAPP) != 0;
			try
			{
				if (Interlocked.Exchange(ref _ended, 1) == 0)
				{
					Stop(lParam, appOnly);
				}
			}
			finally
			{
				if (appOnly && closeApp is not null)
				{
					Interlocked.Increment(ref _closes);
					log?.LogInformation("[session] {Kind}: the app closes", Kind(lParam));
					closeApp();
				}
			}
		}

		private void Stop(nint lParam, bool appOnly)
		{
			var watch = Stopwatch.StartNew();
			log?.LogInformation("[session] Windows is ending the session ({Kind}): stopping what plays and sending its place first, for at most {Seconds} s",
				Kind(lParam), bound.TotalSeconds);
			Task running;
			try
			{
				running = stop() ?? Task.CompletedTask;
			}
			catch (Exception ex)
			{
				log?.LogWarning(ex, "[session] the stop could not be started");
				return;
			}

			if (WaitPumpingSentMessages(running, bound))
			{
				log?.LogInformation("[session] the stop and its place: done after {Ms} ms", watch.ElapsedMilliseconds);
			}
			else if (appOnly)
			{
				log?.LogWarning("[session] the stop wasn't done after {Ms} ms; the app's close waits for it", watch.ElapsedMilliseconds);
			}
			else
			{
				log?.LogWarning("[session] the stop wasn't done after {Ms} ms; Windows ends the app without waiting more", watch.ElapsedMilliseconds);
			}
		}
	}

	/// <summary>What Windows is ending, from <c>WM_QUERYENDSESSION</c>'s and <c>WM_ENDSESSION</c>'s lParam (for the log).</summary>
	internal static string Kind(nint lParam)
	{
		var flags = unchecked((uint)lParam);
		var what = (flags & ENDSESSION_LOGOFF) != 0 ? "a sign-out"
			: (flags & ENDSESSION_CLOSEAPP) != 0 ? "an app update or restart"
			: "a shutdown or restart";
		return (flags & ENDSESSION_CRITICAL) != 0 ? $"{what}, forced" : what;
	}

	/// <summary>
	/// Follows the main window's session messages (once; later calls are ignored), and asks Windows to end this app before the
	/// others. Never throws: a Windows that refuses either leaves the close as it was. <paramref name="closeApp"/>: the app's close, for
	/// an app's end alone (<see cref="ENDSESSION_CLOSEAPP"/>), called on the window's thread inside the message (queue the close).
	/// </summary>
	public static void Start(Window window, Func<Task> stop, ILogger? log = null, Action? closeApp = null)
	{
		if (s_main is not null)
		{
			return;
		}

		s_main = new Handler(stop, log, Bound, closeApp);
		try
		{
			if (!SetProcessShutdownParameters(ShutdownLevel, 0))
			{
				log?.LogInformation("[session] Windows did not take the app's shutdown order ({Error})", Marshal.GetLastPInvokeError());
			}

			var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
			if (!Attach(hwnd, s_main))
			{
				log?.LogWarning("[session] Windows' session messages can't be followed ({Error}); a shutdown mid-play leaves the place to the last progress report",
					Marshal.GetLastPInvokeError());
			}
		}
		catch (Exception ex)
		{
			log?.LogWarning(ex, "[session] Windows' session messages can't be followed");
		}
	}

	/// <summary>Subclasses <paramref name="hwnd"/> (its own thread only) so <paramref name="handler"/> sees its session messages first.</summary>
	internal static bool Attach(nint hwnd, Handler handler)
	{
		// the handler lives as long as the window: the app's main window, or a test's
		var data = GCHandle.ToIntPtr(GCHandle.Alloc(handler));
		return SetWindowSubclass(hwnd, &SubclassProc, SubclassId, (nuint)data);
	}

	/// <summary>Takes the subclass off <paramref name="hwnd"/> (its own thread only; tests).</summary>
	internal static bool Detach(nint hwnd) => RemoveWindowSubclass(hwnd, &SubclassProc, SubclassId);

	[UnmanagedCallersOnly]
	private static nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
	{
		if (message is WM_QUERYENDSESSION or WM_ENDSESSION && data != 0 && GCHandle.FromIntPtr((nint)data).Target is Handler handler)
		{
			handler.OnMessage(message, wParam, lParam);
		}

		return DefSubclassProc(hwnd, message, wParam, lParam);
	}

	/// <summary>
	/// Waits for <paramref name="task"/>, at most <paramref name="bound"/>, dispatching only the messages other threads send this
	/// one (a cross-process <c>SendMessage</c> from mpv's child window would otherwise wait for this thread, and the stop for it).
	/// True when it finished in time.
	/// </summary>
	internal static bool WaitPumpingSentMessages(Task task, TimeSpan bound)
	{
		var deadline = Environment.TickCount64 + (long)bound.TotalMilliseconds;
		var handle = ((IAsyncResult)task).AsyncWaitHandle.SafeWaitHandle;
		var added = false;
		try
		{
			handle.DangerousAddRef(ref added);
			var raw = handle.DangerousGetHandle();
			while (!task.IsCompleted)
			{
				var left = deadline - Environment.TickCount64;
				if (left <= 0)
				{
					return false;
				}

				var result = MsgWaitForMultipleObjectsEx(1, &raw, (uint)left, QS_SENDMESSAGE, MWMO_INPUTAVAILABLE);
				if (result == WAIT_OBJECT_0 + 1)
				{
					// dispatches the sent messages waiting for this thread; takes no posted one
					PeekMessageW(out _, 0, 0, 0, PM_NOREMOVE | PM_QS_SENDMESSAGE);
				}
				else if (result == WAIT_FAILED)
				{
					return task.Wait(TimeSpan.FromMilliseconds(Math.Max(0, deadline - Environment.TickCount64)));
				}
			}

			return true;
		}
		finally
		{
			if (added)
			{
				handle.DangerousRelease();
			}
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MSG
	{
		public nint hwnd;
		public uint message;
		public nint wParam;
		public nint lParam;
		public uint time;
		public int ptX;
		public int ptY;
		public uint lPrivate;
	}

	[LibraryImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool SetProcessShutdownParameters(uint level, uint flags);

	[LibraryImport("comctl32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool SetWindowSubclass(nint hwnd, delegate* unmanaged<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id, nuint data);

	[LibraryImport("comctl32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool RemoveWindowSubclass(nint hwnd, delegate* unmanaged<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id);

	[LibraryImport("comctl32.dll")]
	private static partial nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

	[LibraryImport("user32.dll")]
	private static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wakeMask, uint flags);

	[LibraryImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool PeekMessageW(out MSG msg, nint hwnd, uint filterMin, uint filterMax, uint remove);
}
