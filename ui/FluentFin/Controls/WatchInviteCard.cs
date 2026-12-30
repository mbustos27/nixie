using FluentFin.Core;
using FluentFin.Core.Social;
using FluentFin.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23 (one-click invites): a friend's watch invite, as a card at the bottom of the window: "Sam invites you to watch together", with Join and
/// Not now. Nothing is joined before Join. It stays until it is answered, taken back or run out (<see cref="WatchFlow.Pending"/> decides, and keeps it
/// away from a film and the sign-in screen); the invite screen shows the same invite while it is open, so the card stands back then.
/// One of the window's notices (<see cref="UndoNotices"/>): it stacks with the others, D-pad Down from the bottom row reaches Join, Left and Right move
/// between its buttons, and Up, B or Esc go back. Ctrl+Z and X are never its: an invite is not undone. Narrator hears it as it appears.
/// </summary>
internal static class WatchInviteCard
{
	/// <summary>What Narrator hears after the card's own words.</summary>
	internal const string Said = " Join and Not now are on the notice.";

	private static readonly object s_owner = new();
	private static WatchFlow? s_flow;
	private static DialogCommands? s_dialogs;
	private static Popup? s_popup;
	private static PendingWatch? s_shown;
	private static TextBlock? s_detail;
	private static Action? s_place;
	private static Control? s_from; // what had the keyboard before it went onto the card, by any way in (Tab, a screen reader, the D-pad)
	private static bool s_pressedByKey; // Join or Not now was pressed with the keyboard on the card: disabling the button moves the focus before the card goes

	public static void Listen(WatchFlow flow, DialogCommands dialogs)
	{
		if (s_flow is not null)
		{
			return;
		}

		(s_flow, s_dialogs) = (flow, dialogs);
		flow.Changed += () => App.MainWindow.DispatcherQueue.TryEnqueue(Sync); // from a socket's or a timer's thread
		dialogs.WatchOpenChanged += Sync;
		UndoNotices.Shared.Changed += () => App.MainWindow.DispatcherQueue.TryEnqueue(() => s_place?.Invoke());
		Sync();
	}

	/// <summary>Whether the card shows, given the invite that waits and whether the invite screen is open.</summary>
	internal static bool Shows(PendingWatch? pending, bool screenOpen) => pending is not null && !screenOpen;

	private static void Sync()
	{
		if (App.IsClosing || s_flow is not { } flow || s_dialogs is not { } dialogs)
		{
			return;
		}

		var pending = flow.Pending;
		if (!Shows(pending, dialogs.IsWatchOpen))
		{
			Close();
			return;
		}

		if (s_popup is not null && s_shown is { } shown && shown.From == pending!.From && shown.Text == pending.Text && shown.Invite == pending.Invite) // the same invite: a friend's newer one gets its own card, whose buttons answer it
		{
			if (s_detail is { } detail && shown.Detail != pending.Detail) // the title was looked up meanwhile: the card stays, with the keyboard where it is
			{
				detail.Text = pending.Detail;
				detail.Visibility = pending.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
				if (pending.Detail.Length > 0)
				{
					Announce(detail, pending.Detail);
				}
			}

			s_shown = pending;
			return;
		}

		Show(flow, pending!);
	}

