using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Helpers;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Views;

public sealed partial class SelectServerPage : Page
{
	public SelectServerViewModel ViewModel { get; } = App.GetService<SelectServerViewModel>();

	/// <summary>The card's width: 560, or what the window leaves beside the card's 24 px margins when that is less (0: not laid out yet).</summary>
	public static double CardWidth(double viewport) => viewport > 0 ? Math.Max(0, Math.Min(560, viewport - 48)) : 560;

	private void FitCard()
	{
		var width = CardWidth(PageScroller.ViewportWidth);
		if (ServerCard.Width != width)
		{
			ServerCard.Width = width;
		}
	}

	public SelectServerPage()
	{
		InitializeComponent();

		// the card is as wide as the page allows, 560 at most (CardWidth). Set from here and not by an x:Bind to the scroller: a
		// binding to a named element makes the page's bindings class keep that element (Mem181Tests). Nothing to unhook: the
		// scroller and the card are this page's own elements, so the handlers live and die with the page
		PageScroller.SizeChanged += (_, _) => FitCard();
		Loaded += (_, _) => FitCard();

		// an error that appears or grows below a short window's edge is scrolled into view (three lines were cut at 640 x 480)
		ErrorBar.SizeChanged += (_, e) => { if (e.NewSize.Height > 0) { ErrorBar.StartBringIntoView(); } };

		// 1.1.4 (states): asks before a saved server goes (Cancel is the default)
		ViewModel.Confirm = prompt => Dialogs.ConfirmDialog.AskAsync(XamlRoot, prompt);

		// fluentfin-mpv: with no saved server, look for one on this network straight away (docs/research/ux-review.md F2)
		// 1.1.4 (states): the keyboard starts in the address box (the saved servers are one Shift+Tab away)
		Loaded += async (_, _) =>
		{
			SavedServersView.ItemsSource ??= ViewModel.Servers; // 174-signin: back on a page that was shown before (Unloaded below)
			TxtUrl.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
			SayOpeningLine();
			await ViewModel.OnShown();
		};

		// 1.9.1 (silo): the Silo sign-in opens with empty boxes and the keyboard in its name box; closed (cancelled, signed in), the
		// password and PIN typed are gone from the boxes (their text is not bound), and the keyboard returns to the address box
		ViewModel.Silo.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName != nameof(ViewModel.Silo.IsOpen))
			{
				return;
			}

