using System.ComponentModel;
using CommunityToolkit.WinUI;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.12.3 (QOL pass 2, item 20): a Home row that failed alone: its line and Try again (RowRetryLine.xaml). When Try again
/// brings the cards while the keyboard (or a gamepad) is on it, the keyboard goes on to the row's first card: the line it was on
/// is gone, and the keyboard would be lost with it. A mouse press leaves the focus alone.
/// </summary>
public sealed partial class RowRetryLine : UserControl
{
	/// <summary>The row the line is for.</summary>
	[GeneratedDependencyProperty]
	public partial NamedQueryResult? Row { get; set; }

	/// <summary>The row's cards, where the keyboard goes once they come (a <see cref="ShelfRow"/>, or any control holding cards).</summary>
	[GeneratedDependencyProperty]
	public partial UIElement? FocusTarget { get; set; }

	private NamedQueryResult? _watched;

	// Try again was pressed with the keyboard or a gamepad (its focus then), read at the press: by the time the cards come the
	// line may be collapsed already (the page's binding can run first), and the button's focus with it
	private bool _pressedByKeyboard;

	public RowRetryLine()
	{
		InitializeComponent();
		Unloaded += (_, _) => Watch(null);
		Loaded += (_, _) => Watch(Row);
		TryAgainButton.Click += (_, _) => _pressedByKeyboard = TryAgainButton.FocusState is FocusState.Keyboard;
	}

	/// <summary>The Try again button (the gate's and the tests' handle on it).</summary>
	internal Button Button => TryAgainButton;

	partial void OnRowChanged(NamedQueryResult? newValue) => Watch(newValue);

	private void Watch(NamedQueryResult? row)
	{
		if (_watched is not null)
		{
			_watched.PropertyChanged -= Row_PropertyChanged;
		}

		_watched = row;
		if (row is not null)
		{
			row.PropertyChanged += Row_PropertyChanged;
		}
	}

	private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(NamedQueryResult.IsFailed) || sender is not NamedQueryResult { HasCards: true })
		{
			return;
		}

		// the cards came: the keyboard that pressed Try again goes on to the first of them once they are laid out, unless it
		// went somewhere else meanwhile
		var pressed = _pressedByKeyboard;
		_pressedByKeyboard = false;
		var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) : null;
		// (with the line collapsed first, WinUI may have put it on the page or its scroller: not a place the user chose)
		if (pressed && (focused is null or ScrollViewer or Page || ReferenceEquals(focused, TryAgainButton)))
		{
			FocusCardsSoon(tries: 10);
		}
	}

	private void FocusCardsSoon(int tries)
	{
		DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
		{
			if (FocusCards() || tries <= 1)
			{
				return;
			}

			_ = Task.Delay(50).ContinueWith(_ => DispatcherQueue.TryEnqueue(() => FocusCardsSoon(tries - 1)), TaskScheduler.Default);
		});
	}

	private bool FocusCards()
	{
		switch (FocusTarget)
		{
			case ShelfRow shelf:
				return shelf.FocusItem(_ => true, FocusState.Keyboard);
			case { } target when FocusManager.FindFirstFocusableElement(target) is Control first:
				return first.Focus(FocusState.Keyboard);
			default:
				return false;
		}
	}
}
