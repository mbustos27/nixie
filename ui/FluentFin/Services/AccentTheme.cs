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
/// Nixie 1.13: Settings &gt; Appearance &gt; Accent color. Each layout theme keeps its own choice (<see cref="AccentSettings"/>);
/// the active theme's is applied at once, with no restart and no page reload: every brush that draws the accent changes its
/// color IN PLACE, as <see cref="NixieTheme"/> and <see cref="GlassTheme"/> do (writing a theme dictionary's entry at run time
/// makes RequestedTheme="Dark" parts of a light window read the light entry: GlassSolidInPlaceTests), and a drawn brush redraws
/// by itself. What it recolors:
/// <list type="bullet">
/// <item>Glass.xaml's accent brushes, dark and light (<see cref="GlassKeys"/>): Play, Primary buttons and their labels, the
/// seek bar (the player aliases NixieAccentBrush), the picked tab's line, toggles, links, the current letter, the open rim,
/// progress on artwork; and Button.xaml's checked favourite;</item>
/// <item>WinUI's own accent (Styles/Accent.xaml: toggle switches, links, combo boxes, sliders, rings, a focused text box's
/// underline, a gradient's stop), each brush to the ramp step generic.xaml gives it, but selected text's highlight
/// (<see cref="SelectionKeys"/>), which takes <see cref="AccentPalette.Selection"/>: white text reads on it;</item>
/// <item>the layout themes' own accent uses (<see cref="LayoutKeys"/>), in the theme's dictionary each time it loads; since 1.14.2
/// every color a theme draws in its own accent's hue (rules, kickers, numbers, highlights, neon), mapped into the swatch's hue at
/// its own luminance (<see cref="Role.Hue"/>), and colors drawn in code in that hue (<see cref="InAccentHue"/>);</item>
/// <item>colors drawn outside brushes: the glows (<see cref="Controls.AccentGlow"/>), Drive-in's lit seek tube
/// (<see cref="Controls.NeonUnderline"/>) and Cinematic's hero pager (<see cref="ArtFillBrush"/>), through <see cref="Changed"/>.</item>
/// </list>
/// Backgrounds, glass, text, pictures (the scenes) and high contrast (its own dictionaries, none of these) stay.
/// "Theme's own" puts every brush back to the color it had when it was first changed. UI thread only.
/// 1.13 brand: a theme never given a choice shows the default, Nixie (the logo's tube glow), not its own; and the tube inside
/// the app follows the choice too (<see cref="TubeGlow"/>: the wordmark, the window's icon and the in-app logo, AppTube).
/// </summary>
public static class AccentTheme
{
	/// <summary>What a recolored brush becomes, from the chosen swatch's palette (<see cref="AccentPalette"/>).</summary>
	internal enum Role
	{
		/// <summary>Left as it is on this side.</summary>
		Keep,

		/// <summary>The side's fill (Play, Primary, the tab line, a toggle's rim).</summary>
		Fill,

		/// <summary>Black or white on the side's fill.</summary>
		OnFill,

		/// <summary>Accent text and icons on the side's background.</summary>
		Text,

		/// <summary>The accent on artwork (a progress bar on a poster's dark track), the same on both sides.</summary>
		OnImage,

		/// <summary>Black or white on <see cref="OnImage"/>.</summary>
		OnOnImage,

		/// <summary>The dark side's fill on both sides: an accent that always sits on dark (a theme's art, its dark tiles).</summary>
		ArtFill,

		/// <summary>A step deeper than the light side's text (Dark2): text on a pale accent wash.</summary>
		DeepText,

		/// <summary>
		/// 1.14.2: the brush's own color (each stop of a gradient) in the swatch's hue, at its own luminance (<see cref="AccentHue"/>):
		/// a theme's accent-hue decoration, text and numbers keep their lightness, steps and contrast in the chosen accent's tones.
		/// </summary>
		Hue,

