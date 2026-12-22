using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Views;

/// <summary>Nixie 1.21: the release calendar (<see cref="CalendarViewModel"/>; see CalendarPage.xaml).</summary>
public sealed partial class CalendarPage : Page
{
	public CalendarViewModel ViewModel { get; } = App.GetService<CalendarViewModel>();

	private bool _focused;

	public CalendarPage()
	{
		InitializeComponent();
		// arriving, the keyboard is on the first line, not left on the Account button (the app's one arrival rule)
		ViewModel.State.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(LoadState.Status) && ViewModel.State.IsLoaded && !_focused)
			{
				_focused = true;
				UiDispatch.Enqueue(DispatcherQueue, "the calendar's arrival focus", () => ArrivalFocus.TryTake(this, "the first line", FocusFirstLine),
					Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
			}
		};
	}

	private bool FocusFirstLine()
	{
		SectionsView.UpdateLayout();
		return FocusManager.FindFirstFocusableElement(SectionsView) is Control line && line.Focus(FocusState.Programmatic);
	}

	private void Line_Click(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement { Tag: CalendarRow row })
		{
			ViewModel.OpenCommand.Execute(row);
		}
	}
}
