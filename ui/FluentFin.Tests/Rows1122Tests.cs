using FluentFin.Controls;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.2 (the rows stream): a row's cards where its layout puts them (1.12.0's B8, Cinematic's Up next after the gamepad's
/// Undo at 2576 wide), and where the keyboard goes when a row's last card leaves (1.12's Minor, Home's watchlist row).
/// </summary>
public sealed class Rows1122Tests
{
	private const double Width = 384;
	private const double Stride = 416; // the card and its margins (Up next's cards at 2576 wide)

	private static (int Index, double Left, double Width) Card(int index, double? left = null, double width = Width) =>
		(index, left ?? 16 + (index * Stride), width);

	[Fact]
	public void TheB8RunsCards_AfterTheUndo_DoNotHold()
	{
		// the B8 run's Up next after the hidden show came back at 12 (the app's log, 2026-12-05): 12 drawn in 13's place, 13 not
		// drawn, 12's own slot empty
		var cards = Enumerable.Range(4, 8).Select(i => Card(i)).Append(Card(12, 5424)).Concat(Enumerable.Range(14, 10).Select(i => Card(i)));
		Assert.False(RowPaging.PlacesHold(cards));
	}

	[Fact]
	public void TheSameRow_LaidOutRight_Holds() =>
		Assert.True(RowPaging.PlacesHold(Enumerable.Range(4, 20).Select(i => Card(i))));

	[Fact]
	public void ACardDrawnOverTheNext_DoesNotHold() =>
		Assert.False(RowPaging.PlacesHold([Card(4), Card(5), Card(6, 16 + (5 * Stride)), Card(7)]));

	[Fact]
	public void TheCardKeptForTheKeyboard_OutsideTheDrawnOnes_AtItsOwnPlace_Holds() =>
		Assert.True(RowPaging.PlacesHold(new[] { Card(3) }.Concat(Enumerable.Range(20, 10).Select(i => Card(i)))));

	[Fact]
	public void AMissingCard_WhoseSpaceIsNotLeft_DoesNotHold() =>
		Assert.False(RowPaging.PlacesHold([Card(4), Card(5), Card(7, 16 + (6 * Stride)), Card(8, 16 + (7 * Stride))]));

	[Fact]
	public void CardsOfOtherWidths_TheSameSpaceApart_Hold()
	{
		// a row whose cards differ in width: each where the one before it ends, 32 apart
		var lefts = new[] { 16.0, 16 + 384 + 32, 16 + 384 + 32 + 200 + 32 };
		Assert.True(RowPaging.PlacesHold([(0, lefts[0], 384), (1, lefts[1], 200), (2, lefts[2], 384)]));
	}

	[Fact]
	public void CardsNotLaidOutYet_AreLeftOut_AndOneOrNoCardHolds()
	{
		Assert.True(RowPaging.PlacesHold([Card(4), Card(5), Card(6, 0, 0), Card(7)]));
		Assert.True(RowPaging.PlacesHold([Card(9)]));
		Assert.True(RowPaging.PlacesHold([]));
	}

	// the row's last card gone with the keyboard: the neighbouring row takes it from where HandOn would, and from the page only at
	// its first look (WinUI's own fallback, the next row's See all), never later (the user is there) nor out of a dialog
	[Theory]
	[InlineData("Nowhere", true, true)]
	[InlineData("Nowhere", false, true)]
	[InlineData("InRow", false, true)]
	[InlineData("Gone", false, true)]
	[InlineData("InMenu", false, true)]
	[InlineData("OnPage", true, true)]
	[InlineData("OnPage", false, false)]
	[InlineData("InDialog", true, false)]
	public void AnEmptiedRow_HandsTheKeyboardOn_FromItsFallback_AtTheFirstLookOnly(string where, bool firstLook, bool takes) =>
		Assert.Equal(takes, RowMemory.EmptiedHandOnTakes(Enum.Parse<RowMemory.Place>(where), firstLook));
}
