using FluentFin.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentFin.Services;

/// <summary>
/// The window's chrome is ONE fixed palette (1.1.4: the desert sunset): calm deep plum glass from the sunset's maroon end (pale
/// peach glass in the light theme) with a hot-pink accent (crimson in the light theme). The title being shown does not recolour any
/// panel or button; its hue only tints the ambient backdrop, faintly (<see cref="TitleTint"/>). This applies
/// <see cref="NixiePalette"/> (default hue) to the shared brushes of Glass.xaml, in place, and again when <see cref="GlassMode"/>
/// changes (Solid gets the opaque 7:1 ladder). While the window is in the background (<see cref="GlassActivity"/>) the light edge
/// and the inner glow dim. UI thread only.
/// </summary>
public static class NixieTheme
{
	/// <summary>The page backdrop's dim: what the scrim keeps of the artwork (1 - the ceiling the contrast check assumes).</summary>
	public static double DimAlpha => 1 - NixiePalette.BackdropCeiling;

	private static ResourceDictionary? _dark;
	private static ResourceDictionary? _light;

	public static void Attach()
	{
		_dark = FindTheme(Application.Current.Resources, "Dark");
		_light = FindTheme(Application.Current.Resources, "Light");
		var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
		GlassMode.Changed += (_, _) =>
		{
			if (queue.HasThreadAccess)
			{
				Refresh();
			}
			else
			{
				queue.TryEnqueue(Refresh);
			}
		};
		GlassActivity.Changed += (_, _) => ApplyEdge(GlassActivity.EdgeLevel(GlassActivity.IsActive));
		Refresh();
	}

	/// <summary>The brushes that dim with the window: the light edge and the inner glow (their stops' colours as Glass.xaml has them).</summary>
	internal static readonly string[] EdgeKeys = ["GlassStrokeBrush", "GlassGlowBrush"];

	private static readonly Dictionary<GradientStop, Color> _edgeStops = [];

	/// <summary>
	/// Nixie 1.14: what every color written here goes through: the palette shown (<see cref="PaletteTheme.Map(Color, bool)"/>, by side, set by
	/// PaletteTheme.Attach); as it is until then.
	/// </summary>
	internal static Func<Color, bool, Color> Map { get; set; } = (c, _) => c;

	/// <summary>The edge's level now (1 while the window is active).</summary>
	private static double _edgeLevel = 1;

	/// <summary>Nixie 1.14: everything written here again, in the palette shown (a palette pick, a theme switch, a Glass change).</summary>
	public static void Repaint()
	{
		if (_dark is null && _light is null)
		{
			return;
		}

		Refresh();
		ApplyEdge(_edgeLevel);
	}

	/// <summary>Scale the alpha of the light edge and the glow, in both themes (1: as designed).</summary>
	public static void ApplyEdge(double level)
	{
		_edgeLevel = level;
		foreach (var d in new[] { _dark, _light })
		{
			if (d is null)
			{
				continue;
			}

			foreach (var key in EdgeKeys)
			{
				if (!d.TryGetValue(key, out var found) || found is not LinearGradientBrush brush)
				{
					continue;
				}

				foreach (var stop in brush.GradientStops)
				{
					if (!_edgeStops.TryGetValue(stop, out var original))
					{
						original = stop.Color;
						_edgeStops[stop] = original;
					}

					stop.Color = Scaled(Map(original, d == _light), level); // 1.14: the edge's tint in the palette
				}
			}
		}
	}

	/// <summary>A colour with its alpha scaled by <paramref name="level"/> (0..1).</summary>
	public static Color Scaled(Color color, double level) =>
		Color.FromArgb((byte)Math.Round(color.A * Math.Clamp(level, 0, 1)), color.R, color.G, color.B);

	public static void Refresh()
	{
		var solid = GlassMode.Current == GlassModeKind.Solid;
		Apply(NixiePalette.Build(NixiePalette.DefaultHue, solid));
		Apply(NixiePalette.Build(NixiePalette.DefaultHue, solid, light: true));
	}

	private static ResourceDictionary? FindTheme(ResourceDictionary resources, string theme)
	{
		foreach (var merged in resources.MergedDictionaries)
		{
			if (merged.ThemeDictionaries.TryGetValue(theme, out var found) && found is ResourceDictionary d && d.ContainsKey("GlassPanelSolidBrush"))
			{
				return d;
			}

			if (FindTheme(merged, theme) is { } nested)
			{
				return nested;
			}
		}

		return null;
	}

	/// <summary>How much of what is behind a menu or a tooltip the overlay tint lets through (0xE6: 10 %), outside Solid.</summary>
	public const byte OverlayAlpha = 0xE6;

	/// <summary>
	/// The overlay tint of menus and tooltips (GlassOverlayBrush): the palette's container colour, translucent over the menu's own
	/// system backdrop, opaque in Solid. In Solid, GlassTheme has put GlassOverlaySolidBrush under that key, and it stays opaque.
	/// </summary>
	public static Color OverlayColor(NixiePalette p) => C(p.ContainerHigh, p.Light, p.Solid ? (byte)255 : OverlayAlpha);

