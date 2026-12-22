using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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
		KeepFocusInTheLists();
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

	private async void OnAnswer(object sender, RoutedEventArgs e)
	{
		// 1.21.1: while "Add Sam?" is open the keyboard is in that window, and the row may go before it comes back
		_answering = true;
		try
		{
			await ViewModel.AnswerCommand.ExecuteAsync((sender as FrameworkElement)?.Tag as AddQuestion);
		}
		finally
		{
			_answering = false;
			if (_afterAnswer is { } move)
			{
				_afterAnswer = null;
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => move());
			}
		}
	}

	private void OnDecline(object sender, RoutedEventArgs e) => ViewModel.DeclineCommand.Execute((sender as FrameworkElement)?.Tag as AddQuestion);

	private void OnWatchTogether(object sender, RoutedEventArgs e) => _ = WatchTogetherViewModel.ShowScreen?.Invoke();

	// Nixie 1.23 (one-click invites): a friend's row: the invite screen with that friend picked
	private void OnWatchWith(object sender, RoutedEventArgs e) => _ = WatchTogetherViewModel.ShowFor?.Invoke((sender as FrameworkElement)?.Tag as string, null);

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

	// ---- Nixie 1.21.1 (accessibility): Answer, Don't add, Dismiss and Remove take their own row out of its list, and the
	// keyboard went with it (Narrator began again at the top of the page). The focus now goes to the same button of the row
	// that takes its place, else of the row before, else to the page's first control (RowFocus, tested in Core). Keyboard and
	// gamepad alike; a mouse click keeps its own focus state, so no focus ring appears that wasn't there.

	private INotifyCollectionChanged[] _lists = [];
	private ItemsControl? _rowHost; // the list whose row holds the keyboard
	private object? _rowItem;
	private Button? _rowButton;
	private int _rowOrdinal;
	private FocusState _rowState;
	private bool _answering;
	private Action? _afterAnswer; // a move that waits for "Add Sam?" to close: nothing takes the keyboard from an open window

	private void KeepFocusInTheLists()
	{
		_lists = [ViewModel.Asking, ViewModel.Suggestions, ViewModel.Friends];
		Loaded += (_, _) =>
		{
			foreach (var list in _lists)
			{
				list.CollectionChanged -= OnRowsChanged;
				list.CollectionChanged += OnRowsChanged;
			}

			FocusManager.GotFocus -= OnWindowGotFocus;
			FocusManager.GotFocus += OnWindowGotFocus;
		};
		Unloaded += (_, _) =>
		{
			foreach (var list in _lists)
			{
				list.CollectionChanged -= OnRowsChanged; // the view model outlives the page
			}

			FocusManager.GotFocus -= OnWindowGotFocus; // the event is the app's own: it outlives the page too
			ForgetRow();
		};
		GotFocus += OnPageGotFocus;
		PreviewKeyDown += OnPagePreviewKeyDown;
	}

	private void ForgetRow() => (_rowHost, _rowItem, _rowButton) = (null, null, null);

	/// <summary>Notes the row whose button has the keyboard; forgets it when the user moves on to anything else on the page.</summary>
	private void OnPageGotFocus(object sender, RoutedEventArgs e)
	{
		if (e.OriginalSource is Button button && RowOf(button) is { } row)
		{
			(_rowHost, _rowItem, _rowButton, _rowOrdinal, _rowState) = (row.Host, row.Item, button, row.Ordinal, button.FocusState);
		}
		else if (_rowButton is not null && IsWithin(_rowButton))
		{
			ForgetRow(); // the row is still there and the focus left it: the user's own move
		}
	}

	/// <summary>
	/// Nixie 1.22: the focus went somewhere outside the page (the page's own GotFocus does not hear that). While the row's button
	/// is still there, that is the user's move (the search box, the top bar) and the row is forgotten; once the row has gone it is
	/// only where WinUI dropped the focus (the window's first control, for a row of the last list), and the row's move still follows.
	/// </summary>
	private void OnWindowGotFocus(object? sender, FocusManagerGotFocusEventArgs e)
	{
		if (_rowButton is { } button && e.NewFocusedElement is DependencyObject now && !IsWithin(now)
			&& RowFocus.UserMovedOn(rowButtonIsStillOnThePage: IsWithin(button), answering: _answering))
		{
			ForgetRow();
		}
	}

	/// <summary>One press, one row: a held Enter or A must not walk down the list removing each friend in turn.</summary>
	private void OnPagePreviewKeyDown(object sender, KeyRoutedEventArgs e)
	{
		var isPress = e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.GamepadA;
		if (RowFocus.DropsRepeat(e.KeyStatus.WasKeyDown, isPress, isPress && e.OriginalSource is Button button && RowOf(button) is not null))
		{
			e.Handled = true;
		}
	}

	private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		// Remove: the row went. Replace: the row's text changed and the list drew it anew, with a new button (its place is kept)
		if (e.Action is not (NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace) || _rowHost is not { } host || _rowItem is null
			|| !ReferenceEquals(host.ItemsSource, sender) || e.OldItems is not { Count: > 0 } gone || !ReferenceEquals(gone[0], _rowItem))
		{
			return;
		}

		var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
		var may = RowFocus.MayMove(
			focusIsNowhere: focused is null,
			focusIsInThePage: focused is not null && IsWithin(focused),
			focusedElementHasLeft: focused is FrameworkElement { IsLoaded: false },
			answering: _answering,
			rowHeldItUntilItWent: true); // a move away while the row was there forgot it (OnPageGotFocus, OnWindowGotFocus)
		var (index, ordinal, state) = (e.OldStartingIndex, _rowOrdinal, _rowState);
		ForgetRow();
		if (!may)
		{
			return; // the keyboard is somewhere else in the window by the user's own move: it stays there
		}

		// after the list has dropped the row and laid the others out
		void Move()
		{
			if (!IsLoaded)
			{
				return;
			}

			if (_answering)
			{
				_afterAnswer = Move;
				return;
			}

			UpdateLayout();
			Control target = WatchTogetherButton; // the page's first control
			if (host.ItemsSource is ICollection rows && RowFocus.After(index, rows.Count) is var at && at != RowFocus.FirstControl
				&& host.ContainerFromIndex(at) is { } container)
			{
				var buttons = new List<Button>();
				Buttons(container, buttons);
				if (RowFocus.Button(ordinal, buttons.Count) is var which && which != RowFocus.FirstControl)
				{
					target = buttons[which];
				}
			}

			// a mouse click's focus stays without a ring; the keyboard's and the gamepad's keep theirs
			target.Focus(state == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic);
		}

		DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Move);
	}

	/// <summary>The list, the row's item and the button's place among the row's buttons, for a button in one of the three lists.</summary>
	private (ItemsControl Host, object Item, int Ordinal)? RowOf(Button button)
	{
		var presenters = new List<ContentPresenter>();
		for (var at = VisualTreeHelper.GetParent(button); at is not null && !ReferenceEquals(at, this); at = VisualTreeHelper.GetParent(at))
		{
			if (at is ContentPresenter presenter)
			{
				presenters.Add(presenter);
			}
			else if (at is ItemsControl host && Array.IndexOf(_lists, host.ItemsSource as INotifyCollectionChanged) >= 0)
			{
				for (var i = presenters.Count - 1; i >= 0; i--)
				{
					if (host.IndexFromContainer(presenters[i]) >= 0 && host.ItemFromContainer(presenters[i]) is { } item)
					{
						var buttons = new List<Button>();
						Buttons(presenters[i], buttons);
						return (host, item, Math.Max(0, buttons.IndexOf(button)));
					}
				}

				return null;
			}
		}

		return null;
	}

	private bool IsWithin(DependencyObject element)
	{
		for (var at = element; at is not null; at = VisualTreeHelper.GetParent(at))
		{
			if (ReferenceEquals(at, this))
			{
				return true;
			}
		}

		return false;
	}

	private static void Buttons(DependencyObject from, List<Button> into)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
		{
			var child = VisualTreeHelper.GetChild(from, i);
			if (child is Button button)
			{
				into.Add(button);
			}
			else
			{
				Buttons(child, into);
			}
		}
	}
}
