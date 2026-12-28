using FluentFin.Controls;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.3.1, dev builds only: the off-screen harness's mouse (tools\ui-harness\offscreen\then-keys-matrix.ps1). WinUI reads
/// pointer input, which a script cannot post on a desktop nobody sees (posted clicks do nothing there; SendInput would reach
/// the user's desktop), so with <see cref="Variable"/>=1 a dev build takes a registered window message
/// (<see cref="MessageName"/>: wParam's low word the <see cref="Kind"/>, its high word a drag's end x; lParam a point on the
/// screen) and does what a click there does, through the same code: the control WinUI would focus on the press is focused
/// the way WinUI does it (only a button, a slider, a list item or a toggle that allows focus on interaction), a button is
/// clicked (its automation peer), the seek bar is pressed, moved and let go (MpvPlayerControls' own handlers), the video's
/// tap and double tap run, and the player's after-click step follows. A release package never listens.
/// </summary>
public static class HarnessPointer
{
	public const string Variable = "NIXIE_HARNESS_POINTER";

	public const string MessageName = "NixieHarnessPointer";

	/// <summary>What the harness asks for.</summary>
	public enum Kind
	{
		Click = 1,
		DoubleClick = 2,
		/// <summary>Press at the point, move to (the high word's x, the same y), let go.</summary>
		Drag = 3,
		/// <summary>
		/// Nixie 1.4.0: the pointer moves over the player at the point (what the player's own PointerMoved does), and the
		/// overlay's state is logged ("[harness] overlay ..."): the overlay stress of tools\ui-harness\offscreen\then-keys-matrix.ps1.
		/// </summary>
		Move = 4,
		/// <summary>
		/// Nixie 1.7.4: Windows' glass settings changed (<see cref="GlassMode.Changed"/>, as transparency effects, Energy saver or
		/// high contrast raise it) while the player shows: tools\ui-harness\offscreen\then-174-hud.ps1's theme part.
		/// </summary>
		GlassChanged = 5,
		/// <summary>
		/// Nixie 1.7.4: the next layout theme chosen in place while the player shows (what Settings' choice does). 1.7.5 (g4): a
		/// high word of 1 to 4 chooses that theme (<see cref="Themes.LayoutThemeId"/> + 1), for every pair of themes.
		/// </summary>
		NextTheme = 6,
		/// <summary>
		/// Nixie 1.7.4: the player's bars' fades stopped where they are, as the compositor stops one short (the player at the
		/// point; MpvPlayerControls.HarnessCutFades), then the overlay's state logged.
		/// </summary>
		CutFades = 7,
		/// <summary>
		/// Nixie 1.7.4: the player at the point hidden for the high word's milliseconds and shown again, as the page hides and
		/// shows it with its video (the video gone after a crash, or at the end, and back with the next playback).
		/// </summary>
		HidePlayer = 8,
		/// <summary>
		/// Nixie 1.9 (the scroll stream): the frame clock (<see cref="HarnessFrames"/>): a high word of 1 starts timing the frames
		/// the UI thread draws, 2 stops and logs them ("[harness] frames: ..."). No point needed.
		/// </summary>
		Frames = 9,
		/// <summary>
		/// devlogs (2026-12-06, the freeze watch): the UI thread kept busy for the high word's milliseconds, as named work
		/// (<see cref="BlockWork"/>, through <see cref="UiDispatch.Run"/>), so the watch's <c>[freeze]</c> line can be checked
		/// (tools\ui-harness\offscreen\then-freeze.ps1). No point needed. 12, not 11 (1.12.2 focusclick's Cursor); written here,
		/// out of number order, so the two additions merge without a conflict.
		/// </summary>
		Block = 12,
		/// <summary>
		/// Nixie 1.13 (the accent review): the window switched to Light (high word 1) or Dark (2) in place, as a Windows switch
		/// changes the theme the window's content resolves (its root's RequestedTheme and the caption, <see cref="GlassTheme.SetAppTheme"/>),
		/// so the harness never changes the PC's own setting; logged with the root's ActualTheme. No point needed. 14, not 11
		/// (1.12.2 focusclick's Cursor) or 13 (1.13 habits' Overlay); written here, out of number order, so the additions merge.
		/// </summary>
		WindowTheme = 14,
		/// <summary>
		/// Nixie 1.11 (silo, S9; the review): the window's named pictures logged ("[harness] pictures: ..."): each Image's control and name,
		/// its effective opacity (its own times its ancestors'), whether it and they are shown, and its bitmap's decoded size. The heroes
		/// fade in on ImageOpened; a Silo picture is filled after it is attached (SetSourceAsync). No point needed.
		/// </summary>
		Pictures = 10,
		/// <summary>
		/// 1.12.2 (focusclick): the system cursor at the point, as the player's heartbeat reads it (GetCursorPos), with no pointer
		/// event (XAML heard nothing, as for a window in the background); a high word of 1 gives the cursor back to GetCursorPos.
		/// A private desktop has no cursor of its own. Logged with the window under it and Nixie's activation ("[harness] cursor ...").
		/// </summary>
		Cursor = 11,

