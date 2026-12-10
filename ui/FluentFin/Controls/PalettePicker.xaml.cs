using FluentFin.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>Nixie 1.14: the palette chips (PalettePicker.xaml) over a <see cref="PalettePickerViewModel"/>, in the side the app is drawn in.</summary>
public sealed partial class PalettePicker : UserControl
{
	public PalettePicker()
	{
		InitializeComponent();
		Loaded += (_, _) => ViewModel?.SetLight(ActualTheme == ElementTheme.Light);
		ActualThemeChanged += (_, _) => ViewModel?.SetLight(ActualTheme == ElementTheme.Light);
	}

	public static readonly DependencyProperty ViewModelProperty =
		DependencyProperty.Register(nameof(ViewModel), typeof(PalettePickerViewModel), typeof(PalettePicker), new PropertyMetadata(null, (d, _) => ((PalettePicker)d).Bindings.Update()));

	public PalettePickerViewModel? ViewModel
	{
		get => (PalettePickerViewModel?)GetValue(ViewModelProperty);
		set => SetValue(ViewModelProperty, value);
	}
}