		/// <summary>
		/// 1.14.2 (the review's Major): a brush a palette tints too (Drive-in's rims and lines, Editorial's light chips and rows): its
		/// own color in the palette shown first (<see cref="PaletteTheme.Map(Color, bool)"/>, as 1.14.1 tinted it), then, for a swatch,
		/// in the swatch's hue at that luminance. The palette's own lists leave it (PaletteTheme.LayoutKept); a palette change
		/// recolors it here (<see cref="PaletteRepaint"/>).
		/// </summary>
		PaletteHue,
	}

	/// <summary>Glass.xaml's accent brushes (in both its Dark and Light dictionaries), with what each becomes.</summary>
	internal static readonly (string Key, Role Role)[] GlassKeys =
	[
		("NixieAccentBrush", Role.Fill),
		("NixieAccentFillBrush", Role.Fill),
		("NixieAccentForegroundBrush", Role.OnFill),
		("GlassTabUnderlineBrush", Role.Fill),
		("NixiePrimaryForegroundBrush", Role.OnFill),
		("NixiePrimaryHoverForegroundBrush", Role.OnFill),
		("NixiePrimaryPressedForegroundBrush", Role.OnFill),
		("NixieLinkHoverForegroundBrush", Role.Text),
		("NixieToggleOnForegroundBrush", Role.Text),
		("NixieToggleOnBorderBrush", Role.Fill),
		("NixieOpenRimBrush", Role.Fill),
		("NixieCurrentLetterForegroundBrush", Role.Text),
		("NixieAccentOnImageBrush", Role.OnImage),
		("NixieOnAccentOnImageBrush", Role.OnOnImage),
	];

	/// <summary>Button.xaml's accent brushes (its Default dictionary serves both sides).</summary>
	internal static readonly (string Key, Role Role)[] ButtonKeys = [("FavoriteCheckedBrush", Role.OnImage)];

	/// <summary>
	/// The layout themes' own accent uses, by key (dark side's role, light side's role). 1.14.2 (the owner: "the pink top bar is
	/// still there"): every color a theme draws in its own accent's hue follows a chosen accent too, its decoration included
	/// (Editorial's sunset rule, kickers, numbers, highlight and arc), through <see cref="Role.Hue"/>; a solid brush or a gradient.
	/// AccentXamlTests' hue check lists every accent-hue color left and why.
	/// </summary>
	internal static readonly (string Key, Role Dark, Role Light)[] LayoutKeys =
	[
		("CinematicProgressBrush", Role.ArtFill, Role.ArtFill),
		("DriveInFocusGlowBrush", Role.ArtFill, Role.ArtFill),
		("DriveInPresetLitTextBrush", Role.OnImage, Role.OnImage),
		("EditorialChipSelectedFillBrush", Role.Fill, Role.Fill),
		("EditorialRowSelectedBrush", Role.Fill, Role.Fill),
		("EditorialChipSelectedTextBrush", Role.Hue, Role.DeepText),
		// 1.14.2: Editorial's sunset rule (under the top bar, the player's, sign-in's), kickers, numbers, highlight, lit genre, arc
		("EditorialSunsetRuleBrush", Role.Hue, Role.Hue),
		("EditorialKickerBrush", Role.Hue, Role.Hue),
		("EditorialNumberBrush", Role.Hue, Role.Hue),
		("EditorialStillNumberBrush", Role.Hue, Role.Hue),
		("EditorialHighlightTextBrush", Role.Hue, Role.Hue),
		("EditorialLitTextBrush", Role.Hue, Role.Hue),
		("EditorialArcBrush", Role.Hue, Role.Hue),
		("EditorialSparkBrush", Role.Hue, Role.Hue),
		// the review: the light side's wine chips, rows and panel edge (a palette's tint first, then the accent's hue)
		("EditorialChipFillBrush", Role.PaletteHue, Role.PaletteHue),
		("EditorialChipStrokeBrush", Role.PaletteHue, Role.PaletteHue),
		("EditorialRowHoverBrush", Role.PaletteHue, Role.PaletteHue),
		("EditorialRowPressedBrush", Role.PaletteHue, Role.PaletteHue),
		("EditorialPanelStrokeBrush", Role.PaletteHue, Role.PaletteHue),
		// 1.14.2: Drive-in's kickers, the NOW SHOWING neon, the boards' rims (the player bar's too), hairlines and rules, the lit
		// preset's bulb, the screen's spill. Its sky and hills (DriveInScene) are the scene's ground: a palette's, as Classic's sky
		("DriveInKickerBrush", Role.Hue, Role.Hue),
		("DriveInNeonCoralBrush", Role.Hue, Role.Hue),
		("DriveInNeonTextBrush", Role.Hue, Role.Hue),
		("DriveInBoardRimBrush", Role.PaletteHue, Role.PaletteHue),
		("DriveInBoardHairlineBrush", Role.PaletteHue, Role.PaletteHue),
		("DriveInBoardRuleBrush", Role.PaletteHue, Role.PaletteHue),
		("DriveInPresetLitTileBrush", Role.PaletteHue, Role.PaletteHue),
		// 1.14.3 (the owner: "Drive-in's background should change too"): the lot's ground under every page (and the shared pages'
		// PageGroundBrush, its alias), the sky behind the top bar and the outdoor screen's painted steel frame (the review: it stayed
		// maroon while its legs followed), at the palette's lightness
		("DriveInGroundBrush", Role.PaletteHue, Role.PaletteHue),
		("DriveInSkyBarBrush", Role.PaletteHue, Role.PaletteHue),
		("DriveInScreenFrameBrush", Role.PaletteHue, Role.PaletteHue),
		("DriveInPresetLitBulbBrush", Role.Hue, Role.Hue),
		("DriveInScreenSpillBrush", Role.Hue, Role.Hue),
		// 1.14.2: Cinematic's kickers, numbers and the horizon line on Home
		("CinematicKickerBrush", Role.Hue, Role.Hue),
		("CinematicNumberBrush", Role.Hue, Role.Hue),
		("CinematicHorizonBrush", Role.Hue, Role.Hue),
	];

