using FluentFin.Core.Shortcuts;
using static FluentFin.Core.Shortcuts.LibraryHeaderReach;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (the Cinematic bug hunt's F8): with a gamepad, Cinematic's library never reached its header line (the sections, Sort,
/// Filter and View): Up from the A to Z went past it to the stage and the top bar. The page sends the arrows there
/// (<see cref="LibraryHeaderReach"/>); that each theme's D-pad reaches them from the grid is the basics gate's (clicks-reach).
/// </summary>
public sealed class LibraryHeaderReachTests
{
	[Theory]
	[InlineData(0x26, 0x26, Direction.Up)] // the arrow
	[InlineData(0xCB, 0xCB, Direction.Up)] // the D-pad
	[InlineData(0x26, 0xCB, Direction.Up)] // the D-pad handed on as the arrow
	[InlineData(0xD3, 0xD3, Direction.Up)] // the left stick
	[InlineData(0x28, 0x28, Direction.Down)]
	[InlineData(0xCC, 0xCC, Direction.Down)]
	[InlineData(0x25, 0x25, Direction.Left)]
	[InlineData(0xCD, 0xCD, Direction.Left)]
	[InlineData(0x27, 0x27, Direction.Right)]
	[InlineData(0xCE, 0xCE, Direction.Right)]
	[InlineData(0x0D, 0x0D, Direction.None)]
	[InlineData(0x1B, 0xC4, Direction.None)] // B (WinUI's Esc)
	public void TheArrows_TheDPad_AndTheStick(int key, int original, Direction direction) => Assert.Equal(direction, Of(key, original));

	[Fact]
	public void UpFromTheAToZ_DownFromTheStage_ReachTheSections()
	{
		Assert.Equal(LibraryHeaderTarget.Sections, For(HeaderPlace.Letters, Direction.Up, lettersShown: true));
		Assert.Equal(LibraryHeaderTarget.Sections, For(HeaderPlace.AppliedFilters, Direction.Up, lettersShown: true));
		Assert.Equal(LibraryHeaderTarget.Sections, For(HeaderPlace.Stage, Direction.Down, lettersShown: true));
		// the grid's top row: the A to Z is next (its own Up then reaches the sections); with none, the sections
		Assert.Equal(LibraryHeaderTarget.None, For(HeaderPlace.Grid, Direction.Up, lettersShown: true));
		Assert.Equal(LibraryHeaderTarget.Sections, For(HeaderPlace.Grid, Direction.Up, lettersShown: false));
	}

	[Fact]
	public void RightFromTheLastSection_IsTheToolbar_AndLeftComesBack()
	{
		Assert.Equal(LibraryHeaderTarget.Toolbar, For(HeaderPlace.LastSection, Direction.Right, lettersShown: true));
		Assert.Equal(LibraryHeaderTarget.Sections, For(HeaderPlace.ToolbarFirst, Direction.Left, lettersShown: true));
	}

	[Fact]
	public void EverythingElse_GoesOnAsBefore()
	{
		foreach (var place in Enum.GetValues<HeaderPlace>())
		{
			foreach (var direction in Enum.GetValues<Direction>())
			{
				var moved = (place, direction) is (HeaderPlace.Letters or HeaderPlace.AppliedFilters or HeaderPlace.Grid, Direction.Up)
					or (HeaderPlace.Stage, Direction.Down) or (HeaderPlace.LastSection, Direction.Right) or (HeaderPlace.ToolbarFirst, Direction.Left);
				if (!moved)
				{
					Assert.Equal(LibraryHeaderTarget.None, For(place, direction, lettersShown: false));
				}
			}
		}

		// Down from the A to Z is the grid's, Up from the stage the top bar's, Left along the sections the strip's
		Assert.Equal(LibraryHeaderTarget.None, For(HeaderPlace.Letters, Direction.Down, lettersShown: true));
		Assert.Equal(LibraryHeaderTarget.None, For(HeaderPlace.Stage, Direction.Up, lettersShown: true));
		Assert.Equal(LibraryHeaderTarget.None, For(HeaderPlace.LastSection, Direction.Left, lettersShown: true));
	}
}
