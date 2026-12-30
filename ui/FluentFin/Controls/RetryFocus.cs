using System.ComponentModel;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.12: a series page's Try again goes away once the seasons (or a season's episodes) are in. The keyboard that was on it goes to
/// the first episode, or to the seasons when there is none; it fell to the top bar's Back. Not once the user has moved on.
/// </summary>
internal static class RetryFocus
{
	private const int Tries = 15;

	/// <param name="toEpisode">Puts the keyboard on the page's first episode; false while there is none to take it.</param>
	/// <param name="seasons">The page's seasons, for a season with no episodes.</param>
	public static void Keep(Page page, SeriesViewModel viewModel, Button retry, Func<FocusState, bool> toEpisode, FrameworkElement seasons)
	{
		var had = FocusState.Unfocused;
		PropertyChangingEventHandler changing = (_, e) =>
		{
			if (e.PropertyName == nameof(SeriesViewModel.EpisodesFailed))
			{
				had = page.XamlRoot is { } root && ReferenceEquals(FocusManager.GetFocusedElement(root), retry) ? retry.FocusState : FocusState.Unfocused;
			}
		};
		PropertyChangedEventHandler changed = (_, e) =>
		{
			if (e.PropertyName == nameof(SeriesViewModel.EpisodesFailed) && had is not FocusState.Unfocused && !viewModel.EpisodesFailed)
			{
				var state = had;
				had = FocusState.Unfocused;
				Take(page, state, Environment.TickCount64, toEpisode, seasons, Tries);
			}
		};
		Services.WhileLoaded.Hold(page,
			() =>
			{
				viewModel.PropertyChanging += changing;
				viewModel.PropertyChanged += changed;
			},
			() =>
			{
				viewModel.PropertyChanging -= changing;
				viewModel.PropertyChanged -= changed;
			});
	}

	private static void Take(Page page, FocusState state, long at, Func<FocusState, bool> toEpisode, FrameworkElement seasons, int tries) =>
		page.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, async () =>
		{
			if (App.IsClosing || page.XamlRoot is null || Services.ArrivalFocus.UserActedAt > at || Services.ArrivalFocus.OpenPopups(page.XamlRoot) > 0)
			{
				return;
			}

			page.UpdateLayout();
			if (toEpisode(state) || (tries <= 1 && First(seasons, state)) || tries <= 1)
			{
				return;
			}

			await Task.Delay(50); // the episodes are drawn a moment after they are in
			Take(page, state, at, toEpisode, seasons, tries - 1);
		});

	/// <summary>Puts the keyboard on the first thing in <paramref name="within"/> that takes it.</summary>
	public static bool First(FrameworkElement within, FocusState state) =>
		within.Visibility == Visibility.Visible && FocusManager.FindFirstFocusableElement(within) is Control first && first.Focus(state);
}
