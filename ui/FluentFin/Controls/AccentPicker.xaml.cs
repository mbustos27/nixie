using FluentFin.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>Nixie 1.13: the accent colour swatches (AccentPicker.xaml) over an <see cref="AccentPickerViewModel"/>.</summary>
public sealed partial class AccentPicker : UserControl
{
	public AccentPicker()
	{
		InitializeComponent();
	}

	public static readonly DependencyProperty ViewModelProperty =
		DependencyProperty.Register(nameof(ViewModel), typeof(AccentPickerViewModel), typeof(AccentPicker), new PropertyMetadata(null, (d, _) => ((AccentPicker)d).Bindings.Update()));

	public AccentPickerViewModel? ViewModel
	{
		get => (AccentPickerViewModel?)GetValue(ViewModelProperty);
		set => SetValue(ViewModelProperty, value);
	}
}