	/// <summary>The WinUI ramp's steps, as App.xaml names them.</summary>
	internal static readonly string[] RampKeys =
	[
		"SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
		"SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
	];

	/// <summary>
	/// Styles/Accent.xaml's brushes of selected text's highlight, under WinUI's white text: on the ramp's base step (the swatch
	/// itself, white on amber 1.8:1), so they take <see cref="AccentPalette.Selection"/> instead (<see cref="SelectionStep"/>).
	/// </summary>
	internal static readonly string[] SelectionKeys = ["AccentFillColorSelectedTextBackgroundBrush", "TextControlSelectionHighlightColor"];

	/// <summary>The step <see cref="Step"/> gives <see cref="SelectionKeys"/>: after the ramp's seven.</summary>
	internal const int SelectionStep = 7;

	private static ThemeService? _themes;
	private static ILocalSettingsService? _settings;
	private static ILogger? _log;
	private static ResourceDictionary? _glassDark, _glassLight, _accentDark, _accentLight, _buttons;

	// every brush of the app's dictionaries recolored: its color before (the theme's own). Held, not weak: a brush looked up
	// again is the same object only while one is held, and a new one would read back the swatch as its own color ("Theme's
	// own" left the swatch on: 1.13's harness check)
	private static readonly Dictionary<SolidColorBrush, Color> _original = new(ReferenceEqualityComparer.Instance);

	// the same for the active layout theme's brushes and gradient stops (its dictionary is new at every switch: the last one's are let go)
	private static Dictionary<object, Color> _originalLayout = new(ReferenceEqualityComparer.Instance);

	// WinUI's accent brushes and the ramp step each takes (from App.xaml's ramp, matched once by color)
	private static readonly List<(SolidColorBrush Brush, bool Light, int Step)> _winUi = [];

	// the accent stops of WinUI's gradients (a focused text box's underline), the same way, with their own colors before
	private static readonly List<(GradientStop Stop, bool Light, int Step)> _winUiStops = [];
	private static readonly Dictionary<GradientStop, Color> _originalStops = new(ReferenceEqualityComparer.Instance);

