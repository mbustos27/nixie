namespace FluentFin.Core.Theming;

/// <summary>
/// Nixie 1.14: one palette of a layout theme (Settings &gt; Appearance &gt; Palette): its id (what the settings keep; never rename
/// one), its name (shown under its chip and read by Narrator), a sentence saying what it looks like, and its
/// <see cref="Tone"/>. The theme's first palette is the theme as it has always been: <see cref="Tone"/> null, nothing recolored.
/// </summary>
public sealed record ThemePalette(string Id, string Name, string Description, PaletteTone? Tone)
{
	/// <summary>The theme as it is (its first palette, the default): nothing recolored.</summary>
	public bool IsThemeOwn => Tone is null;

	/// <summary><paramref name="color"/> of a side's dictionary (<paramref name="light"/>: the light theme's) in this palette (as it is in the theme's own).</summary>
	public Rgb Map(Rgb color, bool light) => Tone is { } tone ? tone.Map(color, light) : color;

	/// <summary>
	/// The background the accent is checked against on a side in this palette (relative luminance; <see cref="AccentPalette"/>
	/// builds the accent so its text has 4.5:1 there): the glass over the backdrop's extreme, its container and the page's ground
	/// (Editorial's panel too, on light), recolored by this palette; never easier than the theme's own (so the theme's own
	/// palette is exactly <see cref="AccentPalette.DarkBackground"/> and <see cref="AccentPalette.LightBackground"/>).
	/// </summary>
	public double AccentBackground(bool light)
	{
		if (Tone is null)
		{
			return light ? AccentPalette.LightBackground : AccentPalette.DarkBackground;
		}

		var p = NixiePalette.Build(NixiePalette.DefaultHue, light: light);
		var glass = OkLab.CompositeLuminance(Map(p.GlassTint, light), p.TintAlpha, light ? NixiePalette.LightBackdropFloor : NixiePalette.BackdropCeiling);
		double[] surfaces = light
			? [glass, Map(p.ContainerHigh, light).Luminance, Map(p.Background, light).Luminance, Map(ThemePalettes.EditorialLightPanel, light).Luminance]
			: [glass, Map(p.ContainerHigh, light).Luminance, Map(p.Background, light).Luminance];
		return light ? Math.Min(AccentPalette.LightBackground, surfaces.Min()) : Math.Max(AccentPalette.DarkBackground, surfaces.Max());
	}

	public override string ToString() => Name;
}

/// <summary>Nixie 1.14: the two colors a palette's chip shows for a side, as the theme has them: its page's ground and a surface on it.</summary>
public readonly record struct PaletteSwatchSource(Rgb Ground, Rgb Surface);

/// <summary>
/// Nixie 1.14: a layout theme's palettes (<see cref="ThemePalettes"/>), its first the default, and what its chips are drawn from
/// on each side.
/// </summary>
public sealed class ThemePaletteSet(string themeId, string themeName, PaletteSwatchSource dark, PaletteSwatchSource light, IReadOnlyList<ThemePalette> palettes)
{
	/// <summary>The theme's id, as <c>LayoutThemeId</c> names it ("DriveIn"), the key the setting is saved under.</summary>
	public string ThemeId { get; } = themeId;

	/// <summary>The theme's name as Settings shows it ("Drive-in").</summary>
	public string ThemeName { get; } = themeName;

	/// <summary>Every palette, in the order the picker shows them: the theme's own (the default) first.</summary>
	public IReadOnlyList<ThemePalette> All { get; } = palettes;

	/// <summary>The theme's own palette, what a theme never given a pick shows.</summary>
	public ThemePalette Default => All[0];

	/// <summary>The ground and the surface the chips show on the dark side (in the theme's own colors).</summary>
	public PaletteSwatchSource Dark { get; } = dark;

	/// <summary>The same on the light side.</summary>
	public PaletteSwatchSource Light { get; } = light;

	/// <summary>The palette with this id (any case); null, empty or an id this theme has no palette for (another theme's, a newer version's, a hand edit) is <see cref="Default"/>.</summary>
	public ThemePalette Find(string? id)
	{
		if (string.IsNullOrWhiteSpace(id))
		{
			return Default;
		}

		var trimmed = id.Trim();
		return All.FirstOrDefault(p => string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase)) ?? Default;
	}

	/// <summary>The chip's two colors for <paramref name="palette"/> on a side.</summary>
	public (Rgb Ground, Rgb Surface) Swatch(ThemePalette palette, bool light)
	{
		var source = light ? Light : Dark;
		return (palette.Map(source.Ground, light), palette.Map(source.Surface, light));
	}
}

/// <summary>
/// Nixie 1.14 (the owner, 2026-12-09: "we should have different theme color variations"): the palettes of each layout theme. Each
/// theme has four: its own look first (the default, so nobody's app changes unless they pick one), then three that change its
/// backgrounds, surfaces, glass, borders and scrims (never the accent, the decoration, pictures or the player). Each is a
/// <see cref="PaletteTone"/>: one hue, a chroma and two small lifts (and for some a hue of their own for the light theme's pale grounds,
/// so their light version differs from the theme's own), so it applies to the light side as well as the dark one, and
/// a palette is changed here, as data, never in the themes' XAML. Nixie for TV offers the same palettes (FluentFin.Core.Tests'
/// ThemePalettesTests pins every id, name and tone). The ids are what the settings keep; never rename one.
/// </summary>
public static class ThemePalettes
{
	/// <summary>Editorial's panel on light (#FCE8E4): the darkest opaque surface the light side puts accent text on.</summary>
	public static readonly Rgb EditorialLightPanel = new(0xFC, 0xE8, 0xE4);

