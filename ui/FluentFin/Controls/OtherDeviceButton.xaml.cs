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

	public OtherDeviceButton()
	{
		InitializeComponent();
		Loaded += (_, _) =>
		{
			FitTextSize();
			s_settings.TextScaleFactorChanged += OnTextSizeChanged;
		};
		Unloaded += (_, _) => s_settings.TextScaleFactorChanged -= OnTextSizeChanged;
	}

	// ---- Nixie 1.22 (accessibility audit, OD-1): the card grows with Windows' "Text size". At 100% it is the 148 the XAML gives it;
	// from about 130% its five lines no longer fit in that and "Continue here" was cut off.

	/// <summary>The card's height in the XAML, and the height of its five lines of text at 100% (16 + 22 + 16 + 24 + 16).</summary>
	internal const double DesignedHeight = 148;
	internal const double TextHeight = 94;

	private static readonly Windows.UI.ViewManagement.UISettings s_settings = new();

	private void FitTextSize() => Height = FluentFin.Core.Accessibility.TextScaledSize.Height(DesignedHeight, TextHeight, s_settings.TextScaleFactor);

	// the setting changes on Windows' own thread
	private void OnTextSizeChanged(Windows.UI.ViewManagement.UISettings sender, object args) => DispatcherQueue.TryEnqueue(FitTextSize);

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
