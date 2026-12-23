using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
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
		// 1.23: the view model starts listening (the inbox, friend status, the names) from the page's Loaded, not from here: a page
		// replaced before it was shown gets no Unloaded, so it never left, and the app's services kept its view model for good
		Loaded += (_, _) => ViewModel.Load();
		Unloaded += (_, _) => ViewModel.Leave();
		KeepFocusInTheLists();
		KeepFocusWhenTheInboxTurnsOn();
	}

	// ---- Nixie 1.23: the "Add a friend" panel, the inbox's switch on the page, and a friend's "..." menu

	/// <summary>Opens the panel and puts the keyboard in it (on Copy when there is a link to send, else in the box); closes it and gives the keyboard back to the button.</summary>
	private void OnToggleAdd(object sender, RoutedEventArgs e)
	{
		var state = (sender as Control)?.FocusState is FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
		ViewModel.ToggleAddCommand.Execute(null);
		UpdateLayout();
		if (!ViewModel.IsAdding)
		{
			AddFriendButton.Focus(state);
		}
		else if (ViewModel.HasLink)
		{
			CopyLinkButton.Focus(state);
		}
		else
		{
			PasteBox.Focus(state);
		}
	}

	/// <summary>Escape, or B on a gamepad, closes the panel: the way out for every input (the mouse has Done, and the button itself).</summary>
	private void OnAddPanelKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key is Windows.System.VirtualKey.Escape or Windows.System.VirtualKey.GamepadB && ViewModel.IsAdding)
		{
			e.Handled = true;
			ViewModel.IsAdding = false;
			UpdateLayout();
			AddFriendButton.Focus(FocusState.Keyboard);
		}
	}

	private void OnSetName(object sender, RoutedEventArgs e)
	{
		MoreOptions.IsExpanded = true;
		UpdateLayout();
		NameBox.Focus(FocusState.Keyboard);
		NameBox.SelectAll();
		NameBox.StartBringIntoView();
	}

	private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter)
		{
			e.Handled = true;
			OnSaveName(sender, e);
		}
	}

	/// <summary>Undo goes once it is taken: the keyboard that was on it goes to the page's first control, not to nowhere.</summary>
	private async void OnUndo(object sender, RoutedEventArgs e)
	{
		var state = UndoButton.FocusState;
		await ViewModel.UndoDismissCommand.ExecuteAsync(null);
		if (state != FocusState.Unfocused && IsLoaded && !ViewModel.HasUndo)
		{
			UpdateLayout();
			AddFriendButton.Focus(state == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic);
		}
	}

	private FocusState _switchState; // how the inbox's switch on the page was pressed, until its panel goes or the user moves on

	private void OnInboxToggled(object sender, RoutedEventArgs e) => _switchState = InboxSwitch.FocusState;

	/// <summary>The switch on the page goes with its panel once the inbox is on: the keyboard that was on it goes to the page's first control.</summary>
	private void KeepFocusWhenTheInboxTurnsOn()
	{
		GotFocus += (_, e) =>
		{
			if (ViewModel.InboxIsOff && !ReferenceEquals(e.OriginalSource, InboxSwitch))
			{
				_switchState = FocusState.Unfocused; // the user's own move while it was turning on
			}
		};

		void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ViewModel.InboxIsOff) && !ViewModel.InboxIsOff && _switchState != FocusState.Unfocused)
			{
				var state = _switchState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
				_switchState = FocusState.Unfocused;
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
				{
					if (IsLoaded)
					{
						AddFriendButton.Focus(state);
					}
				});
			}
		}

		Loaded += (_, _) =>
		{
			ViewModel.PropertyChanged -= OnChanged;
			ViewModel.PropertyChanged += OnChanged;
		};
		Unloaded += (_, _) => ViewModel.PropertyChanged -= OnChanged; // the view model may outlive the page
	}

	/// <summary>
	/// A friend's "...": what to share with them (when status can be shared), the title they watch to find, and Remove. Built when it opens, so it
	/// says what holds now. While it is open the row keeps the keyboard's place (as with "Add Sam?"), and Remove runs once it has closed, so the
	/// keyboard goes from the row's own button to the next row's.
	/// </summary>
	private void OnFriendMenu(object sender, RoutedEventArgs e)
	{
		if (sender is not Button { Tag: FriendRow row } button)
		{
			return;
		}

		var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight, ShouldConstrainToRootBounds = true };
		Action? afterClose = null;
		if (row.CanShare)
		{
			var share = new MenuFlyoutSubItem { Text = row.ShareName };
			AutomationProperties.SetHelpText(share, ViewModel.SharingLine);
			foreach (var (level, text, detail) in FriendShare.Choices)
			{
				var choice = new RadioMenuFlyoutItem { Text = text, GroupName = "FriendShare", IsChecked = row.Share == level };
				var says = level == FluentFin.Core.Social.Sync.ShareLevel.Watching && ViewModel.ShareNote is { } held ? held : detail;
				AutomationProperties.SetHelpText(choice, says);
				ToolTipService.SetToolTip(choice, says);
				choice.Click += (_, _) => ViewModel.SetShareCommand.Execute(new FriendShare(row.Id, level));
				share.Items.Add(OnePress(choice));
			}

			if (ViewModel.ShareNote is { } note)
			{
				// a profile with an age limit: one line that says "What I'm watching" sends no title. Not a choice, so it can't be pressed
				share.Items.Add(new MenuFlyoutSeparator());
				var said = new MenuFlyoutItem { Text = note, IsEnabled = false };
				AutomationProperties.SetName(said, note);
				share.Items.Add(said);
			}

			menu.Items.Add(OnePress(share));
		}

		if (row.Watching is { } title)
		{
			var find = new MenuFlyoutItem { Text = $"Find {title.Name}" };
			ToolTipService.SetToolTip(find, "Find it in your library");
			find.Click += (_, _) => ViewModel.FindWatchingCommand.Execute(row);
			menu.Items.Add(OnePress(find));
		}

		if (menu.Items.Count > 0)
		{
			menu.Items.Add(new MenuFlyoutSeparator());
		}

		var remove = new MenuFlyoutItem { Text = row.RemoveName };
		remove.Click += (_, _) => afterClose = () => ViewModel.RemoveFriendCommand.Execute(row.Id);
		menu.Items.Add(OnePress(remove));

		menu.Opening += (_, _) => _answering = true; // before the keyboard goes into the menu: the row is not forgotten for it
		menu.Closed += (_, _) =>
		{
			_answering = false;
			if (afterClose is { } run)
			{
				afterClose = null;
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => run()); // once the keyboard is back on the row's button
			}
			else if (_afterAnswer is { } move)
			{
				_afterAnswer = null; // the row went while its menu was open (the friend was removed elsewhere)
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => move());
			}
		};
		menu.ShowAt(button);
	}

	/// <summary>One press, one choice: the repeats of the Enter, Space or A that opened the menu must not also pick its first item (Remove, for a friend added by code).</summary>
	private static T OnePress<T>(T item)
		where T : MenuFlyoutItemBase
	{
		item.PreviewKeyDown += (_, e) =>
		{
			if (e.KeyStatus.WasKeyDown && e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space or Windows.System.VirtualKey.GamepadA)
			{
				e.Handled = true;
			}
		};
		return item;
	}

	public Visibility NotHasSuggestions(bool has) => has ? Visibility.Collapsed : Visibility.Visible;

	private void OnCopyCode(object sender, RoutedEventArgs e) => Copy(ViewModel.MyCode, "Your code is copied. Send it to a friend.");

	/// <summary>1.21 (friend inbox)</summary>
	private void OnCopyLink(object sender, RoutedEventArgs e) => Copy(ViewModel.MyLink, ViewModel.LinkCopied);

	/// <summary>1.23: a clipboard another program holds says so, instead of ending the click with an error.</summary>
	private void Copy(string text, string said)
	{
		try
		{
			var data = new DataPackage();
			data.SetText(text);
			Clipboard.SetContent(data);
			ViewModel.Notice = said;
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
		{
			ViewModel.Notice = "Nixie couldn't use the clipboard. Select the text in the box and copy it instead.";
		}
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

	// ---- Nixie 1.21.1 (accessibility): Add, Don't add, Dismiss and Remove (1.23: in the row's "..." menu) take their own row out of its list, and the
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

	/// <summary>
	/// One press, one row: a held Enter or A must not walk down the list removing each friend in turn. Nor, 1.23, go from "Add a friend" on to
	/// Copy in the panel it opens (the keyboard is put there), which would replace what is on the clipboard.
	/// </summary>
	private void OnPagePreviewKeyDown(object sender, KeyRoutedEventArgs e)
	{
		var isPress = e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.GamepadA;
		var button = isPress ? e.OriginalSource as Button : null;
		if (RowFocus.DropsRepeat(e.KeyStatus.WasKeyDown, isPress, button is not null && RowOf(button) is not null, button is not null && IsAddFlow(button)))
		{
			e.Handled = true;
		}
	}

	/// <summary>"Add a friend" itself, and the buttons of its panel (Copy, Set your name, Add, Paste, Done).</summary>
	private bool IsAddFlow(Button button)
	{
		for (DependencyObject? at = button; at is not null && !ReferenceEquals(at, this); at = VisualTreeHelper.GetParent(at))
		{
			if (ReferenceEquals(at, AddFriendButton) || ReferenceEquals(at, AddPanel))
			{
				return true;
			}
		}

		return false;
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
			Control target = AddFriendButton; // the page's first control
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