		/// <summary>
		/// Nixie 1.13 habits: the overlay's state logged for the player at the point ("[harness] overlay ..."), and nothing else: no
		/// move, so the bars and the pointer stay as they are (<see cref="Move"/> shows them first). tools\gate\checks\6-habits.ps1
		/// reads the pointer the player drew after the bars went. 13, after devlogs' 12.
		/// </summary>
		Overlay = 13,

		/// <summary>
		/// Nixie 1.15 (bar): the seek bar's preview. The high word: 1 the pointer over the bar at the point, 2 the same with the thumb
		/// held (a drag), 3 the pointer leaves (a held thumb is let go), 4 the fake frame reader in and the switch on (5: off). Each
		/// logs "[harness] preview: ..." (the time, the picture, its opacity, the corner radius, the box in the player). 15, after habits' 13.
		/// </summary>
		Preview = 15,

		/// <summary>
		/// Nixie 1.21: a scripted drag of the mini player's bottom-right corner (<see cref="HarnessMini"/>): the high word is how many
		/// pixels wider (negative: narrower), it lasts 2 seconds. No point needed. Logs
		/// "[harness] minidrag: ...". 16, after Preview's 15.
		/// </summary>
		MiniDrag = 16,

		/// <summary>Nixie 1.21: Ctrl and the wheel over the mini player: the high word is the notches (signed, negative: smaller). No point needed.</summary>
		MiniWheel = 17,

		/// <summary>Nixie 1.21: the mini player moved sideways by the high word (signed pixels) and dropped (snap, place kept), as a caption drag ends. No point needed.</summary>
		MiniNudge = 18,

		/// <summary>Nixie 1.21: a video of another shape arrives: the high word is the aspect times 10000 (17778 is 16:9, 23900 is 2.39). No point needed.</summary>
		MiniAspect = 19,

		/// <summary>
		/// Nixie 1.23.9: the wheel over the point. What scrolls under it (a row, a list) goes on by the high word's pixels (signed;
		/// positive: toward the end) the way a wheel notch moves it: a row through its own wheel step (<see cref="EdgeScroller"/>),
		/// a list through its scroll viewer's own glide (an animated ChangeView: a list's wheel is the scroll viewer's own, which
		/// nothing can drive off-screen). Logs "[harness] wheel ..." with whether the view was still gliding, and
		/// "[harness] the view came to rest ..." at each change that is the last of its move. 20, after MiniAspect's 19.
		/// </summary>
		Wheel = 20,
	}

	/// <summary>devlogs: the name <see cref="Kind.Block"/>'s work runs under (the <c>[freeze]</c> line's "UI work").</summary>
	public const string BlockWork = "the harness's block";

	/// <summary>Whether the hook listens: never in a release package, otherwise only with <see cref="Variable"/> exactly 1.</summary>
	public static bool Listens(string? value, bool releasePackage) => !releasePackage && value == "1";

