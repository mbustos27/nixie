using System.Collections;
using System.Collections.Specialized;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.9.1 (fix2, the review's Major): a row's remembered card (the card that last had the keyboard or a click: Tab back
/// into the row lands on it, Back comes back to it, the keyboard after a change of the row) and what the row does about the
/// keyboard when its items change. ShelfRow asks it on every change and carries out what it says (its timers, FocusIndex).
/// <para>
/// It follows the card by what it is (its item), not by its place. CollectionsRow.Take (This week when the people come in)
/// moves a tile by taking it out and putting it straight back, since ItemsRepeater does not follow a Move: followed by its
/// place, every card taken out while the keyboard was in the row sent the keyboard to whatever card its old place named once
/// the row was done, and the last one won (the keyboard went from "Time Travel Romances", which Take never moved, to
/// "Acclaimed"). Now: a card the keyboard is not on going out does nothing to the keyboard; the remembered card taken out and
/// put straight back is the same card, the keyboard (if it had it) back on it; only a remembered card really gone hands the
/// keyboard on (Seaglass 1.1.4: to the card that took its place).
/// </para>
/// </summary>
internal sealed class RowMemory
{
	internal enum Act
	{
		/// <summary>Nothing for the keyboard to do.</summary>
		None,

		/// <summary>The remembered card, taken out with the keyboard, came straight back: the keyboard back on <see cref="Decision.Item"/> (once a menu from before is closed).</summary>
		KeyboardBack,

		/// <summary>The remembered card was taken out with the keyboard: unless it comes back, the keyboard goes to the card that took its place (<see cref="Decision.Index"/>, <see cref="Decision.Removed"/>).</summary>
		Leaving,

		/// <summary>The remembered card was replaced where it is (<see cref="Decision.Index"/>): the keyboard on it goes to the card in its place.</summary>
		Replaced,

		/// <summary>The remembered card moved (a Move, from a list other than Take's): the keyboard follows it to <see cref="Decision.Index"/>.</summary>
		Moved,
	}

	/// <summary>
	/// What the row does after a change. <see cref="Index"/>: the card's place (Leaving: the remembered card's place before the
	/// change). <see cref="Count"/>: the decision's number (<see cref="IsCurrent"/>).
	/// </summary>
	internal readonly record struct Decision(Act Act, object? Item = null, int Index = -1, int Removed = -1, int Count = 0);

	/// <summary>Where the keyboard is when a timer of the row ticks (ShelfRow reads it from the window).</summary>
	internal enum Place
	{
		/// <summary>On nothing.</summary>
		Nowhere,

		/// <summary>On a card of this row, or on one it no longer shows but still holds (a card taken out).</summary>
		InRow,

		/// <summary>In an open menu or flyout (a card's menu).</summary>
		InMenu,

		/// <summary>In another open popup: a ContentDialog (F1's Shortcuts sheet, a confirmation), a teaching tip.</summary>
		InDialog,

		/// <summary>On something else of the page or the window (another row, the top bar).</summary>
		OnPage,

		/// <summary>On an element no longer in the window (the card a menu gave the focus back to, gone).</summary>
		Gone,
	}

	/// <summary>
	/// Nixie 1.9.1 (fix2, the review of 31b41cdf): KeyboardBack puts the keyboard back on its moved card only from nowhere or
	/// from this row (the repeater's neighbour, or the card a menu gave it back to); never out of a dialog, a menu still open,
	/// or anything else the user is on.
	/// </summary>
	public static bool KeyboardBackTakes(Place place) => place is Place.Nowhere or Place.InRow;

	/// <summary>
	/// Seaglass 1.1.4, Nixie 1.9.1 (fix2): HandOn gives the keyboard to the card that took a gone card's place from nowhere,
	/// this row, the gone card itself, or the gone card's menu still open after its wait; never out of a dialog or from
	/// anything else the user is on.
	/// </summary>
	public static bool HandOnTakes(Place place) => place is Place.Nowhere or Place.InRow or Place.Gone or Place.InMenu;

	/// <summary>
	/// Nixie 1.12.2 (rows, 1.12's Minor): the row's last card gone with the keyboard (Home's watchlist row, its last title taken
	/// off): HandOn gives the keyboard to the neighbouring row's card from where <see cref="HandOnTakes"/> would, and from the page,
	/// where WinUI's own fallback put it (the next row's See all). HandOn looks once, as soon as a menu or dialog is closed, before
	/// anyone could move it; never out of a dialog.
	/// </summary>
	public static bool EmptiedHandOnTakes(Place place) => HandOnTakes(place) || place == Place.OnPage;

	/// <summary>
	/// Nixie 1.9.1 (fix2): KeyboardBack waits while a menu is open (one opened on the moved card gives the focus back to it when
	/// it closes) or the keyboard is in a dialog (F1's Shortcuts sheet): it never takes the keyboard out of either.
	/// </summary>
	public static bool KeyboardBackWaits(Place place, bool menuOpen) => menuOpen || place == Place.InDialog;

	/// <summary>Seaglass 1.1.4, Nixie 1.9.1 (fix2): HandOn waits (30 ticks at most) while a menu or a dialog is still closing.</summary>
	public static bool HandOnWaits(Place place, bool menuOpen) => menuOpen || place == Place.InDialog;

	private object? _away;
	private bool _awayHadKeyboard;

	/// <summary>
	/// Nixie 1.9.1 (fix2, the review of 31b41cdf): how many decisions the row has made (and Forget). A timer or a queued refocus
	/// acts only while its decision is the latest (<see cref="IsCurrent"/>), as CollectionsPage's arrival tries end: a tile
	/// moved and renamed in one Take (the Franchises row, a rename that sorts it earlier) made Leaving, then KeyboardBack, then
	/// Replaced, and Leaving's timer fired last, handing the keyboard to whatever was at the tile's old place.
	/// </summary>
	public int Decisions { get; private set; }

	/// <summary>Whether <paramref name="decision"/> is still the row's latest.</summary>
	public bool IsCurrent(Decision decision) => decision.Count == Decisions;

	/// <summary>The remembered card's place (-1: none).</summary>
	public int Index { get; private set; } = -1;

	/// <summary>The remembered card's item (null: none).</summary>
	public object? Item { get; private set; }

	/// <summary>The card at <paramref name="index"/> (its item <paramref name="item"/>) is the remembered one: it took the keyboard, or a click.</summary>
	public void Remember(int index, object? item)
	{
		Index = index;
		Item = item;
	}

	/// <summary>Whether the remembered card was just taken out and may still come straight back (<see cref="Settled"/> ends it).</summary>
	public bool Waiting => _away is not null;

	/// <summary>
	/// The change is over (ShelfRow: on the dispatcher after it; Take's taking out and putting back are one synchronous run): a
	/// card taken out and not put back is gone, and one the same that comes back later is not the moved card coming back.
	/// </summary>
	public void Settled()
	{
		_away = null;
		_awayHadKeyboard = false;
	}

	/// <summary>The row shows other items: nothing remembered.</summary>
	public void Forget()
	{
		Index = -1;
		Item = null;
		_away = null;
		_awayHadKeyboard = false;
		Decisions++; // what was under way ends
	}

	/// <summary>The row's change: <see cref="Changing"/>'s decision, numbered (a decision to act ends every earlier one).</summary>
	public Decision Changed(NotifyCollectionChangedEventArgs e, IList items, bool keyboardHere)
	{
		var decision = Changing(e, items, keyboardHere);
		return decision.Act == Act.None ? decision : decision with { Count = ++Decisions };
	}

	/// <summary>
	/// The row's items changed (<paramref name="e"/>; <paramref name="items"/> as they are now). <paramref name="keyboardHere"/>:
	/// the keyboard is in the row right after the change (the repeater moves it off a card it takes out to a neighbour), or in
	/// the remembered card's menu.
	/// </summary>
	private Decision Changing(NotifyCollectionChangedEventArgs e, IList items, bool keyboardHere)
	{
		var away = _away;
		var awayHadKeyboard = _awayHadKeyboard;
		_away = null;
		_awayHadKeyboard = false;
		var before = Index;
		switch (e.Action)
		{
			case NotifyCollectionChangedAction.Add:
				if (away is not null && e.NewItems is { Count: 1 } added && ReferenceEquals(added[0], away))
				{
					// taken out and put straight back (a moved tile): the same card at its new place
					Remember(e.NewStartingIndex, away);
					return awayHadKeyboard ? new Decision(Act.KeyboardBack, away, e.NewStartingIndex) : default;
				}

				Follow(items, RowPaging.IndexAfterInsert(before, e.NewStartingIndex, e.NewItems?.Count ?? 1));
				return default;

			case NotifyCollectionChangedAction.Remove:
			{
				var at = e.OldStartingIndex;
				var count = e.OldItems?.Count ?? 1;
				var gone = Item is not null ? Holds(e.OldItems, Item) : before >= 0 && before >= at && before < at + count;
				if (!gone)
				{
					// another card went: the remembered one (and the keyboard, on a card still here) stays where it is
					Follow(items, RowPaging.IndexAfterRemoval(before, at, count));
					return default;
				}

				// the remembered card went; it may come straight back (Take moves a tile so). Until then the card that took its place
				_away = Item ?? (e.OldItems is { Count: > 0 } old ? old[Math.Clamp(before - at, 0, old.Count - 1)] : null);
				_awayHadKeyboard = keyboardHere;
				var next = items.Count == 0 ? -1 : Math.Clamp(at, 0, items.Count - 1);
				Remember(next, next >= 0 ? items[next] : null);
				return keyboardHere ? new Decision(Act.Leaving, _away, before >= 0 ? before : at, at) : default;
			}

			case NotifyCollectionChangedAction.Replace:
				if (Item is not null && Holds(e.OldItems, Item))
				{
					// replaced where it is: the card in its place is the remembered one
					Remember(before, before >= 0 && before < items.Count ? items[before] : null);
					return new Decision(Act.Replaced, Item, e.OldStartingIndex);
				}

				Follow(items, before);
				return default;

			case NotifyCollectionChangedAction.Move:
			{
				var moved = Item is not null ? Holds(e.OldItems, Item) : before >= 0 && before == e.OldStartingIndex;
				Follow(items, RowPaging.IndexAfterMove(before, e.OldStartingIndex, e.NewStartingIndex));
				return moved ? new Decision(Act.Moved, Item, Index) : default;
			}

			default:
				Follow(items, before);
				return default;
		}
	}

	/// <summary>The remembered card's place now: where its item is, else <paramref name="otherwise"/> (and the card there).</summary>
	private void Follow(IList items, int otherwise)
	{
		if (Item is not null && IndexOf(items, Item) is >= 0 and var at)
		{
			Index = at;
			return;
		}

		Index = otherwise >= 0 && otherwise < items.Count ? otherwise : (otherwise >= 0 && items.Count > 0 ? items.Count - 1 : -1);
		Item = Index >= 0 ? items[Index] : null;
	}

	/// <summary>
	/// Nixie 1.23.11 (the release review, H1): where a replaced card's queued focus goes when it runs: the place its card (the decision's
	/// item, the one put in the old one's place) has now, else <paramref name="queued"/>, the place it had when it was replaced. Home
	/// replaces the card of a title with new progress and, in the same change, puts cards in or takes cards out ahead of it; those
	/// make no decision, so the queued focus was still the latest and went to the old place: another title.
	/// </summary>
	internal static int PlaceWhenRun(IList items, Decision decision, int queued) =>
		decision.Item is { } item && IndexOf(items, item) is >= 0 and var at ? at : queued;

	/// <summary>The place of <paramref name="item"/> in <paramref name="items"/> (the same object), -1 when it isn't there.</summary>
	public static int IndexOf(IList items, object item)
	{
		for (var i = 0; i < items.Count; i++)
		{
			if (ReferenceEquals(items[i], item))
			{
				return i;
			}
		}

		return -1;
	}

	private static bool Holds(IList? list, object item) => list is not null && IndexOf(list, item) >= 0;
}
