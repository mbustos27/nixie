using System.Runtime.CompilerServices;
using FluentFin.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.14 (the stale shared page): a theme switch leaves a shared page that is showing as it is (NavigationService.PlanReload:
/// no theme view, no reload, so its scroll and focus stay), but it was dressed by the outgoing theme: its ground
/// (PageGroundBrush), its title's style (PageHeaderStyle) and case (PageGrid.Title), its gutter (PageGrid) came from the dictionary
/// ThemeResources keeps behind the new one, which no palette recolors. Settings switched from Drive-in to Classic kept Drive-in's
/// maroon ground and spaced capitals, and a palette picked right under Theme changed nothing on it. On
/// <see cref="ThemeResources.Applied"/> the page shown takes the new theme's dress in place: every brush and style it holds that
/// is the outgoing theme's (or the shared default) for one of <see cref="BrushKeys"/> or <see cref="StyleKeys"/> is swapped for the
/// new theme's, its title is cased again, its page grid laid again. An element given a brush here reads its key again on a Light
/// or Dark change (the {ThemeResource} its XAML had is gone once a value is set). UI thread.
/// </summary>
public static class SharedPageDress
{
	/// <summary>The brushes a shared page takes from the layout theme by key.</summary>
	internal static readonly string[] BrushKeys = ["PageGroundBrush", "PageTitleFrameForeground"];

	/// <summary>The styles a shared page takes from the layout theme by key.</summary>
	internal static readonly string[] StyleKeys = ["PageHeaderStyle", "PageTitleFrameStyle", "LibrariesGroupHeadingStyle", "CollectionStandfirstStyle", "LibraryPresetChipStyle",
		"FriendsPageTitleStyle", "FriendsStageStyle", "FriendsHeroStyle", "FriendsBoardStyle", "FriendsNameStyle", "FriendsTitleStyle", "FriendsKickerStyle", "FriendsLineStyle", "FriendsChoiceStyle"];

	private static readonly DependencyProperty[] s_brushProperties =
	[
		Control.BackgroundProperty, Panel.BackgroundProperty, Border.BackgroundProperty, Control.ForegroundProperty, TextBlock.ForegroundProperty,
	];

	// the elements given a brush here, each property with its key (read again on a Light or Dark change, and at the next switch)
	private static readonly ConditionalWeakTable<FrameworkElement, Dictionary<DependencyProperty, string>> s_taken = [];

	/// <summary>The page the frame shows, when it stays through the switch (a shared page, not the player): dressed again.</summary>
	internal static void OnApplied(object? sender, EventArgs e)
	{
		try
		{
			// only the page the switch keeps (a themed page is shown again in the new theme's view right after)
			if (App.GetService<Contracts.Services.INavigationService>() is NavigationService navigation && navigation.PageKeptThroughSwitch() is { } page)
			{
				Refresh(page, ThemeResources.Outgoing);
			}
		}
		catch (Exception)
		{
			// raised inside ThemeResources.Show, before the page reload (see AccentTheme): never let a throw out
		}
	}

	/// <summary>Dresses <paramref name="page"/> in the active theme in place; the number of values changed.</summary>
	public static int Refresh(Page page, ResourceDictionary? outgoing)
	{
		var keys = BrushKeys.Concat(StyleKeys).ToArray();
		var old = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
		foreach (var key in keys)
		{
			if (outgoing is not null)
			{
				foreach (var side in Sides)
				{
					if (FindSide(outgoing, key, side) is { } value)
					{
						old.TryAdd(value, key);
					}
				}
			}

			foreach (var side in Sides)
			{
				if (FindShared(key, side) is { } shared)
				{
					old.TryAdd(shared, key);
				}
			}
		}

		var changed = 0;
		foreach (var element in Tree(page).ToList())
		{
			if (element.Style is { } style && old.TryGetValue(style, out var styleKey) && Resolve(styleKey, element.ActualTheme) is Style next
				&& !ReferenceEquals(next, style) && (next.TargetType is null || next.TargetType.IsAssignableFrom(element.GetType())))
			{
				element.Style = next;
				changed++;
				if (styleKey == "PageHeaderStyle" && element is TextBlock title && AutomationProperties.GetName(title) is { Length: > 0 } name
					&& (title.Text == name || title.Text == name.ToUpper(System.Globalization.CultureInfo.CurrentCulture)))
				{
					title.Text = PageGrid.Title(name);
				}
			}

			s_taken.TryGetValue(element, out var taken);
			foreach (var property in s_brushProperties)
			{
				if (!Owns(element, property))
				{
					continue;
				}

				string? key = null;
				if (taken is not null && taken.TryGetValue(property, out var had))
				{
					key = had;
				}
				else if (element.GetValue(property) is Brush brush && old.TryGetValue(brush, out var found) && BrushKeys.Contains(found))
				{
					key = found;
				}

				if (key is not null && Resolve(key, element.ActualTheme) is Brush nextBrush)
				{
					if (!ReferenceEquals(element.GetValue(property), nextBrush))
					{
						element.SetValue(property, nextBrush);
						changed++;
					}

					Take(element, property, key);
				}
			}

			if (PageGrid.GetApply(element))
			{
				PageGrid.Update(element);
			}
		}

		return changed;
	}

	private static readonly string[] Sides = ["Dark", "Light", "HighContrast"];

	// the side's name of a theme dictionary for an element's theme (high contrast: Windows' own)
	private static string SideOf(ElementTheme theme)
	{
		var high = false;
		try
		{
			high = GlassMode.IsHighContrast;
		}
		catch (Exception)
		{
		}

		return high ? "HighContrast" : theme == ElementTheme.Light ? "Light" : "Dark";
	}

	/// <summary>The value of <paramref name="key"/> an element in <paramref name="theme"/> gets now: the active layout theme's, else the shared default.</summary>
	internal static object? Resolve(string key, ElementTheme theme)
	{
		var side = SideOf(theme);
		return (ThemeResources.Current is { } layout ? FindSide(layout, key, side) : null) ?? FindShared(key, side);
	}

	// <key> in <dictionary> for a side: its theme dictionary of that side (Default for Dark), its own keys, its merged ones (last first)
	private static object? FindSide(ResourceDictionary dictionary, string key, string side)
	{
		foreach (var name in side == "Dark" ? new[] { "Dark", "Default" } : [side])
		{
			if (dictionary.ThemeDictionaries.TryGetValue(name, out var found) && found is ResourceDictionary themed && FindSide(themed, key, side) is { } value)
			{
				return value;
			}
		}

		if (dictionary.TryGetValue(key, out var own))
		{
			return own;
		}

		for (var i = dictionary.MergedDictionaries.Count - 1; i >= 0; i--)
		{
			if (FindSide(dictionary.MergedDictionaries[i], key, side) is { } merged)
			{
				return merged;
			}
		}

		return null;
	}

	// <key> in the app's own dictionaries (PageGrid.xaml's Transparent ground), never the layout theme's slot nor the one kept behind it
	private static object? FindShared(string key, string side)
	{
		if (Application.Current?.Resources is not { } resources)
		{
			return null;
		}

		for (var i = resources.MergedDictionaries.Count - 1; i >= 0; i--)
		{
			var dictionary = resources.MergedDictionaries[i];
			if (dictionary is Themes.LayoutThemeSlot || ThemeResources.IsBehind(dictionary))
			{
				continue;
			}

			if (FindSide(dictionary, key, side) is { } value)
			{
				return value;
			}
		}

		return null;
	}

	private static bool Owns(FrameworkElement element, DependencyProperty property) =>
		property == Control.BackgroundProperty || property == Control.ForegroundProperty ? element is Control
		: property == Panel.BackgroundProperty ? element is Panel
		: property == Border.BackgroundProperty ? element is Border
		: element is TextBlock;

	private static void Take(FrameworkElement element, DependencyProperty property, string key)
	{
		if (!s_taken.TryGetValue(element, out var map))
		{
			map = [];
			s_taken.Add(element, map);
			element.ActualThemeChanged += OnSideChanged;
		}

		map[property] = key;
	}

	private static void OnSideChanged(FrameworkElement element, object args)
	{
		if (s_taken.TryGetValue(element, out var map))
		{
			foreach (var (property, key) in map)
			{
				if (Resolve(key, element.ActualTheme) is Brush brush)
				{
					element.SetValue(property, brush);
				}
			}
		}
	}

	// the page and every element under it
	private static IEnumerable<FrameworkElement> Tree(DependencyObject root)
	{
		var stack = new Stack<DependencyObject>();
		stack.Push(root);
		while (stack.Count > 0)
		{
			var node = stack.Pop();
			if (node is FrameworkElement element)
			{
				yield return element;
			}

			var count = VisualTreeHelper.GetChildrenCount(node);
			for (var i = 0; i < count; i++)
			{
				stack.Push(VisualTreeHelper.GetChild(node, i));
			}
		}
	}
}
