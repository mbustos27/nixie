using FluentFin.Core.Social;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Dialogs.Views;

/// <summary>Suggest on a friend's card: see the XAML. <see cref="DialogCommands.SuggestTitleAsync"/> shows it.</summary>
public sealed partial class SuggestTitleDialog
{
	public SuggestTitleViewModel ViewModel { get; }

	public SuggestTitleDialog(SuggestTitleViewModel viewModel)
	{
		ViewModel = viewModel;
		InitializeComponent();
		Opened += (_, _) => TitleSearchBox.Focus(FocusState.Programmatic);
		Closed += (_, _) => ViewModel.Close();
	}

	/// <summary>Down goes into what was found; Enter picks the first of it, and doesn't press Send on the way.</summary>
	private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key is Windows.System.VirtualKey.Down or Windows.System.VirtualKey.Enter && ViewModel.Found.Count > 0)
		{
			e.Handled = true;
			ViewModel.Picked ??= ViewModel.Found[0];
			FoundList.UpdateLayout();
			(FoundList.ContainerFromItem(ViewModel.Picked) as Microsoft.UI.Xaml.Controls.Control)?.Focus(FocusState.Keyboard);
		}
		else if (e.Key == Windows.System.VirtualKey.Enter)
		{
			e.Handled = true;
		}
	}
}
