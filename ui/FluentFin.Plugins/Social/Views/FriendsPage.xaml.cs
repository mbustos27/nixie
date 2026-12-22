using System;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;

namespace FluentFin.Plugins.Social.Views;

/// <summary>Nixie 1.19 (social): the Friends page. The logic is in <see cref="FriendsViewModel"/> (tested in Core); this adds the clipboard and the buttons' clicks.</summary>
public sealed partial class FriendsPage : Page
{
	public FriendsViewModel ViewModel { get; } = Locator.GetService<FriendsViewModel>();

	public FriendsPage()
	{
		InitializeComponent();
		ViewModel.Load();
		Unloaded += (_, _) => ViewModel.Leave();
	}

	public Visibility NotHasSuggestions(bool has) => has ? Visibility.Collapsed : Visibility.Visible;

	private void OnCopyCode(object sender, RoutedEventArgs e)
	{
		var data = new DataPackage();
		data.SetText(ViewModel.MyCode);
		Clipboard.SetContent(data);
		ViewModel.Notice = "Your code is copied. Send it to a friend.";
	}

	/// <summary>1.21 (friend inbox)</summary>
	private void OnCopyLink(object sender, RoutedEventArgs e)
	{
		var data = new DataPackage();
		data.SetText(ViewModel.MyLink);
		Clipboard.SetContent(data);
		ViewModel.Notice = ViewModel.LinkCopied;
	}

	private void OnAnswer(object sender, RoutedEventArgs e) => ViewModel.AnswerCommand.Execute((sender as FrameworkElement)?.Tag as AddQuestion);

	private void OnDecline(object sender, RoutedEventArgs e) => ViewModel.DeclineCommand.Execute((sender as FrameworkElement)?.Tag as AddQuestion);

	private void OnWatchTogether(object sender, RoutedEventArgs e) => _ = WatchTogetherViewModel.ShowScreen?.Invoke();

	private void OnSaveName(object sender, RoutedEventArgs e) => ViewModel.SaveNameCommand.Execute(NameBox.Text);

	private void OnAdd(object sender, RoutedEventArgs e)
	{
		ViewModel.PasteCommand.Execute(PasteBox.Text);
		PasteBox.Text = "";
	}

	private void OnPasteCode(object sender, TextControlPasteEventArgs e) => FluentFin.UI.Core.CodePaste.OnPaste(sender, e);

	private void OnPasteKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter)
		{
			e.Handled = true;
			OnAdd(sender, e);
		}
	}

	private async void OnPasteClipboard(object sender, RoutedEventArgs e)
	{
		try
		{
			var view = Clipboard.GetContent();
			var text = view.Contains(StandardDataFormats.Text) ? await view.GetTextAsync() : "";
			ViewModel.PasteCommand.Execute(text);
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
		{
			ViewModel.Notice = "Nixie couldn't read the clipboard. Paste into the box instead.";
		}
	}

	private void OnFind(object sender, RoutedEventArgs e) => ViewModel.FindCommand.Execute((sender as FrameworkElement)?.Tag as PackTitle);

	private void OnDismiss(object sender, RoutedEventArgs e) => ViewModel.DismissCommand.Execute((sender as FrameworkElement)?.Tag as string);

	private void OnRemove(object sender, RoutedEventArgs e) => ViewModel.RemoveFriendCommand.Execute((sender as FrameworkElement)?.Tag as string);
}
