using FluentFin.Controls;
using FluentFin.Core.Mpv;
using Microsoft.UI.Input;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.5 (1.12.4's review, Minor): the player tells a finger's and a pen's press from the mouse's, so a double tap on
/// Play/Pause gets a touch target's box (<see cref="DoublePressBox"/>; PlayPauseOnceTests has the rule). In 1.12.4 every press
/// had the mouse's 4 by 4 pixels.
/// </summary>
public sealed class PlayPauseTapTests
{
	[Theory]
	[InlineData(PointerDeviceType.Touch, PressDevice.Touch)]
	[InlineData(PointerDeviceType.Pen, PressDevice.Pen)]
	[InlineData(PointerDeviceType.Mouse, PressDevice.Mouse)]
	[InlineData((PointerDeviceType)99, PressDevice.Mouse)] // a device WinUI adds later: the mouse's rectangle, as before
	public void The_press_says_its_device(PointerDeviceType type, PressDevice device) =>
		Assert.Equal(device, MpvPlayerControls.PressDeviceOf(type));

	[Fact]
	public void A_finger_two_taps_12_pixels_apart_on_Play_Pause_at_150_percent_is_one_double_tap()
	{
		// as MpvPlayerControls.PressAt hands it on: the device, the mouse's rectangle and the window's scale
		var (width, height) = DoublePressBox.For(MpvPlayerControls.PressDeviceOf(PointerDeviceType.Touch), 4, 4, 1.5);
		var presses = new PointerPresses();
		var first = presses.Press(1288, 1342, 1_000_000, 3_000_000, TimeSpan.FromMilliseconds(500), width, height);
		presses.Press(1300, 1351, 1_180_000, 3_180_000, TimeSpan.FromMilliseconds(500), width, height);

		Assert.Equal(first, presses.Doubles);
	}
}
