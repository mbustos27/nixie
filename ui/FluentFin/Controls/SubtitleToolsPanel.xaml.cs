using System.ComponentModel;
using FluentFin.Core.Mpv;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.21: the Subtitle tools panel over the video (SubtitleToolsPanel.xaml), shown while
/// <see cref="MpvControlsViewModel.IsSubtitleToolsOpen"/>. It opens with the keyboard on "I hear it"; with the keyboard inside, the arrows,
/// Space and Enter are the panel's (<see cref="MpvPlayerKeys.OwnsArrowsProperty"/>) and every other player key still works. A click takes no
/// focus. A close with the keyboard inside hands it back to the player, as the Playback stats panel does.
/// </summary>
public sealed partial class SubtitleToolsPanel : UserControl
{
	public static readonly DependencyProperty ControlsProperty = DependencyProperty.Register(
		nameof(Controls), typeof(MpvControlsViewModel), typeof(SubtitleToolsPanel), new PropertyMetadata(null, OnControlsChanged));

	public SubtitleToolsPanel()
	{
		InitializeComponent();
		MpvPlayerKeys.SetOwnsArrows(this, true);
		Visibility = Visibility.Collapsed;
		LosingFocus += OnLosingFocus;
	}

	private long _tookKeyboardAt = -1000;

	/// <summary>
	/// The menu that opened the panel can hand the keyboard back to its button after the panel took it (seen on a slow PC): no input asked
	/// for that, so it stays here. The user's own keys and clicks come with their device, and a close (<see cref="Controls"/>) is let go.
	/// </summary>
	private void OnLosingFocus(UIElement sender, LosingFocusEventArgs e)
	{
		if (Environment.TickCount64 - _tookKeyboardAt is >= 0 and < 1000 && Controls is { IsSubtitleToolsOpen: true }
			&& e.InputDevice == FocusInputDeviceKind.None && e.NewFocusedElement is Button { Name: "TracksButton" })
		{
			e.TryCancel();
		}
	}

	public MpvControlsViewModel? Controls
	{
		get => (MpvControlsViewModel?)GetValue(ControlsProperty);
		set => SetValue(ControlsProperty, value);
	}

	private static void OnControlsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		var self = (SubtitleToolsPanel)d;
		if (e.OldValue is MpvControlsViewModel old)
		{
			old.PropertyChanging -= self.OnControlsPropertyChanging;
			old.PropertyChanged -= self.OnControlsPropertyChanged;
		}

		if (e.NewValue is MpvControlsViewModel controls)
		{
			controls.PropertyChanging += self.OnControlsPropertyChanging;
			controls.PropertyChanged += self.OnControlsPropertyChanged;
		}

		self.Bindings.Update();
		self.Visibility = self.Controls?.IsSubtitleToolsOpen == true ? Visibility.Visible : Visibility.Collapsed;
	}

	private void OnControlsPropertyChanging(object? sender, PropertyChangingEventArgs e)
	{
		if (e.PropertyName == nameof(MpvControlsViewModel.IsSubtitleToolsOpen) && Controls is { IsSubtitleToolsOpen: true } && KeyboardInside())
		{
			Player()?.Focus(FocusState.Programmatic);
		}
	}

	private void OnControlsPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (Controls is not { } controls)
		{
			return;
		}

		switch (e.PropertyName)
		{
			case nameof(MpvControlsViewModel.IsSubtitleToolsOpen):
				Visibility = controls.IsSubtitleToolsOpen ? Visibility.Visible : Visibility.Collapsed;
				Announce(controls.IsSubtitleToolsOpen ? "Subtitle tools shown. Esc hides them." : "Subtitle tools hidden.");
				if (controls.IsSubtitleToolsOpen)
				{
					// after the menu that opened it has closed and given the keyboard back (twice at low priority, as Cinematic's panel)
					DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TakeKeyboard));
				}

				break;
			case nameof(MpvControlsViewModel.SyncMessage):
				Announce(controls.SyncMessage);
				break;
			case nameof(MpvControlsViewModel.FindMessage):
				Announce(controls.FindMessage);
				break;
			case nameof(MpvControlsViewModel.SubtitleLines) when controls.SubtitleLines.Count > 0:
				// the lines around the moment of the press in view, not the start of the list
				var first = controls.FirstLineInView;
				DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
				{
					if (ReferenceEquals(LinesList.ItemsSource, Controls?.SubtitleLines) && first is not null)
					{
						LinesList.ScrollIntoView(first, ScrollIntoViewAlignment.Leading);
					}
				});
				break;
		}
	}

	private void TakeKeyboard()
	{
		if (Controls is { IsSubtitleToolsOpen: true } controls && IsLoaded)
		{
			_tookKeyboardAt = Environment.TickCount64;
			(controls.HasSubtitleChoice ? HeardButton : FindButton).Focus(FocusState.Programmatic);
		}
	}

	private void OnCloseClick(object sender, RoutedEventArgs e) => Controls?.SetSubtitleToolsOpen(false);

	private void OnHeardClick(object sender, RoutedEventArgs e) => _ = Controls?.MarkHeard();

	private void OnShownClick(object sender, RoutedEventArgs e) => _ = Controls?.MarkShown();

	private void OnResetClick(object sender, RoutedEventArgs e)
	{
		if (KeyboardInside())
		{
			HeardButton.Focus(FocusState.Programmatic); // Reset is disabled once there is nothing to reset
		}

		_ = Controls?.ResetSubtitleTiming();
	}

	private void OnFindClick(object sender, RoutedEventArgs e) => _ = Controls?.Find();

	private void OnLineClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is SubtitleLineChoice line && Controls is { } controls)
		{
			var inside = KeyboardInside();
			_ = controls.PickLine(line);
			if (inside)
			{
				HeardButton.Focus(FocusState.Programmatic); // the list goes
			}
		}
	}

	private void OnFoundClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is FoundSubtitle found)
		{
			_ = Controls?.Get(found);
		}
	}

	private Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

	private Visibility ShowAny(int count) => Show(count > 0);

	private Visibility ShowText(string? text) => Show(!string.IsNullOrEmpty(text));

	private string TimingName(string? text) => $"Subtitle timing: {text}";

	private string HeardName(bool marked) => marked ? "I hear it, marked" : "I hear it";

	private string ShownName(bool marked) => marked ? "I see it, marked" : "I see it";

	private bool KeyboardInside()
	{
		var node = XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
		for (; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, this))
			{
				return true;
			}
		}

		return false;
	}

	private MpvPlayerControls? Player()
	{
		for (var node = VisualTreeHelper.GetParent(this); node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is MpvPlayerControls player)
			{
				return player;
			}
		}

		return null;
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new PanelPeer(this);

	private sealed partial class PanelPeer(SubtitleToolsPanel owner) : FrameworkElementAutomationPeer(owner)
	{
		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

		protected override string GetNameCore() => "Subtitle tools";

		protected override string GetClassNameCore() => nameof(SubtitleToolsPanel);
	}

	/// <summary>Narrator says <paramref name="text"/> without moving the focus.</summary>
	private void Announce(string text)
	{
		if (text.Length > 0 && (FrameworkElementAutomationPeer.FromElement(this) ?? FrameworkElementAutomationPeer.CreatePeerForElement(this)) is { } peer)
		{
			peer.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text, "SubtitleTools");
		}
	}
}