	/// <summary>
	/// An acrylic panel's FallbackColor: nearly opaque glass, and fully opaque in Solid, where the acrylic draws only this
	/// colour (GlassTheme sets AlwaysUseFallback: Nixie 1.3.0, the brush changed in place rather than replaced).
	/// </summary>
	internal static Color FallbackFor(Color color, byte glassAlpha, bool solid) => Color.FromArgb(solid ? (byte)255 : glassAlpha, color.R, color.G, color.B);

	// 1.14: in the palette shown (Map), on the side the palette of the glass is for
	private static Color C(Rgb c, bool light, byte alpha = 255) => Map(Color.FromArgb(alpha, c.R, c.G, c.B), light);

	/// <summary>Nixie 1.14: the title bar's own tint and Solid stand-in as Glass.xaml has them, per side (read once), for the palette to recolor.</summary>
	private static readonly Dictionary<(bool Light, string Key), Color> _titleBar = [];

	private static void Apply(NixiePalette p)
	{
		if ((p.Light ? _light : _dark) is not { } d)
		{
			return;
		}

		void Solid(string key, Color color)
		{
			if (d.TryGetValue(key, out var found) && found is SolidColorBrush brush)
			{
				brush.Color = color;
			}
		}

		Solid("GlassPanelSolidBrush", C(p.GlassTint, p.Light));
		Solid("GlassPanelStrongSolidBrush", C(p.ContainerHigh, p.Light));
		Solid("GlassOverlaySolidBrush", C(p.ContainerHigh, p.Light));
		Solid("GlassOverlayBrush", OverlayColor(p));
		// 1.13: the accent brushes are AccentTheme's (Settings > Appearance > Accent color): rewriting them here at a Glass change
		// put the theme's own color back over a chosen swatch. Glass.xaml has the palette's accent (NixiePalette.AccentDark,
		// AccentLight) as their colors.
		Solid("NixieDeepBrush", C(p.Background, p.Light));
		Solid("GlassTextPrimaryBrush", C(p.OnSurface, p.Light));
		Solid("GlassTextSecondaryBrush", C(p.Muted, p.Light));
		Solid("GlassAmbientDimBrush", C(p.Background, p.Light, (byte)Math.Round(DimAlpha * 255)));

		var tint = C(p.GlassTint, p.Light);
		if (d.TryGetValue("GlassPanelBrush", out var panel) && panel is AcrylicBrush acrylic)
		{
			acrylic.TintColor = tint;
			acrylic.TintOpacity = Math.Clamp(p.TintAlpha - 0.2, 0.2, 0.9);
			acrylic.FallbackColor = FallbackFor(tint, 0xF0, p.Solid);
		}

		if (d.TryGetValue("GlassPanelStrongBrush", out var strong) && strong is AcrylicBrush strongAcrylic)
		{
			var high = C(p.ContainerHigh, p.Light);
			strongAcrylic.TintColor = high;
			strongAcrylic.TintOpacity = Math.Clamp(p.TintAlpha - 0.05, 0.4, 0.95);
			strongAcrylic.FallbackColor = FallbackFor(high, 0xF5, p.Solid);
		}

		if (d.TryGetValue("GlassImageScrimBrush", out var scrim) && scrim is LinearGradientBrush gradient && gradient.GradientStops.Count >= 3)
		{
			var deep = C(p.Background, p.Light);
			gradient.GradientStops[0].Color = Color.FromArgb(0, deep.R, deep.G, deep.B);
			gradient.GradientStops[1].Color = Color.FromArgb(0x66, deep.R, deep.G, deep.B);
			gradient.GradientStops[2].Color = Color.FromArgb(0xF2, deep.R, deep.G, deep.B);
		}

		// 1.14: the title bar's glass, never written here before: its own tint (Glass.xaml's) in the palette, its Solid stand-in
		// too, and its fallback as the panels' (opaque in Solid, where GlassTheme draws only the fallback)
		if (d.TryGetValue("GlassTitleBarSolidBrush", out var barSolid) && barSolid is SolidColorBrush barStandIn)
		{
			barStandIn.Color = Map(Own(p.Light, "GlassTitleBarSolidBrush", barStandIn.Color), p.Light);
		}

		if (d.TryGetValue("GlassTitleBarBrush", out var bar) && bar is AcrylicBrush barAcrylic)
		{
			var barTint = Map(Own(p.Light, "GlassTitleBarBrush", barAcrylic.TintColor), p.Light);
			barAcrylic.TintColor = barTint;
			barAcrylic.FallbackColor = FallbackFor(barTint, 0xF0, p.Solid);
		}
	}

	// a title bar color as Glass.xaml has it (the first one seen)
	private static Color Own(bool light, string key, Color now)
	{
		if (!_titleBar.TryGetValue((light, key), out var own))
		{
			own = now;
			_titleBar[(light, key)] = own;
		}

		return own;
	}
}
