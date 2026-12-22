using System.ComponentModel;
using CommunityToolkit.WinUI;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Views;

/// <summary>Nixie 1.21: the release calendar (<see cref="CalendarViewModel"/>; see CalendarPage.xaml).</summary>
public sealed partial class CalendarPage : Page
{
	public CalendarViewModel ViewModel { get; } = App.GetService<CalendarViewModel>();

	private bool _focused;
	private bool _returned;
	private CalendarRow? _keyboardOn;

	public CalendarPage() => InitializeComponent();

	// Back shows the view model kept (IKeptOnBack), so the page hears it only while it is shown
	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		_returned = e.NavigationMode is NavigationMode.Back or NavigationMode.Forward;
		ViewModel.State.PropertyChanged += OnStateChanged;
		ViewModel.PropertyChanging += OnChanging;
		ViewModel.PropertyChanged += OnChanged;
		base.OnNavigatedTo(e);
		FocusOnArrival();
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		ViewModel.State.PropertyChanged -= OnStateChanged;
		ViewModel.PropertyChanging -= OnChanging;
		ViewModel.PropertyChanged -= OnChanged;
		base.OnNavigatedFrom(e);
	}

	private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(LoadState.Status))
		{
			FocusOnArrival();
		}
	}

	// arriving, the keyboard is on the first line, or the one Back returns to, not left on the Account button (the app's one arrival rule)
	private void FocusOnArrival()
	{
		if (_focused || !ViewModel.State.IsLoaded)
		{
			return;
		}

		if (!IsLoaded)
		{
			void OnLoaded(object sender, RoutedEventArgs e)
			{
				Loaded -= OnLoaded;
				FocusOnArrival();
			}

			Loaded += OnLoaded;
			return;
		}

		_focused = true;
		var back = _returned ? ViewModel.Opened : null;
		UiDispatch.Enqueue(DispatcherQueue, "the calendar's arrival focus", () => ArrivalFocus.TryTake(this, back is null ? "the first line" : "the line Back returns to",
			() => FocusLine(back) || FocusFirstLine()), Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
	}

	// the lines are about to be replaced (read again behind Back): the keyboard goes back to its line
	private void OnChanging(object? sender, PropertyChangingEventArgs e)
	{
		if (e.PropertyName == nameof(CalendarViewModel.Sections))
		{
			_keyboardOn = XamlRoot is { } root && FocusManager.GetFocusedElement(root) is FrameworkElement { Tag: CalendarRow row } ? row : null;
		}
	}

	private void OnChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(CalendarViewModel.Sections) && _keyboardOn is { } row)
		{
			_keyboardOn = null;
			UiDispatch.Enqueue(DispatcherQueue, "the calendar's keyboard, its lines read again", () => _ = FocusLine(row) || FocusFirstLine(), Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
		}
	}

	private bool FocusLine(CalendarRow? row)
	{
		if (row is null)
		{
			return false;
		}

		SectionsView.UpdateLayout();
		return SectionsView.FindDescendants().OfType<Button>().FirstOrDefault(x => x.Tag is CalendarRow line && CalendarViewModel.SameLine(line, row)) is { } button
			&& button.Focus(FocusState.Programmatic);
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