	[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	private static extern uint RegisterWindowMessage(string name);

	[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
	private struct POINT
	{
		public int X, Y;
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool ScreenToClient(nint hwnd, ref POINT point);

	private static WinUIEx.Messaging.WindowMessageMonitor? _monitor;

	public static void Attach(Window window)
	{
		if (_monitor is not null || !Listens(Environment.GetEnvironmentVariable(Variable), Core.AppVersion.IsReleasePackage))
		{
			return;
		}

		var message = RegisterWindowMessage(MessageName);
		var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
		_monitor = new WinUIEx.Messaging.WindowMessageMonitor(window);
		_monitor.WindowMessageReceived += (_, e) =>
		{
			if (e.Message.MessageId != message)
			{
				return;
			}

			e.Handled = true;
			e.Result = 1;
			var w = (long)e.Message.WParam;
			var l = (long)e.Message.LParam;
			var kind = (Kind)(w & 0xFFFF);
			var toX = (short)((w >> 16) & 0xFFFF);
			var point = new POINT { X = (short)(l & 0xFFFF), Y = (short)((l >> 16) & 0xFFFF) };
			if (kind == Kind.Cursor)
			{
				// 1.12.2 (focusclick): on the screen, as GetCursorPos has it; the player's heartbeat reads it at its next beat
				MpvPlayerControls.HarnessCursorAt = toX == 1 ? null : (point.X, point.Y);
				Log().LogInformation("[harness] cursor at {X},{Y} on the screen{Back}, over {Window}, Nixie {Front}", point.X, point.Y, toX == 1 ? " (given back to GetCursorPos)" : "",
					MpvPlayerControls.DescribeWindowAt((point.X, point.Y)), KeyboardFocus.AppIsActive() ? "active" : "in the background");
				return;
			}

			var toPoint = new POINT { X = toX, Y = point.Y };
			ScreenToClient(hwnd, ref point);
			ScreenToClient(hwnd, ref toPoint);
			window.DispatcherQueue.TryEnqueue(() => Run(window, kind, point, toPoint, toX));
		};
		// devlogs: the message's number, so a check can post it with a type the harness already has (then-freeze.ps1 compiles none:
		// Defender's machine learning took its own Add-Type DLL for a trojan, 2026-12-06)
		Log().LogInformation("[harness] the pointer hook listens ({Variable}=1, a dev build; message {MessageId})", Variable,
			string.Create(System.Globalization.CultureInfo.InvariantCulture, $"0x{message:X4}"));
	}

	private static ILogger Log() => App.GetService<ILogger<MainWindow>>();

	private static async void Run(Window window, Kind kind, POINT client, POINT clientTo, int high)
	{
		try
		{
			if (window.Content is not UIElement content || content.XamlRoot is not { } root)
			{
				return;
			}

			// Nixie 1.9 (the scroll stream): the frame clock, started or stopped (no point)
			if (kind is Kind.Frames)
			{
				if (high == 1)
				{
					HarnessFrames.Start(content);
					Log().LogInformation("[harness] frames: timing");
				}
				else
				{
					HarnessFrames.Log(Log(), HarnessFrames.Stop());
				}

				return;
			}

			// devlogs (the freeze watch): the UI thread busy for the high word's ms, on purpose (no point)
			if (kind is Kind.Block)
			{
				Log().LogInformation("[harness] the UI thread kept busy for {Ms} ms", high);
				UiDispatch.Run(BlockWork, () => Thread.Sleep(Math.Clamp(high, 0, 30_000)));
				return;
			}

			// Nixie 1.21: the mini player's scripted drag (2 seconds) and wheel (no point)
			if (kind is Kind.MiniDrag)
			{
				HarnessMini.Drag?.Invoke(high, 2000);
				return;
			}

			if (kind is Kind.MiniWheel)
			{
				HarnessMini.Wheel?.Invoke(high);
				return;
			}

			if (kind is Kind.MiniNudge)
			{
				HarnessMini.Nudge?.Invoke(high);
				return;
			}

			if (kind is Kind.MiniAspect)
			{
				HarnessMini.Aspect?.Invoke(high / 10000.0);
				return;
			}

			// 1.11 (silo, S9): the named pictures and how they are drawn (no point)
			if (kind is Kind.Pictures)
			{
				Log().LogInformation("[harness] pictures: {Pictures}", Pictures(content));
				return;
			}

			// 1.13: Light or Dark in place, as Windows' own switch (no point)
			if (kind is Kind.WindowTheme)
			{
				var theme = high switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default };
				GlassTheme.SetAppTheme(window, theme);
				Log().LogInformation("[harness] the window's theme: {Theme} (shown {Actual})", theme, (content as FrameworkElement)?.ActualTheme);
				return;
			}

			if (kind is Kind.GlassChanged)
			{
				GlassMode.RaiseChanged();
				Log().LogInformation("[harness] the glass mode changed (raised)");
				return;
			}

			if (kind is Kind.NextTheme && App.GetService<ThemeService>() is { } themes)
			{
				var count = Enum.GetValues<Themes.LayoutThemeId>().Length;
				var next = high > 0 && high <= count ? (Themes.LayoutThemeId)(high - 1) : (Themes.LayoutThemeId)(((int)(themes.ActiveId ?? Themes.LayoutThemeId.DriveIn) + 1) % count);
				Log().LogInformation("[harness] the layout theme chosen: {Theme} ({Changed})", next, themes.Choose(next) ? "shown" : "not shown");
				return;
			}

			var scale = root.RasterizationScale > 0 ? root.RasterizationScale : 1;
			var at = new Windows.Foundation.Point(client.X / scale, client.Y / scale);
			var hit = VisualTreeHelper.FindElementsInHostCoordinates(at, content).FirstOrDefault();
			Log().LogInformation("[harness] {Kind} at {X},{Y}: {Hit}", kind, (int)at.X, (int)at.Y, Describe(hit));
			if (hit is null)
			{
				return;
			}

			// Nixie 1.23.9: the wheel over the seasons (a glide a pick can be made in, and a scroll after a pick)
			if (kind == Kind.Wheel)
			{
				Wheel(hit, high);
				return;
			}

			// Nixie 1.7.4 (the rows stream): a move hovers the row under it (its end arrows show) and leaves every other row; a
			// drag that starts on a row moves the row through its own drag steps
			if (kind == Kind.Move)
			{
				EdgeScroller.HarnessHover(hit);
				PointerRest.HarnessHover(hit); // 1.23.8: over the seasons it is over, gone from the others (a pick's settle waits for that)
				PlayAhead.HarnessHover(hit); // play start (124): a Play control of Home under the pointer starts the backend ahead
			}

			if (kind == Kind.Drag && EdgeScroller.At(hit) is { } row)
			{
				var toRow = content.TransformToVisual(row.Area);
				await row.HarnessDrag(toRow.TransformPoint(at).X, toRow.TransformPoint(new Windows.Foundation.Point(clientTo.X / scale, clientTo.Y / scale)).X);
				Log().LogInformation("[harness] the row dragged");
				return;
			}

			switch (kind)
			{
				case Kind.Click:
					await Click(hit, at, content, second: false);
					break;
				case Kind.DoubleClick:
					await Click(hit, at, content, second: false);
					await Task.Delay(90);
					// Nixie 1.12.4: each press is hit-tested again, as WinUI does: the first click can bring the bars under the second
					await Click(VisualTreeHelper.FindElementsInHostCoordinates(at, content).FirstOrDefault() ?? hit, at, content, second: true);
					break;
				case Kind.Drag:
					await Drag(hit, at, new Windows.Foundation.Point(clientTo.X / scale, clientTo.Y / scale), content);
					break;
				case Kind.Move when Ancestor<MpvPlayerControls>(hit) is { } player:
					player.HarnessPointerMoved();
					Log().LogInformation("[harness] overlay {State}", player.OverlayState());
					break;
				case Kind.CutFades when Ancestor<MpvPlayerControls>(hit) is { } player:
					player.HarnessCutFades();
					Log().LogInformation("[harness] the bars' fades cut: overlay {State}", player.OverlayState());
					break;
				case Kind.Preview when Ancestor<MpvPlayerControls>(hit) is { } player:
					if (high is 4 or 5)
					{
						player.HarnessFramesOn(high == 4);
					}
					else if (high is 6 or 7)
					{
						player.HarnessRealFrames(high == 6); // 1.15 (frames): the page's real reader, the switch on or off
					}
					else if (high == 3)
					{
						player.HarnessPreviewLeave();
					}
					else
					{
						player.HarnessPreview(at, content, press: high == 2);
					}

					await Task.Delay(400); // the frame's fade
					Log().LogInformation("[harness] preview: {State}", player.PreviewState());
					break;
				case Kind.Overlay when Ancestor<MpvPlayerControls>(hit) is { } player:
					Log().LogInformation("[harness] overlay {State}", player.OverlayState()); // Nixie 1.13 habits
					break;
				case Kind.HidePlayer when Ancestor<MpvPlayerControls>(hit) is { } player:
					player.Visibility = Visibility.Collapsed;
					await Task.Delay(Math.Max(0, high));
					player.Visibility = Visibility.Visible;
					Log().LogInformation("[harness] the player hidden for {Ms} ms and shown again: overlay {State}", high, player.OverlayState());
					break;
			}
		}
		catch (Exception ex)
		{
			Log().LogWarning(ex, "[harness] the pointer hook failed");
		}
	}

	/// <summary>The scroll viewers the harness's wheel has moved, each with whether its last change was not the last of its move.</summary>
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, System.Runtime.CompilerServices.StrongBox<bool>> s_wheeled = new();

	/// <summary>
	/// Nixie 1.23.9: <see cref="Kind.Wheel"/>. The row under <paramref name="hit"/> takes its own wheel step; with no row there,
	/// the nearest scroll viewer above glides up or down by <paramref name="pixels"/>. The view's changes are logged from the
	/// first wheel on, so a check can read from the log that a click or a second wheel came while the first glide still ran.
	/// </summary>
	private static void Wheel(UIElement hit, int pixels)
	{
		var row = EdgeScroller.At(hit);
		var viewer = row?.Scroller ?? Ancestor<ScrollViewer>(hit);
		if (viewer is null)
		{
			Log().LogInformation("[harness] wheel {Pixels}: nothing under the point scrolls", pixels);
			return;
		}

		var sideways = row is not null;
		if (!s_wheeled.TryGetValue(viewer, out var gliding))
		{
			gliding = new System.Runtime.CompilerServices.StrongBox<bool>(false);
			s_wheeled.Add(viewer, gliding);
			viewer.ViewChanged += (sender, e) =>
			{
				if (!e.IsIntermediate && sender is ScrollViewer moved)
				{
					Log().LogInformation("[harness] the view came to rest at {Offset} ({How})", (int)(sideways ? moved.HorizontalOffset : moved.VerticalOffset), gliding.Value ? "a glide's end" : "at once");
				}

				gliding.Value = e.IsIntermediate;
			};
		}

		Log().LogInformation("[harness] wheel {Pixels}: the view at {Offset}, {State}", pixels, (int)(sideways ? viewer.HorizontalOffset : viewer.VerticalOffset), gliding.Value ? "gliding" : "at rest");
		if (row is not null)
		{
			row.HarnessWheel(pixels);
		}
		else
		{
			// the seasons hear the notch as their own wheel handler does (before the scroll viewer moves), then the glide
			PointerRest.HarnessWheeled(hit, -pixels);
			viewer.ChangeView(null, viewer.VerticalOffset + pixels, null, disableAnimation: !SafeMotion.Allowed);
		}
	}

	/// <summary>
	/// One click: the press (WinUI's focus on press, the seek bar's press), the release (a button's click, the seek bar's seek),
	/// the video's tap (the second click of a double click: its double tap), then the player's after-click step.
	/// </summary>
	private static async Task Click(UIElement hit, Windows.Foundation.Point at, UIElement content, bool second)
	{
		var player = Ancestor<MpvPlayerControls>(hit);
		var target = PressTarget(hit);
		ReturnFocus.Pressed(); // 1.23.2: the window's own note of a press, as a real one reaches it (WindowShortcuts)
		PointerRest.HarnessPressed(hit); // 1.23.8: the seasons under the press note where they are, as their own press handler does
		// 1.12.2 (focusclick): what the press went to, for a check that a click reached its control and not the video under it
		Log().LogInformation("[harness] the press goes to {Target}", target is null ? $"no control ({Describe(hit)})" : Describe(target));
		player?.HarnessPointerPressed(at); // Nixie 1.12.4: the player's press handler, as a real press reaches it
		FocusOnPress(target);
		var seek = player is not null && target is Slider { Name: MpvPlayerKeys.SeekBarName } slider ? slider : null;
		if (seek is not null)
		{
			player!.SeekBarPressed();
			seek.Value = ValueAt(seek, at, content);
		}

		await Task.Delay(40);
		PointerRest.HarnessReleased(); // 1.23.10: the button let go, as the seasons' own release handler hears it
		// Nixie 1.12.4's review: the press ends before the button's click, the order a button that lets go of its capture
		// first gives (the player's PointerCaptureLost, then Click): its click must still be the pointer's
		player?.PointerEnded();
		if (seek is not null)
		{
			player!.SeekBarReleased();
		}
		else if (target is ButtonBase { IsEnabled: true } button
			&& FrameworkElementAutomationPeer.CreatePeerForElement(button)?.GetPattern(PatternInterface.Invoke) is Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider invoke)
		{
			invoke.Invoke();
		}
		// Nixie 1.4.0 (the library stream): a switch (a ToggleButton has no Invoke) turns, as a click turns it
		else if (target is ButtonBase { IsEnabled: true } toggle
			&& FrameworkElementAutomationPeer.CreatePeerForElement(toggle)?.GetPattern(PatternInterface.Toggle) is Microsoft.UI.Xaml.Automation.Provider.IToggleProvider turn)
		{
			turn.Toggle();
		}

		// Nixie 1.16 (the Collections page's mouse-first Back check): a card in a row is no button; a click on it opens it through its
		// own Invoke, the element nearest above the point that has one (the video's press is the player's, above)
		else if (target is null && player is null && InvokeAbove(hit) is { } card
			&& FrameworkElementAutomationPeer.CreatePeerForElement(card)?.GetPattern(PatternInterface.Invoke) is Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider cardInvoke)
		{
			// (a press on a row's card does not take the keyboard to it: the keyboard stays where it was, as the row's own press handler leaves it)
			// 1.23.1 (the review's M1): and what a real press does before the card opens: the row notes the card and the time of the
			// press (its PointerPressed handler), and the window notes that the user acted (WindowShortcuts' own)
			ShelfRow.HarnessPressed(hit);
			ReturnFocus.Pressed();
			PageRefresh.UserActed("a click");
			ArrivalFocus.UserActed();
			// 1.23.2: an Editorial poster takes the keyboard on its tap, as a pointer's (EditorialPoster.OnTapped), before it opens
			// its details in place; the shared card does not
			if (card is Themes.Editorial.Controls.EditorialPoster poster)
			{
				poster.Focus(FocusState.Pointer);
			}

			cardInvoke.Invoke();
		}

		if (player is not null)
		{
			Windows.Foundation.Point Position(UIElement relative) => content.TransformToVisual(relative).TransformPoint(at);
			_ = second ? player.DoubleTapVideo(hit, Position) : player.TapVideo(hit, Position);
			player.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, player.KeepKeyboardAfterPointer);
		}
	}

	private static async Task Drag(UIElement hit, Windows.Foundation.Point from, Windows.Foundation.Point to, UIElement content)
	{
		var player = Ancestor<MpvPlayerControls>(hit);
		if (player is null || PressTarget(hit) is not Slider { Name: MpvPlayerKeys.SeekBarName } seek)
		{
			Log().LogInformation("[harness] the drag did not start on the seek bar");
			return;
		}

		FocusOnPress(seek);
		player.SeekBarPressed();
		for (var i = 0; i <= 6; i++)
		{
			var x = from.X + (to.X - from.X) * i / 6;
			seek.Value = ValueAt(seek, new Windows.Foundation.Point(x, from.Y), content);
			await Task.Delay(40);
		}

		player.SeekBarReleased();
		player.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, player.KeepKeyboardAfterPointer);
	}

