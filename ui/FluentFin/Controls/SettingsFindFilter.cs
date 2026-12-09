using CommunityToolkit.WinUI.Controls;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.13 (qol #14): narrows Settings to what "Find a setting" names. Each setting (a SettingsCard, a SettingsExpander, or a block
/// with no card in it, as the theme tiles) shows when its words have every word typed (SettingsFind.Matches), or when its group's title,
/// or a heading over it, does; a group or a panel (a page's own panels too, as Updates, and any a later stream adds) shows when something
/// in it does. Only what was shown is hidden, and only that is shown again (a card a switch keeps hidden stays hidden).
/// </summary>
public sealed class SettingsFindFilter(Panel groups)
{
	private readonly List<UIElement> _hidden = [];

	/// <summary>Shows what matches <paramref name="query"/>; how many settings show (all of them for an empty box).</summary>
	public int Apply(string? query)
	{
		foreach (var element in _hidden)
		{
			element.Visibility = Visibility.Visible;
		}

		_hidden.Clear();
		var words = SettingsFind.Words(query);
		var count = 0;
		foreach (var group in groups.Children.OfType<FrameworkElement>())
		{
			count += Narrow(group, words, inherited: false);
		}

		return count;
	}

	// how many settings show in the element (0: hidden)
	private int Narrow(FrameworkElement element, IReadOnlyList<string> words, bool inherited)
	{
		if (element.Visibility != Visibility.Visible)
		{
			return 0; // kept hidden by the page (a switch, a sign-in kind): not ours to show
		}

		var children = Children(element);
		if (element is SettingsCard or SettingsExpander || !children.Any(HasSetting))
		{
			var shows = inherited || SettingsFind.Matches(words, TextOf(element));
			return Hide(element, shows) ? 1 : 0;
		}

		// a group or panel: its headings and sentences (texts) say what's under them; the settings under them each on their own, and a
		// block with no card in it (the theme tiles) as one setting
		var headed = inherited || children.OfType<TextBlock>().Any(c => SettingsFind.Matches(words, c.Text));
		var count = 0;
		foreach (var child in children.Where(c => c is not TextBlock && c.Visibility == Visibility.Visible))
		{
			count += HasSetting(child) ? Narrow(child, words, headed) : Hide(child, headed || SettingsFind.Matches(words, TextOf(child))) ? 1 : 0;
		}

		foreach (var text in children.OfType<TextBlock>())
		{
			Hide(text, count > 0);
		}

		Hide(element, count > 0);
		return count;
	}

	// shows or hides; true when shown
	private bool Hide(UIElement element, bool shows)
	{
		if (!shows && element.Visibility == Visibility.Visible)
		{
			element.Visibility = Visibility.Collapsed;
			_hidden.Add(element);
		}

		return shows;
	}

	private static bool HasSetting(FrameworkElement element) =>
		element is SettingsCard or SettingsExpander || Children(element).Any(HasSetting);

	/// <summary>The element's own parts: a panel's children, a user control's content, a border's child.</summary>
	private static IReadOnlyList<FrameworkElement> Children(FrameworkElement element) => element switch
	{
		SettingsCard or SettingsExpander => [],
		Panel panel => [.. panel.Children.OfType<FrameworkElement>()],
		UserControl { Content: FrameworkElement content } => [content],
		Border { Child: FrameworkElement child } => [child],
		ContentControl { Content: FrameworkElement content } and not Button => [content],
		_ => [],
	};

	/// <summary>Everything the element says: its texts, its controls' names, a card's title and sentence (an expander's inner cards too).</summary>
	internal static string TextOf(DependencyObject element)
	{
		var parts = new List<string>();
		void Add(object? value)
		{
			switch (value)
			{
				case string text when text.Length > 0:
					parts.Add(text);
					break;
				case TextBlock block:
					parts.Add(block.Text);
					break;
				case SettingsCard card:
					Add(card.Header);
					Add(card.Description);
					break;
			}
		}

		void Walk(DependencyObject node)
		{
			switch (node)
			{
				case SettingsCard card:
					Add(card.Header);
					Add(card.Description);
					break;
				case SettingsExpander expander:
					Add(expander.Header);
					Add(expander.Description);
					foreach (var item in expander.Items ?? [])
					{
						Add(item);
					}

					break;
				case TextBlock block:
					Add(block.Text);
					break;
			}

			if (node is UIElement ui && AutomationProperties.GetName(ui) is { Length: > 0 } name)
			{
				parts.Add(name);
			}

			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
			{
				Walk(VisualTreeHelper.GetChild(node, i));
			}
		}

		Walk(element);
		return string.Join(" · ", parts);
	}
}
