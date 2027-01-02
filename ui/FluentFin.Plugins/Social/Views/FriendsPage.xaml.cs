using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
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

	/// <summary>Set by the app: the page takes the layout theme's margins, its title's place and capitals, and whether its top runs under the bar.</summary>
	public static Action<Page, FrameworkElement, TextBlock>? Dress { get; set; }

	private static volatile FriendsPage? s_shown;

	/// <summary>1.26: this page is in the window; from any thread.</summary>
	public static bool IsShown => s_shown is not null;

	public FriendsPage()
	{
		InitializeComponent();
		Dress?.Invoke(this, PageContent, PageTitle);
		HoldTheNoticeWhileItIsUsed();
		// what the keyboard goes to keeps clear of the top bar, where the page runs under it, and of a notice at the foot
		PageContent.BringIntoViewRequested += (_, e) => e.TargetRect = new Windows.Foundation.Rect(e.TargetRect.X, e.TargetRect.Y - 72, e.TargetRect.Width, e.TargetRect.Height + 144);
		// 1.23: the view model starts listening (the inbox, friend status, the names) from the page's Loaded, not from here: a page
		// replaced before it was shown gets no Unloaded, so it never left, and the app's services kept its view model for good
		Loaded += (_, _) => ViewModel.Load();
		Unloaded += (_, _) => ViewModel.Leave();
		Loaded += (_, _) => s_shown = this;
		Unloaded += (_, _) => s_shown = ReferenceEquals(s_shown, this) ? null : s_shown; // a refresh has the next one up before this one goes
		KeepFocusInTheLists();
		KeepFocusWhenTheInboxTurnsOn();
		KeepFocusWhenAPartyComesOrGoes();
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
		else if (ViewModel.ShowsNameHint)
		{
			NameBox.Focus(state); // the link would call them "Me": the name comes first
			NameBox.SelectAll();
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

	private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter)
		{
			e.Handled = true;
			if (e.KeyStatus.WasKeyDown)
			{
				return; // the repeats of the Enter that opened the panel: they would save the name it opens with
			}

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

	/// <summary>The button goes with what it offered once status is on: the keyboard that was on it goes to the page's first control.</summary>
	private async void OnTurnOnStatus(object sender, RoutedEventArgs e)
	{
		var state = TurnOnStatusButton.FocusState;
		await ViewModel.TurnOnStatusCommand.ExecuteAsync(null);
		if (state != FocusState.Unfocused && IsLoaded && !ViewModel.StatusIsOff)
		{
			UpdateLayout();
			AddFriendButton.Focus(state == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic);
		}
	}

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
	/// A friend's "...": the title they watch to find, and Remove (what they see is chosen on the card itself). Built when it opens, so it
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

		ShowMenu(menu, () => afterClose, () => menu.ShowAt(button));
	}

	/// <summary>Shows a row's menu; what <paramref name="chosen"/> gives runs once it has closed, since it takes the row away.</summary>
	private void ShowMenu(MenuFlyout menu, Func<Action?> chosen, Action show)
	{
		menu.Opening += (_, _) => _answering = true; // before the keyboard goes into the menu: the row is not forgotten for it
		menu.Closed += (_, _) =>
		{
			_answering = false;
			if (chosen() is { } run)
			{
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => run()); // once the keyboard is back on the row's button
			}
			else if (_afterAnswer is { } move)
			{
				_afterAnswer = null; // the row went while its menu was open (the friend was removed elsewhere)
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => move());
			}
		};
		show();
	}

	/// <summary>The Undo's line stays while the keyboard or the pointer is on it.</summary>
	private void HoldTheNoticeWhileItIsUsed()
	{
		var over = false;
		void Hold() => ViewModel.HoldNotice(over || UndoButton.FocusState != FocusState.Unfocused);
		NoticeBar.PointerEntered += (_, _) =>
		{
			over = true;
			Hold();
		};
		NoticeBar.PointerExited += (_, _) =>
		{
			over = false;
			Hold();
		};
		UndoButton.GotFocus += (_, _) => Hold();
		UndoButton.LostFocus += (_, _) => Hold();
		NoticeBar.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
		{
			if (NoticeBar.Visibility == Visibility.Collapsed)
			{
				over = false; // it went from under the pointer: no PointerExited comes for that
			}
		});
	}

	// ---- what a friend sees, on their card: three choices, one sentence

	private void OnChooseNothing(object sender, RoutedEventArgs e) => Choose(sender, FluentFin.Core.Social.Sync.ShareLevel.Nothing);

	private void OnChooseOnline(object sender, RoutedEventArgs e) => Choose(sender, FluentFin.Core.Social.Sync.ShareLevel.Online);

	private void OnChooseWatching(object sender, RoutedEventArgs e) => Choose(sender, FluentFin.Core.Social.Sync.ShareLevel.Watching);

	/// <summary>The keyboard stays on the choice that was pressed.</summary>
	private void Choose(object sender, FluentFin.Core.Social.Sync.ShareLevel level)
	{
		if (sender is FriendChoice { Tag: FriendRow row })
		{
			ViewModel.SetShareCommand.Execute(new FriendShare(row.Id, level));
		}
	}

	private static FrameworkElement? Find(DependencyObject from, string name)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
		{
			var child = VisualTreeHelper.GetChild(from, i);
			if ((child is FrameworkElement element && element.Name == name ? element : Find(child, name)) is { } found)
			{
				return found;
			}
		}

		return null;
	}

	// ---- a poster: its actions show while the pointer or the keyboard is on it, and are in its context menu (touch, the menu key)

	private FrameworkElement? _hovered;

	private void OnPosterPointer(object sender, PointerRoutedEventArgs e)
	{
		if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch) // a tap opens the title; its other actions are in the menu a long press opens
		{
			_hovered = (FrameworkElement)sender;
			ShowActions(_hovered, true);
		}
	}

	private void OnPosterPointerLeft(object sender, PointerRoutedEventArgs e)
	{
		_hovered = null;
		ShowActions((FrameworkElement)sender, HasKeyboard((FrameworkElement)sender));
	}

	private void OnPosterFocus(object sender, RoutedEventArgs e)
	{
		var poster = (FrameworkElement)sender;
		ShowActions(poster, ReferenceEquals(sender, _hovered) || (e.OriginalSource as Control)?.FocusState == FocusState.Keyboard);
		LinkActions(poster);
	}

	/// <summary>A gamepad's down goes from a poster to its first action, and up back: they are drawn on the poster, where the D-pad finds nothing by itself.</summary>
	private static void LinkActions(FrameworkElement poster)
	{
		if (Find(poster, "PosterButton") is Button open && Find(poster, "PosterActions") is Panel actions)
		{
			var shown = actions.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).ToList();
			open.XYFocusDown = shown.FirstOrDefault();
			shown.ForEach(b => b.XYFocusUp = open);
		}
	}

	private void OnPosterLeft(object sender, RoutedEventArgs e) => ShowActions((FrameworkElement)sender, ReferenceEquals(sender, _hovered));

	private bool HasKeyboard(FrameworkElement poster)
	{
		for (var at = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null; at is not null; at = VisualTreeHelper.GetParent(at))
		{
			if (ReferenceEquals(at, poster))
			{
				return true;
			}
		}

		return false;
	}

	private static void ShowActions(FrameworkElement poster, bool shows)
	{
		if (Find(poster, "PosterActions") is { } actions)
		{
			(actions.Opacity, actions.IsHitTestVisible) = (shows ? 1 : 0, shows);
		}
	}

	private void OnPosterMenu(UIElement sender, ContextRequestedEventArgs e)
	{
		var poster = (FrameworkElement)sender;
		var (card, listed) = (poster.Tag as SuggestedTitle, poster.Tag as OurTitle);
		if ((card?.Title ?? listed?.Title) is not { } title)
		{
			return;
		}

		e.Handled = true;
		var menu = new MenuFlyout { ShouldConstrainToRootBounds = true };
		Action? afterClose = null;
		void Add(string text, Action does)
		{
			var item = new MenuFlyoutItem { Text = text };
			item.Click += (_, _) => does();
			menu.Items.Add(OnePress(item));
		}

		if (title.CanPlay)
		{
			Add(title.PlayName, () => ViewModel.PlayCommand.Execute(title));
		}

		Add(title.OpenName, () => ViewModel.OpenCommand.Execute(title));
		if (card is not null)
		{
			if (card.From.CanList)
			{
				Add(card.AddName, () => ViewModel.AddToListCommand.Execute(card));
			}

			Add(card.From.DismissName, () => afterClose = () => ViewModel.DismissCommand.Execute(card.From.PackId));
		}
		else if (listed is not null)
		{
			if (title.CanPlay && ViewModel.CanWatch)
			{
				Add(listed.WatchName, () => Watch(listed));
			}

			Add(listed.RemoveName, () => afterClose = () => ViewModel.RemoveFromListCommand.Execute(listed));
		}

		ShowMenu(menu, () => afterClose, () =>
		{
			if (e.TryGetPosition(poster, out var at))
			{
				menu.ShowAt(poster, at);
			}
			else
			{
				menu.ShowAt(poster);
			}
		});
	}

	// ---- 1.24: our list

	private void OnAddToList(object sender, RoutedEventArgs e) => ViewModel.AddToListCommand.Execute((sender as FrameworkElement)?.Tag as SuggestedTitle);

	private void OnRemoveListed(object sender, RoutedEventArgs e) => ViewModel.RemoveFromListCommand.Execute((sender as FrameworkElement)?.Tag as OurTitle);

	private void OnWatchListed(object sender, RoutedEventArgs e)
	{
		if ((sender as FrameworkElement)?.Tag is OurTitle title)
		{
			Watch(title);
		}
	}

	/// <summary>The invite screen with the friend picked and this film named.</summary>
	private void Watch(OurTitle title) => OpenWatch(WatchTogetherViewModel.ShowFor?.Invoke(title.List.FriendId, title.Title.Item));

	/// <summary>The button goes once all of them show: the keyboard goes on to the first poster that came with them.</summary>
	private void OnShowAllListed(object sender, RoutedEventArgs e)
	{
		if (sender is not Button { Tag: OurListRow list } button)
		{
			return;
		}

		var (state, host) = (button.FocusState, button.Parent is { } part ? Find(part, "Listed") as ItemsControl : null);
		ViewModel.ShowAllCommand.Execute(list);
		UpdateLayout();
		if (state != FocusState.Unfocused && host?.ContainerFromIndex(OurListRow.First) is { } next && Find(next, "PosterButton") is Control poster)
		{
			poster.Focus(state);
		}
	}

	private async void OnAcceptList(object sender, RoutedEventArgs e) => await AnswerList(sender, ViewModel.AcceptListCommand);

	private async void OnDeclineList(object sender, RoutedEventArgs e) => await AnswerList(sender, ViewModel.DeclineListCommand);

	/// <summary>The two buttons go with the answer: the keyboard goes to the list's own menu button, else to the page's first control.</summary>
	private async System.Threading.Tasks.Task AnswerList(object sender, CommunityToolkit.Mvvm.Input.IAsyncRelayCommand<OurListRow?> answer)
	{
		if (sender is not Button { Tag: OurListRow list } button)
		{
			return;
		}

		var state = button.FocusState;
		var part = VisualTreeHelper.GetParent(button) is { } buttons ? VisualTreeHelper.GetParent(buttons) : null; // the list's own part of the page
		await answer.ExecuteAsync(list);
		if (state != FocusState.Unfocused && IsLoaded && !list.IsInvited)
		{
			UpdateLayout();
			(list.CanLeave && part is not null && Find(part, "ListMenu") is Control menu ? menu : AddFriendButton).Focus(state);
		}
	}

	// Nixie 1.26 (Watch together lock)
	private void OnLockFirst(object sender, RoutedEventArgs e) => AnswerLock(sender, ViewModel.LockFirstCommand);

	private void OnLockSecond(object sender, RoutedEventArgs e) => AnswerLock(sender, ViewModel.LockSecondCommand);

	/// <summary>The button, or its whole row, can go with the answer: the keyboard goes to the row's first button, else to the page's first control.</summary>
	private void AnswerLock(object sender, CommunityToolkit.Mvvm.Input.IRelayCommand<LockRow?> answer)
	{
		if (sender is not Button { Tag: LockRow row } button)
		{
			return;
		}

		var state = button.FocusState;
		var buttons = VisualTreeHelper.GetParent(button);
		answer.Execute(row);
		if (state == FocusState.Unfocused || !IsLoaded)
		{
			return;
		}

		UpdateLayout();
		if (button is { IsLoaded: true, Visibility: Visibility.Visible })
		{
			return;
		}

		(buttons is not null && Find(buttons, "LockFirst") is Button { IsLoaded: true, Visibility: Visibility.Visible } first ? first : AddFriendButton).Focus(state);
	}

	/// <summary>The list's "...": leaving takes a second press, as it can't be undone (the friend is told).</summary>
	private void OnListMenu(object sender, RoutedEventArgs e)
	{
		if (sender is not Button { Tag: OurListRow list } button)
		{
			return;
		}

		var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight, ShouldConstrainToRootBounds = true };
		Action? afterClose = null;
		var leave = new MenuFlyoutSubItem { Text = "Leave this list" };
		var yes = new MenuFlyoutItem { Text = list.LeaveText };
		yes.Click += (_, _) => afterClose = async () =>
		{
			var state = button.FocusState;
			await ViewModel.LeaveListCommand.ExecuteAsync(list);
			if (state != FocusState.Unfocused && IsLoaded)
			{
				UpdateLayout();
				AddFriendButton.Focus(state);
			}
		};
		leave.Items.Add(OnePress(yes));
		menu.Items.Add(OnePress(leave));
		ShowMenu(menu, () => afterClose, () => menu.ShowAt(button));
	}

	// ---- titles

	private void OnOpenNow(object sender, RoutedEventArgs e) => ViewModel.OpenCommand.Execute(((sender as FrameworkElement)?.Tag as FriendRow)?.Now);

	private void OnOpenTitle(object sender, RoutedEventArgs e) => ViewModel.OpenCommand.Execute((sender as FrameworkElement)?.Tag as FriendTitle);

	private void OnPlayTitle(object sender, RoutedEventArgs e) => ViewModel.PlayCommand.Execute((sender as FrameworkElement)?.Tag as FriendTitle);

	/// <summary>Suggest on a friend's card: a title found by typing, for them. While the window is open the row keeps the keyboard's place.</summary>
	private async void OnSuggest(object sender, RoutedEventArgs e)
	{
		if (sender is not Button { Tag: FriendRow row } || SuggestTitleViewModel.ShowScreen is not { } show)
		{
			return;
		}

		_answering = true;
		try
		{
			var pick = new SuggestTitleViewModel(row.Name, ViewModel.SearchTitlesAsync);
			if (await show(pick) && pick.Picked is { } picked)
			{
				ViewModel.SuggestTo(row, picked.Title, pick.Note);
			}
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

	public Visibility Not(bool has) => has ? Visibility.Collapsed : Visibility.Visible;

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

	private void OnWatchTogether(object sender, RoutedEventArgs e) => OpenWatch(WatchTogetherViewModel.ShowScreen?.Invoke());

	// Nixie 1.23 (one-click invites): a friend's row: the invite screen with that friend picked
	private void OnWatchWith(object sender, RoutedEventArgs e) => OpenWatch(WatchTogetherViewModel.ShowFor?.Invoke((sender as FrameworkElement)?.Tag as string, null));

	// ---- 1.24.1: a party turns "Watch together" off on every card and poster and shows "Watch party"; its end does the opposite. The keyboard or
	// gamepad on the button that is off or gone goes to the one that is there instead.

	private Button? _watchButton; // the one of those buttons that has the keyboard, or had it as its screen opened
	private FocusState _watchState;
	private (Button Button, FocusState State)? _watchLeft; // had it as the party came or went
	private bool _watchOpen;

	private void KeepFocusWhenAPartyComesOrGoes()
	{
		GotFocus += (_, e) => (_watchButton, _watchState) = e.OriginalSource is Button { Name: nameof(WatchTogetherButton) or "WatchWith" or "WatchListed" } button ? (button, button.FocusState) : (null, FocusState.Unfocused);

		// said before the cards change, so the button still has the keyboard
		void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ViewModel.CanWatch) && _watchButton is { } button)
			{
				_watchLeft = (button, _watchState);
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, MoveFromWatch);
			}
		}

		Loaded += (_, _) =>
		{
			ViewModel.PropertyChanged -= OnChanged;
			ViewModel.PropertyChanged += OnChanged;
		};
		Unloaded += (_, _) =>
		{
			ViewModel.PropertyChanged -= OnChanged; // the view model may outlive the page
			(_watchButton, _watchLeft) = (null, null);
		};
	}

	/// <summary>The invite screen, or the party's; the party may come or go in it, and the keyboard moves once it has closed.</summary>
	private async void OpenWatch(Task? screen)
	{
		_watchOpen = true;
		await Task.WhenAny(screen ?? Task.CompletedTask); // closed, or it never opened: neither is this page's to throw
		_watchOpen = false;
		DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, MoveFromWatch);
	}

	private void MoveFromWatch()
	{
		if (_watchOpen || _watchLeft is not { } left)
		{
			return;
		}

		_watchLeft = null;
		if (!IsLoaded)
		{
			return;
		}

		UpdateLayout();
		if (left.Button is { IsLoaded: true, IsEnabled: true, Visibility: Visibility.Visible })
		{
			return;
		}

		Control target = AddFriendButton;
		if (WatchTogetherButton.Visibility == Visibility.Visible)
		{
			target = WatchTogetherButton;
		}
		else if (ViewModel.Friends.Count > 0 && FriendsList.ContainerFromIndex(0) is { } first && Find(first, "WatchWith") is Control card)
		{
			target = card;
		}

		target.Focus(left.State == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic);
	}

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
			if (e.KeyStatus.WasKeyDown)
			{
				return;
			}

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
	private string _rowButtonName = "";
	private FocusState _rowState;
	private bool _answering;
	private Action? _afterAnswer; // a move that waits for "Add Sam?" to close: nothing takes the keyboard from an open window

	private void KeepFocusInTheLists()
	{
		_lists = [ViewModel.Asking, ViewModel.Suggestions, ViewModel.Friends];
		// 1.24: each list kept with a friend has its own titles
		void Follow(object? sender, NotifyCollectionChangedEventArgs? e)
		{
			foreach (var list in ViewModel.Lists)
			{
				list.Shown.CollectionChanged -= OnRowsChanged;
				list.Shown.CollectionChanged += OnRowsChanged;
			}
		}

		Loaded += (_, _) =>
		{
			ViewModel.Lists.CollectionChanged -= Follow;
			ViewModel.Lists.CollectionChanged += Follow;
			Follow(null, null);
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
			ViewModel.Lists.CollectionChanged -= Follow;
			foreach (var list in ViewModel.Lists)
			{
				list.Shown.CollectionChanged -= OnRowsChanged;
			}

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
			(_rowHost, _rowItem, _rowButton, _rowOrdinal, _rowState, _rowButtonName) = (row.Host, row.Item, button, row.Ordinal, button.FocusState, button.Name);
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
		if (!_watchOpen && e.NewFocusedElement is DependencyObject other && !IsWithin(other))
		{
			_watchButton = null; // the top bar, a notice, an invite's card: a party that begins from there moves nothing
		}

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

	/// <summary>"Add a friend" itself, and the buttons of its panel (Save name, Copy, Add, Paste, Done).</summary>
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
		var (index, ordinal, state, name) = (e.OldStartingIndex, _rowOrdinal, _rowState, _rowButtonName);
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
				if (name.Length > 0 && buttons.Find(b => b.Name == name) is { } same)
				{
					target = same; // the cards don't all show the same buttons: "..." goes to "..."
				}
				else if (RowFocus.Button(ordinal, buttons.Count) is var which && which != RowFocus.FirstControl)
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
			else if (at is ItemsControl host && (Array.IndexOf(_lists, host.ItemsSource as INotifyCollectionChanged) >= 0 || IsOurs(host.ItemsSource)))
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

	private bool IsOurs(object? rows)
	{
		foreach (var list in ViewModel.Lists)
		{
			if (ReferenceEquals(list.Shown, rows))
			{
				return true;
			}
		}

		return false;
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
			if (child is UIElement { Visibility: Visibility.Collapsed })
			{
				continue; // it can't take the keyboard
			}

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