	private static AccentPalette? _dark, _light;

	/// <summary>The theme's own colors of the glows (NixieAccentColor, GlassNeonGlowColor) on each side, read once.</summary>
	private static Color _ownAccentDark = Color.FromArgb(255, 0xF9, 0x69, 0x85), _ownAccentLight = Color.FromArgb(255, 0xBC, 0x1E, 0x47);
	private static Color _ownNeonDark = Color.FromArgb(255, 0xFF, 0x7A, 0x50), _ownNeonLight = Color.FromArgb(255, 0xBC, 0x1E, 0x47);

	/// <summary>The choice shown now (the active theme's).</summary>
	public static AccentChoice Current { get; private set; } = AccentChoices.ThemeOwn;

	/// <summary>True once a swatch has been shown in this run: from then on the glows are set by color, not left to their ThemeResource.</summary>
	public static bool HasRecolored { get; private set; }

	/// <summary>Raised on the UI thread after the accent changed (a choice, or a theme switch to a theme with another choice).</summary>
	public static event EventHandler? Changed;

	private static SolidColorBrush? _artFill;

	/// <summary>
	/// The dark side's fill as a brush the app owns, for accents drawn in code on artwork (Cinematic's hero pager): it follows
	/// the choice live. (Made when first asked for: the tests read this class's tables with no XAML running.)
	/// </summary>
	public static SolidColorBrush ArtFillBrush => _artFill ??= new(_dark is { } d ? C(d.Fill) : _ownAccentDark);

	/// <summary>The key the choice is saved under for the active theme ("DriveIn"; Classic when no theme is active).</summary>
	public static string ActiveThemeKey => (_themes?.ActiveId ?? Themes.LayoutThemeId.Classic).ToString();

	/// <summary>Finds the brushes, applies the active theme's saved choice and follows theme switches. Once, on the UI thread, after <see cref="NixieTheme.Attach"/>.</summary>
	public static void Attach(ThemeService themes, ILocalSettingsService settings, ILogger? log = null)
	{
		_themes = themes;
		_settings = settings;
		_log = log;
		var resources = Application.Current.Resources;
		_glassDark = FindTheme(resources, "Dark", "GlassPanelSolidBrush");
		_glassLight = FindTheme(resources, "Light", "GlassPanelSolidBrush");
		_accentDark = FindTheme(resources, "Dark", "AccentFillColorDefaultBrush");
		_accentLight = FindTheme(resources, "Light", "AccentFillColorDefaultBrush");
		_buttons = FindTheme(resources, "Default", "FavoriteCheckedBrush");
		ReadOwnGlows();
		MapWinUi(resources);
		_log?.LogInformation("Accent: Glass.xaml's accent {Glass}, Styles/Accent.xaml {WinUi} ({Mapped} of WinUI's brushes on a ramp step), Button.xaml {Buttons}",
			_glassDark is not null && _glassLight is not null ? "found" : "MISSING", _accentDark is not null && _accentLight is not null ? "found" : "MISSING",
			_winUi.Count + _winUiStops.Count, _buttons is not null ? "found" : "MISSING");
		ThemeResources.Applied -= OnLayoutApplied;
		ThemeResources.Applied += OnLayoutApplied;
		ShowLogged(AccentSettings.Read(settings, ActiveThemeKey), "start");
	}

	/// <summary>Saves <paramref name="choice"/> for the active theme and shows it at once.</summary>
	public static void Choose(AccentChoice choice)
	{
		if (_settings is { } settings)
		{
			AccentSettings.Save(settings, ActiveThemeKey, choice);
		}

		ShowLogged(choice, "chosen");
	}

	/// <summary>The palette of the side (dark or light) of the choice shown, null for the theme's own.</summary>
	public static AccentPalette? PaletteFor(bool light) => light ? _light : _dark;

