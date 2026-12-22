using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.22 (the subtitle usability review, finding 4): the player bar's Audio and subtitles button, which also shows
/// whether subtitles are on (<see cref="IsOn"/>: its icon is filled). A screen reader gets that as a state, not only in a
/// name: the button says "on" or "off" as a toggle does. Pressing it still opens the panel (Invoke); a screen reader's own
/// Toggle asks for subtitles on or off (<see cref="ToggleRequested"/>), which is what the state it reads is about.
/// </summary>
public sealed partial class SubtitleStateButton : Button
{
	public static readonly DependencyProperty IsOnProperty =
		DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(SubtitleStateButton), new PropertyMetadata(false, OnIsOnChanged));

	/// <summary>Subtitles show now.</summary>
	public bool IsOn
	{
		get => (bool)GetValue(IsOnProperty);
		set => SetValue(IsOnProperty, value);
	}

	/// <summary>A screen reader asked for the other state (UI Automation's Toggle).</summary>
	public event EventHandler? ToggleRequested;

	protected override AutomationPeer OnCreateAutomationPeer() => new SubtitleStateButtonAutomationPeer(this);

	internal void RequestToggle() => ToggleRequested?.Invoke(this, EventArgs.Empty);

	private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		// only when something listens: a peer is made the first time a screen reader asks for one
		if (d is SubtitleStateButton button && FrameworkElementAutomationPeer.FromElement(button) is { } peer)
		{
			peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, State((bool)e.OldValue), State((bool)e.NewValue));
		}
	}

	internal static ToggleState State(bool on) => on ? ToggleState.On : ToggleState.Off;
}

/// <summary>The button to a screen reader: a button (it opens the panel) that also has a state, on or off.</summary>
internal sealed partial class SubtitleStateButtonAutomationPeer(SubtitleStateButton owner) : ButtonAutomationPeer(owner), IToggleProvider
{
	// the button through the peer's own Owner, never a field of this class (1.8.1, BH-175-M2: a peer outlives its element)
	private SubtitleStateButton? Button => Owner as SubtitleStateButton;

	public ToggleState ToggleState => SubtitleStateButton.State(Button?.IsOn == true);

	public void Toggle()
	{
		if (Button is { IsEnabled: true } button)
		{
			button.RequestToggle();
		}
	}

	protected override object GetPatternCore(PatternInterface patternInterface) =>
		patternInterface == PatternInterface.Toggle ? this : base.GetPatternCore(patternInterface);
}
