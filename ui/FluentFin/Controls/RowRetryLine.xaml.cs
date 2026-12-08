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
/// is gone, and the keyboard would be lost with it. A mouse press leaves the focus alone. Up and Down (keys and the gamepad's
/// D-pad) stop at the line on the way between rows (<see cref="ShelfRow.NextStop"/>), and go on from it to the rows around.
/// </summary>
public sealed partial class RowRetryLine : UserControl
{
	/// <summary>The row the line is for.</summary>
	[GeneratedDependencyProperty]
	public partial NamedQueryResult? Row { get; set; }

	/// <summary>The row's cards, where the keyboard goes once they come (a <see cref="ShelfRow"/>, or any control holding cards).</summary>
	[GeneratedDependencyProperty]
	public partial UIElement? FocusTarget { get; set; }

	/// <summary>Every line on screen, in no order: how Up and Down from a row (<see cref="ShelfRow.NextStop"/>) find one.</summary>
	private static readonly List<RowRetryLine> s_lines = [];

	private NamedQueryResult? _watched;

	// whether the keyboard goes on to the row's first card once they come (RowRetryRules.cs)
	private readonly RetryHandOn _handOn = new();

	public RowRetryLine()
	{
		InitializeComponent();
		Unloaded += (_, _) =>
		{
			s_lines.Remove(this);
			Watch(null);
		};
		Loaded += (_, _) =>
		{
			if (!s_lines.Contains(this))
			{
				s_lines.Add(this);
			}

			Watch(Row);
		};
		TryAgainButton.Click += (_, _) => _handOn.Pressed(byKeyboard: TryAgainButton.FocusState is FocusState.Keyboard);
		TryAgainButton.LostFocus += (_, _) => _handOn.Left(rowStillFailed: Row is { IsFailed: true });
		// before the button's own press on Enter: a held key's repeats press nothing (the review of wip/1122-small, Minor 5)
		TryAgainButton.PreviewKeyDown += (_, e) => e.Handled |= RowRetryKeys.IsHeldRepeat(e.Key, e.KeyStatus.WasKeyDown);
		TryAgainButton.KeyDown += TryAgainButton_KeyDown;
	}

	/// <summary>The Try again button (the gate's and the tests' handle on it).</summary>
	internal Button Button => TryAgainButton;

	/// <summary>The line shows: its row failed (the line's panel shows with <see cref="NamedQueryResult.IsFailed"/>).</summary>
	internal bool IsShown => IsLoaded && XamlRoot is not null && Row is { IsFailed: true };

	/// <summary>The lines shown on the page <paramref name="page"/> scrolls.</summary>
	internal static IEnumerable<RowRetryLine> ShownOn(ScrollViewer? page) =>
		s_lines.Where(l => l.IsShown && ReferenceEquals(EdgeScroller.PageScroller(l), page));

	/// <summary>The keyboard onto Try again (Up or Down from a row): the keys handled.</summary>
	internal bool FocusButton()
	{
		TryAgainButton.Focus(FocusState.Keyboard);
		return true;
	}

	// Up and Down from Try again: as a row's (a theme whose rows are ShelfRows, Editorial's shelves holding one each): the row above or
	// below, the card nearest in its column, or another line's Try again; nothing below: the newest notice's Undo (BH-112-M2); nothing
	// above: the hero (the review of wip/1122-small, Minor 3: both were missing, and the keys went wherever WinUI's own search found)
	private void TryAgainButton_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (RowRetryKeys.Direction(e.Key) is not { } down || TargetRow is null)
		{
			return;
		}

		e.Handled = ShelfRow.MoveVertical(down, TryAgainButton, this, EdgeScroller.PageScroller(this), except: null);
	}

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
		// went somewhere else meanwhile (wherever WinUI put it as the line collapsed: not a place the user chose)
		if (_handOn.CardsCame())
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

	// the row's cards: the target itself, or the ShelfRow inside it (Editorial's shelf: its first focusable is its See all, not a card)
	private ShelfRow? TargetRow => FocusTarget as ShelfRow ?? FocusTarget?.FindDescendant<ShelfRow>();

	private bool FocusCards()
	{
		switch (FocusTarget)
		{
			case not null when TargetRow is { } shelf:
				return shelf.FocusItem(_ => true, FocusState.Keyboard);
			case { } target when FocusManager.FindFirstFocusableElement(target) is Control first:
				return first.Focus(FocusState.Keyboard);
			default:
				return false;
		}
	}
}
