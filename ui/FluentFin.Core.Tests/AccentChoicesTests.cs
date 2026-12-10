using FluentFin.Core.Theming;

namespace FluentFin.Core.Tests;

/// <summary>
/// 1.13: the nine choices of Settings &gt; Appearance &gt; Accent color, pinned. Nixie for TV offers the same nine and the
/// settings keep the ids, so a rename, a new swatch, a moved one or a changed color fails here first. The ramp and roles each
/// swatch gives a theme are AccentColorTests'. 1.13 brand: Nixie, the logo's tube glow, comes first and is the default; it
/// took the Orange swatch's place.
/// </summary>
public sealed class AccentChoicesTests
{
	// the owner's list (1.13's brief, then the brand brief's "3 plus 4"): Nixie, the theme's own, then these seven in this order
	private static readonly (string Id, string Name, byte R, byte G, byte B)[] Swatches =
	[
		("Nixie", "Nixie (default)", 0xFF, 0x80, 0x1C),
		("Red", "Red", 0xE5, 0x48, 0x4D),
		("Amber", "Amber", 0xFF, 0xB2, 0x24),
		("Green", "Green", 0x30, 0xA4, 0x6C),
		("Teal", "Teal", 0x12, 0xA5, 0x94),
		("Blue", "Blue", 0x3E, 0x63, 0xDD),
		("Violet", "Violet", 0x8E, 0x4E, 0xC6),
		("Pink", "Pink", 0xD6, 0x40, 0x9F),
	];

	[Fact]
	public void There_are_nine_choices_Nixie_first_then_the_themes_own()
	{
		Assert.Equal(9, AccentChoices.All.Count);
		Assert.Same(AccentChoices.Nixie, AccentChoices.All[0]);
		Assert.Same(AccentChoices.ThemeOwn, AccentChoices.All[1]);
		Assert.Equal(("ThemeOwn", "Theme's own"), (AccentChoices.All[1].Id, AccentChoices.All[1].Name));
		Assert.Equal(AccentChoices.ThemeOwnId, AccentChoices.ThemeOwn.Id);
		Assert.Null(AccentChoices.ThemeOwn.Color);
		Assert.True(AccentChoices.ThemeOwn.IsThemeOwn);
		Assert.False(AccentChoices.Nixie.IsThemeOwn);
	}

	[Fact]
	public void The_default_is_Nixie_the_logos_tube_glow()
	{
		Assert.Same(AccentChoices.Nixie, AccentChoices.Default);
		Assert.Equal("Nixie", AccentChoices.NixieId);
		// tools/icons/make_icons.py's ORANGE = (255, 128, 28): the N's tube in the logo
		Assert.Equal(new Rgb(255, 128, 28), AccentChoices.Nixie.Color);
	}

	[Fact]
	public void The_eight_colors_are_pinned_in_order_with_their_ids_names_and_exact_colors()
	{
		Assert.Equal(Swatches.Length, AccentChoices.Swatches.Count);
		var colored = AccentChoices.All.Where(c => !c.IsThemeOwn).ToList();
		for (var i = 0; i < Swatches.Length; i++)
		{
			var (id, name, r, g, b) = Swatches[i];
			var choice = colored[i];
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
	public void Orange_is_gone_from_the_list_its_near_twin_Nixie_took_its_place()
	{
		Assert.DoesNotContain(AccentChoices.All, c => c.Id == AccentChoices.RetiredOrangeId);
		// the retired swatch (#F76B15) and Nixie (#FF801C) were near twins: the same hue to within 8 degrees (45 and 51)
		var orange = AccentPalette.Lch(new Rgb(0xF7, 0x6B, 0x15));
		var nixie = AccentPalette.Lch(AccentChoices.Nixie.Color!.Value);
		Assert.True(Math.Abs(orange.H - nixie.H) < 8, $"hues {orange.H:0.0} and {nixie.H:0.0}");
		// and every other swatch is a long way from Nixie (it isn't a second near twin)
		foreach (var other in AccentChoices.Swatches.Where(c => c != AccentChoices.Nixie))
		{
			var (_, _, h) = AccentPalette.Lch(other.Color!.Value);
			var d = Math.Abs(((h - nixie.H + 540) % 360) - 180);
			Assert.True(d > 15, $"{other.Id} is {d:0} degrees from Nixie");
		}
	}

	[Fact]
	public void The_ids_and_the_colors_are_all_different()
	{
		Assert.Equal(AccentChoices.All.Count, AccentChoices.All.Select(c => c.Id.ToUpperInvariant()).Distinct().Count());
		Assert.Equal(AccentChoices.Swatches.Count, AccentChoices.Swatches.Select(c => c.Color).Distinct().Count());
	}

	[Theory]
	[InlineData("Teal", "Teal")]
	[InlineData("teal", "Teal")]
	[InlineData(" Amber ", "Amber")]
	[InlineData("ThemeOwn", "ThemeOwn")]
	[InlineData("themeown", "ThemeOwn")]
	[InlineData("Nixie", "Nixie")]
	[InlineData(null, "Nixie")]
	[InlineData("", "Nixie")]
	[InlineData("  ", "Nixie")]
	[InlineData("Chartreuse", "Nixie")]
	[InlineData("#FF0000", "Nixie")]
	public void Find_reads_an_id_in_any_case_and_anything_else_is_the_default(string? id, string expected) =>
		Assert.Equal(expected, AccentChoices.Find(id).Id);

	[Theory]
	[InlineData("Orange")]
	[InlineData("orange")]
	[InlineData(" ORANGE ")]
	public void A_saved_Orange_reads_as_Nixie_the_closest_color(string id) =>
		Assert.Same(AccentChoices.Nixie, AccentChoices.Find(id));

	[Fact]
	public void Every_id_finds_its_own_choice()
	{
		Assert.All(AccentChoices.All, c => Assert.Same(c, AccentChoices.Find(c.Id)));
	}
}
