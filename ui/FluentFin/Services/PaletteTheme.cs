using System.Diagnostics;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Theming;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.14: Settings &gt; Appearance &gt; Palette. Each layout theme keeps its own pick (<see cref="PaletteSettings"/>); the active
/// theme's is applied at once, with no restart and no page reload, the way <see cref="AccentTheme"/> applies the accent: every
/// brush of a theme's grounds, surfaces, glass, borders and scrims (and the neutral text on them) changes its color IN PLACE
/// (never a dictionary entry rewritten: GlassSolidInPlaceTests), each to <see cref="ThemePalette.Map"/> of the color it had
/// first, so the theme's own palette puts every one back exactly. What it recolors:
/// <list type="bullet">
/// <item>Glass.xaml's own (<see cref="GlassKeys"/>), in both its Dark and Light dictionaries;</item>
/// <item>what <see cref="NixieTheme"/> writes from the palette of the glass (<see cref="NixieThemeKeys"/>: the panels, the overlays,
/// the deep color, the text, the dim, the scrim, the title bar and the lit edge), which it passes through <see cref="Map(Color, bool)"/>
/// (so a Glass mode change keeps the palette);</item>
/// <item>ItemPage.xaml's hero scrim (<see cref="SharedKeys"/>);</item>
/// <item>the active layout theme's own (<see cref="LayoutKeys"/>), in its dictionary each time it loads, and Cinematic's Cards.xaml
/// in the app's own resources (CinematicResources);</item>
/// <item>colors drawn in code (Drive-in's lot and its title page's scrims, Cinematic's sign-in): they read <see cref="Map(Color, bool)"/>
/// and draw again on <see cref="Changed"/>.</item>
/// </list>
/// The accent (AccentTheme's), the decoration (neon, kickers, numbers, the sunset rule), pictures and the player's own bars stay
/// (<see cref="GlassKept"/>, <see cref="LayoutKept"/>; FluentFin.Tests' PaletteXamlTests checks every key with a color is in one
/// list or the other). Every color keeps its luminance (PaletteTone), so the accent is still built against the palette's
/// backgrounds (<see cref="ThemePalette.AccentBackground"/>, through <see cref="AccentTheme"/>). High contrast has its own
/// dictionaries, none of these. UI thread only.
/// </summary>
public static class PaletteTheme
{
	/// <summary>Glass.xaml's keys (Dark and Light) recolored here.</summary>
	internal static readonly string[] GlassKeys =
	[
		"SystemControlFocusVisualPrimaryBrush", "SystemControlFocusVisualSecondaryBrush", "ContentDialogSmokeFill",
		"GlassTitleBarStrokeBrush", "NixieDisabledForegroundBrush", "NixieTabHoverLineBrush", "NixieBadgeFillBrush",
		"NixieBadgeForegroundBrush", "NixieWatchedGlyphBrush", "NixieCardStripScrimBrush", "NixieChipSelectedFillBrush",
		"NixieChipSelectedBorderBrush",
	];

	/// <summary>Glass.xaml's keys <see cref="NixieTheme"/> writes, through <see cref="Map(Color, bool)"/>.</summary>
	internal static readonly string[] NixieThemeKeys =
	[
		"NixieDeepBrush", "GlassPanelBrush", "GlassPanelStrongBrush", "GlassPanelSolidBrush", "GlassPanelStrongSolidBrush",
		"GlassOverlayBrush", "GlassOverlaySolidBrush", "GlassTextPrimaryBrush", "GlassTextSecondaryBrush", "GlassAmbientDimBrush",
		"GlassImageScrimBrush", "GlassStrokeBrush", "GlassGlowBrush", "GlassTitleBarBrush", "GlassTitleBarSolidBrush",
	];

