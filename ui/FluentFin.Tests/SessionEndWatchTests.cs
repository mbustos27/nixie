using System.Diagnostics;
using System.Runtime.InteropServices;
using FluentFin.Services;
using FluentFin.Tests.Mpv;
using Microsoft.Extensions.Logging;

namespace FluentFin.Tests;

/// <summary>
/// 1.12.3 logs (docs/BRIDGE.md §3, "Windows ending the session"): the main window's session messages. Only <c>WM_ENDSESSION</c>
/// with the session really ending runs the stop, once, and holds the message until it is done (bounded), dispatching what other
/// threads send the window meanwhile.
/// </summary>
public sealed class SessionEndWatchTests
{
	private const nint Ending = 1;
	private static readonly nint SignOut = unchecked((nint)SessionEndWatch.ENDSESSION_LOGOFF);

	[Fact]
	public void WindowsAskingWhetherTheSessionMayEnd_StopsNothing()
	{
		// another app may still cancel the shutdown: what plays must be where it was then
		var stops = 0;
		var handler = new SessionEndWatch.Handler(() => { stops++; return Task.CompletedTask; }, null, TimeSpan.FromSeconds(1));

		handler.OnMessage(SessionEndWatch.WM_QUERYENDSESSION, 0, 0);
		handler.OnMessage(SessionEndWatch.WM_QUERYENDSESSION, 0, SignOut);

		Assert.Equal(0, stops);
	}

	[Fact]
	public void ACancelledEnd_StopsNothing()
	{
		var stops = 0;
		var handler = new SessionEndWatch.Handler(() => { stops++; return Task.CompletedTask; }, null, TimeSpan.FromSeconds(1));

		handler.OnMessage(SessionEndWatch.WM_ENDSESSION, 0, 0);

		Assert.Equal(0, stops);
		Assert.Equal(0, handler.Stops);
	}

	[Fact]
	public void TheSessionEnding_RunsTheStopOnce_AndWaitsForIt()
	{
		var stops = 0;
		var log = new ListLogger<SessionEndWatchTests>();
		Task? running = null;
		var handler = new SessionEndWatch.Handler(() =>
		{
			stops++;
			return running = Task.Delay(300);
		}, log, TimeSpan.FromSeconds(3));

		handler.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, SignOut);

