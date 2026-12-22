using FluentFin.Core.Mpv;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.21.1 (accessibility): a slider that counts seconds and tells Narrator the time, not the number. A plain
/// <see cref="Slider"/> in every other way: same template, same keys, same range for tools that set it. Only its automation
/// peer differs, and a slider's peer can't be changed from XAML, which is why this is a class. It adds a text value beside the
/// number, as WinUI's own color sliders do ("Red 128, dark orange"); the words are <see cref="SeekSpeech.Value"/>.
/// </summary>
public sealed partial class SpokenTimeSlider : Slider
{
	public SpokenTimeSlider()
	{
		// Slider's own default style, by name and not by inheritance alone: the template that reads the player's and the accent's
		// Slider* resources (SliderTrackValueFill and the rest). No style in the app targets Slider by type, so none is lost to a
		// derived type (SeekSpeechTests holds both facts).
		DefaultStyleKey = typeof(Slider);
		ValueChanged += (_, e) => Said(e.OldValue, Maximum, e.NewValue, Maximum);
		RegisterPropertyChangedCallback(MaximumProperty, (_, _) => _lastMaximum = Said(Value, _lastMaximum, Value, Maximum));
	}

	private double _lastMaximum;

	protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

	/// <summary>Tells a listening screen reader that the words changed; nothing is built when nobody listens or they didn't.</summary>
	private double Said(double oldValue, double oldMaximum, double newValue, double newMaximum)
	{
		if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) && FrameworkElementAutomationPeer.FromElement(this) is Peer peer)
		{
			var (old, now) = (SeekSpeech.Value(oldValue, oldMaximum), SeekSpeech.Value(newValue, newMaximum));
			if (old != now)
			{
				peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, now);
			}
		}

		return newMaximum;
	}

	private sealed partial class Peer(SpokenTimeSlider element) : SliderAutomationPeer(element), IValueProvider
	{
		// its element through Owner, never a field of the peer: UI Automation keeps a peer after its element has left (1.8.1, BH-175-M2)
		private SpokenTimeSlider Element => Owner as SpokenTimeSlider ?? throw new ElementNotAvailableException();

		protected override object GetPatternCore(PatternInterface patternInterface) =>
			patternInterface == PatternInterface.Value ? this : base.GetPatternCore(patternInterface);

		// the text value's members by the interface's name: the peer's own Value and IsReadOnly are the number's (the range value)
		string IValueProvider.Value => SeekSpeech.Value(Element.Value, Element.Maximum);

		/// <summary>Not read-only: the range value beside this one is how a tool moves the bar (as WinUI's color slider answers).</summary>
		bool IValueProvider.IsReadOnly => false;

		void IValueProvider.SetValue(string value)
		{
			// the bar is moved by its number (the range value), never by words
		}
	}
}
