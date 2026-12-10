namespace FluentFin.Core.Theming;

/// <summary>
/// 1.13: one choice of Settings &gt; Appearance &gt; Accent color: its id (what the settings keep), the name shown and read by
/// Narrator, and its color; <see cref="Color"/> is null for <see cref="AccentChoices.ThemeOwn"/>, the theme as it is.
/// </summary>
public sealed record AccentChoice(string Id, string Name, Rgb? Color)
{
	/// <summary>The theme's own accent: nothing is recolored.</summary>
	public bool IsThemeOwn => Color is null;

	public override string ToString() => Name;
}

/// <summary>
/// 1.13: the accent colors a user can pick (the owner: "simple, simple. Just change the color ... of the theme"). Nine choices,
/// in this order: Nixie (the default), the theme's own, then seven swatches. No custom color. Nixie for TV offers the same nine,
/// so this list is the one place they are written (FluentFin.Core.Tests' AccentChoicesTests pins every id, name and color). The
/// ids are what the settings keep; never rename one.
/// </summary>
/// <remarks>
/// 1.13 brand (the owner's "3 plus 4", 2026-12-09): the app joins the logo. <see cref="Nixie"/>, the nixie tube's glow
/// (tools/icons/make_icons.py's ORANGE), is the default, so a theme never given a choice shows it; the theme's own accent (the
/// dusk pink) is one pick away. Nixie took the place of the Orange swatch (#F76B15), a near twin of it: a saved "Orange" reads as
/// Nixie (<see cref="Find"/>).
/// </remarks>
public static class AccentChoices
{
	public const string ThemeOwnId = "ThemeOwn";

	public const string NixieId = "Nixie";

	/// <summary>1.13 brand: the Orange swatch's id until Nixie took its place; read as <see cref="Nixie"/>.</summary>
	public const string RetiredOrangeId = "Orange";

	/// <summary>The theme as it is: nothing recolored (each theme's own accent: Classic's dusk pink, crimson on light).</summary>
	public static AccentChoice ThemeOwn { get; } = new(ThemeOwnId, "Theme's own", null);

	/// <summary>
	/// 1.13 brand: Nixie's own color, the default: the tube's glow in the logo (#FF801C). The dark side uses it as it is (it already
	/// has 3:1 as a fill and 4.5:1 as text on the dark glass); the light side darkens it, hue kept, until accent text reads at
	/// 4.5:1 on the pale glass (<see cref="AccentPalette.Build"/>).
	/// </summary>
	public static AccentChoice Nixie { get; } = new(NixieId, "Nixie (default)", new Rgb(0xFF, 0x80, 0x1C));

	/// <summary>What a theme never given a choice shows: <see cref="Nixie"/>.</summary>
	public static AccentChoice Default => Nixie;

	/// <summary>Every choice, in the order the picker shows them: <see cref="Nixie"/>, <see cref="ThemeOwn"/>, then the swatches.</summary>
	public static IReadOnlyList<AccentChoice> All { get; } =
	[
		Nixie,
		ThemeOwn,
		new("Red", "Red", new Rgb(0xE5, 0x48, 0x4D)),
		new("Amber", "Amber", new Rgb(0xFF, 0xB2, 0x24)),
		new("Green", "Green", new Rgb(0x30, 0xA4, 0x6C)),
		new("Teal", "Teal", new Rgb(0x12, 0xA5, 0x94)),
		new("Blue", "Blue", new Rgb(0x3E, 0x63, 0xDD)),
		new("Violet", "Violet", new Rgb(0x8E, 0x4E, 0xC6)),
		new("Pink", "Pink", new Rgb(0xD6, 0x40, 0x9F)),
	];

	/// <summary>The eight choices with a color of their own (Nixie and the seven swatches), without <see cref="ThemeOwn"/>.</summary>
	public static IReadOnlyList<AccentChoice> Swatches { get; } = [.. All.Where(c => !c.IsThemeOwn)];

	/// <summary>
	/// The choice with this id (any case). Null, empty or an id no choice has (a newer version's, a hand edit) is the default,
	/// <see cref="Nixie"/>; so is <see cref="RetiredOrangeId"/>, Nixie's near twin, which it replaced.
	/// </summary>
	public static AccentChoice Find(string? id)
	{
		if (string.IsNullOrWhiteSpace(id))
		{
			return Default;
		}

		var trimmed = id.Trim();
		if (string.Equals(trimmed, RetiredOrangeId, StringComparison.OrdinalIgnoreCase))
		{
			return Nixie;
		}

		return All.FirstOrDefault(c => string.Equals(c.Id, trimmed, StringComparison.OrdinalIgnoreCase)) ?? Default;
	}
}
