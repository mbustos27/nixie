using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Dialogs;

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Major 1): "Enter Kid's PIN": the prompt <see cref="SiloPinGate"/> opens by itself, once,
/// when Silo asks for the PIN of the profile in use. One PIN box; Continue checks it once (a wrong one is said and the prompt stays;
/// never retried by itself); Not now and Escape close it. Built in code, as "Who's watching" is; one size from first to last.
/// </summary>
public static class SiloPinDialog
{
	public const string Continue = "Continue";

	public const string NotNow = "Not now";

	/// <summary>The width of the PIN box, and of the title's lines.</summary>
	private const double ContentWidth = 360;

	/// <param name="closed">Cancelled when the profile is no longer the one in use (signed out, another profile): the prompt closes.</param>
	public static async Task<SiloPinAnswer> ShowAsync(XamlRoot? root, SiloPinPromptViewModel vm, CancellationToken closed)
	{
		if (root is null || closed.IsCancellationRequested)
		{
			return SiloPinAnswer.NotShown;
		}

		// (the words round: no text under the title: "Enter Kid's PIN", the box, Continue and Not now)
		var pin = new PasswordBox { Header = SiloPinWords.PinBox };
		AutomationProperties.SetName(pin, SiloPinWords.PinBox);
		var ring = new ProgressRing { Width = 16, Height = 16, IsActive = false, HorizontalAlignment = HorizontalAlignment.Left };
		AutomationProperties.SetName(ring, "Checking the PIN");
		var error = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false, IsOpen = false };
		AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);

		var dialog = new ContentDialog
		{
			Title = vm.Title,
			// one size from first to last: the ring's and the message's room is kept. Under the title's start: a long name made the
			// card wider than this, and the box stood in its middle, off to one side of the title
			Content = new StackPanel { Spacing = 12, Width = ContentWidth, MinHeight = 170, HorizontalAlignment = HorizontalAlignment.Left, Children = { pin, ring, error } },
			PrimaryButtonText = Continue,
			CloseButtonText = NotNow,
			DefaultButton = ContentDialogButton.Primary,
			XamlRoot = root,
		};
		// the card is no wider than the box and its margins (24 a side, the card's own border), so a long name's title wraps at the
		// box's width: one card width for any name
		FluentFin.Services.GlassDialog.SetPanelMaxWidth(dialog, ContentWidth + 50);
		dialog.Resources["ContentDialogMaxWidth"] = ContentWidth + 50;
		if (root.Content is FrameworkElement content)
		{
			dialog.RequestedTheme = content.ActualTheme;
		}

		void Show()
		{
			if (vm.Pin.Length == 0 && pin.Password.Length > 0)
			{
				pin.Password = ""; // a PIN checked (right or wrong) is gone from the box
			}

			ring.IsActive = vm.IsBusy;
			ring.Opacity = vm.IsBusy ? 1 : 0;
			pin.IsEnabled = !vm.IsBusy;
			dialog.IsPrimaryButtonEnabled = vm.CanContinue;
			error.Message = vm.ErrorMessage;
			error.IsOpen = vm.HasError;
		}

		vm.PropertyChanged += (_, _) => dialog.DispatcherQueue.TryEnqueue(Show);
		pin.PasswordChanged += (_, _) => vm.Pin = pin.Password;

		var renewed = false;
		dialog.PrimaryButtonClick += async (_, args) =>
		{
			var deferral = args.GetDeferral();
			try
			{
				error.IsOpen = false; // Narrator hears the bar as it opens: closed before each check, so the same words are said again
				renewed = await vm.ConfirmAsync(closed);
				args.Cancel = !renewed && !closed.IsCancellationRequested; // stays open for the words (no PIN, a wrong one, the profile locked)
				if (args.Cancel)
				{
					// the box is enabled again first: its own update is still queued here, a disabled box takes no focus, and the
					// keyboard stayed on Not now (seen on screen: Enter after a wrong PIN then closed the prompt)
					Show();
					pin.Focus(FocusState.Programmatic); // the box again, for another try by the person
				}
			}
			finally
			{
				deferral.Complete();
			}
		};

		Show();
		dialog.Opened += (_, _) => pin.Focus(FocusState.Programmatic);

		var gone = false;
		using var closing = closed.Register(() => dialog.DispatcherQueue.TryEnqueue(() =>
		{
			gone = true;
			dialog.Hide();
		}));
		try
		{
			await dialog.ShowAsync();
		}
		catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
		{
			return SiloPinAnswer.NotShown; // another dialog is open (only one can be): asked again at the next page
		}

		return renewed ? SiloPinAnswer.Renewed : gone ? SiloPinAnswer.NotShown : SiloPinAnswer.Declined;
	}
}