		Assert.Equal(1, stops);
		Assert.True(running!.IsCompleted); // held until the stop was done
		handler.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, 0); // a second one: the same stop, not another
		Assert.Equal(1, stops);
		Assert.Contains(log.Messages, x => x.Contains("Windows is ending the session (a sign-out)"));
		Assert.Contains(log.Messages, x => x.StartsWith("[session] the stop and its place: done after", StringComparison.Ordinal));
	}

	[Fact]
	public void AStopThatHangs_HoldsTheMessageNoLongerThanTheBound()
	{
		var log = new ListLogger<SessionEndWatchTests>();
		var handler = new SessionEndWatch.Handler(() => new TaskCompletionSource().Task, log, TimeSpan.FromMilliseconds(400));

		var watch = Stopwatch.StartNew();
		handler.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, 0);

		Assert.InRange(watch.ElapsedMilliseconds, 350, 2500);
		Assert.Contains(log.Messages, x => x.Contains("the stop wasn't done after"));
	}

	[Fact]
	public void AStopThatThrows_NeverEscapesTheWindowsProcedure()
	{
		var handler = new SessionEndWatch.Handler(() => throw new InvalidOperationException("no"), null, TimeSpan.FromSeconds(1));

		var error = Record.Exception(() => handler.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, 0));

		Assert.Null(error);
	}

	[Fact]
	public void WindowsStayInsideItsFiveSeconds()
	{
		Assert.True(SessionEndWatch.Bound < TimeSpan.FromSeconds(5));
		Assert.Equal(0x3FFu, SessionEndWatch.ShutdownLevel); // ended before the backend (0x100) and mpv (the default, 0x280)
	}

	[Theory]
	[InlineData(0u, "a shutdown or restart")]
	[InlineData(0x80000000u, "a sign-out")]
	[InlineData(0x00000001u, "an app update or restart")]
	[InlineData(0xC0000000u, "a sign-out, forced")]
	public void TheLogSaysWhatIsEnding(uint flags, string kind) => Assert.Equal(kind, SessionEndWatch.Kind(unchecked((nint)flags)));

	// ---- a real window: the subclass, and the messages other threads send while the stop runs

	[Fact]
	public async Task OnARealWindow_EndSessionRunsTheStop_AndAnswersOnlyOnceItIsDone()
	{
		var stopDone = false;
		using var window = await TestWindow.StartAsync(new SessionEndWatch.Handler(async () =>
		{
			await Task.Delay(300);
			stopDone = true;
		}, null, TimeSpan.FromSeconds(3)));

		SendMessageW(window.Handle, SessionEndWatch.WM_QUERYENDSESSION, 0, SignOut);
		Assert.False(stopDone);
		SendMessageW(window.Handle, SessionEndWatch.WM_ENDSESSION, Ending, SignOut);

		Assert.True(stopDone); // the message was held until the stop was done
	}

	[Fact]
	public async Task WhileTheStopRuns_WhatOtherThreadsSendTheWindowIsAnswered()
	{
		// mpv's window is a child of the main window, in another process: a message it sends the main window while the stop runs must
		// not wait for the stop (and the stop for it)
		var answeredIn = TimeSpan.MaxValue;
		var handle = (nint)0;
		using var window = await TestWindow.StartAsync(new SessionEndWatch.Handler(() => Task.Run(() =>
		{
			var watch = Stopwatch.StartNew();
			SendMessageTimeoutW(handle, 0 /* WM_NULL */, 0, 0, 0, 2500, out _);
			answeredIn = watch.Elapsed;
		}), null, TimeSpan.FromSeconds(3)));
		handle = window.Handle;

		var held = Stopwatch.StartNew();
		SendMessageW(window.Handle, SessionEndWatch.WM_ENDSESSION, Ending, 0);

		Assert.True(answeredIn < TimeSpan.FromSeconds(1), $"answered in {answeredIn}");
		Assert.True(held.Elapsed < TimeSpan.FromSeconds(2), $"held {held.Elapsed}");
	}

	/// <summary>A message-only window on its own thread with its own message loop, subclassed by the watch.</summary>
	private sealed class TestWindow : IDisposable
	{
		private readonly Thread _thread;
		private readonly TaskCompletionSource<nint> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private uint _threadId;

		private TestWindow(SessionEndWatch.Handler handler)
		{
			_thread = new Thread(() =>
			{
				_threadId = GetCurrentThreadId();
				var hwnd = CreateWindowExW(0, "STATIC", "session-end test", 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, 0, 0);
				if (hwnd == 0 || !SessionEndWatch.Attach(hwnd, handler))
				{
					_ready.SetException(new InvalidOperationException($"the test window could not be made ({Marshal.GetLastWin32Error()})"));
					return;
				}

				_ready.SetResult(hwnd);
				while (GetMessageW(out var msg, 0, 0, 0) > 0)
				{
					TranslateMessage(ref msg);
					DispatchMessageW(ref msg);
				}

				SessionEndWatch.Detach(hwnd);
				DestroyWindow(hwnd);
			})
			{ IsBackground = true, Name = "session-end test window" };
			_thread.SetApartmentState(ApartmentState.STA);
			_thread.Start();
		}

		public nint Handle { get; private set; }

		public static async Task<TestWindow> StartAsync(SessionEndWatch.Handler handler)
		{
			var window = new TestWindow(handler);
			window.Handle = await window._ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
			return window;
		}

		public void Dispose()
		{
			PostThreadMessageW(_threadId, 0x0012 /* WM_QUIT */, 0, 0);
			_thread.Join(TimeSpan.FromSeconds(5));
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

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

	[DllImport("user32.dll")]
	private static extern bool DestroyWindow(nint hwnd);

	[DllImport("user32.dll")]
	private static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

	[DllImport("user32.dll")]
	private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);

	[DllImport("user32.dll")]
	private static extern bool TranslateMessage(ref MSG msg);

	[DllImport("user32.dll")]
	private static extern nint DispatchMessageW(ref MSG msg);

	[DllImport("user32.dll")]
	private static extern bool PostThreadMessageW(uint thread, uint message, nint wParam, nint lParam);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();
}
