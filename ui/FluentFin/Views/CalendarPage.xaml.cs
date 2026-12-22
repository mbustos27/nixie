using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Views;

/// <summary>Nixie 1.21: the release calendar (<see cref="CalendarViewModel"/>; see CalendarPage.xaml).</summary>
public sealed partial class CalendarPage : Page
{
	public CalendarViewModel ViewModel { get; } = App.GetService<CalendarViewModel>();

	public CalendarPage() => InitializeComponent();

	private void Line_Click(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement { Tag: CalendarRow row })
		{
			ViewModel.OpenCommand.Execute(row);
		}
	}
}
