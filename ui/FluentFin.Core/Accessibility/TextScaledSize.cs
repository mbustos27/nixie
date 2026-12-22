namespace FluentFin.Core.Accessibility;

/// <summary>
/// Nixie 1.22 (accessibility audit, OD-1): a box of fixed height that holds text, at Windows' "Text size" setting (100% to 225%).
/// Text grows with that setting and a fixed box does not, so its last line was cut off (the "Continue here" of an
/// "On your other devices" card, from about 130%). The box keeps its designed height at 100% and grows by what its text grows.
/// Computed, not measured, so every card of a row has one height and nothing jumps when a picture arrives.
/// </summary>
public static class TextScaledSize
{
	/// <summary>Windows' largest text size.</summary>
	public const double Largest = 2.25;

	/// <param name="designed">The box's height at 100%.</param>
	/// <param name="text">The height of its lines of text at 100%, without margins and paddings (they don't grow).</param>
	/// <param name="textScale">Windows' text size, 1 for 100%.</param>
	public static double Height(double designed, double text, double textScale)
	{
		var scale = double.IsFinite(textScale) ? Math.Clamp(textScale, 1, Largest) : 1;
		return designed + Math.Ceiling(Math.Max(0, text) * (scale - 1));
	}
}