	/// <summary>
	/// Glass.xaml's keys with a color that a palette leaves: the accent (AccentTheme's), the neon, the danger color, and the deep
	/// color as a Color (the player's bars: the player stays). Keys whose colors are all white or black need not be listed.
	/// </summary>
	internal static readonly string[] GlassKept =
	[
		"NixieAccentColor", "NixieDeepColor", "NixieAccentBrush", "NixieThemeOwnAccentBrush", "NixieAccentOnImageBrush",
		"NixieOnAccentOnImageBrush", "NixieAccentFillBrush", "NixieAccentForegroundBrush", "GlassTabUnderlineBrush",
		"GlassNeonGlowColor", "NixiePrimaryForegroundBrush", "NixiePrimaryHoverForegroundBrush", "NixiePrimaryPressedForegroundBrush",
		"NixieDangerForegroundBrush", "NixieLinkHoverForegroundBrush", "NixieToggleOnForegroundBrush", "NixieToggleOnBorderBrush",
		"NixieOpenRimBrush", "NixieCurrentLetterForegroundBrush", "NixieDangerColor",
	];

	/// <summary>ItemPage.xaml's keys recolored (the shared item pages' hero, dark in both themes).</summary>
	internal static readonly string[] SharedKeys = ["ItemHeroSideScrimBrush"];

	/// <summary>Each layout theme's keys recolored (its dictionary and the dictionaries it merges, both sides).</summary>
	internal static readonly IReadOnlyDictionary<string, string[]> LayoutKeys = new Dictionary<string, string[]>
	{
		["DriveIn"] =
		[
			"DriveInGroundBrush", "DriveInConsoleBrush", "DriveInHeaderTextBrush", "DriveInTileBrush", "DriveInTileRestBrush",
			"DriveInFocusRingBrush", "DriveInSkyBarBrush", "DriveInPageTextBrush", "DriveInPageTextSecondaryBrush",
			"DriveInScreenFrameBrush", "DriveInScreenFrameEdgeBrush", "DriveInScreenEdgeBrush", "DriveInScreenTextBrush",
			"DriveInScreenTextSecondaryBrush", "DriveInSignFaceBrush", "DriveInBoardBrush", "DriveInBoardRimBrush",
			"DriveInBoardHairlineBrush", "DriveInBoardTextBrush", "DriveInBoardTextSecondaryBrush", "DriveInBoardRuleBrush",
			"DriveInEntryForegroundBrush", "DriveInPresetLitTileBrush",
		],
		["Cinematic"] =
		[
			"PageGroundBrush", "CinematicNightBrush", "CinematicNightFromLeftBrush", "CinematicNightFromFootBrush",
			"CinematicArtGroundBrush", "CinematicBadgeFillBrush", "CinematicGlyphFillBrush", "CinematicHeroSideScrimBrush",
			"CinematicHeroFootScrimBrush", "CinematicItemFootScrimBrush", "CinematicCreditsBackingBrush", "CinematicIslandHeroBrush",
			"CinematicFirstScreenFadeBrush", "CinematicStageFootScrimBrush", "CinematicHeroTopScrimBrush", "CinematicIslandBrush",
		],
		["Editorial"] =
		[
			"EditorialGroundBrush", "EditorialTopBarTintBrush", "EditorialItemScrimBrush", "EditorialItemFadeBrush",
			"EditorialStageFadeBrush", "EditorialPanelBrush", "EditorialPanelStrokeBrush", "EditorialFocusOuterBrush",
			"EditorialFocusInnerBrush", "EditorialHeroScrimBrush", "EditorialHeroBottomScrimBrush", "EditorialPanelArtFadeBrush",
			"EditorialChipFillBrush", "EditorialChipStrokeBrush", "EditorialRowHoverBrush", "EditorialRowPressedBrush",
			"EditorialChipFadeBrush",
		],
		["Classic"] = [],
	};

