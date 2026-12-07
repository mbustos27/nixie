using FluentFin.Controls;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.4.0, the user's report on 1.3.1: "we've lost the player controls overlay" ("i opened the player and then hit the
/// spacebar and it like locked me in keyboard only mode"). A move of the mouse always shows the bars, whatever XAML's pointer
/// events did: the heartbeat reads the cursor itself (CursorWakes), and the player hears every move, handled or not. No mode
/// to get out of: tools\ui-harness\offscreen\then-keys-matrix.ps1's overlay section checks every transition in every theme.
/// </summary>
public sealed class OverlayWakeTests
{
	[Fact]
	public void ACursorThatMovedOverThePlayer_InOneOfOurWindows_ShowsTheBars()
	{
		Assert.True(MpvPlayerControls.CursorWakes((100, 100), (101, 100), overPlayer: true, overOurWindow: true));
	}

	[Theory]
	[InlineData(false, true, "the cursor is not over the player (the title bar)")]
	[InlineData(true, false, "another app's window covers the player there: its cursor is not ours")]
	public void NoWake_OffThePlayer_OrOverAnotherAppsWindow(bool overPlayer, bool overOurWindow, string why)
	{
		Assert.False(MpvPlayerControls.CursorWakes((100, 100), (140, 120), overPlayer, overOurWindow), why);
	}

	[Fact]
	public void NoWake_ForACursorThatStayedStill_OrWasNotReadBefore()
	{
		// a cursor resting over the video must let the bars hide; the first reading has nothing to compare with
		Assert.False(MpvPlayerControls.CursorWakes((100, 100), (100, 100), overPlayer: true, overOurWindow: true));
		Assert.False(MpvPlayerControls.CursorWakes(null, (100, 100), overPlayer: true, overOurWindow: true));
	}

	[Theory]
	[InlineData(4242u, 4242u, true)]
	[InlineData(777u, 4242u, false)]   // another app's window
	[InlineData(0u, 4242u, false)]     // a window whose process could not be read
	public void TheWindowUnderTheCursor_IsOurs_OnlyWhenItsProcessIsThisOne(uint process, uint ours, bool expected)
	{
		Assert.Equal(expected, MpvPlayerControls.IsOurs(process, ours));
	}

	/// <summary>
	/// Nixie 1.12.2 (focusclick; the owner: "pausing from out of focus like clicking into on the pause button"): the bars wake for
	/// the cursor over Nixie whichever app is in front, so the first click on Pause, the seek bar, Next, the volume or full
	/// screen lands on the control, not on the video under the hidden bars. 1.4.0 to 1.12.1 asked for Nixie in front
	/// (GetForegroundWindow); what keeps another app's cursor out now is the window under the cursor. Behaviour:
	/// tools\gate\checks\6-focus-click.ps1 (the gate's focus-click).
	/// </summary>
	[Theory]
	[InlineData(true, false, false, true, "Nixie in the background, the cursor over its window, no button: the bars come up for the click")]
	[InlineData(true, true, false, true, "Nixie in front")]
	[InlineData(false, false, false, false, "another app's window over the player")]
	[InlineData(false, true, false, false, "another app's window over the player, Nixie in front")]
	public void TheHeartbeatsCursor_CountsOverNixieInTheBackground_ByTheWindowUnderIt_NotTheForeground(bool ourWindow, bool inFront, bool button, bool wakes, string why)
	{
		var system = new MpvPlayerControls.CursorSystem(_ => ourWindow, () => inFront, () => button);
		Assert.True(wakes == MpvPlayerControls.CursorWakesNow((100, 100), (130, 110), overPlayer: true, system), why);
	}

	/// <summary>
	/// The review (1.12.2): a drag from another app (a file from Explorer, a text selection) across the player brought up the
	/// bars and the cursor. With another app in front a held button wakes nothing; in front it is Nixie's own drag (the seek bar).
	/// </summary>
	[Theory]
	[InlineData(false, false, "a drag from another app across Nixie in the background")]
	[InlineData(true, true, "Nixie's own drag (the seek bar, the volume)")]
	public void AHeldButton_WakesTheBars_OnlyWithNixieInFront(bool inFront, bool wakes, string why)
	{
		var system = new MpvPlayerControls.CursorSystem(_ => true, () => inFront, () => true);
		Assert.True(wakes == MpvPlayerControls.CursorWakesNow((100, 100), (130, 110), overPlayer: true, system), why);
		Assert.False(MpvPlayerControls.CursorWakesNow((100, 100), (100, 100), overPlayer: true, system), "a still cursor never wakes");
	}

	/// <summary>The heartbeat asks Windows through <see cref="MpvPlayerControls.RealCursorSystem"/> (the readings a test fakes).</summary>
	[Fact]
	public void TheHeartbeat_DecidesWithTheRealReadings()
	{
		var code = File.ReadAllText(FindUp("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs"));
		var wake = code[code.IndexOf("private void WakeOnCursorMove()", StringComparison.Ordinal)..];
		wake = wake[..wake.IndexOf("\n\t}", StringComparison.Ordinal)];

		Assert.Contains("CursorWakesNow(last, at, OverPlayer(at), RealCursorSystem)", wake);
		Assert.Contains("RealCursorSystem = new(CursorOverOurWindow, InFront, AnyMouseButtonDown);", code);
		var over = code[code.IndexOf("private static bool CursorOverOurWindow(", StringComparison.Ordinal)..];
		over = over[..over.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("WindowFromPoint(", over);
		Assert.Contains("GetAncestor(under, GA_ROOT)", over);
		Assert.DoesNotContain("GetForegroundWindow", over);
	}

	[Fact]
	public void ThePlayerHearsEveryMove_HandledOrNot_AndTheHeartbeatReadsTheCursor()
	{
		var code = File.ReadAllText(FindUp("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs"));
		var xaml = File.ReadAllText(FindUp("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml"));

		Assert.Contains("Root.AddHandler(PointerMovedEvent, new PointerEventHandler(OnPointerMoved), handledEventsToo: true);", code);
		Assert.DoesNotContain("PointerMoved=\"OnPointerMoved\"", xaml);
		var tick = code[code.IndexOf("private void OnTick(", StringComparison.Ordinal)..];
		// 1.7.3 fix round: after its guard for the close (nothing in the window's teardown), the method's own body
		Assert.Contains("WakeOnCursorMove();", tick[..tick.IndexOf("\n\t}", StringComparison.Ordinal)]);
	}

	private static string FindUp(params string[] parts)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine([dir.FullName, .. parts]);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(Path.Combine(parts));
	}
}
