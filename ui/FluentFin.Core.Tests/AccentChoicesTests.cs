using FluentFin.Core.Theming;

namespace FluentFin.Core.Tests;

/// <summary>
/// 1.13: the nine choices of Settings &gt; Appearance &gt; Accent color, pinned. Nixie for TV offers the same nine and the
/// settings keep the ids, so a rename, a new swatch, a moved one or a changed colour fails here first. The ramp and roles each
/// swatch gives a theme are AccentColorTests'.
/// </summary>
public sealed class AccentChoicesTests
{
	// the owner's list (1.13's brief): the theme's own, then these eight in this order, in these colours
	private static readonly (string Id, string Name, byte R, byte G, byte B)[] Swatches =
	[
		("Red", "Red", 0xE5, 0x48, 0x4D),
		("Orange", "Orange", 0xF7, 0x6B, 0x15),
		("Amber", "Amber", 0xFF, 0xB2, 0x24),
		("Green", "Green", 0x30, 0xA4, 0x6C),
		("Teal", "Teal", 0x12, 0xA5, 0x94),
		("Blue", "Blue", 0x3E, 0x63, 0xDD),
		("Violet", "Violet", 0x8E, 0x4E, 0xC6),
		("Pink", "Pink", 0xD6, 0x40, 0x9F),
	];

	[Fact]
	public void There_are_nine_choices_the_themes_own_first()
	{
		Assert.Equal(9, AccentChoices.All.Count);
		Assert.Same(AccentChoices.ThemeOwn, AccentChoices.All[0]);
		Assert.Equal(("ThemeOwn", "Theme's own"), (AccentChoices.All[0].Id, AccentChoices.All[0].Name));
		Assert.Equal(AccentChoices.ThemeOwnId, AccentChoices.ThemeOwn.Id);
		Assert.Null(AccentChoices.ThemeOwn.Color);
		Assert.True(AccentChoices.ThemeOwn.IsThemeOwn);
	}

	[Fact]
	public void The_eight_swatches_are_pinned_in_order_with_their_ids_names_and_exact_colours()
	{
		Assert.Equal(Swatches.Length, AccentChoices.Swatches.Count);
		for (var i = 0; i < Swatches.Length; i++)
		{
			var (id, name, r, g, b) = Swatches[i];
			var choice = AccentChoices.All[i + 1];
			Assert.Same(choice, AccentChoices.Swatches[i]);
			Assert.Equal(id, choice.Id);
			Assert.Equal(name, choice.Name);
			Assert.Equal(name, choice.ToString()); // what the picker shows and Narrator reads
			Assert.Equal(new Rgb(r, g, b), choice.Color);
			Assert.Equal($"#{r:X2}{g:X2}{b:X2}", choice.Color!.Value.Hex);
			Assert.False(choice.IsThemeOwn);
		}
	}

	[Fact]
	public void The_ids_and_the_colours_are_all_different()
	{
		Assert.Equal(AccentChoices.All.Count, AccentChoices.All.Select(c => c.Id.ToUpperInvariant()).Distinct().Count());
		Assert.Equal(AccentChoices.Swatches.Count, AccentChoices.Swatches.Select(c => c.Color).Distinct().Count());
	}

	[Theory]
	[InlineData("Teal", "Teal")]
	[InlineData("teal", "Teal")]
	[InlineData(" Amber ", "Amber")]
	[InlineData("ThemeOwn", "ThemeOwn")]
	[InlineData(null, "ThemeOwn")]
	[InlineData("", "ThemeOwn")]
	[InlineData("Chartreuse", "ThemeOwn")]
	[InlineData("#FF0000", "ThemeOwn")]
	public void Find_reads_an_id_in_any_case_and_anything_else_is_the_themes_own(string? id, string expected) =>
		Assert.Equal(expected, AccentChoices.Find(id).Id);

	[Fact]
	public void Every_id_finds_its_own_choice()
	{
		Assert.All(AccentChoices.All, c => Assert.Same(c, AccentChoices.Find(c.Id)));
	}
}
