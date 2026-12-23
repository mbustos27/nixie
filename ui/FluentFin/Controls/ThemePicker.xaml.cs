using FluentFin.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>Nixie 1.3.0: the layout theme picker's tiles (ThemePicker.xaml) over a <see cref="ThemePickerViewModel"/>.</summary>
public sealed partial class ThemePicker : UserControl
{
	public ThemePicker()
	{
		InitializeComponent();
		// 1.23.1: the tiles hear their options only while they are shown. XAML holds the view model by a plain COM reference (a
		// collection can't see through it), and its options held these tiles by this handler: every visit to Settings left its
		// theme tiles alive, and through the view model every view model of that visit (4 to 5 MB a visit, with no end).
		Loaded += (_, _) => Hear(ViewModel);
		Unloaded += (_, _) =>
		{
			if (!IsLoaded) // (an Unloaded that comes after the tiles were shown again leaves them listening)
			{
				Hear(null);
			}
		};
	}

	private ThemePickerViewModel? _heard;

	/// <summary>The one view model whose options are heard (none: the tiles left the screen).</summary>
	private void Hear(ThemePickerViewModel? vm)
	{
		if (ReferenceEquals(_heard, vm))
		{
			return;
		}

		if (_heard is { } old)
		{
			foreach (var option in old.Options)
			{
				option.PropertyChanged -= OnOptionChanged;
			}
		}

		_heard = vm;
		if (vm is not null)
		{
			foreach (var option in vm.Options)
			{
				option.PropertyChanged += OnOptionChanged;
				if (Options.ContainerFromItem(option) is GridViewItem tile)
				{
					AutomationProperties.SetName(tile, TileName(option)); // (what changed while they were away)
				}
			}
		}
	}

	public static readonly DependencyProperty ViewModelProperty =
		DependencyProperty.Register(nameof(ViewModel), typeof(ThemePickerViewModel), typeof(ThemePicker), new PropertyMetadata(null, OnViewModelChanged));

	public ThemePickerViewModel? ViewModel
	{
		get => (ThemePickerViewModel?)GetValue(ViewModelProperty);
		set => SetValue(ViewModelProperty, value);
	}

	private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		var picker = (ThemePicker)d;
		picker.Hear(picker.IsLoaded ? e.NewValue as ThemePickerViewModel : null); // (not shown yet: heard from its Loaded)
		picker.Bindings.Update();
	}

	/// <summary>Moves the keyboard to the tile of the selected theme (the "Choose a look" step opens on it).</summary>
	public void FocusSelected()
	{
		if (Options.SelectedItem is { } item && Options.ContainerFromItem(item) is GridViewItem tile)
		{
			tile.Focus(FocusState.Keyboard);
		}
		else
		{
			Options.Focus(FocusState.Keyboard);
		}
	}

	/// <summary>The name Narrator reads for an option's tile.</summary>
	public static string TileName(ThemeOption option) => option.IsActive ? $"{option.AutomationName} In use." : option.AutomationName;

	private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
	{
		if (args.Item is ThemeOption option)
		{
			AutomationProperties.SetName(args.ItemContainer, TileName(option));
		}
	}

	private void OnOptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (sender is ThemeOption option && e.PropertyName == nameof(ThemeOption.IsActive) && Options.ContainerFromItem(option) is GridViewItem tile)
		{
			AutomationProperties.SetName(tile, TileName(option));
		}
	}
}
