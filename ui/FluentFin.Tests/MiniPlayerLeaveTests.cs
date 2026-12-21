namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.20.1: leaving the mini player clears the hidden parts' Visibility and runs the bindings again. The stats panel and the seek bar's time
/// box have no Visibility binding, so cleared they showed: they are put back by hand. (On screen: the gate's mini-player check.)
/// </summary>
public sealed class MiniPlayerLeaveTests
{
	private static string Read(string name) => File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Controls", name)).Replace("\r\n", "\n");

	[Fact]
	public void LeavingTheMiniPlayer_PutsTheUnboundPartsBack_AfterTheBindings()
	{
		var source = Read("MpvPlayerControls.Mini.cs");
		var cleared = source.IndexOf("part.ClearValue(VisibilityProperty)", StringComparison.Ordinal);
		var bound = source.IndexOf("Bindings.Update();", StringComparison.Ordinal);
		var stats = source.IndexOf("StatsPanel.Visibility = c.IsStatsOpen ? Visibility.Visible : Visibility.Collapsed;", StringComparison.Ordinal);
		var time = source.IndexOf("HoverTime.Visibility = Visibility.Collapsed;", StringComparison.Ordinal);
		Assert.True(cleared >= 0 && bound > cleared && stats > bound && time > bound);
	}
}