	/// <summary>Each layout theme's keys with a color that a palette leaves: the accent, the decoration, what sits on pictures, the player.</summary>
	internal static readonly IReadOnlyDictionary<string, string[]> LayoutKept = new Dictionary<string, string[]>
	{
		["DriveIn"] =
		[
			"DriveInFocusGlowBrush", "DriveInKickerBrush", "DriveInNeonCoralBrush", "DriveInNeonCoreBrush", "DriveInNeonTextBrush",
			"DriveInPresetLitTextBrush", "DriveInPresetLitBulbBrush",
		],
		["Cinematic"] =
		[
			"CinematicOnArtSecondaryBrush", "CinematicKickerBrush", "CinematicNumberBrush", "CinematicProgressBrush",
			"CinematicPlayerPanelBrush", "CinematicHorizonBrush",
			// Colors, not brushes (a palette can't change one in place): nothing may draw with them (PaletteXamlTests)
			"CinematicNightColor", "CinematicNightClearColor",
		],
		["Editorial"] =
		[
			"EditorialNumberBrush", "EditorialKickerBrush", "EditorialHighlightTextBrush", "EditorialLitTextBrush",
			"EditorialChipSelectedFillBrush", "EditorialChipSelectedTextBrush", "EditorialRowSelectedBrush", "EditorialSunsetRuleBrush",
			"EditorialArcBrush", "EditorialSparkBrush", "EditorialStillNumberBrush",
			// Colors, not brushes: nothing may draw with them (PaletteXamlTests)
			"EditorialGroundColor", "EditorialPanelColor", "EditorialPanelClearColor",
		],
		["Classic"] = [],
	};

	private static ThemeService? _themes;
	private static ILocalSettingsService? _settings;
	private static ILogger? _log;
	// each with its side (Light: the light theme's dictionary; a palette may have a light version of its own: PaletteTone.PaleHue)
	private static readonly List<(ResourceDictionary Dictionary, bool Light)> _glass = [];
	private static readonly List<(ResourceDictionary Dictionary, bool Light)> _shared = [];

	// every brush recolored in the app's own dictionaries (Glass.xaml, ItemPage.xaml, Cinematic's Cards.xaml once merged): its colors before (the theme's own).
	// Held, as AccentTheme holds its own: a brush looked up again is the same object only while one is held
	private static readonly Dictionary<object, Color[]> _original = new(ReferenceEqualityComparer.Instance);

	// the same for the active layout theme's brushes (its dictionary is new at every switch: the last one's are let go)
	private static Dictionary<object, Color[]> _originalLayout = new(ReferenceEqualityComparer.Instance);

	/// <summary>The palette shown now (the active theme's).</summary>
	public static ThemePalette Current { get; private set; } = ThemePalettes.Classic.Default;

	/// <summary>The palettes of the active theme.</summary>
	public static ThemePaletteSet CurrentSet => ThemePalettes.For(ActiveThemeKey);

	/// <summary>Raised on the UI thread after the palette changed (a pick, or a theme switch to a theme with another pick).</summary>
	public static event EventHandler? Changed;

	/// <summary>The key the pick is saved under for the active theme ("DriveIn"; Classic when no theme is active).</summary>
	public static string ActiveThemeKey => (_themes?.ActiveId ?? Themes.LayoutThemeId.Classic).ToString();

	/// <summary><paramref name="color"/> of a side (<paramref name="light"/>: drawn in the light theme) in the palette shown, its alpha kept.</summary>
	public static Color Map(Color color, bool light)
	{
		if (Current.IsThemeOwn)
		{
			return color;
		}

		var c = Current.Map(new Rgb(color.R, color.G, color.B), light);
		return Color.FromArgb(color.A, c.R, c.G, c.B);
	}

	/// <summary><paramref name="color"/> of a side in the palette shown.</summary>
	public static Rgb Map(Rgb color, bool light) => Current.Map(color, light);

	/// <summary>Finds the dictionaries, applies the active theme's saved pick and follows theme and Glass changes. Once, on the UI thread, after <see cref="AccentTheme.Attach"/>.</summary>
	public static void Attach(ThemeService themes, ILocalSettingsService settings, ILogger? log = null)
	{
		_themes = themes;
		_settings = settings;
		_log = log;
		var resources = Application.Current.Resources;
		_glass.Clear();
		_shared.Clear();
		foreach (var side in new[] { "Dark", "Light" })
		{
			if (FindTheme(resources, side, "GlassPanelSolidBrush") is { } glass)
			{
				_glass.Add((glass, side == "Light"));
			}
		}

		// the item hero is dark in both themes: its Default serves both
		if (FindTheme(resources, "Default", "ItemHeroSideScrimBrush") is { } itemPage)
		{
			_shared.Add((itemPage, false));
		}

		// NixieTheme writes through it from now on, a Glass mode change included (its own handler, after GlassTheme's)
		NixieTheme.Map = (color, light) => Map(color, light);
		ThemeResources.Applied -= OnLayoutApplied;
		ThemeResources.Applied += OnLayoutApplied;
		_log?.LogInformation("Palette: Glass.xaml {Glass}, ItemPage.xaml {Shared}", _glass.Count == 2 ? "found" : "MISSING", _shared.Count == 1 ? "found" : "MISSING");
		ShowLogged(PaletteSettings.Read(settings, ActiveThemeKey), "start");
	}