	private static void Show(WatchFlow flow, PendingWatch pending)
	{
		Close();
		if (App.MainWindow.Content is not FrameworkElement root || root.XamlRoot is null)
		{
			return;
		}

		var text = new TextBlock { Text = pending.Text, MaxWidth = 460, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] };
		var detail = new TextBlock
		{
			Text = pending.Detail,
			MaxWidth = 460,
			TextWrapping = TextWrapping.Wrap,
			Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
			Visibility = pending.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed,
		};
		var join = new Button { Content = "Join", MinHeight = 40, MinWidth = 96, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
		AutomationProperties.SetName(join, pending.JoinName);
		var notNow = new Button { Content = "Not now", MinHeight = 40 };
		AutomationProperties.SetName(notNow, pending.NotNowName);
		var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
		buttons.Children.Add(join);
		buttons.Children.Add(notNow);
		var panel = new StackPanel { Spacing = 8 };
		panel.Children.Add(text);
		panel.Children.Add(detail);
		panel.Children.Add(buttons);

		var card = new Border
		{
			Child = panel,
			Padding = new Thickness(16, 12, 16, 12),
			CornerRadius = new CornerRadius(8),
			BorderThickness = new Thickness(1),
			Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"],
			BorderBrush = (Brush)Application.Current.Resources["SurfaceStrokeColorFlyoutBrush"],
			RequestedTheme = root.ActualTheme,
		};
		AutomationProperties.SetName(card, pending.Text);
		FluentFin.Services.LiveCount.Note(card);

		join.Click += async (_, _) =>
		{
			s_pressedByKey = HasKeyboard(card);
			join.IsEnabled = notNow.IsEnabled = false; // a double click joins once
			if (await flow.JoinAsync(pending) is { Length: > 0 } error) // this card's invite, whatever is in front by now
			{
				ItemUserData.Say(error);
				join.IsEnabled = notNow.IsEnabled = true; // not joined, and the invite may still wait (Direct link is needed; another press was on its way): never a card with two dead buttons
				// the press is over and the card stays: a key's press gets the keyboard back on Join (disabling it had moved it off the card), and
				// the mark goes. Left set, the card's going later (taken back, run out) pulled the keyboard out of whatever was being typed in
				var byKey = s_pressedByKey;
				s_pressedByKey = false;
				if (byKey && ReferenceEquals(s_popup?.Child, card))
				{
					join.Focus(FocusState.Keyboard);
				}
			}

			App.MainWindow.DispatcherQueue.TryEnqueue(Sync); // joined, or gone: the card goes
		};
		notNow.Click += (_, _) =>
		{
			s_pressedByKey = HasKeyboard(card);
			join.IsEnabled = notNow.IsEnabled = false;
			flow.NotNow(pending);
			Sync();
		};

		var popup = new Popup { Child = card, XamlRoot = root.XamlRoot, Tag = UndoToast.NoticeTag };
		void Place()
		{
			if (!ReferenceEquals(s_popup, popup))
			{
				return;
			}

			popup.HorizontalOffset = Math.Max(0, (root.ActualWidth - card.ActualWidth) / 2);
			popup.VerticalOffset = Math.Max(0, root.ActualHeight - card.ActualHeight - UndoNotices.Shared.WindowBottomOf(s_owner));
		}

		card.SizeChanged += (_, _) =>
		{
			UndoNotices.Shared.Measured(s_owner, card.ActualHeight);
			Place();
		};
		root.SizeChanged += OnRootSizeChanged;
		card.KeyDown += (_, e) => NoticeFocus.OnKeyDown(e, ownKeys: true, join, notNow);
		// the way back for every way in: on a page without shelf rows (Friends, Settings) NoticeFocus has nowhere to send the keyboard, and it
		// fell to the page's first control when the card went
		(s_from, s_pressedByKey) = (null, false);
		card.GettingFocus += (_, e) =>
		{
			if (e.OldFocusedElement is Control from && !NoticeFocus.IsWithin(from, card))
			{
				s_from = from;
			}
		};
		popup.IsOpen = true;
		(s_popup, s_shown, s_detail, s_place) = (popup, pending, detail, Place);
		UndoNotices.Shared.Show(s_owner, card, null, () => join.Focus(FocusState.Keyboard), reachable: true);
		Announce(text, pending.Text + (pending.Detail.Length > 0 ? " " + pending.Detail : "") + Said);
	}

	private static void OnRootSizeChanged(object sender, SizeChangedEventArgs e) => s_place?.Invoke();

	/// <summary>Narrator hears it without the focus moving to it.</summary>
	private static void Announce(TextBlock from, string words)
	{
		var peer = FrameworkElementAutomationPeer.FromElement(from) ?? FrameworkElementAutomationPeer.CreatePeerForElement(from);
		peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, words, "NixieWatchInvite");
	}

	private static void Close()
	{
		s_place = null;
		s_shown = null;
		s_detail = null;
		if (s_popup is not { } popup)
		{
			return;
		}

		// the keyboard on it (Join or Not now pressed by a key or the gamepad) goes back where it came from, not nowhere
		var focusWithin = s_pressedByKey || (popup.Child is { } child && HasKeyboard(child));
		var from = s_from;
		(s_from, s_pressedByKey) = (null, false);
		if (App.MainWindow.Content is FrameworkElement root)
		{
			root.SizeChanged -= OnRootSizeChanged;
		}

		popup.IsOpen = false;
		s_popup = null;
		UndoNotices.Shared.Gone(s_owner);
		if (focusWithin && !NoticeFocus.Back() && from is { XamlRoot: not null, IsLoaded: true, Visibility: Visibility.Visible })
		{
			from.Focus(FocusState.Programmatic); // where it was before the card (a friend's card on the Friends page, not the top of the page); a mouse click gets no focus ring from it
		}
	}

	private static bool HasKeyboard(UIElement card) =>
		card.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject focused && NoticeFocus.IsWithin(focused, card);
}
