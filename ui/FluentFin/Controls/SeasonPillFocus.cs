using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.4.1: a series page's season pills are an ItemsControl made anew for each season shown (Classic's, Drive-in's): the
/// pill pressed with the keyboard is gone with the old list, and the keyboard fell to the next thing in the page ("Season 2
/// details"). The pill of the season now shown gets it back, the way the pressed one had it (a ring only for the keyboard).
/// Nixie 1.13 (the review of the qol stream, Major 1): the pills are made anew for a recount too (a season marked from its menu, on
/// the series page or a season's own), so the season page's pills keep it as well, and the pill that had the keyboard gets it back
/// (the season marked, not the season shown); the season now shown when that one is gone, as before.
/// </summary>
internal static class SeasonPillFocus
{
	public static void Keep(Page page, SeriesViewModel viewModel, ItemsControl picker) => Keep(page, viewModel, () => viewModel.SeasonPills, picker);

	public static void Keep(Page page, SeasonViewModel viewModel, ItemsControl picker) => Keep(page, viewModel, () => viewModel.SeasonPills, picker);

	private static void Keep(Page page, ObservableObject viewModel, Func<List<SeasonPill>> pills, ItemsControl picker)
	{
		var had = FocusState.Unfocused;
		Guid? season = null;
		System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
		{
			if (e.PropertyName == nameof(SeriesViewModel.SeasonPills))
			{
				(had, season) = FocusedIn(page, picker);
			}
		};
		System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
		{
			if (e.PropertyName == nameof(SeriesViewModel.SeasonPills) && had is not FocusState.Unfocused)
			{
				var state = had;
				var on = season;
				had = FocusState.Unfocused;
				page.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusPill(pills(), picker, state, on));
			}
		};
		// Nixie 1.7.5 (review Major 3): only while the page is shown. Back hands the kept view model to a new page, and the
		// handlers, holding the page and its picker, kept every page left alive with it (one more for every Back)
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

	/// <summary>How the pill with the keyboard got it and its season, or Unfocused when no pill has it.</summary>
	private static (FocusState State, Guid? Season) FocusedIn(Page page, ItemsControl picker)
	{
		if (page.XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not Control focused)
		{
			return (FocusState.Unfocused, null);
		}

		for (DependencyObject? node = focused; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, picker))
			{
				return (focused.FocusState is FocusState.Unfocused ? FocusState.Programmatic : focused.FocusState, (focused.DataContext as SeasonPill)?.Dto.Id);
			}
		}

		return (FocusState.Unfocused, null);
	}

	private static void FocusPill(List<SeasonPill> pills, ItemsControl picker, FocusState state, Guid? season)
	{
		var index = season is { } id ? pills.FindIndex(p => p.Dto.Id == id) : -1;
		index = index >= 0 ? index : pills.FindIndex(p => p.IsCurrent);
		picker.UpdateLayout();
		if (index >= 0 && picker.ContainerFromIndex(index) is DependencyObject container
			&& VisualTreeHelper.GetChildrenCount(container) > 0 && VisualTreeHelper.GetChild(container, 0) is Control pill)
		{
			pill.Focus(state);
		}
	}
}