	/// <summary>Saves <paramref name="palette"/> for the active theme and shows it at once.</summary>
	public static void Choose(ThemePalette palette)
	{
		if (_settings is { } settings)
		{
			PaletteSettings.Save(settings, ActiveThemeKey, palette);
		}

		ShowLogged(palette, "chosen");
	}

	// raised inside ThemeResources.Show, before the switch reloads the page shown (see AccentTheme: never let a throw out)
	private static void OnLayoutApplied(object? sender, EventArgs e)
	{
		if (_settings is { } settings)
		{
			ShowLogged(PaletteSettings.Read(settings, ActiveThemeKey), "theme switch");
		}
	}

	private static void ShowLogged(ThemePalette palette, string why)
	{
		try
		{
			Show(palette, why);
		}
		catch (Exception ex)
		{
			_log?.LogError(ex, "Palette {Palette} for the {Theme} theme ({Why}) could not be shown in full", palette.Id, ActiveThemeKey, why);
		}
	}

	private static void Show(ThemePalette palette, string why)
	{
		var watch = Stopwatch.StartNew();
		// the accent was last built against these (AccentTheme reads Current; on a theme switch its handler runs before this one)
		var accentWas = (Current.AccentBackground(false), Current.AccentBackground(true));
		// a pick from another theme's list (a stale picker) is this theme's own
		Current = CurrentSet.All.Contains(palette) ? palette : CurrentSet.Find(palette.Id);
		var count = 0;
		foreach (var (dictionary, light) in _glass)
		{
			foreach (var key in GlassKeys)
			{
				count += Recolor(dictionary, light, key, _original);
			}
		}

		foreach (var (dictionary, light) in _shared)
		{
			foreach (var key in SharedKeys)
			{
				count += Recolor(dictionary, light, key, _original);
			}
		}

		count += RecolorLayout();
		NixieTheme.Repaint();
		// the accent is built against the palette's backgrounds (the theme's own palette's are the ones it always had): again
		// only when they changed
		if (accentWas != (Current.AccentBackground(false), Current.AccentBackground(true)))
		{
			AccentTheme.PaletteChanged(Current);
		}
		// the tone in the line (the harness's palette114 row reads the hue the grounds should have from it)
		var tone = Current.Tone is { } t
			? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"hue {t.Hue:0} chroma {t.ChromaMax:0.000}")
			: "the theme's own";
		_log?.LogInformation("Palette {Palette} for the {Theme} theme ({Why}): tone {Tone}, {Count} brushes in {Ms} ms",
			Current.Id, ActiveThemeKey, why, tone, count, watch.ElapsedMilliseconds);
		Changed?.Invoke(null, EventArgs.Empty);
	}

	// Cinematic's Cards.xaml in the app's resources while Cinematic is the theme (it stays merged for good: its colors before are
	// held with the app's own), then the active layout theme's own brushes (its dictionary is new at every switch)
	private static int RecolorLayout()
	{
		var count = 0;
		if (!LayoutKeys.TryGetValue(ActiveThemeKey, out var keys))
		{
			_originalLayout = new(ReferenceEqualityComparer.Instance);
			return 0;
		}

		foreach (var (dictionary, light) in AppLayoutSides())
		{
			foreach (var key in keys)
			{
				count += Recolor(dictionary, light, key, _original);
			}
		}

		var kept = new Dictionary<object, Color[]>(ReferenceEqualityComparer.Instance);
		if (ThemeResources.Current is { } layout)
		{
			foreach (var (dictionary, light) in ThemeSides(layout))
			{
				foreach (var key in keys)
				{
					count += Recolor(dictionary, light, key, kept);
				}
			}
		}

		_originalLayout = kept;
		return count;
	}

	/// <summary>
	/// Cinematic's resources just merged into the app's own (CinematicResources, the first time a card is made): their brushes take
	/// the palette shown. UI thread; a failure is logged, never thrown (a card is being made).
	/// </summary>
	internal static void LayoutMerged()
	{
		try
		{
			var count = RecolorLayout();
			_log?.LogInformation("Palette {Palette}: a layout theme's resources merged into the app's, {Count} brushes", Current.Id, count);
		}
		catch (Exception ex)
		{
			_log?.LogError(ex, "Palette: a layout theme's resources merged into the app's could not take the palette shown");
		}
	}

	private static IEnumerable<(ResourceDictionary, bool Light)> AppLayoutSides()
	{
		if (ActiveThemeKey == "Cinematic" && Application.Current?.Resources is { } resources)
		{
			foreach (var merged in resources.MergedDictionaries)
			{
				if (merged.Source == Themes.Cinematic.CinematicResources.Cards)
				{
					foreach (var side in ThemeSides(merged))
					{
						yield return side;
					}
				}
			}
		}
	}

	// a dictionary's Dark, Default and Light theme dictionaries (never HighContrast), its merged ones' too, each with its side
	// (Default: the dark one, beside a Light)
	private static IEnumerable<(ResourceDictionary, bool Light)> ThemeSides(ResourceDictionary dictionary)
	{
		foreach (var name in new[] { "Dark", "Default", "Light" })
		{
			if (dictionary.ThemeDictionaries.TryGetValue(name, out var found) && found is ResourceDictionary side)
			{
				yield return (side, name == "Light");
			}
		}

		foreach (var merged in dictionary.MergedDictionaries)
		{
			foreach (var side in ThemeSides(merged))
			{
				yield return side;
			}
		}
	}

	// a key's brush to the palette shown, from the colors it had first (kept in <own>; a layout brush seen before keeps the ones it had then)
	private static int Recolor(ResourceDictionary dictionary, bool light, string key, Dictionary<object, Color[]> own)
	{
		if (!dictionary.TryGetValue(key, out var found) || found is not Brush brush)
		{
			return 0;
		}

		if (!own.TryGetValue(brush, out var was))
		{
			// held elsewhere already (a brush in two dictionaries, the last layout dictionary's): those, never the palette's colors
			was = _original.TryGetValue(brush, out var app) ? app : _originalLayout.TryGetValue(brush, out var before) ? before : Colors(brush);
			own[brush] = was;
		}

		switch (brush)
		{
			case SolidColorBrush solid:
				Set(solid, Map(was[0], light));
				break;
			case GradientBrush gradient:
				for (var i = 0; i < gradient.GradientStops.Count && i < was.Length; i++)
				{
					var next = Map(was[i], light);
					if (gradient.GradientStops[i].Color != next)
					{
						gradient.GradientStops[i].Color = next;
					}
				}

				break;
			case AcrylicBrush acrylic:
				acrylic.TintColor = Map(was[0], light);
				acrylic.FallbackColor = Map(was[1], light);
				break;
			default:
				return 0;
		}

		return 1;
	}

	// a brush's own colors, in the order Recolor writes them
	private static Color[] Colors(Brush brush) => brush switch
	{
		SolidColorBrush solid => [solid.Color],
		GradientBrush gradient => [.. gradient.GradientStops.Select(s => s.Color)],
		AcrylicBrush acrylic => [acrylic.TintColor, acrylic.FallbackColor],
		_ => [],
	};

	private static void Set(SolidColorBrush brush, Color color)
	{
		if (brush.Color != color)
		{
			brush.Color = color;
		}
	}

	// the theme dictionary named <theme> of the first merged dictionary (at any depth) whose one has <marker>; never WinUI's own
	private static ResourceDictionary? FindTheme(ResourceDictionary resources, string theme, string marker)
	{
		foreach (var merged in resources.MergedDictionaries)
		{
			if (merged is Microsoft.UI.Xaml.Controls.XamlControlsResources)
			{
				continue;
			}

			if (merged.ThemeDictionaries.TryGetValue(theme, out var found) && found is ResourceDictionary d && d.ContainsKey(marker))
			{
				return d;
			}

			if (FindTheme(merged, theme, marker) is { } nested)
			{
				return nested;
			}
		}

		return null;
	}
}