	/// <summary>
	/// 1.13 brand: what the nixie tube inside the app glows in (the window's icon, the in-app logo; AppTube): the choice's dark
	/// side fill (the logo's plate is always dark), or for the theme's own, the theme's own dark accent (Classic's dusk pink).
	/// Nixie's own color is the logo's glow exactly (TubeTint.Source), so the shipped icon is used as it is.
	/// </summary>
	public static Rgb TubeGlow => TubeTint.GlowFor(_dark, new Rgb(_ownAccentDark.R, _ownAccentDark.G, _ownAccentDark.B));

	/// <summary>
	/// 1.14.2: a color a control draws in code in the theme's own accent hue (Drive-in's marquee bulbs and NOW SHOWING glow,
	/// Classic's dusk hills) in the choice shown: in the swatch's hue at its own luminance (<see cref="AccentHue"/>), its alpha kept;
	/// as it is for the theme's own. The control draws again on <see cref="Changed"/>.
	/// </summary>
	public static Color InAccentHue(Color own)
	{
		if (_dark is not { } d)
		{
			return own;
		}

		var c = AccentHue.Map(new Rgb(own.R, own.G, own.B), d.Swatch);
		return Color.FromArgb(own.A, c.R, c.G, c.B);
	}

	/// <summary>The color of a glow on a side: the accent's fill, or the neon (the nixie orange on dark, the accent on light).</summary>
	public static Color GlowColor(bool neon, bool light)
	{
		if (neon && !light)
		{
			return _ownNeonDark; // decoration, not the accent: the orange stays
		}

		if (PaletteFor(light) is { } p)
		{
			return C(p.Fill);
		}

		return neon ? _ownNeonLight : light ? _ownAccentLight : _ownAccentDark;
	}

	// raised inside ThemeResources.Show, before the switch reloads the page shown: a throw here would skip that reload and leave
	// the old theme's page under the new dictionary (the 1.7.5 crash path), so ShowLogged never lets one out
	private static void OnLayoutApplied(object? sender, EventArgs e)
	{
		if (_settings is { } settings)
		{
			ShowLogged(AccentSettings.Read(settings, ActiveThemeKey), "theme switch");
		}
	}

	/// <summary><see cref="Show"/>, a failure logged and never thrown: the theme switch, the start and the picker go on with what was shown.</summary>
	private static void ShowLogged(AccentChoice choice, string why)
	{
		try
		{
			Show(choice, why);
		}
		catch (Exception ex)
		{
			_log?.LogError(ex, "Accent {Choice} for the {Theme} theme ({Why}) could not be shown in full", choice.Id, ActiveThemeKey, why);
		}
	}

	/// <summary>
	/// Nixie 1.14: the palette changed (Settings &gt; Appearance &gt; Palette, or a theme switch): the choice shown is built again
	/// against the palette's backgrounds (<see cref="ThemePalette.AccentBackground"/>; the theme's own palette's are the ones it
	/// always had). Raised by <see cref="PaletteTheme"/>, never throws.
	/// </summary>
	internal static void PaletteChanged(ThemePalette palette)
	{
		if (_settings is not null)
		{
			ShowLogged(Current, "palette " + palette.Id);
		}
	}