	private static readonly NixiePalette s_glassDark = NixiePalette.Build(NixiePalette.DefaultHue);
	private static readonly NixiePalette s_glassLight = NixiePalette.Build(NixiePalette.DefaultHue, light: true);

	private static Rgb Hex(string hex) => new(Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16));

	/// <summary>Classic: the glass of 1.2.0, on the window's deep color.</summary>
	public static ThemePaletteSet Classic { get; } = new("Classic", "Classic",
		new(s_glassDark.Background, s_glassDark.GlassTint),
		new(s_glassLight.Background, s_glassLight.GlassTint),
		[
			new("Plum", "Plum (default)", "Deep plum glass, as Classic has always been.", null),
			new("Charcoal", "Charcoal", "Warm charcoal, the color behind Nixie's logo; warm stone in the light theme.", new PaletteTone(55, 0.30, 0.02, DarkLift: 0.003, PaleHue: 88, PaleChroma: 0.014)),
			new("Oled", "OLED black", "Pure black behind everything, for OLED screens; neutral white in the light theme.", new PaletteTone(0, 0, 0, DarkLift: -0.006)),
			new("Slate", "Slate", "Cool blue-gray.", new PaletteTone(255, 0.6, 0.035, DarkLift: 0.004)),
		]);

	/// <summary>Drive-in: the ground under the rows and the boards, tiles, signs and screen (dark in both themes).</summary>
	public static ThemePaletteSet DriveIn { get; } = new("DriveIn", "Drive-in",
		new(Hex("#1A0710"), Hex("#2A0814")),
		new(Hex("#FBEFEA"), Hex("#2A0814")),
		[
			new("Sunset", "Sunset (default)", "Maroon dusk, as Drive-in has always been.", null),
			new("Dusk", "Dusk", "Deep purple, the sky after the sun is gone.", new PaletteTone(305, 1.1, 0.08)),
			new("Diner", "Diner", "Warm red-brown, like a roadside diner's booths; cream in the light theme.", new PaletteTone(40, 0.9, 0.08, DarkLift: 0.002, PaleHue: 88, PaleChroma: 0.03)),
			new("Midnight", "Midnight", "Near black with a little blue.", new PaletteTone(265, 0.4, 0.03, DarkLift: -0.003)),
		]);

	/// <summary>Cinematic: the night the art fades into, and the ground behind it.</summary>
	public static ThemePaletteSet Cinematic { get; } = new("Cinematic", "Cinematic",
		new(Hex("#1A0710"), Hex("#2A0F19")),
		new(Hex("#FFF6F3"), Hex("#3A1A22")),
		[
			new("Velvet", "Velvet (default)", "Theater velvet, as Cinematic has always been.", null),
			new("Noir", "Noir", "Pure black, like a dark theater.", new PaletteTone(0, 0, 0, DarkLift: -0.005)),
			new("Sepia", "Sepia", "Warm brown, like an old print.", new PaletteTone(70, 0.6, 0.04, DarkLift: 0.002, PaleHue: 80, PaleChroma: 0.028)),
			new("Steel", "Steel", "Cool gray-blue.", new PaletteTone(235, 0.5, 0.03, DarkLift: 0.004)),
		]);

	/// <summary>Editorial: the page and its panel.</summary>
	public static ThemePaletteSet Editorial { get; } = new("Editorial", "Editorial",
		new(Hex("#160610"), Hex("#2A0C18")),
		new(Hex("#FFF6F3"), EditorialLightPanel),
		[
			new("Rose", "Rose (default)", "Dusky rose, as Editorial has always been.", null),
			new("Paper", "Paper", "Warm off-white paper in the light theme, warm brown in the dark one.", new PaletteTone(85, 0.7, 0.035, DarkLift: 0.001, LightLift: 0.01, PaleHue: 92, PaleChroma: 0.02)),
			new("Ink", "Ink", "Deep blue-black.", new PaletteTone(262, 1.0, 0.06, DarkLift: -0.001)),
			new("Graphite", "Graphite", "Neutral gray.", new PaletteTone(250, 0.1, 0.006, DarkLift: 0.004)),
		]);

	/// <summary>Every theme's palettes, in the themes' order (Drive-in, Cinematic, Editorial, Classic).</summary>
	public static IReadOnlyList<ThemePaletteSet> All { get; } = [DriveIn, Cinematic, Editorial, Classic];

	/// <summary>The palettes of the theme with this id (any case); Classic's for any other (Classic is where every missing theme ends).</summary>
	public static ThemePaletteSet For(string? themeId) =>
		All.FirstOrDefault(s => string.Equals(s.ThemeId, themeId?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Classic;
}
