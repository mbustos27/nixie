using FluentFin.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Dialogs;

/// <summary>
/// Nixie 1.11 (silo, S1, B9): "Who's watching" (Account > Switch profile, on a native Silo sign-in): the account's profiles, the one in use
/// marked; a PIN profile asks its PIN, checked once per Continue (a wrong one is said and the dialog stays; never retried by itself). The
/// pick, or null (Cancel, Escape, the profile already in use). Built in code, as the other sign-in dialog is; one size from first to last.
/// </summary>
public static class SiloProfileDialog
{
	public const string Title = "Who's watching?";

	public static async Task<SiloProfilePick?> ShowAsync(XamlRoot? root, SiloProfilePickerViewModel vm)
	{
		if (root is null)
		{
			return null;
		}

		var list = new ListView { SelectionMode = ListViewSelectionMode.Single, ItemsSource = vm.Profiles, DisplayMemberPath = nameof(SiloProfileChoice.Label), MaxHeight = 320 };
		AutomationProperties.SetName(list, "Profiles");
		var pin = new PasswordBox { Header = "PIN" };
		AutomationProperties.SetName(pin, "PIN");
		var ring = new ProgressRing { Width = 16, Height = 16, IsActive = false, HorizontalAlignment = HorizontalAlignment.Left };
		AutomationProperties.SetName(ring, "Working");
		var error = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false, IsOpen = false };
		AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);

		var dialog = new ContentDialog
		{
			Title = Title,
			Content = new StackPanel { Spacing = 12, MinWidth = 360, MinHeight = 260, Children = { list, pin, ring, error } },
			PrimaryButtonText = "Continue",
			CloseButtonText = "Cancel",
			DefaultButton = ContentDialogButton.Primary,
			XamlRoot = root,
		};
		if (root.Content is FrameworkElement content)
		{
			dialog.RequestedTheme = content.ActualTheme;
		}

		void Show()
		{
			list.SelectedItem = vm.Selected;
			pin.Visibility = vm.ShowPin ? Visibility.Visible : Visibility.Collapsed;
			if (vm.Pin.Length == 0 && pin.Password.Length > 0)
			{
				pin.Password = ""; // a PIN checked (right or wrong) is gone from the box
			}

			ring.IsActive = vm.IsBusy;
			ring.Visibility = vm.IsBusy ? Visibility.Visible : Visibility.Collapsed;
			dialog.IsPrimaryButtonEnabled = vm.CanContinue;
			error.Message = vm.ErrorMessage;
			error.IsOpen = vm.HasError;
		}

		vm.PropertyChanged += (_, _) => dialog.DispatcherQueue.TryEnqueue(Show);
		vm.Post = action => dialog.DispatcherQueue.TryEnqueue(() => action()); // 1.22: a refusal heard on another thread while it is open
		list.SelectionChanged += (_, _) =>
		{
			if (list.SelectedItem is SiloProfileChoice choice && !ReferenceEquals(choice, vm.Selected))
			{
				vm.Selected = choice;
				vm.ErrorMessage = "";
				if (vm.ShowPin)
				{
					dialog.DispatcherQueue.TryEnqueue(() => pin.Focus(FocusState.Programmatic));
				}
			}
		};
		pin.PasswordChanged += (_, _) => vm.Pin = pin.Password;

		SiloProfilePick? picked = null;
		dialog.PrimaryButtonClick += async (_, args) =>
		{
			var deferral = args.GetDeferral();
			try
			{
				picked = await vm.ConfirmAsync();
				// stays open for a word to read (no PIN, a wrong one, the profile locked); the profile in use closes it, nothing switched
				args.Cancel = picked is null && vm.HasError;
			}
			finally
			{
				deferral.Complete();
			}
		};

		Show();
		dialog.Opened += async (_, _) =>
		{
			await vm.LoadAsync();
			Show();
			list.Focus(FocusState.Programmatic);
		};

		try
		{
			await dialog.ShowAsync();
		}
		catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
		{
			return null; // another dialog is open (only one can be)
		}

		return picked;
	}
}