	/// <summary>Shows <paramref name="choice"/>: every accent brush recolored (or put back), then <see cref="Changed"/>.</summary>
	private static void Show(AccentChoice choice, string why)
	{
		var watch = Stopwatch.StartNew();
		Current = choice;
		// 1.14: checked against the palette's backgrounds (PaletteTheme; the theme's own palette: AccentPalette's own)
		var palette = PaletteTheme.Current;
		var (darkBackground, lightBackground) = (palette.AccentBackground(light: false), palette.AccentBackground(light: true));
		_dark = choice.Color is { } swatch ? AccentPalette.Build(swatch, light: false, darkBackground, lightBackground) : null;
		_light = choice.Color is { } swatch2 ? AccentPalette.Build(swatch2, light: true, darkBackground, lightBackground) : null;
		HasRecolored |= !choice.IsThemeOwn;

		var count = 0;
		foreach (var (dictionary, light) in new[] { (_glassDark, false), (_glassLight, true) })
		{
			foreach (var (key, role) in GlassKeys)
			{
				count += Recolor(dictionary, key, role, light);
			}
		}

		foreach (var (key, role) in ButtonKeys)
		{
			count += Recolor(_buttons, key, role, light: false);
		}

		foreach (var (brush, light, step) in _winUi)
		{
			Set(brush, PaletteFor(light) is { } p ? Step(p, step) : null, _original);
			count++;
		}

		foreach (var (stop, light, step) in _winUiStops)
		{
			if (!_originalStops.TryGetValue(stop, out var own))
			{
				own = stop.Color;
				_originalStops.Add(stop, own);
			}

			// keeping its own alpha, as a brush does; back to its own color for the theme's own
			var next = PaletteFor(light) is { } p && Step(p, step) is var c ? Color.FromArgb(own.A, c.R, c.G, c.B) : own;
			if (stop.Color != next)
			{
				stop.Color = next;
			}

			count++;
		}

		count += RecolorLayout();
		if (_artFill is { } art)
		{
			art.Color = _dark is { } d ? C(d.Fill) : _ownAccentDark;
		}

		_log?.LogInformation("Accent {Choice} for the {Theme} theme ({Why}): {Count} brushes in {Ms} ms; dark fill {DarkFill}, light fill {LightFill}",
			choice.Id, ActiveThemeKey, why, count, watch.ElapsedMilliseconds, _dark?.Fill.Hex ?? "own", _light?.Fill.Hex ?? "own");
		Changed?.Invoke(null, EventArgs.Empty);
	}

	// the active layout theme's own accent brushes (its dictionary is new at every switch): a solid brush, or each stop of a gradient
	private static int RecolorLayout()
	{
		var count = 0;
		var kept = new Dictionary<object, Color>(ReferenceEqualityComparer.Instance);
		foreach (var (dictionary, light) in LayoutSides())
		{
			foreach (var (key, dark, lightRole) in LayoutKeys)
			{
				var role = light ? lightRole : dark;
				if (role == Role.Keep || !dictionary.TryGetValue(key, out var found))
				{
					continue;
				}

				if (found is SolidColorBrush brush)
				{
					var own = OwnLayout(brush, brush.Color, kept);
					var next = LayoutColor(role, light, own);
					if (brush.Color != next)
					{
						brush.Color = next;
					}

					count++;
				}
				else if (found is GradientBrush gradient)
				{
					foreach (var stop in gradient.GradientStops)
					{
						var own = OwnLayout(stop, stop.Color, kept);
						var next = LayoutColor(role, light, own);
						if (stop.Color != next)
						{
							stop.Color = next;
						}
					}

					count++;
				}
			}
		}

		_originalLayout = kept;
		return count;
	}

	// a layout brush's (or stop's) own color: as first seen (one seen before keeps the one it had then), held in <kept>
	private static Color OwnLayout(object target, Color now, Dictionary<object, Color> kept)
	{
		if (!kept.TryGetValue(target, out var own))
		{
			own = _originalLayout.TryGetValue(target, out var before) ? before : now;
			kept.Add(target, own);
		}

		return own;
	}

	// what a layout color of <role> is for the choice shown, its own alpha kept; its own color for the theme's own
	private static Color LayoutColor(Role role, bool light, Color own)
	{
		Rgb? next = role is Role.Hue or Role.PaletteHue
			? HueColor(role, new Rgb(own.R, own.G, own.B), light, _dark?.Swatch, PaletteTheme.Current)
			: ColorFor(role, light);
		return next is { } c ? Color.FromArgb(own.A, c.R, c.G, c.B) : own;
	}

	/// <summary>
	/// 1.14.2: a <see cref="Role.Hue"/> or <see cref="Role.PaletteHue"/> color: <paramref name="own"/> (the theme's own) in
	/// <paramref name="palette"/> first for PaletteHue, then in <paramref name="swatch"/>'s hue at that luminance; null (the
	/// brush's own color) for a Hue color under the theme's own accent.
	/// </summary>
	internal static Rgb? HueColor(Role role, Rgb own, bool light, Rgb? swatch, ThemePalette palette)
	{
		var tinted = role == Role.PaletteHue && !palette.IsThemeOwn ? palette.Map(own, light) : own;
		return swatch is { } s ? AccentHue.Map(tinted, s) : role == Role.PaletteHue ? tinted : null;
	}

