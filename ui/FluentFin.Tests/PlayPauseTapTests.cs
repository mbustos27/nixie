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

	[Theory]
	[InlineData(PointerDeviceType.Touch, 1.5, PressDevice.Touch, 1.5)]
	[InlineData(PointerDeviceType.Pen, 2.0, PressDevice.Pen, 2.0)]
	[InlineData(PointerDeviceType.Mouse, 1.25, PressDevice.Mouse, 1.25)]
	[InlineData(PointerDeviceType.Touch, 0.0, PressDevice.Touch, 1.0)] // (a window with no scale yet: 1)
	public void A_press_keeps_its_device_and_the_windows_scale_on_its_way_to_the_view_model(PointerDeviceType type, double windowScale, PressDevice device, double scale)
	{
		// Nixie 1.14.5 (1.12.5's integration review, its Minor): the step PressAt hands on, one function: the point in pixels, the
		// device and the scale. The test above built the box by hand from them, so a press that lost either on the way still passed.
		var press = MpvPlayerControls.PressStep(new Windows.Foundation.Point(858.0, 894.0), windowScale, type);

		Assert.Equal((858.0 * scale, 894.0 * scale, device, scale), press);
	}

	[Fact]
	public void A_finger_double_tap_as_the_press_step_hands_it_on_is_one_double_tap()
	{
		// two taps 8 DIPs apart at 150 %: 12 pixels, inside a finger's box at that scale, outside the mouse's 4 by 4
		var first = MpvPlayerControls.PressStep(new Windows.Foundation.Point(858.0, 894.0), 1.5, PointerDeviceType.Touch);
		var second = MpvPlayerControls.PressStep(new Windows.Foundation.Point(866.0, 900.0), 1.5, PointerDeviceType.Touch);
		var (width, height) = DoublePressBox.For(first.Device, 4, 4, first.Scale);
		var presses = new PointerPresses();
		var one = presses.Press(first.X, first.Y, 1_000_000, 3_000_000, TimeSpan.FromMilliseconds(500), width, height);
		presses.Press(second.X, second.Y, 1_180_000, 3_180_000, TimeSpan.FromMilliseconds(500), width, height);

		Assert.Equal(one, presses.Doubles);
	}

	[Fact]
	public void The_player_hands_on_the_press_step_the_pointers_device_and_the_windows_scale()
	{
		var code = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Controls", "MpvPlayerControls.xaml.cs")).Replace("\r\n", "\n");
		Assert.Contains("PressAt(point.Position, point.Timestamp, point.PointerDeviceType);", code);
		var pressAt = code[code.IndexOf("private void PressAt(", StringComparison.Ordinal)..];
		pressAt = pressAt[..pressAt.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("PressStep(at, XamlRoot?.RasterizationScale ?? 0, type)", pressAt);
		Assert.Contains("press.Device,", pressAt);
		Assert.Contains("press.Scale);", pressAt);
	}
}
