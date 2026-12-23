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
/// Nixie 1.21: the subtitle panel over the video (SubtitleToolsPanel.xaml; "Sync and find subtitles" since 1.22), shown while
/// <see cref="MpvControlsViewModel.IsSubtitleToolsOpen"/>. It opens with the keyboard on the first button of the part asked for
/// ("I hear it", or Search: <see cref="MpvControlsViewModel.SubtitleToolsPart"/>); with the keyboard inside, the arrows,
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
				Announce(controls.IsSubtitleToolsOpen ? "Sync and find subtitles shown. Esc hides it." : "Sync and find subtitles hidden.");
				if (controls.IsSubtitleToolsOpen)
				{
					TakeKeyboard();
				}

				break;
			case nameof(MpvControlsViewModel.SubtitleToolsPart) when controls.IsSubtitleToolsOpen:
				TakeKeyboard(move: true); // 1.22: open already, and the other way in was pressed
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

	private DispatcherQueueTimer? _taking;

	/// <summary>
	/// The keyboard onto the first button of the part asked for (which also brings it into view). Not once: the panel isn't laid out
	/// yet as it opens (a focus then does nothing), and the menu that opened it gives the keyboard back to its own button when it is
	/// done closing (both seen on a slow PC). So the panel tries until it has it, and takes it back for its first 0.6 s from that
	/// button, the player or nowhere; anywhere else is the user's own move.
	/// </summary>
	/// <param name="move">Nixie 1.22: the panel is open and may have the keyboard already, on the other part: it goes to this one.</param>
	private void TakeKeyboard(bool move = false)
	{
		_taking?.Stop();
		(_takingLeft, _takingHad, _takingMoved) = (12, false, !move);
		// Nixie 1.23 (the player page leak): one timer, holding the panel weakly. A timer made per call with a lambda of the panel's
		// kept the panel, and through its controls the player page, once the subtitle tools had been opened
		_taking ??= FluentFin.Services.UiDispatch.WeakTimer(DispatcherQueue, this, "the subtitle panel's keyboard", static (panel, timer) => panel.OnTakingTick(timer));
		_taking.Interval = TimeSpan.FromMilliseconds(50);
		_taking.Start();
	}

	private int _takingLeft;
	private bool _takingHad;
	private bool _takingMoved;

	private void OnTakingTick(DispatcherQueueTimer timer)
	{
		if (App.IsClosing || Controls is not { IsSubtitleToolsOpen: true } controls || XamlRoot is null || --_takingLeft < 0)
		{
			timer.Stop();
			return;
		}

		if (_takingMoved && KeyboardInside())
		{
			_takingHad = true;
		}
		else if (!_takingMoved || !_takingHad || FocusManager.GetFocusedElement(XamlRoot) is null or MpvPlayerControls or Button { Name: "TracksButton" })
		{
			_takingMoved = First(controls).Focus(FocusState.Programmatic) || _takingMoved;
		}
	}

	/// <summary>Search when "Find subtitles" opened the panel, or there is no subtitle to sync; "I hear it" otherwise.</summary>
	private Button First(MpvControlsViewModel controls) =>
		(controls.SubtitleToolsPart == SubtitleToolsPart.Find && controls.CanFindSubtitles) || !controls.HasSubtitleChoice ? FindButton : HeardButton;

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

		protected override string GetNameCore() => "Sync and find subtitles";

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
