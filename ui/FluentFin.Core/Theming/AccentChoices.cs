namespace FluentFin.Core.Theming;

/// <summary>
/// 1.13: one choice of Settings &gt; Appearance &gt; Accent color: its id (what the settings keep), the name shown and read by
/// Narrator, and its colour; <see cref="Color"/> is null for <see cref="AccentChoices.ThemeOwn"/>, the theme as it is.
/// </summary>
public sealed record AccentChoice(string Id, string Name, Rgb? Color)
{
	/// <summary>The theme's own accent: nothing is recoloured.</summary>
	public bool IsThemeOwn => Color is null;

	public override string ToString() => Name;
}

/// <summary>
/// 1.13: the accent colours a user can pick (the owner: "simple, simple. Just change the color ... of the theme"). Nine choices,
/// in this order: the theme's own, then eight swatches. No custom colour. Nixie for TV offers the same nine, so this list is the
/// one place they are written (FluentFin.Core.Tests' AccentChoicesTests pins every id, name and colour). The ids are what the settings keep; never rename one.
/// </summary>
public static class AccentChoices
{
	public const string ThemeOwnId = "ThemeOwn";

	/// <summary>The default: the theme as it is today.</summary>
	public static AccentChoice ThemeOwn { get; } = new(ThemeOwnId, "Theme's own", null);

	/// <summary>Every choice, in the order the picker shows them: <see cref="ThemeOwn"/> first, then the swatches.</summary>
	public static IReadOnlyList<AccentChoice> All { get; } =
	[
		ThemeOwn,
		new("Red", "Red", new Rgb(0xE5, 0x48, 0x4D)),
		new("Orange", "Orange", new Rgb(0xF7, 0x6B, 0x15)),
		new("Amber", "Amber", new Rgb(0xFF, 0xB2, 0x24)),
		new("Green", "Green", new Rgb(0x30, 0xA4, 0x6C)),
		new("Teal", "Teal", new Rgb(0x12, 0xA5, 0x94)),
		new("Blue", "Blue", new Rgb(0x3E, 0x63, 0xDD)),
		new("Violet", "Violet", new Rgb(0x8E, 0x4E, 0xC6)),
		new("Pink", "Pink", new Rgb(0xD6, 0x40, 0x9F)),
	];

	/// <summary>The eight swatches, without <see cref="ThemeOwn"/>.</summary>
	public static IReadOnlyList<AccentChoice> Swatches { get; } = [.. All.Where(c => !c.IsThemeOwn)];

	/// <summary>The choice with this id (any case); <see cref="ThemeOwn"/> for null, empty or an id no choice has.</summary>
	public static AccentChoice Find(string? id) =>
		string.IsNullOrWhiteSpace(id) ? ThemeOwn : All.FirstOrDefault(c => string.Equals(c.Id, id.Trim(), StringComparison.OrdinalIgnoreCase)) ?? ThemeOwn;
}
