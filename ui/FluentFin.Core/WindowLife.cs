namespace FluentFin.Core;

/// <summary>
/// Nixie 1.26.1: whether the app's window is gone. What a card, a row or a page is told after that ends Nixie in an access violation (the server's
/// answer about the last play, 45 ms after the close), so nothing is told any more: <see cref="ItemUserData.Changed"/>, a play (<see cref="Services.RecentPlays"/>)
/// and Home's rows ask here.
/// </summary>
public static class WindowLife
{
	private static volatile bool _gone;
	private static readonly AsyncLocal<ForOneTest?> Test = new();

	public static bool IsGone => _gone || Test.Value?.IsGone == true;

	/// <summary>The window closes now: its last play is reported and all is saved. There is no way back.</summary>
	public static void Gone() => _gone = true;

	/// <summary>A window of the calling test's own: the tests run side by side, and this one's end is seen only by what the test started.</summary>
	internal static ForOneTest ForTest() => Test.Value = new();

	internal sealed class ForOneTest : IDisposable
	{
		private volatile bool _isGone;

		public bool IsGone => _isGone;

		public void Gone() => _isGone = true;

		public void Dispose() => Test.Value = null;
	}
}
