using FluentFin.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// 1.2.0 (Nixie button review, I4 and I24): after a whole series or season was marked (un)watched, a notice at the bottom of
/// the window for <see cref="ShowFor"/>: what happened and Undo (also Ctrl+Z while it shows), which puts each episode back as
/// it was (<see cref="ItemUserData.UndoOffered"/>). Narrator reads it when it appears; it stays while the pointer or the
/// keyboard is on it; Close takes it away. One at a time: a new one replaces the last. The cards and the item pages' heroes,
/// where the toggles are, start it listening (<see cref="Listen"/>).
/// 1.12 (the 1.12 bug hunt, BH-112-M2, m4, m9): one of <see cref="UndoNotices"/>: Ctrl+Z and the gamepad's X (1.12.2; Y until then) undo the newest notice (the
/// window's key handler; its own while the keyboard is on it, in its popup), D-pad Down from the bottom row reaches its Undo
/// (<see cref="NoticeFocus"/>), it sits above Home's notice when both show, and a sign-in (a profile switch) closes it: its Undo was the
/// last profile's, and runs only as that one (<see cref="UndoOffer.UndoAs"/>).
/// </summary>
internal static class UndoToast
{
	public static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(10);

	/// <summary>The notice's popup's Tag: it is not a menu (Services.ArrivalFocus.CountsAsMenu), a page's arrival does not wait it out.</summary>
	public const string NoticeTag = "NixieUndoNotice";

	private static bool s_listening;
	private static Popup? s_popup;
	private static DispatcherTimer? s_timer;

	// 1.12: its entry in the window's one stack of notices (UndoNotices), and the one placing it now
	private static readonly object s_owner = new();
	private static Action? s_place;

