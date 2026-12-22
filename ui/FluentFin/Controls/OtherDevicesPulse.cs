using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.21 (On your other devices): <c>lc:OtherDevicesPulse.Home="{x:Bind ViewModel}"</c> on Home's row, in every theme: the row is read
/// once Home is drawn, and again every <see cref="HomeViewModel.OtherDevicesEvery"/> while its page is in the window and the window is in sight. Leaving Home stops the
/// timer; a minimized window asks nothing, nor does Home while the display is off (HomeViewModel.DevicesPause; design rule 5), and the row is read as soon as that ends.
/// </summary>
public static class OtherDevicesPulse
{
	public static readonly DependencyProperty HomeProperty =
		DependencyProperty.RegisterAttached("Home", typeof(HomeViewModel), typeof(OtherDevicesPulse), new PropertyMetadata(null, OnHomeChanged));

	private static readonly DependencyProperty TimerProperty =
		DependencyProperty.RegisterAttached("Timer", typeof(object), typeof(OtherDevicesPulse), new PropertyMetadata(null));

	private static readonly DependencyProperty AfterPauseProperty =
		DependencyProperty.RegisterAttached("AfterPause", typeof(object), typeof(OtherDevicesPulse), new PropertyMetadata(null));

	public static HomeViewModel? GetHome(DependencyObject d) => (HomeViewModel?)d.GetValue(HomeProperty);

	public static void SetHome(DependencyObject d, HomeViewModel? value) => d.SetValue(HomeProperty, value);

	private static void OnHomeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (d is not FrameworkElement row || e.OldValue is not null)
		{
			return;
		}

		row.Loaded += Row_Loaded;
		row.Unloaded += Row_Unloaded;
		if (row.IsLoaded)
		{
			Start(row);
		}
	}

	private static void Row_Loaded(object sender, RoutedEventArgs e) => Start((FrameworkElement)sender);

	private static void Row_Unloaded(object sender, RoutedEventArgs e)
	{
		var row = (FrameworkElement)sender;
		(row.GetValue(TimerProperty) as DispatcherQueueTimer)?.Stop();
		(row.GetValue(AfterPauseProperty) as IDisposable)?.Dispose();
		row.ClearValue(AfterPauseProperty);
	}

	private static void Start(FrameworkElement row)
	{
		if (row.GetValue(TimerProperty) is not DispatcherQueueTimer timer)
		{
			timer = row.DispatcherQueue.CreateTimer();
			timer.Interval = HomeViewModel.OtherDevicesEvery;
			timer.Tick += UiDispatch.WeakTick(row, "Home's other devices", static (element, ticked) =>
			{
				if (element.XamlRoot?.IsHostVisible == true && GetHome(element) is { } home)
				{
					_ = home.RefreshOtherDevices();
				}
			});
			row.SetValue(TimerProperty, timer);
		}

		timer.Start();
		(row.GetValue(AfterPauseProperty) as IDisposable)?.Dispose();
		var queue = row.DispatcherQueue;
		row.SetValue(AfterPauseProperty, GetHome(row)?.RefreshAfterPause(read => UiDispatch.Enqueue(queue, "Home's other devices, after a pause", read, DispatcherQueuePriority.Low)));
		// the first read waits for the page: the first screen never waits for the row (design rule 1)
		UiDispatch.Enqueue(row.DispatcherQueue, "Home's other devices, the first read", () => _ = GetHome(row)?.RefreshOtherDevices(), DispatcherQueuePriority.Low);
	}
}