	/// <summary>The nearest element above <paramref name="hit"/> whose automation peer has an Invoke (a row's card), else null.</summary>
	private static FrameworkElement? InvokeAbove(DependencyObject hit)
	{
		for (var node = hit; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			// (a list item only: a click on a blank part of a page, or on a panel that happens to be invokable, does nothing here)
			if (node is FrameworkElement element
				&& FrameworkElementAutomationPeer.CreatePeerForElement(element) is { } peer
				&& peer.GetAutomationControlType() == Microsoft.UI.Xaml.Automation.Peers.AutomationControlType.ListItem
				&& peer.GetPattern(PatternInterface.Invoke) is not null)
			{
				return element;
			}
		}

		return null;
	}

	/// <summary>The control a press at <paramref name="hit"/> goes to: the nearest button, slider, list item or toggle above it.</summary>
	private static Control? PressTarget(DependencyObject hit)
	{
		for (var node = hit; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is ButtonBase or Slider or SelectorItem or ToggleSwitch)
			{
				return (Control)node;
			}

			if (node is MpvPlayerControls)
			{
				return null;
			}
		}

		return null;
	}

	/// <summary>What WinUI does on a press: the control takes the focus, in the pointer's state, if it allows focus on interaction.</summary>
	private static void FocusOnPress(Control? target)
	{
		if (target is { IsEnabled: true, IsTabStop: true, AllowFocusOnInteraction: true })
		{
			target.Focus(FocusState.Pointer);
		}
	}

	private static double ValueAt(Slider slider, Windows.Foundation.Point at, UIElement content)
	{
		var x = content.TransformToVisual(slider).TransformPoint(at).X;
		var fraction = slider.ActualWidth > 0 ? Math.Clamp(x / slider.ActualWidth, 0, 1) : 0;
		return slider.Minimum + (slider.Maximum - slider.Minimum) * fraction;
	}

	private static T? Ancestor<T>(DependencyObject element) where T : DependencyObject
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is T found)
			{
				return found;
			}
		}

		return null;
	}

	// 1.11 (silo, S9): "Owner.Name opacity 1 shown 1920x1080; ..." for every named Image with a bitmap (the cards' own Image and Blur
	// left out: there are hundreds), at most 40
	private static string Pictures(UIElement content)
	{
		var found = new List<string>();
		var stack = new Stack<DependencyObject>();
		stack.Push(content);
		while (stack.Count > 0 && found.Count < 40)
		{
			var node = stack.Pop();
			if (node is Image { Name.Length: > 0 } image && image.Name is not ("Image" or "Blur") && image.Source is Microsoft.UI.Xaml.Media.Imaging.BitmapSource bitmap)
			{
				var opacity = 1.0;
				var shown = true;
				var owner = "";
				for (var up = (DependencyObject)image; up is not null; up = VisualTreeHelper.GetParent(up))
				{
					if (up is UIElement element)
					{
						opacity *= element.Opacity;
						shown &= element.Visibility == Visibility.Visible;
					}

					if (owner.Length == 0 && !ReferenceEquals(up, image) && up is UserControl control)
					{
						owner = control.GetType().Name;
					}
				}

				found.Add(FormattableString.Invariant($"{owner}.{image.Name} opacity {opacity:0.##} {(shown ? "shown" : "hidden")} {bitmap.PixelWidth}x{bitmap.PixelHeight}"));
			}

			for (var i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--)
			{
				stack.Push(VisualTreeHelper.GetChild(node, i));
			}
		}

		return found.Count == 0 ? "none" : string.Join("; ", found);
	}

	private static string Describe(UIElement? element) => element switch
	{
		null => "nothing",
		FrameworkElement { Name.Length: > 0 } named => $"{element.GetType().Name} {named.Name}",
		_ => element.GetType().Name,
	};
}
