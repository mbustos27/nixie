using FluentFin.Core.Accessibility;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.UI.Core;

/// <summary>
/// Nixie 1.22 (accessibility audit, FR-1 and its twenty siblings): the one way a change on screen is said to Narrator.
/// <c>AutomationProperties.LiveSetting</c> alone says nothing in WinUI: the app must raise the event when the content changes
/// (Microsoft's sample: "a LiveRegionChanged event must be raised in code-behind"; WinUI's TextBlock raises none itself).
/// In XAML, beside the LiveSetting: <c>uic:Live.Says="True"</c>. In code: <see cref="Watch"/>. Either way the line is said once
/// per change (<see cref="SpokenOnce"/>), politely or assertively as its own LiveSetting says. <see cref="Say"/> is for news
/// that has no line of its own. A line that some code already announces must not get this as well: it would be said twice.
/// </summary>
public static class Live
{
	/// <summary>On a TextBlock with a LiveSetting: its changes are said (see <see cref="Watch"/>).</summary>
	public static readonly DependencyProperty SaysProperty = DependencyProperty.RegisterAttached(
		"Says", typeof(bool), typeof(Live), new PropertyMetadata(false, (d, e) =>
		{
			if (e.NewValue is true && d is TextBlock line)
			{
				Watch(line);
			}
		}));

	public static bool GetSays(DependencyObject element) => (bool)element.GetValue(SaysProperty);

	public static void SetSays(DependencyObject element, bool value) => element.SetValue(SaysProperty, value);

	// a line is watched once, however it was asked for
	private static readonly DependencyProperty WatchedProperty = DependencyProperty.RegisterAttached("Watched", typeof(bool), typeof(Live), new PropertyMetadata(false));

	/// <summary>
	/// Each of these lines is said when what it shows changes: its text, or its coming into view with text. Not what it shows
	/// as its page or window opens (Narrator reads that itself), and never the same words twice in a row. A line without a
	/// LiveSetting is made polite.
	/// </summary>
	public static void Watch(params TextBlock?[] lines)
	{
		foreach (var line in lines)
		{
			if (line is null || (bool)line.GetValue(WatchedProperty))
			{
				continue;
			}

			line.SetValue(WatchedProperty, true);

			if (AutomationProperties.GetLiveSetting(line) == AutomationLiveSetting.Off)
			{
				AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
			}

			var once = new SpokenOnce();
			var queued = false;
			void Changed()
			{
				if (!line.IsLoaded)
				{
					return; // not on screen yet: Loaded takes what it shows then as known
				}

				if (queued)
				{
					return;
				}

				// after the bindings of this change have all landed (a text and its Visibility come as two changes): said once
				queued = line.DispatcherQueue.TryEnqueue(() =>
				{
					queued = false;
					if (once.ShouldSay(line.Text, IsShown(line)) && (FrameworkElementAutomationPeer.FromElement(line) ?? FrameworkElementAutomationPeer.CreatePeerForElement(line)) is { } peer)
					{
						peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
					}
				});
			}

			line.Loaded += (_, _) => once.Seed(line.Text, IsShown(line));
			line.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Changed());
			line.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Changed());
			line.SizeChanged += (_, _) => Changed(); // a panel around it was collapsed and now shows
		}
	}

	/// <summary>
	/// Says <paramref name="text"/> once, for news with no line of its own (a card's description, a button that appeared).
	/// The same <paramref name="id"/> replaces what is still waiting to be said, so a burst is heard as its last word.
	/// </summary>
	public static void Say(UIElement? near, string? text, string id, bool assertive = false)
	{
		if (near is null || string.IsNullOrWhiteSpace(text))
		{
			return;
		}

		var peer = FrameworkElementAutomationPeer.FromElement(near) ?? FrameworkElementAutomationPeer.CreatePeerForElement(near);
		peer?.RaiseNotificationEvent(
			assertive ? AutomationNotificationKind.ActionAborted : AutomationNotificationKind.ActionCompleted,
			assertive ? AutomationNotificationProcessing.ImportantMostRecent : AutomationNotificationProcessing.MostRecent,
			text,
			id);
	}

	/// <summary>Shown: neither the line nor anything around it is collapsed.</summary>
	private static bool IsShown(FrameworkElement line)
	{
		for (DependencyObject? at = line; at is not null; at = VisualTreeHelper.GetParent(at))
		{
			if (at is UIElement { Visibility: Visibility.Collapsed })
			{
				return false;
			}
		}

		return true;
	}
}
