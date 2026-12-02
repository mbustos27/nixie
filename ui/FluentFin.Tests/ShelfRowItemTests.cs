using FluentFin.Controls;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.3.0: a shared row's card is its item's DataContext, so a layout theme's {Binding} card template (PosterTemplate,
/// StillTemplate) is never empty in a ShelfRow (Drive-in found its cards empty and used x:Bind copies).
/// </summary>
public sealed class ShelfRowItemTests
{
	[Fact]
	public void A_prepared_card_is_given_its_item()
	{
		var source = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("ui", "FluentFin", "Controls", "ShelfRow.xaml.cs")));
		var prepared = source[source.IndexOf("Repeater.ElementPrepared +=", StringComparison.Ordinal)..];
		Assert.Contains("GiveItem(e.Element, e.Index)", prepared[..prepared.IndexOf("};", StringComparison.Ordinal)], StringComparison.Ordinal);
	}

	// Nixie 1.9.1 (fix2): a row that takes newer tiles in place (the Collections page's This week when the people come in) gives
	// every card it has drawn its place and the row's count again once the repeater has the change, whatever the change: the
	// repeater re-places only the cards an Add or a Remove shifts and never gives a new count, so the cards before a tile put in
	// kept the row's old count for Narrator ("1 of 7" in a row of 9). (RowMove191Tests: Take sends no Move, which it doesn't follow.)
	[Fact]
	public void A_row_changed_in_place_gives_every_card_its_place_again()
	{
		var source = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("ui", "FluentFin", "Controls", "ShelfRow.xaml.cs")));
		var changed = source[source.IndexOf("private void Source_CollectionChanged", StringComparison.Ordinal)..];
		changed = changed[..changed.IndexOf("\n\t}", StringComparison.Ordinal)];
		var stamp = changed.IndexOf("StampPlaces);", StringComparison.Ordinal);
		Assert.True(stamp > 0, "Source_CollectionChanged does not give the cards their places again (StampPlaces)");
		// before any return: an Add, a Move, a Replace and a Remove alike
		Assert.True(stamp < changed.IndexOf("return", StringComparison.Ordinal), "StampPlaces comes after a return: some changes skip it");

		var places = source[source.IndexOf("private void StampPlaces()", StringComparison.Ordinal)..];
		places = places[..places.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("for (var i = 0; i < Count; i++)", places, StringComparison.Ordinal);
		Assert.Contains("SetPosition(element, i);", places, StringComparison.Ordinal);
		// and a card's place is its index and the row's count now
		var position = source[source.IndexOf("private void SetPosition(UIElement element, int index)", StringComparison.Ordinal)..];
		position = position[..position.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("AutomationProperties.SetPositionInSet(element, index + 1);", position, StringComparison.Ordinal);
		Assert.Contains("AutomationProperties.SetSizeOfSet(element, Count);", position, StringComparison.Ordinal);
	}

	[Fact]
	public void A_card_takes_its_item_once()
	{
		var item = new object();
		Assert.Same(item, ShelfRow.NeedsItem(null, item));
		Assert.Same(item, ShelfRow.NeedsItem(new object(), item));
		Assert.Null(ShelfRow.NeedsItem(item, item));
		Assert.Null(ShelfRow.NeedsItem(null, null));
	}
}
