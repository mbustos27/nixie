using CommunityToolkit.WinUI.Controls;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.13 (qol #14): narrows Settings to what "Find a setting" names. Each setting (a SettingsCard, a SettingsExpander, or a block
/// with no card in it, as the theme tiles) shows when its words have every word typed (SettingsFind.Matches), or when its group's title,
/// or a heading over it, does; a group or a panel (a page's own panels too, as Updates, and any a later stream adds) shows when something
/// in it does. Only what was shown is hidden, and only that is shown again (a card a switch keeps hidden stays hidden).
/// <para>
/// The review of the qol stream (Minor 2): the find's hiding and the page's own were one value, so they fought. "player" typed, Windows
/// Media Player picked, the box emptied: the mpv cards the find had hidden came back (the page's hiding them set the value they had, so
/// nothing told the find). And a panel the page shows late (the playback preferences, once loaded) showed unfiltered, over "No settings
/// match". Now the find hides by holding the value over the page's (an animation's hold, <see cref="Hold"/>): what the page says stays
/// the page's own value underneath (GetAnimationBaseValue), what the find lets go of shows as the page says now, and a setting the
/// page shows or hides while words are in the box narrows again (<see cref="PageChanged"/>).
/// </para>
/// </summary>
public sealed class SettingsFindFilter(Panel groups)
{
	/// <summary>What the find holds hidden now.</summary>
	private readonly HashSet<UIElement> _hidden = [];

	/// <summary>Each element's hold (made once, started and stopped).</summary>
	private readonly Dictionary<UIElement, Storyboard> _holds = [];

	/// <summary>What the page last said of each element looked at (its own Visibility, under the find's hold).</summary>
	private readonly Dictionary<UIElement, Visibility> _pageSaid = [];

	private bool _changePending;

	/// <summary>The page showed or hid a setting itself (once for a batch, after it): the words in the box narrow it again.</summary>
	public event EventHandler? PageChanged;

	/// <summary>Shows what matches <paramref name="query"/>; how many settings show (all of them for an empty box).</summary>
	public int Apply(string? query)
	{
		var words = SettingsFind.Words(query);
		var hide = new HashSet<UIElement>();
		var count = 0;
		foreach (var group in groups.Children.OfType<FrameworkElement>())
		{
			count += Narrow(group, words, inherited: false, hide);
		}

		foreach (var element in _hidden.Where(e => !hide.Contains(e)).ToList())
		{
			Hold(element).Stop(); // shown as the page says now
			_hidden.Remove(element);
		}

		foreach (var element in hide)
		{
			if (_hidden.Add(element))
			{
				Hold(element).Begin();
			}
		}

		if (words.Count == 0)
		{
			// the box is empty (Esc, or the page left): every list the find opened is shut, also one the page hid meanwhile
			foreach (var expander in _lists.Emptied())
			{
				Set(expander, open: false);
			}
		}
		return count;
	}

	// how many settings show in the element (0: hidden)
	// (rowWords: for a card a list made from a row, the row's own words, SettingsFind.RowWords: what the card says only once open)
	private int Narrow(FrameworkElement element, IReadOnlyList<string> words, bool inherited, HashSet<UIElement> hide, string? rowWords = null)
	{
		Watch(element);
		if (!PageShows(element))
		{
			return 0; // kept hidden by the page (a switch, a sign-in kind, still loading): not ours to show
		}

		if (element is ItemsRepeater repeater && IsRowList(repeater))
		{
			return NarrowRows(repeater, words, inherited, hide);
		}

		var children = Children(element);
		if (element is SettingsCard or SettingsExpander || !children.Any(HasSetting))
		{
			var says = rowWords is null ? TextOf(element) : $"{TextOf(element)} · {rowWords}";
			var shows = inherited || SettingsFind.Matches(words, says);
			if (element is SettingsExpander expander)
			{
				// Nixie 1.23 (settings pass): found by what is inside it (a row, "What is sent"), not by its own title: it opens, so the
				// setting typed is on screen, and shuts again when the words go (SettingsFind.FoundInside, SettingsFindLists)
				Open(expander, !inherited && SettingsFind.FoundInside(words, $"{expander.Header as string} · {expander.Description as string}", says));
			}

			return Hide(element, shows, hide) ? 1 : 0;
		}

		// a group or panel: its headings say what's under them; the settings under them each on their own, and a block with no card
		// in it (the theme tiles) as one setting. Nixie 1.23 (the settings pass's review, m2): only a heading (a text with a heading
		// level) stands for the whole group. A sentence under it did too, so a word of Skipping's note ("credits", "ads", "show",
		// "next video") showed all six skip settings, and one of Audio and subtitles' note every card under it
		var headed = inherited || children.OfType<TextBlock>().Any(c => IsHeading(c) && SettingsFind.Matches(words, c.Text));
		var count = 0;
		foreach (var child in children.Where(c => c is not TextBlock))
		{
			if (!PageShows(child))
			{
				Watch(child); // the page may show it later
				continue;
			}

			count += HasSetting(child) ? Narrow(child, words, headed, hide) : Hide(child, headed || SettingsFind.Matches(words, TextOf(child)), hide) ? 1 : 0;
		}

		foreach (var text in children.OfType<TextBlock>())
		{
			Hide(text, count > 0, hide);
		}

		Hide(element, count > 0, hide);
		return count;
	}

	/// <summary>The lists made from data whose cards are watched for (<see cref="NarrowRows"/>).</summary>
	private readonly HashSet<ItemsRepeater> _rowLists = [];

	// Nixie 1.23 (the settings pass's review, M1): a list of cards made from data (the saved servers). It was one block to the find:
	// a sign-in's name showed every server, all shut. Now each card it has made is a setting of its own (found by a sign-in inside,
	// it opens), and the list shows by its data, since it makes its cards only once it is in view: a card made later narrows again
	private int NarrowRows(ItemsRepeater repeater, IReadOnlyList<string> words, bool inherited, HashSet<UIElement> hide)
	{
		if (_rowLists.Add(repeater))
		{
			repeater.ElementPrepared += (_, _) => Changed();
		}

		var rows = repeater.ItemsSourceView is { } view ? Enumerable.Range(0, view.Count).Select(view.GetAt).ToList() : [];
		var found = rows.Count(row => inherited || SettingsFind.Matches(words, SettingsFind.RowWords(row)));
		foreach (var card in Realized(repeater))
		{
			// the second review's Minor: a card shows by its row's words, as the list does. Its own text is less while it is shut
			// (its Remove card and buttons are made when it opens), so "remove server" counted the row and then hid its card
			var index = repeater.GetElementIndex(card);
			Narrow(card, words, inherited, hide, index >= 0 && index < rows.Count ? SettingsFind.RowWords(rows[index]) : null);
		}

		Hide(repeater, found > 0, hide);
		return found;
	}

	// a list whose rows the find knows the words of (the saved servers); any other is a block as before
	private static bool IsRowList(ItemsRepeater repeater) =>
		repeater.ItemsSourceView is { Count: > 0 } view && SettingsFind.RowWords(view.GetAt(0)) is not null;

	private static IEnumerable<FrameworkElement> Realized(ItemsRepeater repeater) =>
		Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(repeater)).Select(i => VisualTreeHelper.GetChild(repeater, i)).OfType<FrameworkElement>();

	/// <summary>Which lists the find opened and may shut, and which the person shut themselves (the review's m1).</summary>
	private readonly SettingsFindLists<SettingsExpander> _lists = new();

	/// <summary>The lists whose shutting is listened to.</summary>
	private readonly HashSet<SettingsExpander> _heard = [];

	/// <summary>The find itself is opening or shutting a list (not the person).</summary>
	private bool _setting;

	/// <summary>
	/// Whether the find itself is opening or shutting a list right now, for a list's own Expanded handler: one that reads its rows
	/// from the mpv player when opened does so for the person's hand only (the second review: a word typed started the backend).
	/// </summary>
	public bool IsSetting => _setting;

	private void Open(SettingsExpander expander, bool wanted)
	{
		if (_heard.Add(expander))
		{
			expander.Collapsed += (sender, _) =>
			{
				if (!_setting)
				{
					_lists.PersonShut((SettingsExpander)sender!); // theirs now: not opened again while the words stay
				}
			};
		}

		if (_lists.Decide(expander, wanted, expander.IsExpanded) is { } open)
		{
			Set(expander, open);
		}
	}

	private void Set(SettingsExpander expander, bool open)
	{
		_setting = true;
		try
		{
			expander.IsExpanded = open;
		}
		finally
		{
			_setting = false;
		}
	}

	private static bool IsHeading(TextBlock text) => AutomationProperties.GetHeadingLevel(text) != Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.None;

	// shows or hides (only what the page shows is the find's to hide); true when shown
	private static bool Hide(UIElement element, bool shows, HashSet<UIElement> hide)
	{
		if (!shows && PageShows(element))
		{
			hide.Add(element);
		}

		return shows;
	}

	/// <summary>Whether the page shows the element: its own value, under any hold of the find's.</summary>
	private static bool PageShows(UIElement element) => PageSays(element) == Visibility.Visible;

	private static Visibility PageSays(UIElement element) =>
		element.GetAnimationBaseValue(UIElement.VisibilityProperty) is Visibility visibility ? visibility : element.Visibility;

	/// <summary>The find's hiding of an element: held over the page's own value, which it never changes.</summary>
	private Storyboard Hold(UIElement element)
	{
		if (!_holds.TryGetValue(element, out var hold))
		{
			var hidden = new ObjectAnimationUsingKeyFrames();
			hidden.KeyFrames.Add(new DiscreteObjectKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = Visibility.Collapsed });
			Storyboard.SetTarget(hidden, element);
			Storyboard.SetTargetProperty(hidden, nameof(UIElement.Visibility));
			hold = new Storyboard();
			hold.Children.Add(hidden); // held until stopped (FillBehavior.HoldEnd)
			_holds[element] = hold;
		}

		return hold;
	}

	// the page's own showing or hiding of an element looked at (a hold's start or end isn't: the page's value is as it was)
	private void Watch(UIElement element)
	{
		if (_pageSaid.ContainsKey(element))
		{
			return;
		}

		_pageSaid[element] = PageSays(element);
		element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (sender, _) =>
		{
			var now = PageSays((UIElement)sender);
			if (_pageSaid.TryGetValue((UIElement)sender, out var was) && was == now)
			{
				return;
			}

			_pageSaid[(UIElement)sender] = now;
			Changed();
		});
	}

	/// <summary>The page changed what there is to find (a setting shown or hidden, a list's rows read): once for a batch, after it.</summary>
	public void Changed()
	{
		if (!_changePending)
		{
			_changePending = true; // after the page's other changes of the same moment
			groups.DispatcherQueue.TryEnqueue(() =>
			{
				_changePending = false;
				PageChanged?.Invoke(this, EventArgs.Empty);
			});
		}
	}

	/// <summary>Whether the page itself shows the element (under any hold of the find's).</summary>
	public static bool ShownByPage(UIElement element) => PageShows(element);

	private static bool HasSetting(FrameworkElement element) =>
		element is SettingsCard or SettingsExpander || (element is ItemsRepeater repeater && IsRowList(repeater)) || Children(element).Any(HasSetting);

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

					// Nixie 1.23 (settings pass): and the rows it makes from a list (the Collections switches, the skip rules, a server's sign-ins)
					foreach (var row in expander.ItemsSource as System.Collections.IEnumerable ?? Array.Empty<object>())
					{
						Add(SettingsFind.RowWords(row));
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
