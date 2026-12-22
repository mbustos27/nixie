namespace FluentFin.Services;

/// <summary>
/// Nixie 1.21, dev builds only: the off-screen harness's way into the mini player's sizing. A script cannot run Windows' own modal
/// resize loop on a desktop nobody sees, so <see cref="HarnessPointer.Kind.MiniDrag"/> runs a scripted drag of the corner (the same
/// code the window's messages run, at 60 messages a second) and <see cref="HarnessPointer.Kind.MiniWheel"/> a Ctrl-and-wheel step. The
/// mini player's page sets the two while it is the mini player; a release package never raises them (the hook is HarnessPointer's).
/// </summary>
public static class HarnessMini
{
	/// <summary>A drag of the bottom-right corner: how many pixels wider (negative: narrower) and how long it takes in milliseconds.</summary>
	public static Action<int, int>? Drag { get; set; }

	/// <summary>Ctrl and the wheel: that many notches (negative: smaller).</summary>
	public static Action<int>? Wheel { get; set; }

	/// <summary>The window moved sideways by that many pixels and dropped (the snap and the place kept, as when a caption drag ends).</summary>
	public static Action<int>? Nudge { get; set; }

	/// <summary>A video of another shape arrives (width over height).</summary>
	public static Action<double>? Aspect { get; set; }
}
