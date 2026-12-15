using FluentFin.Core.Mpv;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.15 ("Still watching?"): the prompt that takes the Next pill's place (<see cref="MpvControlsViewModel"/>'s StillWatching part).
/// It follows the view model through <see cref="Bind"/>; the keys that answer it come through <see cref="KeyAnswer"/>.
/// </summary>
public sealed partial class StillWatchingPrompt : UserControl
{
	private MpvControlsViewModel? _controls;
	private bool _asking;

	/// <summary>The prompt went away while the keyboard was on it (an answer by key, or its clock): the player takes the keyboard back.</summary>
	public event Action? KeyboardReleased;

	public StillWatchingPrompt()
	{
		InitializeComponent();
		Visibility = Visibility.Collapsed;
	}

	/// <summary>The player's view model (null: none). Called when the controls' view model changes.</summary>
	public void Bind(MpvControlsViewModel? controls)
	{
		if (_controls is not null)
		{
			_controls.PropertyChanged -= OnChanged;
		}

		_controls = controls;
		if (controls is not null)
		{
			controls.PropertyChanged += OnChanged;
		}

		Refresh();
	}

	private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(MpvControlsViewModel.IsStillPromptVisible) or nameof(MpvControlsViewModel.StillSecondsLeft)
			or nameof(MpvControlsViewModel.StillProgress))
		{
			Refresh();
		}
	}

	private void Refresh()
	{
		var controls = _controls;
		var shown = controls is { IsStillPromptVisible: true };
		var was = Visibility == Visibility.Visible;
		// the keyboard is on Continue or Stop (asking puts it there): collapsing would hand it to the first control of the page (Back)
		// and hold the bars over the next episode (the 1.3.1 shape), so the player takes it back
		var keyboardHere = was && !shown && XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject held && IsWithin(held, this);
		Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
		if (keyboardHere)
		{
			KeyboardReleased?.Invoke();
		}

		if (controls is null)
		{
			return;
		}

		var asking = controls.StillSecondsLeft is not null;
		var askedBefore = _asking;
		_asking = asking;
		Left.Text = controls.StillSecondsLeft is int seconds ? $"Stopping in {seconds}" : "";
		Left.Visibility = asking ? Visibility.Visible : Visibility.Collapsed;
		CountBar.Visibility = asking ? Visibility.Visible : Visibility.Collapsed;
		CountScale.ScaleX = 1 - controls.StillProgress;
		AutomationProperties.SetName(this, controls.StillPromptName);
		if (shown && !was && !asking && FrameworkElementAutomationPeer.FromElement(this) is { } coming)
		{
			coming.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent,
				"Still watching? This episode is the last before a question. Tab reaches its Stop button.", "NixieStillWatching");
		}

		if (shown && asking && !askedBefore)
		{
			// the video waits on its last picture and the count runs: Continue has the keyboard (while the episode still plays the
			// player keeps it); Narrator says it once (not every second)
			ContinueButton.Focus(FocusState.Programmatic);
			if (FrameworkElementAutomationPeer.FromElement(this) is { } peer)
			{
				peer.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent,
					$"Still watching? Continue, or Stop with the button, Esc or B. Playback stops by itself in {controls.StillSecondsLeft} seconds.", "NixieStillWatching");
			}
		}
	}

	private void OnContinue(object sender, RoutedEventArgs e) => _ = _controls?.ContinueWatching();

	private void OnStop(object sender, RoutedEventArgs e) => _controls?.StopWatching();

	/// <summary>The press is on the Stop button (a pointer press elsewhere is Continue).</summary>
	public bool IsOnStop(object? source) => source is DependencyObject d && IsWithin(d, StopButton);

	private static bool IsWithin(DependencyObject? element, DependencyObject parent)
	{
		for (var at = element; at is not null; at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at))
		{
			if (ReferenceEquals(at, parent))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// What a key does while the question is up (<see cref="StillWatchingKeys.For"/>), done: true when the prompt took the key. The
	/// view's pointer path and the key router both come here, so a key, a click and a gamepad press mean the same.
	/// </summary>
	public bool KeyAnswer(Windows.System.VirtualKey key, Windows.System.VirtualKey original)
	{
		if (_controls is not { IsStillPromptVisible: true } controls)
		{
			return false;
		}

		if (!controls.IsStillAsking)
		{
			// the episode still plays and no question was asked: no key is the prompt's (Esc and B close a menu, leave full
			// screen or leave the player as ever; the rule hears the key). Its own Stop button still ends playback.
			return false;
		}

		var stopFocused = FocusManager.GetFocusedElement(XamlRoot) is DependencyObject focused && IsWithin(focused, StopButton);
		switch (StillWatchingKeys.ForState(true, (int)key, (int)original, stopFocused))
		{
			case StillWatchingKeys.Answer.Stop:
				controls.StopWatching();
				return true;
			case StillWatchingKeys.Answer.Continue:
				_ = controls.ContinueWatching();
				return true;
			case StillWatchingKeys.Answer.OtherButton:
				(stopFocused ? ContinueButton : StopButton).Focus(FocusState.Keyboard);
				return true;
			default:
				return false;
		}
	}
}
