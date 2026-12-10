using FluentFin.Core.Shortcuts;
using static FluentFin.Core.Shortcuts.LibraryHeaderReach;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (qol, left by 1.12.3's clicks stream): a short way up from a library's chips to its toolbar. What each arrow decides is here;
/// that each theme's D-pad reaches Sort, Filter and View in a few presses is the basics gate's (clicks-reach, all four themes, and qol-reach).
/// </summary>
public sealed class ChipRowReachTests
{
	[Theory]
	[InlineData(0)]
	[InlineData(5)]
	[InlineData(11)]
	public void UpFromAnyChip_IsSort(int at) => Assert.Equal(ChipRowTarget.Sort, ChipRowReach.For(Direction.Up, at, 12));

	[Fact]
	public void RightFromTheLastPreset_GoesOnToTheGenres_WhereThereAreAny_ElseRoundAsBefore()
	{
		Assert.Equal(ChipRowTarget.NextChips, ChipRowReach.For(Direction.Right, 11, 12, hasNext: true));
		Assert.Equal(ChipRowTarget.None, ChipRowReach.For(Direction.Right, 11, 12)); // Classic and Drive-in: the strip's own Right (round)
		Assert.Equal(ChipRowTarget.None, ChipRowReach.For(Direction.Right, 10, 12, hasNext: true)); // along the strip
	}

	[Fact]
	public void LeftFromTheFirstGenre_GoesBackToThePresets_AndRightFromTheLast_ToTheRowsEnd()
	{
		Assert.Equal(ChipRowTarget.PreviousChips, ChipRowReach.For(Direction.Left, 0, 8, hasPrevious: true));
		Assert.Equal(ChipRowTarget.None, ChipRowReach.For(Direction.Left, 1, 8, hasPrevious: true));
		Assert.Equal(ChipRowTarget.RowEnd, ChipRowReach.For(Direction.Right, 7, 8, hasEnd: true));
	}

	[Theory]
	[InlineData(Direction.Down)]
	[InlineData(Direction.None)]
	public void DownAndOtherKeys_AreLeftAlone(Direction direction) => Assert.Equal(ChipRowTarget.None, ChipRowReach.For(direction, 3, 8, true, true, true));

	[Theory]
	[InlineData(-1, 4)]
	[InlineData(4, 4)]
	[InlineData(0, 0)]
	public void AChipNotInTheRow_GoesNowhere(int at, int count) => Assert.Equal(ChipRowTarget.None, ChipRowReach.For(Direction.Up, at, count));

	// the D-pad and the stick as the arrows (WinUI may hand a pad's button on as another key)
	[Theory]
	[InlineData(0x26, 0xCB)]
	[InlineData(0x26, 0x26)]
	[InlineData(0xD3, 0xD3)]
	public void ThePadsUp_IsUp(int key, int original) => Assert.Equal(ChipRowTarget.Sort, ChipRowReach.For(Of(key, original), 2, 6));

	// ---- each theme wires it ------------------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData("Views/LibraryPage.xaml.cs")]
	[InlineData("Themes/DriveIn/Views/DriveInLibraryPage.xaml.cs")]
	[InlineData("Themes/Editorial/Views/EditorialLibraryPage.xaml.cs")]
	public void ClassicDriveInAndEditorial_SendUpFromTheirPresetsToSort(string page) =>
		Assert.Contains("PresetStrip.Toolbar = SortFilterBar;", Source(page), StringComparison.Ordinal);

	[Fact]
	public void Editorial_GoesFromItsPresetsToItsGenres_AndFromItsGenresUpToSort()
	{
		var code = Source("Themes/Editorial/Views/EditorialLibraryPage.xaml.cs");
		Assert.Contains("PresetStrip.RightPast = () =>", code, StringComparison.Ordinal);
		Assert.Contains("ChipList.AddHandler(PreviewKeyDownEvent", code, StringComparison.Ordinal);
		Assert.Contains("FluentFin.Core.Shortcuts.ChipRowTarget.Sort => SortFilterBar.FocusSort()", code, StringComparison.Ordinal);
	}

	[Fact]
	public void TheStrip_AsksTheRule_BeforeItsOwnRoundTrip()
	{
		var code = Source("Controls/LibraryPresetStrip.xaml.cs");
		var rule = code.IndexOf("Core.Shortcuts.ChipRowReach.For(direction, at, _buttons.Count, hasNext: RightPast is not null)", StringComparison.Ordinal);
		var round = code.IndexOf("TabKeys.Next(e.Key, at, _buttons.Count)", StringComparison.Ordinal);
		Assert.True(rule > 0 && round > rule, $"rule at {rule}, round at {round}");
	}

	private static string Source(string relative) => File.ReadAllText(Path.Combine(UiRoot, "FluentFin", relative));

	private static string UiRoot { get; } = Find();

	private static string Find()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new InvalidOperationException("ui folder not found");
	}
}
