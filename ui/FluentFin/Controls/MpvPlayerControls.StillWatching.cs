using FluentFin.Core.Mpv;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.15 ("Still watching?"): the player view's three doors into the rule. Every key (the page's key router hears them all
/// first, gamepad and media keys among them), every press and every wheel notch is "input" to
/// <see cref="StillWatchingRule"/>; the pointer only moving is not. While the question asks, a key or a press that is not Stop
/// answers it (<see cref="StillWatchingKeys"/>), and nothing under it (Space, a click on the video) reaches the paused video.
/// </summary>
public sealed partial class MpvPlayerControls
{
	/// <summary>Set up once with the view: the keyboard goes back to the player when the prompt lets it go.</summary>
	private void InitStillWatching()
	{
		StillWatching.KeyboardReleased += KeyboardToPlayer;
	}

	/// <summary>The shield covers the player while the question asks (so a press answers it and goes no further); not otherwise.</summary>
	private void UpdateStillShield() =>
		StillShield.Visibility = Controls is { IsStillAsking: true } ? Visibility.Visible : Visibility.Collapsed;

	/// <summary>A tap on the shield is the answer's press: it must not reach the video's own tap (a pause on the next episode).</summary>
	private void OnStillShieldTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

	private void OnStillShieldDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => e.Handled = true;

	/// <summary>A key came to the player page: true when the question took it. Otherwise the rule hears it as input.</summary>
	internal bool StillKey(KeyRoutedEventArgs e)
	{
		if (StillWatching.KeyAnswer(e.Key, e.OriginalKey))
		{
			return true;
		}

		Controls?.NoteInput();
		return false;
	}

	/// <summary>A press at <paramref name="at"/> (window DIPs): true when it answered the question (Continue), and the video never hears it.</summary>
	private bool StillPress(Windows.Foundation.Point at)
	{
		if (Controls is not { IsStillAsking: true } controls)
		{
			Controls?.NoteInput();
			return false;
		}

		var onStop = VisualTreeHelper.FindElementsInHostCoordinates(at, StillWatching).Any(StillWatching.IsOnStop);
		if (onStop || IsOverStillPrompt(at))
		{
			return true; // its own buttons take it
		}

		_ = controls.ContinueWatching();
		return true;
	}

	private bool IsOverStillPrompt(Windows.Foundation.Point at) => VisualTreeHelper.FindElementsInHostCoordinates(at, StillWatching).Any();
}
