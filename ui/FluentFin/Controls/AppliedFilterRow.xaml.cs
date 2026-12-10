using System.ComponentModel;
using CommunityToolkit.WinUI;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>Nixie 1.4.0: the applied-filter row (see AppliedFilterRow.xaml); it shows itself only while a filter is on.</summary>
public sealed partial class AppliedFilterRow : UserControl
{
	[GeneratedDependencyProperty]
	public partial LibraryViewModel? ViewModel { get; set; }

	public AppliedFilterRow()
	{
		InitializeComponent();
		Visibility = Visibility.Collapsed;
	}

	private LibraryViewModel? _watched;

	partial void OnViewModelChanged(LibraryViewModel? newValue)
	{
		if (_watched is not null)
		{
			_watched.PropertyChanged -= ViewModel_PropertyChanged;
		}

		_watched = newValue;
		if (newValue is not null)
		{
			newValue.PropertyChanged += ViewModel_PropertyChanged;
		}

		Bindings.Update();
		Show();
	}

	private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		switch (e.PropertyName)
		{
			case nameof(LibraryViewModel.HasAppliedFilters) or nameof(LibraryViewModel.AppliedFilters) or nameof(LibraryViewModel.CanSaveFilter) or nameof(LibraryViewModel.IsForYou):
				Show();
				break;
			case nameof(LibraryViewModel.ShowingText):
				// the count line is a polite live region: Narrator hears the new count (Nixie 1.4.1: not for each page of a big
				// library as it arrives; for the user's own change, and once every page is in)
				if (Visibility == Visibility.Visible && ViewModel?.UpdatingFromPage != true && FrameworkElementAutomationPeer.FromElement(ShowingLine) is { } peer)
				{
					peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
				}

				break;
		}
	}

	private void Show()
	{
		Visibility = ViewModel is { HasAppliedFilters: true, IsForYou: false } ? Visibility.Visible : Visibility.Collapsed; // 1.13 (D2): not under For you
		SaveButton.Visibility = ViewModel?.CanSaveFilter == true ? Visibility.Visible : Visibility.Collapsed;
	}

	// ---- 1.6 colpage: Save as collection ---------------------------------------------------------------------------------

	private bool _saving;

	private void SaveFlyout_Opening(object? sender, object e)
	{
		// 1.6.1 (colpage queue): a save still on its way (the flyout closed meanwhile) keeps Save off: it never saves twice
		_saving = ViewModel?.IsSavingFilter == true;
		SaveName.Text = ViewModel is { } vm ? vm.SuggestedSaveName : ""; // 1.13 (D2): a genre page's genre in it
		SaveName.SelectAll();
		SaveMessage.Text = _saving ? "Saving the last one…" : ViewModel?.SaveFilterWords ?? "These filters, kept on this PC as a collection."; // the 1.12 review (Major): what Save keeps
		SaveConfirm.IsEnabled = !_saving && LibraryPresets.IsValidName(SaveName.Text);
		DispatcherQueue.TryEnqueue(() => SaveName.Focus(FocusState.Programmatic));
	}

	private void SaveName_TextChanged(object sender, TextChangedEventArgs e) => SaveConfirm.IsEnabled = !_saving && LibraryPresets.IsValidName(SaveName.Text);

	private void SaveName_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter && SaveConfirm.IsEnabled)
		{
			e.Handled = true;
			SaveConfirm_Click(SaveConfirm, new RoutedEventArgs());
		}
	}

	private async void SaveConfirm_Click(object sender, RoutedEventArgs e)
	{
		if (ViewModel is not { } vm || _saving)
		{
			return;
		}

		_saving = true;
		SaveConfirm.IsEnabled = false;
		var name = SaveName.Text.Trim();
		var saved = await vm.SaveFilterAs(name);
		_saving = false;
		if (saved)
		{
			// closed meanwhile (Esc, a click away): the keyboard stays where the user took it
			if (SaveFlyout.IsOpen)
			{
				SaveFlyout.Hide();
				SaveButton.Focus(FocusState.Programmatic);
			}

			return;
		}

		// said in the flyout, which stays open with the name kept (a Nixie message, never nothing)
		SaveMessage.Text = vm.SaveFilterFailure ?? $"Couldn't save \"{name}\". Try again, or another name."; // the 1.12 review (Major): Silo's refusal in Nixie's words
		SaveConfirm.IsEnabled = LibraryPresets.IsValidName(SaveName.Text);
	}

	private void SaveCancel_Click(object sender, RoutedEventArgs e) => SaveFlyout.Hide();

	private void Chip_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Control { Tag: AppliedFilter filter } chip && ViewModel is { } vm)
		{
			// the focus goes to the next chip (or Clear all) rather than nowhere, the way it came (a ring for the keyboard)
			var index = vm.AppliedFilters.ToList().IndexOf(filter);
			var state = chip.FocusState is FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
			vm.RemoveFilter(filter);
			DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusAfterRemove(index, state));
		}
	}

	private void FocusAfterRemove(int index, FocusState state)
	{
		if (Visibility != Visibility.Visible)
		{
			return; // the last filter is off: the row went; the page keeps the focus where WinUI puts it
		}

		var count = ViewModel?.AppliedFilters.Count ?? 0;
		if (count > 0 && Chips.ContainerFromIndex(Math.Min(index, count - 1)) is ContentPresenter { } presenter
			&& Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(presenter) > 0
			&& Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(presenter, 0) is Control chip)
		{
			chip.Focus(state);
			return;
		}

		ClearAllButton.Focus(state);
	}
}