			SiloPassword.Password = "";
			SiloPin.Password = "";
			Microsoft.UI.Xaml.Controls.Control first = !ViewModel.Silo.IsOpen ? TxtUrl : ViewModel.Silo.Username.Length > 0 ? SiloPassword : SiloUsername;
			first.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
		};

		// 174-signin: the list lets go of the saved servers when the page goes. The collection is the settings' and outlives
		// the page: a server page left for the sign-in page kept listening, and Remove on the next one threw in that old
		// list's handler (COMException, "Unspecified error") after the file was saved and before this page's list heard of
		// it, so the removed server stayed on the list.
		Unloaded += (_, _) => SavedServersView.ItemsSource = null;

		// 1.9.1 (silo): a sign-in under way ends with the page (its code withdrawn, its native session ended)
		Unloaded += (_, _) => _ = ViewModel.Silo.LeaveAsync();

		// 1.9.1 (silo): each new step puts the keyboard on its first control
		ViewModel.Silo.FocusRequested += (_, target) => DispatcherQueue.TryEnqueue(() =>
		{
			Microsoft.UI.Xaml.UIElement? control = target switch
			{
				"username" => SiloUsername,
				"password" => SiloPassword, // 1.11 (silo, S1): a saved Silo server's sign-in opens with its name
				"profile" => SiloProfileBox,
				"code" => SiloCodeText,
				_ => null,
			};
			control?.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
		});
	}

	/// <summary>
	/// 174-sessions (BS-M3): the line the page opens with (why the start didn't sign in) is said to Narrator too: an InfoBar
	/// open from the start announces nothing, and the keyboard is in the address box.
	/// </summary>
	private void SayOpeningLine()
	{
		if (!ViewModel.HasError)
		{
			return;
		}

		var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(ErrorBar) ?? Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(ErrorBar);
		peer?.RaiseNotificationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationKind.Other,
			Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationProcessing.ImportantMostRecent, ViewModel.ErrorMessage, "NixieServerPageLine");
	}

	private void InputFieldKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (sender is not TextBox tb)
		{
			return;
		}

		if (e.Key == Windows.System.VirtualKey.Enter)
		{
			ViewModel.CheckConnectivityAndGoToLoginCommand.Execute(tb.Text);
		}
	}

	// 1.9.1 (silo): the Silo sign-in's boxes (a PasswordBox has no binding of its own)
	private void SiloPassword_PasswordChanged(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => ViewModel.Silo.Password = SiloPassword.Password;

	private void SiloPin_PasswordChanged(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => ViewModel.Silo.Pin = SiloPin.Password;

	private void SiloPassword_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter && ViewModel.Silo.SignInCommand.CanExecute(null))
		{
			ViewModel.Silo.SignInCommand.Execute(null);
		}
	}

	private void SiloPin_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter && ViewModel.Silo.ContinueCommand.CanExecute(null))
		{
			ViewModel.Silo.ContinueCommand.Execute(null);
		}
	}

	/// <summary>1.9.1 (silo): the saved servers (and with them Find) stay out of the way while the Silo sign-in is open.</summary>
	public static Microsoft.UI.Xaml.Visibility SavedServersShown(bool hasServers, bool siloOpen) =>
		hasServers && !siloOpen ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

	/// <summary>1.1.4 (states): a saved server's address under its name (the address this PC uses first).</summary>
	public static string AddressOf(string localUrl, string publicUrl) =>
		!string.IsNullOrWhiteSpace(localUrl) ? localUrl.Trim() : publicUrl?.Trim() ?? "";

	/// <summary>1.2.0 (the button review, S9 and S11): a row's Remove, named after the server ("Remove Living room").</summary>
	public static string RemoveName(string displayName) =>
		string.IsNullOrWhiteSpace(displayName) ? "Remove" : $"Remove {displayName.Trim()}";

	/// <summary>The More options button of a saved server's row, named after it ("More options for Living room").</summary>
	public static string MoreOptionsName(string displayName) =>
		string.IsNullOrWhiteSpace(displayName) ? "More options" : $"More options for {displayName.Trim()}";

	/// <summary>1.22: a row's undo of "Remember this network", named after the server ("Forget remembered networks for Living room").</summary>
	public static string AskAgainName(string displayName) =>
		string.IsNullOrWhiteSpace(displayName) ? SelectServerViewModel.AskAgainText : $"{SelectServerViewModel.AskAgainText} for {displayName.Trim()}";

	/// <summary>
	/// 1.22: a row's menu opens (More options, or the context menu): the undo is in it only while a network is remembered for
	/// that server (a saved server doesn't say when that changes, so it is read at each opening).
	/// </summary>
	private void ServerMenu_Opening(object? sender, object e)
	{
		if (sender is not MenuFlyout menu)
		{
			return;
		}

		foreach (var item in menu.Items.OfType<MenuFlyoutItem>().Where(x => x.Text == SelectServerViewModel.AskAgainText))
		{
			item.Visibility = SelectServerViewModel.CanAskAgain(item.Tag as SavedServer) ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
		}
	}

	/// <summary>1.22: the undo on a row. Only that: the server stays, nothing signs in, and the page says what was done.</summary>
	private void AskAgain_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
	{
		if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: SavedServer server })
		{
			ViewModel.AskAgainCommand.Execute(server);
		}
	}

	/// <summary>
	/// Remove on a row (its More options menu, or its context menu). The row that had the keyboard is gone with the server:
	/// the keyboard goes to the row now in its place (or the last one), else to the address box.
	/// </summary>
	private async void RemoveServer_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
	{
		if (sender is not Microsoft.UI.Xaml.FrameworkElement { Tag: SavedServer server })
		{
			return;
		}

		var index = ViewModel.Servers.IndexOf(server);
		await ViewModel.RemoveServerCommand.ExecuteAsync(server);
		if (ViewModel.Servers.Contains(server))
		{
			return; // Cancel: the dialog gives the keyboard back to the More options button
		}

		var next = SelectServerViewModel.FocusAfterRemove(index, ViewModel.Servers.Count);
		// after the list has laid itself out again without the row
		DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
		{
			if (next is int row && SavedServersView.ScrollView?.Content is ItemsRepeater repeater && repeater.TryGetElement(row) is Microsoft.UI.Xaml.Controls.Control container)
			{
				container.Focus(Microsoft.UI.Xaml.FocusState.Keyboard);
			}
			else
			{
				TxtUrl.Focus(Microsoft.UI.Xaml.FocusState.Keyboard);
			}
		});
	}

	/// <summary>
	/// 174-signin (a friend's report): a press on a row's More options opens its menu and nothing else. The button takes
	/// the press as its click, but not the tap that comes with it, and the row (ItemContainer) invokes on a tap: the
	/// server's sign-in opened over the menu, so Remove could not be pressed. A double click the same.
	/// </summary>
	private void MoreOptions_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => e.Handled = true;

	private void MoreOptions_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) => e.Handled = true;

	private void ServerSelected(ItemsView sender, ItemsViewItemInvokedEventArgs args)
	{
		if (args.InvokedItem is not SavedServer server)
		{
			return;
		}

		ViewModel.OpenSavedServerCommand.Execute(server); // 1.11 (silo, S1): a Silo server opens Silo's own sign-in
	}

}
