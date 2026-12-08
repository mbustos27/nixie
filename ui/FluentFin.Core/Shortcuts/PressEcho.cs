namespace FluentFin.Core.Shortcuts;

/// <summary>
/// Nixie 1.12.2 (the Cinematic bug hunt's F6, every theme): a double press's second press. Enter, Space or a gamepad's A on a card opens
/// its page (or, on Continue watching, plays it); while the page arrives the card leaves the tree and the keyboard falls on whatever
/// holds it for a moment (the title bar's Back, a top-bar tab, the new page's Play), so a second press 60 to 200 ms later pressed that:
/// the page opened and went straight back, or the film started. A press that comes within the arrival's grace
/// (<c>ArrivalFocus.GraceMs</c>, the time in which a key is still the one that opened the page) of a page a press opened is that press's
/// echo: the window holds it back before anything sees it, and its key-up with it. So do a held press's repeats once the page changed
/// under it. A page a click, Back, a refresh or a theme switch brought arms nothing (no press of the user's is echoing), and a text box
/// keeps its keys (a Space typed into the search box just after a search ran is a space). A press counts from when it went down
/// (<see cref="PressedAt"/>), not from when the window got to it: while a big page is built the second press waits in the queue, and
/// reached the window more than the grace after the page came (Drive-in's film page on a busy machine, the basics gate's clicks-double).
/// </summary>
public static class PressEcho
{
	/// <summary>Enter, Space and a gamepad's A (VK_GAMEPAD_A), the keys that press.</summary>
	public const int Enter = 0x0D, Space = 0x20, GamepadA = 0xC3;

	/// <summary>A page that comes this soon after a press that went through is that press's page: building it can take a moment (a big
	/// library, a debug build), and the echo waits in the queue meanwhile.</summary>
	public const long OpenedByPressMs = 2_000;

	/// <summary>The longest a key message is taken to have waited in the queue (a longer wait, or a time in the future, is no key's: now).</summary>
	public const long MaxQueuedMs = 3_000;

	/// <summary>When a key went down: the time its message was put in the queue (Win32's GetMessageTime, GetTickCount's lower 32 bits, as
	/// <paramref name="messageTime"/>) when that is at most <see cref="MaxQueuedMs"/> before <paramref name="now"/>
	/// (Environment.TickCount64), else now.</summary>
	public static long PressedAt(long now, uint messageTime)
	{
		var queued = unchecked((uint)now - messageTime);
		return queued <= MaxQueuedMs ? now - queued : now;
	}

	/// <summary>Whether a key event is a press: by its key, or by its original key (WinUI may hand a gamepad's button on as another key).</summary>
	public static bool IsPress(int key, int originalKey) => key is Enter or Space or GamepadA || originalKey == GamepadA;

	/// <summary>Whether the window holds a press back as the echo of the one that opened the page.</summary>
	/// <param name="repeat">A held key's auto-repeat.</param>
	/// <param name="now">When the press went down (<see cref="PressedAt"/>; before the page came when it waited in the queue meanwhile).</param>
	/// <param name="arrivedAt">When the last page arrived (0: none yet).</param>
	/// <param name="graceMs">The arrival's grace.</param>
	/// <param name="heldSince">When the held press (a repeat's first press) went down.</param>
	/// <param name="heldPressHeldBack">Whether that first press was held back itself.</param>
	/// <param name="lastPressAt">When the last press that went through (not held back) went down (0: none yet): the page's opener, if
	/// the page came after it and within <see cref="OpenedByPressMs"/>.</param>
	public static bool HoldsBack(int key, int originalKey, bool repeat, bool inTextInput, long now, long arrivedAt, long graceMs, long heldSince, bool heldPressHeldBack, long lastPressAt)
	{
		if (inTextInput || arrivedAt <= 0 || !IsPress(key, originalKey))
		{
			return false;
		}

		// a held press: once a page arrived after it went down (it opened one), or it was an echo itself, its repeats press nothing
		if (repeat)
		{
			return heldPressHeldBack || arrivedAt >= heldSince;
		}

		var openedByAPress = lastPressAt > 0 && arrivedAt >= lastPressAt && arrivedAt - lastPressAt < OpenedByPressMs;
		return openedByAPress && now - arrivedAt < graceMs;
	}
}
