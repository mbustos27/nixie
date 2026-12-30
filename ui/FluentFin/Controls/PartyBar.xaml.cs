using FluentFin.Core;
using FluentFin.Core.Social;
using FluentFin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.12 (Watch together): see the XAML. A joined party with no title showed nothing on any page: its line was only in the invite screen and
/// the player. This shows <see cref="IWatchParty.Now"/> at the window's level. It never takes the keyboard as it comes; Tab, the D-pad and
/// D-pad Down from a page's bottom row (<see cref="UndoNotices.Dock"/>) reach it, Up, B and Esc go back.
/// </summary>
public sealed partial class PartyBar : UserControl
{
	/// <summary>Narrower than this, the buttons go under the words.</summary>
	internal const double OneRowFrom = 620;

	private IWatchParty? _party;
	private PlayerChrome? _chrome;
	private Control? _from; // what had the keyboard before it came onto the bar
	private bool _acting;

	public PartyBar()
	{
		InitializeComponent();
		GettingFocus += (_, e) =>
		{
			if (e.OldFocusedElement is Control from && !NoticeFocus.IsWithin(from, this))
			{
				_from = from;
			}
		};
	}

	/// <summary>The player page's own bar: only for a question ("Watch it too"), since the player's chip says the rest.</summary>
	public bool InPlayer { get; set; }

	/// <summary>Set by the player page: the small player has no room for a question; it is asked once the window is back.</summary>
	public bool IsMini
	{
		get;
		set
		{
			field = value;
			Show();
		}
	}

	/// <summary>Whether a bar shows for <paramref name="view"/>: the window's while no film shows; the player's own only while there is something to press.</summary>
	internal static bool Shows(PartyView view, bool playerOpen, bool inPlayer, bool mini) =>
		view.Stage is not PartyStage.None && (inPlayer ? playerOpen && !mini && view.Action.Length > 0 : !playerOpen);

	public void Follow(IWatchParty party, PlayerChrome chrome)
	{
		Unfollow();
		(_party, _chrome) = (party, chrome);
		party.Changed += OnPartyChanged;
		chrome.PropertyChanged += OnChromeChanged;
		Show();
	}

	public void Unfollow()
	{
		if (_party is { } party)
		{
			party.Changed -= OnPartyChanged;
		}

		if (_chrome is { } chrome)
		{
			chrome.PropertyChanged -= OnChromeChanged;
		}

		(_party, _chrome) = (null, null);
	}

	private void OnPartyChanged() => DispatcherQueue?.TryEnqueue(Show); // from a socket's or a timer's thread

	private void OnChromeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(PlayerChrome.IsPlayerOpen))
		{
			Show();
		}
	}

	private bool HasKeyboard => XamlRoot is { } root && NoticeFocus.IsWithin(FocusManager.GetFocusedElement(root) as DependencyObject, this);

	private void Show()
	{
		if (App.IsClosing || _party is not { } party || _chrome is not { } chrome)
		{
			return;
		}

		var view = party.Now;
		var had = HasKeyboard;
		if (!Shows(view, chrome.IsPlayerOpen, InPlayer, IsMini))
		{
			if (Visibility == Visibility.Visible)
			{
				Visibility = Visibility.Collapsed;
				PartyBarLine.Text = ""; // the next party's first line is news, whatever this one's last was
				if (had)
				{
					GiveBack();
				}
			}

			TakeRoom(0);
			return;
		}

		PartyBarDetail.Text = view.Detail;
		PartyBarDetail.Visibility = view.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		PartyBarAction.Content = view.Action;
		// the button that has the keyboard goes (its question is answered): Leave takes it, before it falls to the page's first control
		if (view.Action.Length == 0 && PartyBarAction.FocusState != FocusState.Unfocused && view.CanLeave)
		{
			PartyBarLeave.Focus(PartyBarAction.FocusState);
		}

		PartyBarAction.Visibility = view.Action.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		PartyBarAction.IsEnabled = !_acting;
		PartyBarLeave.Visibility = view.CanLeave ? Visibility.Visible : Visibility.Collapsed;
		Visibility = Visibility.Visible;
		PartyBarLine.Text = view.Line; // once it is in view: Narrator hears the line as it comes
		if (had && !view.CanLeave && view.Action.Length == 0)
		{
			GiveBack(); // the party ended with the keyboard on Leave: nothing on the bar can hold it
		}

		TakeRoom(ActualHeight);
	}

	/// <summary>The keyboard back where it was before the bar, or on the page's row last used.</summary>
	private void GiveBack()
	{
		var from = _from;
		_from = null;
		if (from is { XamlRoot: not null, IsLoaded: true, Visibility: Visibility.Visible } && from.Focus(FocusState.Programmatic))
		{
			return;
		}

		NoticeFocus.Back();
	}

	/// <summary>The window's bottom notices (popups, placed from the window's edge) stand above the bar, and D-pad Down can reach it.</summary>
	private void TakeRoom(double height)
	{
		if (!InPlayer)
		{
			UndoNotices.Shared.SetDock(height, height > 0 ? FocusFirst : null);
		}
	}

	private bool FocusFirst() => PartyBarAction.Visibility == Visibility.Visible && PartyBarAction.Focus(FocusState.Keyboard)
		|| PartyBarLeave.Visibility == Visibility.Visible && PartyBarLeave.Focus(FocusState.Keyboard);


	private void OnKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (UndoNotices.IsWayBack((int)e.Key))
		{
			e.Handled = true;
			GiveBack();
		}
	}

	private void OnSizeChanged(object sender, SizeChangedEventArgs e)
	{
		var under = e.NewSize.Width < OneRowFrom;
		Grid.SetRow(Buttons, under ? 1 : 0);
		Grid.SetColumn(Buttons, under ? 1 : 2);
		Grid.SetColumnSpan(Buttons, under ? 2 : 1);
		if (Visibility == Visibility.Visible)
		{
			DispatcherQueue.TryEnqueue(() =>
			{
				// the close crash's class (1.7.3): nothing reads XAML from the queue once the app is closing
				if (!App.IsClosing)
				{
					TakeRoom(Visibility == Visibility.Visible ? ActualHeight : 0);
				}
			});
		}
	}

	private async void OnAction(object sender, RoutedEventArgs e)
	{
		if (_party is not { } party || _acting)
		{
			return; // a double click acts once
		}

		_acting = true;
		try
		{
			await party.ActAsync();
		}
		catch (Exception)
		{
			// the party says what went wrong in its line; nothing escapes a click
		}
		finally
		{
			_acting = false;
			Show();
		}
	}

	private void OnLeave(object sender, RoutedEventArgs e) => _party?.Leave();
}
