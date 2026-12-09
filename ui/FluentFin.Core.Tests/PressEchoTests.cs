using FluentFin.Core.Shortcuts;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (the Cinematic bug hunt's F6, every theme): the second press of a double press on a card, while the page the first one
/// opened arrives, landed on the title bar's Back, a top-bar tab or the new page's Play: the page opened and went straight back, or the
/// film started. The window holds such a press back (<see cref="PressEcho"/>); what each theme then shows is the basics gate's
/// (clicks-double).
/// </summary>
public sealed class PressEchoTests
{
	private const int Enter = 0x0D, Space = 0x20, A = 0xC3, Escape = 0x1B, Up = 0x26, R = 0x52;
	private const long Grace = 400;

	// the page arrived at 10,000; by default the press that opened it went down 10 ms before
	private static bool Held(int key, long msAfterArrival, bool repeat = false, bool inText = false, int original = 0, long heldSince = 0, bool heldPressHeldBack = false, long lastPressAt = 9_990) =>
		PressEcho.HoldsBack(key, original == 0 ? key : original, repeat, inText, now: 10_000 + msAfterArrival, arrivedAt: 10_000, Grace, heldSince, heldPressHeldBack, lastPressAt);

	[Theory]
	[InlineData(Enter, 60)]
	[InlineData(Enter, 200)]
	[InlineData(Space, 60)]
	[InlineData(A, 60)]
	[InlineData(A, 399)]
	[InlineData(A, -150)] // pressed while the page was still being built: it waited in the queue
	public void APress_WhileThePageAPressOpenedArrives_IsHeldBack(int key, long ms) => Assert.True(Held(key, ms));

	[Fact]
	public void APress_CountsFromWhenItWentDown_ItsKeyMessagesTime()
	{
		// the window got to it 570 ms after it went down (Drive-in's film page built on a busy machine): it went down at 10,000
		Assert.Equal(10_000, PressEcho.PressedAt(10_570, 10_000));
		Assert.Equal(10_570, PressEcho.PressedAt(10_570, 10_570));
		// GetTickCount's 32 bits wrapped (after 49.7 days up) between the key and now
		const long wrapped = 0x1_0000_0010;
		Assert.Equal(wrapped - 0x20, PressEcho.PressedAt(wrapped, 0xFFFF_FFF0));
		// no key's time: in the future, older than MaxQueuedMs, or none: now
		Assert.Equal(10_570, PressEcho.PressedAt(10_570, 10_620));
		Assert.Equal(10_570, PressEcho.PressedAt(10_570, (uint)(10_570 - PressEcho.MaxQueuedMs - 1)));
		Assert.Equal(10_570, PressEcho.PressedAt(10_570, 0));
		// so the 200 ms double press the window got to 570 ms after the page came is still the echo
		Assert.True(Held(A, PressEcho.PressedAt(10_570, 10_190) - 10_000, lastPressAt: 9_990));
	}

	[Theory]
	[InlineData(Enter, 400)]
	[InlineData(A, 900)]
	public void APress_AfterTheGrace_IsTheUsers(int key, long ms) => Assert.False(Held(key, ms));

	[Fact]
	public void OnlyPresses_AndNeverInATextBox_NorBeforeAnyPage()
	{
		Assert.False(Held(Escape, 60)); // Esc and B (WinUI's Esc) go back: not a press
		Assert.False(Held(Up, 60));
		Assert.False(Held(R, 60));
		Assert.False(Held(Space, 60, inText: true)); // a space typed into the search box just after a search ran
		Assert.False(Held(Enter, 60, inText: true));
		Assert.False(PressEcho.HoldsBack(Enter, Enter, false, false, now: 60, arrivedAt: 0, Grace, 0, false, 50)); // no page yet
		Assert.True(Held(Enter, 60, original: A)); // a gamepad's A handed on as another key: still a press
		Assert.True(PressEcho.IsPress(Space, Space) && PressEcho.IsPress(Enter, Enter) && PressEcho.IsPress(A, A) && PressEcho.IsPress(Enter, A));
	}

	[Fact]
	public void APageNoPressOpened_ArmsNothing()
	{
		Assert.False(Held(Enter, 60, lastPressAt: 0)); // no press yet: a click opened it
		Assert.False(Held(A, 60, lastPressAt: 10_000 - PressEcho.OpenedByPressMs)); // the last press was long before: a click, Back or a refresh
		Assert.False(Held(Enter, 60, lastPressAt: 10_030)); // the last press came after the page: it is the user's on that page, not its opener
	}

	[Fact]
	public void APageAPressOpened_SlowlyBuilt_StillHoldsItsEcho()
	{
		// a big library or a debug build took 1.5 s to show the page; the echo waited in the queue meanwhile
		Assert.True(Held(Enter, 30, lastPressAt: 8_500));
		Assert.True(Held(A, 0, lastPressAt: 10_000)); // the page came in the press's own moment
	}

	[Fact]
	public void AHeldPress_PressesNothingOnThePageItOpened_ButAHoldStartedOnThePageStillRepeats()
	{
		// the press went down at 9,950 and opened the page at 10,000: every repeat, however late, is held back
		Assert.True(Held(Enter, 600, repeat: true, heldSince: 9_950));
		Assert.True(Held(A, 3_000, repeat: true, heldSince: 9_950));
		// held down on the page after it came (a held Enter on a list): its repeats are the user's
		Assert.False(Held(Enter, 2_000, repeat: true, heldSince: 11_000));
		// the second press of a double press was held back: so are its repeats
		Assert.True(Held(Enter, 2_000, repeat: true, heldSince: 10_100, heldPressHeldBack: true));
	}
}