	public static void Listen()
	{
		if (s_listening)
		{
			return;
		}

		s_listening = true;
		ItemUserData.UndoOffered += (_, offer) => App.MainWindow.DispatcherQueue.TryEnqueue(() => Show(offer.Message, offer));
		// 1.7.5: a toggle that sprang back says why (the sign-in ended, the server's error, the connection), with no Undo
		ItemUserData.Refused += (_, message) => App.MainWindow.DispatcherQueue.TryEnqueue(() => Show(message, null));
		ItemUserData.Working += (_, work) => App.MainWindow.DispatcherQueue.TryEnqueue(() => Show(work.Text, null, work)); // 1.26
		// 1.12 (the 1.12 bug hunt, m4): a sign-in, a restore or a profile switch: the notice was the last sign-in's, and so was its Undo
		App.GetService<Core.Services.HomeCache>().SigningIn += (_, _) => App.MainWindow.DispatcherQueue.TryEnqueue(() =>
		{
			if (!App.IsClosing)
			{
				s_promised.Clear();
				Close();
			}
		});
		UndoNotices.Shared.Changed += () => App.MainWindow.DispatcherQueue.TryEnqueue(() => s_place?.Invoke());
		// Nixie 1.22: a notice still up as a video starts names no key on its Undo (in the player Ctrl+Z is not the notice's, and a
		// gamepad's X turns the subtitles on or off); the keys are named again when the player closes
		App.GetService<Services.PlayerChrome>().PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(Services.PlayerChrome.IsPlayerOpen))
			{
				App.MainWindow.DispatcherQueue.TryEnqueue(SayUndoKeys);
			}
		};
	}

	// 1.26: what the notice that shows is, and what comes back after it
	private static readonly PromisedUndos s_promised = new();
	private static UndoOffer? s_offer;
	private static ItemUserDataWork? s_work;

	// the notice's time is up, or it was closed: one it took the place of comes back
	private static void CloseAndReturn()
	{
		Close();
		if (App.IsClosing)
		{
			return;
		}

		var (offer, work) = s_promised.Next();
		if (work is not null || offer is not null)
		{
			Show(work?.Text ?? offer!.Message, offer, work);
		}
	}

	// the Undo button of the notice that shows, when it has one
	private static Button? s_undo;

	/// <summary>Nixie 1.22: the Undo button's tooltip and the accelerator Narrator reads, for where the app is now (<see cref="UndoNotices.HelpFor"/>).</summary>
	private static void SayUndoKeys()
	{
		if (s_undo is not { } undo || App.IsClosing)
		{
			return;
		}

		var help = UndoNotices.HelpFor(App.GetService<Services.PlayerChrome>().IsPlayerOpen);
		ToolTipService.SetToolTip(undo, help.Tip);
		AutomationProperties.SetAcceleratorKey(undo, help.Accelerator);
	}

	/// <summary>Whether the notice should still show: its time is not up, or the pointer or the keyboard is on it.</summary>
	/// <param name="showFor">1.26: the offer's own time (<see cref="UndoOffer.ShowFor"/>); null: <see cref="ShowFor"/>.</param>
	internal static bool StaysOpen(TimeSpan shown, bool pointerOver, bool focusWithin, TimeSpan? showFor = null) => shown < (showFor ?? ShowFor) || pointerOver || focusWithin;

	private static void Show(string message, UndoOffer? offer, ItemUserDataWork? work = null)
	{
		if (App.IsClosing)
		{
			return; // 1.26.1: the window is hidden, or gone
		}

		// 1.13 (clear): a change's notice, with its Undo, can be off (NoticeKinds); a failure (no Undo) is always said
		if (offer is { Always: false } && Core.Hints.NoticeKinds.IsHidden(Settings, Core.Hints.NoticeKinds.Changes))
		{
			return;
		}

		s_promised.Replaced(s_offer, work is null ? s_work : null); // 1.26
		Close();
		if (App.MainWindow.Content is not FrameworkElement root || root.XamlRoot is null)
		{
			return;
		}

		(s_offer, s_work) = (offer, work);

		var text = new TextBlock { Text = message, MaxWidth = 460, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
		var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
		panel.Children.Add(text);
		Button? undo = null;
		if (offer is not null)
		{
			undo = new Button { Content = "Undo", MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
			s_undo = undo;
			SayUndoKeys(); // 1.22: its keys while browsing, no key while the player is open
			undo.Click += (_, _) => Undo(offer);
			panel.Children.Add(undo);
		}

		// 1.13 (clear): "Don't show these again" for the kind, on a change's notice (one with Undo): the notice then says where they come back
		Button? hide = null;
		if (offer is { Always: false }) // 1.26: not on one that was promised
		{
			hide = new Button { Content = Core.Hints.NoticeKinds.HideText, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
			ToolTipService.SetToolTip(hide, Core.Hints.NoticeKinds.HideHelp(Core.Hints.NoticeKinds.Changes));
			AutomationProperties.SetHelpText(hide, Core.Hints.NoticeKinds.HideHelp(Core.Hints.NoticeKinds.Changes));
			hide.Click += (_, _) => HideKind();
			panel.Children.Add(hide);
		}

		var close = new Button
		{
			Content = new FontIcon { Glyph = "", FontSize = 12 },
			Width = 32,
			Height = 32,
			Padding = new Thickness(0),
			VerticalAlignment = VerticalAlignment.Center,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
			BorderThickness = new Thickness(0),
		};
		AutomationProperties.SetName(close, "Close the notice");
		ToolTipService.SetToolTip(close, "Close");
		close.Click += (_, _) => CloseAndReturn();
		panel.Children.Add(close);

		var card = new Border
		{
			Child = panel,
			Padding = new Thickness(16, 8, 8, 8),
			CornerRadius = new CornerRadius(8),
			BorderThickness = new Thickness(1),
			Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"],
			BorderBrush = (Brush)Application.Current.Resources["SurfaceStrokeColorFlyoutBrush"],
			RequestedTheme = root.ActualTheme,
		};
		AutomationProperties.SetName(card, message);
		AutomationProperties.SetLiveSetting(card, AutomationLiveSetting.Polite);

		var popup = new Popup { Child = card, XamlRoot = root.XamlRoot, Tag = NoticeTag };
		// 1.12 (m9): above Home's notice when both show (UndoNotices.BottomOf), never in the same spot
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
		// 1.12 (BH-112-M2): Left/Right between its buttons, Up, B or Esc back where the keyboard came from, Ctrl+Z and Y the newest notice's
		card.KeyDown += (_, e) => NoticeFocus.OnKeyDown(e, ownKeys: true, [.. new Control?[] { undo, hide, close }.OfType<Control>()]);
		popup.IsOpen = true;
		s_popup = popup;
		s_place = Place;
		UndoNotices.Shared.Show(s_owner, card, offer is null ? null : () =>
		{
			Undo(offer);
			return Task.CompletedTask;
		}, undo is null ? null : () => undo.Focus(FocusState.Keyboard));

		// Narrator hears it without the focus moving to it
		var peer = FrameworkElementAutomationPeer.FromElement(text) ?? FrameworkElementAutomationPeer.CreatePeerForElement(text);
		peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent,
			offer is null ? message : message + UndoNotices.HelpFor(App.GetService<Services.PlayerChrome>().IsPlayerOpen).Said, "NixieUndoNotice");

		// 1.12 (m9): Ctrl+Z is the window's key handler's now (UndoNotices: the newest notice's), not an accelerator of its own

		var pointerOver = false;
		card.PointerEntered += (_, _) => pointerOver = true;
		card.PointerExited += (_, _) => pointerOver = false;
		var opened = DateTime.UtcNow;
		s_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
		s_timer.Tick += (_, _) =>
		{
			if (App.IsClosing)
			{
				return; // 1.7.3 fix round (the close crash's class): nothing in the window's teardown
			}

			var focusWithin = FocusManager.GetFocusedElement(root.XamlRoot) is DependencyObject focused && IsWithin(focused, card);
			if (work is not null ? work.Done.IsCompleted : !StaysOpen(DateTime.UtcNow - opened, pointerOver, focusWithin, offer?.ShowFor))
			{
				CloseAndReturn();
			}
		};
		s_timer.Start();
	}

	private static Core.Contracts.Services.ILocalSettingsService Settings => App.GetService<Core.Contracts.Services.ILocalSettingsService>();

	/// <summary>
	/// 1.13 (clear): "Don't show these again": the kind goes off and a notice with no Undo says so and where they come back (the change
	/// stays, as after Close); the keyboard goes back where it came from, as after Close (Narrator hears the new notice).
	/// </summary>
	private static void HideKind()
	{
		Core.Hints.NoticeKinds.Hide(Settings, Core.Hints.NoticeKinds.Changes);
		Show(Core.Hints.NoticeKinds.HiddenSaid(Core.Hints.NoticeKinds.Changes), null);
	}

	private static async void Undo(UndoOffer offer)
	{
		Close();
		// 1.12 (the 1.12 bug hunt, m4): as the one who did it, or nothing at all (a profile switched since: the notice closed then too)
		if (await offer.UndoAs(App.GetService<FluentFin.Core.Contracts.Services.IJellyfinClient>()) is not { } all)
		{
			return;
		}

		// 1.12 (B6, the review's Minor 4): the offer's own words (a watchlist's Undo isn't a season's episodes); none when it said them itself
		if (offer.AfterUndo(all) is { } said)
		{
			Show(said, null);
		}
	}

	private static bool IsWithin(DependencyObject element, DependencyObject container)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, container))
			{
				return true;
			}
		}

		return false;
	}

	private static void Close()
	{
		s_timer?.Stop();
		s_timer = null;
		s_place = null;
		s_undo = null;
		(s_offer, s_work) = (null, null);
		if (s_popup is not null)
		{
			// 1.12 (BH-112-M2): the keyboard on it (Undo or Close pressed, by a key or the gamepad) goes back where it came from, not nowhere
			var popup = s_popup;
			var focusWithin = popup.XamlRoot is { } xamlRoot && popup.Child is { } child
				&& FocusManager.GetFocusedElement(xamlRoot) is DependencyObject focused && IsWithin(focused, child);
			popup.IsOpen = false;
			s_popup = null;
			UndoNotices.Shared.Gone(s_owner);
			if (focusWithin)
			{
				NoticeFocus.Back();
			}
		}
	}
}