	/// <summary>
	/// 1.14.2 (the review's Major): the palette shown changed (PaletteTheme.Show, after its own brushes): the
	/// <see cref="Role.PaletteHue"/> brushes take it, the accent's hue built on it. UI thread; never throws.
	/// </summary>
	internal static void PaletteRepaint()
	{
		try
		{
			var count = RecolorLayout();
			_log?.LogDebug("Accent {Choice}: the palette's tint again, {Count} layout brushes", Current.Id, count);
		}
		catch (Exception ex)
		{
			_log?.LogError(ex, "Accent: the layout brushes could not take the palette shown");
		}
	}

	// 1.13 brand (found when Nixie became the default): the active layout theme's dictionary, and the copy of Cinematic's
	// Cards.xaml in the app's own resources (CinematicResources: a card's XAML is read before it joins a page, so its progress
	// bar takes that copy's brush; left out, the bars stayed the theme's own pink under every other choice)
	private static IEnumerable<(ResourceDictionary, bool Light)> LayoutSides()
	{
		if (ThemeResources.Current is { } layout)
		{
			foreach (var side in ThemeSides(layout))
			{
				yield return side;
			}
		}

		if (Application.Current?.Resources is { } resources)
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

	/// <summary>
	/// 1.13 brand: a layout theme's resources just merged into the app's own (CinematicResources, the first time a card is
	/// made): their accent brushes take the choice shown. UI thread; a failure is logged, never thrown (a card is being made).
	/// </summary>
	internal static void LayoutMerged()
	{
		try
		{
			var count = RecolorLayout();
			_log?.LogInformation("Accent {Choice}: a layout theme's resources merged into the app's, {Count} brushes", Current.Id, count);
		}
		catch (Exception ex)
		{
			_log?.LogError(ex, "Accent: a layout theme's resources merged into the app's could not take the choice shown");
		}
	}

	// a dictionary's Dark and Light theme dictionaries ("Default" serves dark), its merged ones' too
	private static IEnumerable<(ResourceDictionary, bool Light)> ThemeSides(ResourceDictionary dictionary)
	{
		foreach (var (name, light) in new[] { ("Dark", false), ("Default", false), ("Light", true) })
		{
			if (dictionary.ThemeDictionaries.TryGetValue(name, out var found) && found is ResourceDictionary side)
			{
				yield return (side, light);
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

	private static int Recolor(ResourceDictionary? dictionary, string key, Role role, bool light)
	{
		if (role == Role.Keep || dictionary is null || !dictionary.TryGetValue(key, out var found) || found is not SolidColorBrush brush)
		{
			return 0;
		}

		Set(brush, ColorFor(role, light), _original);
		return 1;
	}

	/// <summary>What <paramref name="role"/> is on a side for the choice shown; null for the theme's own.</summary>
	internal static Rgb? ColorFor(Role role, bool light)
	{
		if (PaletteFor(light) is not { } p || _dark is not { } dark)
		{
			return null;
		}

		return role switch
		{
			Role.Fill => p.Fill,
			Role.OnFill => p.OnFill,
			Role.Text => p.Text,
			Role.OnImage => p.OnImage,
			Role.OnOnImage => p.OnOnImage,
			Role.ArtFill => dark.Fill,
			Role.DeepText => light ? p.Dark2 : null,
			_ => null,
		};
	}

	/// <summary>A ramp step of a palette, in <see cref="RampKeys"/> order, then <see cref="SelectionStep"/>.</summary>
	internal static Rgb Step(AccentPalette p, int step) => step switch
	{
		0 => p.Base,
		1 => p.Light1,
		2 => p.Light2,
		3 => p.Light3,
		4 => p.Dark1,
		5 => p.Dark2,
		6 => p.Dark3,
		SelectionStep => p.Selection,
		_ => throw new ArgumentOutOfRangeException(nameof(step), step, "no step of the ramp"),
	};

	// a brush to a color, keeping its own alpha (a wash stays a wash); null: back to the color it had first (kept in <own>)
	private static void Set(SolidColorBrush brush, Rgb? color, Dictionary<SolidColorBrush, Color> own)
	{
		if (!own.TryGetValue(brush, out var original))
		{
			original = brush.Color;
			own.Add(brush, original);
		}

		var next = color is { } c ? Color.FromArgb(original.A, c.R, c.G, c.B) : original;
		if (brush.Color != next)
		{
			brush.Color = next;
		}
	}

	// WinUI's accent brushes in Styles/Accent.xaml, each matched by its color to the step of App.xaml's ramp it was given (a
	// gradient's stops each on their own; a stop in no step, such as the underline's faint rest, is not the accent and stays)
	private static void MapWinUi(ResourceDictionary resources)
	{
		_winUi.Clear();
		_winUiStops.Clear();
		foreach (var (dictionary, rampSide, light) in new[] { (_accentDark, "Dark", false), (_accentLight, "Light", true) })
		{
			if (dictionary is null || !resources.ThemeDictionaries.TryGetValue(rampSide, out var r) || r is not ResourceDictionary ramp)
			{
				continue;
			}

			var steps = RampKeys.Select(k => ramp.TryGetValue(k, out var v) && v is Color color ? color : (Color?)null).ToArray();
			var seen = new HashSet<SolidColorBrush>(ReferenceEqualityComparer.Instance);
			foreach (var entry in dictionary)
			{
				if (entry.Value is GradientBrush gradient)
				{
					var stops = 0;
					foreach (var stop in gradient.GradientStops)
					{
						var stopStep = Array.FindIndex(steps, s => s == Color.FromArgb(255, stop.Color.R, stop.Color.G, stop.Color.B));
						if (stopStep >= 0)
						{
							_winUiStops.Add((stop, light, stopStep));
							stops++;
						}
					}

					if (stops == 0)
					{
						_log?.LogWarning("Accent: WinUI's {Key} ({Side}) is a gradient with no stop on a step of the ramp; it keeps its colors", entry.Key, rampSide);
					}

					continue;
				}

				if (entry.Value is not SolidColorBrush brush || !seen.Add(brush))
				{
					continue;
				}

				var own = Color.FromArgb(255, brush.Color.R, brush.Color.G, brush.Color.B);
				var step = Array.FindIndex(steps, s => s == own);
				if (step == 0 && entry.Key is string key && SelectionKeys.Contains(key))
				{
					step = SelectionStep;
				}

				if (step >= 0)
				{
					_winUi.Add((brush, light, step));
				}
				else
				{
					_log?.LogWarning("Accent: WinUI's {Key} ({Side}) is #{R:X2}{G:X2}{B:X2}, no step of the ramp; it keeps its color",
						entry.Key, rampSide, own.R, own.G, own.B);
				}
			}
		}
	}

	private static void ReadOwnGlows()
	{
		static Color? Read(ResourceDictionary? d, string key) => d is not null && d.TryGetValue(key, out var v) && v is Color c ? c : null;
		_ownAccentDark = Read(_glassDark, "NixieAccentColor") ?? _ownAccentDark;
		_ownAccentLight = Read(_glassLight, "NixieAccentColor") ?? _ownAccentLight;
		_ownNeonDark = Read(_glassDark, "GlassNeonGlowColor") ?? _ownNeonDark;
		_ownNeonLight = Read(_glassLight, "GlassNeonGlowColor") ?? _ownNeonLight;
	}

	// the theme dictionary named <theme> of the first merged dictionary (at any depth) whose one has <marker>; never WinUI's own
	// (XamlControlsResources has the same keys as Styles/Accent.xaml, and its brushes are not the app's to change)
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

	private static Color C(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);
}
