using CommunityToolkit.WinUI;
using FluentFin.Services;
using Microsoft.UI.Xaml;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.13: a glow that is the accent (a button's focus glow and resting glow, the picked tab's glow) follows Settings &gt;
/// Appearance &gt; Accent color. The glows are composition shadows (<c>ui:Effects.Shadow</c>) with a Color, not a brush, so the
/// in-place brush change (<see cref="AccentTheme"/>) cannot reach them, and a theme dictionary's colour cannot be rewritten at
/// run time. Set on the element that carries the shadow: <c>lc:AccentGlow.Role="Accent"</c> for a glow in the accent
/// (NixieAccentColor), <c>"Neon"</c> for the outer glow (GlassNeonGlowColor: the nixie orange on dark, which stays; the accent
/// on light). It sets the shadow's colour for the element's own side (a dark island in a light window keeps dark) when the
/// element loads, whenever the accent changes, and on a theme change. Until a swatch has been shown in this run it changes nothing: the
/// theme's own glows come from their ThemeResource, as before.
/// </summary>
public static class AccentGlow
{
	public static readonly DependencyProperty RoleProperty =
		DependencyProperty.RegisterAttached("Role", typeof(string), typeof(AccentGlow), new PropertyMetadata(null, OnRoleChanged));

	public static string? GetRole(DependencyObject d) => (string?)d.GetValue(RoleProperty);

	public static void SetRole(DependencyObject d, string? value) => d.SetValue(RoleProperty, value);

	// every element with a role, held weakly (nothing static keeps a page's buttons alive, and no Unloaded is needed: WinUI
	// does not always raise it for recycled items); dead ones go at the next accent change
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, object> s_known = [];
	private static readonly List<WeakReference<FrameworkElement>> s_elements = [];
	private static bool s_following;
	private static int s_pruneAt = 512;

	private static void OnRoleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (d is not FrameworkElement element || s_known.TryGetValue(element, out _))
		{
			return;
		}

		s_known.Add(element, s_known);
		s_elements.Add(new WeakReference<FrameworkElement>(element));
		if (s_elements.Count >= s_pruneAt)
		{
			// the pages' buttons come and go: the list stays about the size of what is alive
			s_elements.RemoveAll(w => !w.TryGetTarget(out _));
			s_pruneAt = Math.Max(512, s_elements.Count * 2);
		}
		if (!s_following)
		{
			s_following = true;
			AccentTheme.Changed += OnAccentChanged;
		}

		// the element's own events: they hold nothing beyond the element's life
		element.Loaded += OnLoaded;
		element.ActualThemeChanged += OnThemeChanged;
		if (element.IsLoaded)
		{
			Apply(element);
		}
	}

	private static void OnLoaded(object sender, RoutedEventArgs e) => Apply((FrameworkElement)sender);

	private static void OnThemeChanged(FrameworkElement sender, object args) => Apply(sender);

	// the accent changed: every element still alive (loaded or not: one not loaded is coloured now and again when it loads)
	private static void OnAccentChanged(object? sender, EventArgs e)
	{
		s_elements.RemoveAll(w => !w.TryGetTarget(out _));
		foreach (var weak in s_elements.ToArray())
		{
			if (weak.TryGetTarget(out var element))
			{
				Apply(element);
			}
		}
	}

	/// <summary>The colour <paramref name="role"/> takes on a side, null for an unknown role.</summary>
	public static Windows.UI.Color? ColorFor(string? role, bool light) => role switch
	{
		"Accent" => AccentTheme.GlowColor(neon: false, light),
		"Neon" => AccentTheme.GlowColor(neon: true, light),
		_ => null,
	};

	/// <summary>Sets the element's shadow to its role's colour (when a swatch has been shown in this run).</summary>
	internal static void Apply(FrameworkElement element)
	{
		if (!AccentTheme.HasRecoloured || GlassMode.IsHighContrast)
		{
			return;
		}

		try
		{
			if (Effects.GetShadow(element) is { } shadow && ColorFor(GetRole(element), element.ActualTheme == ElementTheme.Light) is { } color && shadow.Color != color)
			{
				shadow.Color = color;
			}
		}
		catch (Exception)
		{
			// a shadow torn down with its element: nothing to colour
		}
	}
}
