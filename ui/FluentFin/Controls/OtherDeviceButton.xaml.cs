using CommunityToolkit.WinUI;
using FluentFin.Converters;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>Nixie 1.21: a card of Home's "On your other devices" (see OtherDeviceButton.xaml).</summary>
public sealed partial class OtherDeviceButton : Button
{
	[GeneratedDependencyProperty]
	public partial OtherDeviceCard? Card { get; set; }

	public OtherDeviceButton() => InitializeComponent();

	partial void OnCardChanged(OtherDeviceCard? newValue) => Bindings.Update();

	public static Visibility ShownIfAny(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

	/// <summary>Play for Continue here, the info mark for Details.</summary>
	public static string ActionGlyph(bool canContinue) => canContinue ? "\uE768" : "\uE946";

	private void OnContextRequested(UIElement sender, ContextRequestedEventArgs args)
	{
		if (Card is null || JellyfinFlyoutConverter.CardMenu(Card.Dto) is not { } menu)
		{
			return;
		}

		args.Handled = true;
		menu.ShowAt(this, args.TryGetPosition(this, out var at) ? new FlyoutShowOptions { Position = at } : new FlyoutShowOptions());
	}
}
