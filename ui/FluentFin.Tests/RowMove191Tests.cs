using System.Collections;
using System.Collections.Specialized;
using FluentFin.Controls;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.9.1 (fix2): the Collections page's This week takes its newer tiles in place when the people come in
/// (CollectionsRow.Take, 1.8's BH-180-M1). It moved a tile with ObservableCollection.Move, which the row's ItemsRepeater does
/// not follow: its ViewManager (microsoft-ui-xaml, Repeater\ViewManager.cpp, OnItemsSourceChanged) has no Move case while its
/// layout moves the cards, so the cards kept the places they had ("7 of 9" on the ninth), a card was made twice and End gave the
/// keyboard to the one never drawn (rows190 at 2560 x 1392, all four themes). A tile now moves by being taken out and put
/// straight back; ShelfRow follows its remembered card by what it is (RowMemory), so the keyboard stays on its tile (the review
/// of 3de2b1bb: followed by its place, the keyboard went from "Time Travel Romances", which Take never moved, to "Acclaimed").
/// </summary>
public sealed class RowMove191Tests
{
	/// <summary>
	/// The repeater's books for its cards as its ViewManager keeps them: an Add moves the cards at and after it on, a Remove takes
	/// its cards out and brings the later ones nearer, a Replace re-makes its card, a Move changes nothing; the next layout makes a
	/// card for each place no card holds.
	/// </summary>
	private sealed class RepeaterBooks
	{
		public List<(object Item, int Index)> Cards { get; } = [];

		public void On(NotifyCollectionChangedEventArgs e)
		{
			switch (e.Action)
			{
				case NotifyCollectionChangedAction.Add:
					Shift(e.NewStartingIndex, e.NewItems!.Count);
					break;
				case NotifyCollectionChangedAction.Remove:
					Cards.RemoveAll(c => c.Index >= e.OldStartingIndex && c.Index < e.OldStartingIndex + e.OldItems!.Count);
					Shift(e.OldStartingIndex + e.OldItems!.Count, -e.OldItems.Count);
					break;
				case NotifyCollectionChangedAction.Replace:
					Cards.RemoveAll(c => c.Index == e.OldStartingIndex);
					break;
				case NotifyCollectionChangedAction.Reset:
					Cards.Clear();
					break;
				case NotifyCollectionChangedAction.Move:
					break; // ViewManager.cpp: no case
			}
		}

		public void Layout(IReadOnlyList<CollectionTile> items)
		{
			for (var i = 0; i < items.Count; i++)
			{
				if (!Cards.Any(c => c.Index == i))
				{
					Cards.Add((items[i], i));
				}
			}
		}

		private void Shift(int from, int by)
		{
			for (var k = 0; k < Cards.Count; k++)
			{
				if (Cards[k].Index >= from)
				{
					Cards[k] = (Cards[k].Item, Cards[k].Index + by);
				}
			}
		}
	}

	/// <summary>
	/// A ShelfRow over a CollectionsRow's tiles as WinUI runs it, around the real RowMemory and its rules: the repeater handles
	/// a change first (its books; a card it takes out or replaces with the keyboard hands it to the next card it holds, else the
	/// one before: ViewManager.MoveFocusFromClearedIndex), then ShelfRow asks RowMemory (Source_CollectionChanged) and does what
	/// it says: KeyboardBack and HandOn as 60 ms timers, Replaced and Moved as a queued refocus (Refocus). A card that takes the
	/// keyboard tells the row later (GotFocus is queued). The queue runs before the timers; the timers tick in the order they
	/// were started, every round, until each says it is done, each as its tick in ShelfRow does it (RowMemory.IsCurrent,
	/// KeyboardBackTakes, HandOnTakes). The keyboard can be in a dialog (F1's Shortcuts sheet) meanwhile.
	/// </summary>
	private sealed class LiveRow
	{
		private readonly CollectionsRow _row;
		private readonly RepeaterBooks _books = new();
		private readonly Queue<Action> _queue = new();
		private readonly List<Func<bool>> _timers = [];
		private object? _underDialog;

		public LiveRow(CollectionsRow row)
		{
			_row = row;
			_books.Layout(row.Tiles);
			((INotifyCollectionChanged)row.Tiles).CollectionChanged += Changed;
		}

		/// <summary>The keyboard in a dialog (a ContentDialog over the page).</summary>
		public static readonly object Dialog = new();

		public RowMemory Memory { get; } = new();

		/// <summary>The card with the keyboard (its tile), <see cref="Dialog"/>, or null: the keyboard on nothing.</summary>
		public object? Focus { get; private set; }

		public List<string> Trail { get; } = [];

		private IList Items => (IList)_row.Tiles;

		private RowMemory.Place Place => Focus is null ? RowMemory.Place.Nowhere : ReferenceEquals(Focus, Dialog) ? RowMemory.Place.InDialog : RowMemory.Place.InRow;

		/// <summary>A card pressed: the remembered one, the keyboard elsewhere.</summary>
		public void Press(object tile) => Memory.Remember(Items.IndexOf(tile), tile);

		/// <summary>The keyboard on a card (it took it, and its GotFocus has come).</summary>
		public void Keyboard(object tile)
		{
			Focus = tile;
			Memory.Remember(Items.IndexOf(tile), tile);
		}

		/// <summary>A dialog opens over the page and takes the keyboard; closed, it gives it back to what had it.</summary>
		public void OpenDialog()
		{
			_underDialog = Focus;
			Focus = Dialog;
		}

		public void CloseDialog() => Focus = _underDialog;

		/// <summary>The change is over: the queue, then <paramref name="rounds"/> rounds of the timers (each tick's queue after it).</summary>
		public void Settle(int rounds = 1)
		{
			Run();
			for (var r = 0; r < rounds && _timers.Count > 0; r++)
			{
				foreach (var tick in _timers.ToList())
				{
					if (tick())
					{
						_timers.Remove(tick);
					}

					Run();
				}
			}

			_books.Layout(_row.Tiles);
		}

		private void Run()
		{
			while (_queue.TryDequeue(out var next))
			{
				next();
			}
		}

		private void Changed(object? sender, NotifyCollectionChangedEventArgs e)
		{
			_books.On(e);
			if (e.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace && Focus is not null && e.OldItems!.Contains(Focus))
			{
				var next = _books.Cards.Where(c => c.Index >= e.OldStartingIndex).OrderBy(c => c.Index).Select(c => c.Item).FirstOrDefault();
				var before = _books.Cards.Where(c => c.Index < e.OldStartingIndex).OrderByDescending(c => c.Index).Select(c => c.Item).FirstOrDefault();
				Moved(next ?? before, "repeater");
			}

			// ShelfRow.Source_CollectionChanged: RowMemory first, then what it says
			var decision = Memory.Changed(e, Items, keyboardHere: Focus is not null);
			if (Memory.Waiting)
			{
				_queue.Enqueue(Memory.Settled);
			}

			switch (decision.Act)
			{
				case RowMemory.Act.KeyboardBack:
					var back = decision.Item!;
					_timers.Add(() =>
					{
						// KeyboardBack's tick
						if (!Memory.IsCurrent(decision))
						{
							return true;
						}

						if (RowMemory.KeyboardBackWaits(Place, menuOpen: false))
						{
							return false; // waits for the dialog to close
						}

						if (RowMemory.IndexOf(Items, back) >= 0 && RowMemory.KeyboardBackTakes(Place) && !ReferenceEquals(Focus, back))
						{
							Moved(back, "back");
						}

						return true;
					});
					break;
				case RowMemory.Act.Leaving:
					var tries = 0;
					_timers.Add(() =>
					{
						// HandOn's tick
						if (!Memory.IsCurrent(decision))
						{
							return true;
						}

						if (RowMemory.HandOnWaits(Place, menuOpen: false) && ++tries < 30)
						{
							return false;
						}

						if (decision.Item is { } item && RowMemory.IndexOf(Items, item) >= 0)
						{
							return true;
						}

						if (RowMemory.HandOnTakes(Place))
						{
							Moved(Items[RowPaging.FocusAfterRemoval(decision.Index, decision.Removed, Items.Count)], "hand-on");
						}

						return true;
					});
					break;
				case RowMemory.Act.Replaced:
					// RefocusReplaced, then Refocus: the keyboard in the row, the card in the replaced one's place takes it (queued)
					Refocus(decision, RowPaging.FocusAfterReplace(Memory.Index, decision.Index, Items.Count), "replaced", byItem: true);
					break;
				case RowMemory.Act.Moved:
					Refocus(decision, decision.Index, "moved");
					break;
			}
		}

		private void Refocus(RowMemory.Decision decision, int index, string why, bool byItem = false)
		{
			if (Place != RowMemory.Place.InRow || index < 0)
			{
				return;
			}

			_queue.Enqueue(() =>
			{
				var to = byItem ? RowMemory.PlaceWhenRun(Items, decision, index) : index;
				if (Memory.IsCurrent(decision) && to < Items.Count)
				{
					Moved(Items[to], why);
				}
			});
		}

		private void Moved(object? to, string why)
		{
			Focus = to;
			Trail.Add($"{why}:{(to as CollectionTile)?.Title}");
			if (to is not null)
			{
				_queue.Enqueue(() => Memory.Remember(Items.IndexOf(to), to)); // GotFocus: the card's place when it comes
			}
		}
	}

	private static CollectionTile Tile(string id) =>
		CollectionTile.Made(new SmartCollection(id, SmartCollectionKind.Keyword, id, "", false, [Guid.NewGuid()]));

	private static CollectionsRow Week(IEnumerable<CollectionTile> tiles) =>
		new(CollectionsViewModel.ThisWeekTitle, CollectionsSection.MadeByNixie, null, [.. tiles], false) { Heading = "Made by Nixie" };

	// This week before the people step and after it: the rows190 run's (2026-12-01, the app's log), and the review's (its live
	// run: "Time Travel Romances", which Take only shifts, lost the keyboard to "Acclaimed" or "Unfinished series")
	private static readonly Dictionary<string, (string[] Before, string[] After)> Shapes = new()
	{
		["rows190"] = (["next", "like-a", "like-b", "cat-a", "cat-b", "unfinished", "acclaimed"],
			["like-a", "next", "more-from", "like-c", "spotlight", "unfinished", "acclaimed", "cat-a", "cat-b"]),
		["review"] = (["next", "like-z", "like-cc", "time-travel", "revenge", "unfinished", "acclaimed"],
			["like-z", "like-cc", "next", "more-from", "spotlight", "unfinished", "acclaimed", "time-travel", "revenge"]),
	};

	public static TheoryData<string, string> StillThere()
	{
		var data = new TheoryData<string, string>();
		foreach (var (name, shape) in Shapes)
		{
			foreach (var id in shape.Before.Where(shape.After.Contains))
			{
				data.Add(name, id);
			}
		}

		return data;
	}

	private static (CollectionsRow Row, Dictionary<string, CollectionTile> Tiles, CollectionsRow Newer) Make(string shape)
	{
		var (before, after) = Shapes[shape];
		var tiles = before.ToDictionary(id => id, Tile);
		return (Week(before.Select(id => tiles[id])), tiles, Week(after.Select(id => tiles.TryGetValue(id, out var t) ? t : Tile(id))));
	}

	[Fact]
	public void ThisWeekTakingItsTilesInPlace_LeavesEveryCardAtTheRightPlace_NoneMadeTwice()
	{
		var (row, tiles, newer) = Make("rows190");
		var books = new RepeaterBooks();
		books.Layout(row.Tiles); // the row as drawn: a card each
		var actions = new List<NotifyCollectionChangedAction>();
		((INotifyCollectionChanged)row.Tiles).CollectionChanged += (_, e) =>
		{
			actions.Add(e.Action);
			books.On(e);
		};

		row.Take(newer);
		books.Layout(row.Tiles);

		Assert.Equal(Shapes["rows190"].After, row.Tiles.Select(t => t.Nixie!.Id));
		foreach (var id in Shapes["rows190"].Before.Where(Shapes["rows190"].After.Contains))
		{
			Assert.Same(tiles[id], row.Tiles.Single(t => t.Nixie!.Id == id)); // each still in it, the same tile
		}

		Assert.DoesNotContain(NotifyCollectionChangedAction.Move, actions);
		// each card shows the tile at the place it holds ("n of 9" right for Narrator, the rows check's last card the ninth), one card a tile
		Assert.Equal(row.Tiles.Count, books.Cards.Count);
		Assert.All(books.Cards, c => Assert.Same(row.Tiles[c.Index], c.Item));
	}

	// the review's Major: the keyboard on a This week tile when the people come in stays on that tile, whether Take moves it
	// (taken out and put back) or only shifts it (tiles put in and taken out around it)
	[Theory]
	[MemberData(nameof(StillThere))]
	public void TheKeyboard_StaysOnItsTile_WhenThisWeekChangesInPlace(string shape, string id)
	{
		var (row, tiles, newer) = Make(shape);
		var live = new LiveRow(row);
		live.Keyboard(tiles[id]);

		row.Take(newer);
		live.Settle();

		Assert.True(ReferenceEquals(tiles[id], live.Focus), $"{shape}: the keyboard on {id} ends on {(live.Focus as CollectionTile)?.Nixie?.Id}; {string.Join(", ", live.Trail)}");
		Assert.Same(tiles[id], live.Memory.Item);
		Assert.Equal(row.Tiles.ToList().IndexOf(tiles[id]), live.Memory.Index);
	}

	// the review's Minor 2: the remembered card without the keyboard (Tab back into the row lands on it) is the same card, moved or not
	[Theory]
	[MemberData(nameof(StillThere))]
	public void TheRememberedCard_IsTheSameCard_WhenThisWeekChangesInPlace(string shape, string id)
	{
		var (row, tiles, newer) = Make(shape);
		var live = new LiveRow(row);
		live.Press(tiles[id]);

		row.Take(newer);
		live.Settle();

		Assert.Null(live.Focus); // and nothing took the keyboard into the row
		Assert.Same(tiles[id], live.Memory.Item);
		Assert.Equal(row.Tiles.ToList().IndexOf(tiles[id]), live.Memory.Index);
	}

	// Nixie 1.23.11 (the release review, H1): the card under the keyboard is replaced where it is (Home: its title has new progress)
	// and, in the same change, a card ahead of it comes or goes. The queued focus went to the place the card had when it was replaced:
	// the card that came in before it, or the one after it
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void TheKeyboardOnACardReplacedWhereItIs_StaysOnIt_WhenACardAheadComesOrGoesInTheSameChange(bool comes)
	{
		var n = Tile("n"); var x = Tile("x"); var b = Tile("b"); var a = Tile("a"); var b2 = Tile("b2");
		var row = Week(comes ? [b, a] : [x, b, a]);
		var live = new LiveRow(row);
		live.Keyboard(b);

		var list = (IList)row.Tiles;
		list[list.IndexOf(b)] = b2; // the title's new card, where the old one was
		if (comes)
		{
			list.Insert(0, n);
		}
		else
		{
			list.RemoveAt(0);
		}

		live.Settle();

		Assert.True(ReferenceEquals(b2, live.Focus), $"the keyboard ends on {(live.Focus as CollectionTile)?.Nixie?.Id}; {string.Join(", ", live.Trail)}");
		Assert.Same(b2, live.Memory.Item);
		Assert.Equal(list.IndexOf(b2), live.Memory.Index);
	}

	[Fact]
	public void TheKeyboardOnATileReallyGone_GoesToTheCardThatTookItsPlace()
	{
		// "like-b" is not in the newer row: Take pushes it to the end and takes it out last
		var (row, tiles, newer) = Make("rows190");
		var live = new LiveRow(row);
		live.Keyboard(tiles["like-b"]);

		row.Take(newer);
		live.Settle();

		Assert.NotNull(live.Focus);
		Assert.Same(row.Tiles[^1], live.Focus); // it went last of all: the new last card
		Assert.Same(live.Focus, live.Memory.Item);
	}

	[Fact]
	public void ATileTakenOut_ThenTheSameOneLater_IsNotTheMovedTileComingBack()
	{
		var tiles = new[] { Tile("a"), Tile("b"), Tile("c") };
		var items = new List<object>(tiles);
		var memory = new RowMemory();
		memory.Remember(1, tiles[1]);
		items.RemoveAt(1);
		var left = memory.Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, tiles[1], 1), items, keyboardHere: true);
		Assert.Equal(RowMemory.Act.Leaving, left.Act);
		Assert.True(memory.Waiting);

		memory.Settled(); // the change is over: it is gone
		items.Insert(1, tiles[1]);
		var later = memory.Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, tiles[1], 1), items, keyboardHere: true);

		Assert.Equal(RowMemory.Act.None, later.Act);
		Assert.Same(tiles[2], memory.Item); // the card that took its place stays the remembered one
	}

	[Fact]
	public void TheRememberedTileReplaced_HandsTheKeyboardToTheOneInItsPlace_AnotherReplacedDoesNothing()
	{
		var tiles = new[] { Tile("a"), Tile("b"), Tile("c") };
		var items = new List<object>(tiles);
		var memory = new RowMemory();
		memory.Remember(1, tiles[1]);

		var renamed = Tile("b2");
		items[2] = renamed;
		Assert.Equal(RowMemory.Act.None, memory.Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, renamed, tiles[2], 2), items, keyboardHere: true).Act);
		Assert.Same(tiles[1], memory.Item);

		var other = Tile("x");
		items[1] = other;
		var replaced = memory.Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, other, tiles[1], 1), items, keyboardHere: true);
		Assert.Equal((RowMemory.Act.Replaced, 1), (replaced.Act, replaced.Index));
		Assert.Same(other, memory.Item);
	}

	[Theory]
	[InlineData(5, 2, 1, 4)]   // one taken out before it: one nearer
	[InlineData(5, 2, 2, 3)]
	[InlineData(5, 4, 3, 4)]   // never past where they were taken out
	[InlineData(5, 5, 1, 5)]   // itself: where it was (the card that took its place)
	[InlineData(5, 7, 1, 5)]   // after it: where it was
	[InlineData(-1, 0, 1, -1)] // none remembered
	public void AfterCardsAreTakenOut_TheRememberedCardsPlace(int remembered, int at, int removed, int expected) =>
		Assert.Equal(expected, RowPaging.IndexAfterRemoval(remembered, at, removed));

	// the review of 31b41cdf, #1: a tile moved and renamed in the same Take (the Franchises row: TMDb's name sorts it earlier)
	// keeps the keyboard; and one renamed where it is. Take takes it out, puts it back, then replaces it with the renamed one:
	// Leaving, KeyboardBack, Replaced; only the latest decision acts (Leaving's timer gave the keyboard to the old place)
	[Theory]
	[InlineData("review", "like-z")]   // moved to the front
	[InlineData("review", "like-cc")]
	[InlineData("rows190", "like-a")]
	[InlineData("review", "next")]     // shifted only: renamed where it is
	[InlineData("review", "time-travel")]
	public void ATileMovedAndRenamedInOneTake_KeepsTheKeyboard(string shape, string id)
	{
		var (row, tiles, newer) = Make(shape);
		var renamed = CollectionTile.Made(new SmartCollection(id, SmartCollectionKind.Keyword, $"{id} (its name from TMDb)", "", false, [Guid.NewGuid()]));
		newer = Week(newer.Tiles.Select(t => t.Nixie!.Id == id ? renamed : t));
		var live = new LiveRow(row);
		live.Keyboard(tiles[id]);

		row.Take(newer);
		live.Settle(rounds: 3);

		Assert.True(ReferenceEquals(renamed, live.Focus), $"{shape} {id}: ends on {(live.Focus as CollectionTile)?.Title}; {string.Join(", ", live.Trail)}");
		Assert.Same(renamed, live.Memory.Item);
	}

	// the review of 31b41cdf, #3: KeyboardBack never takes the keyboard out of a dialog (F1's Shortcuts sheet opened as the row
	// changed); once the dialog closes and gives the keyboard back to the row, the moved tile has it
	[Fact]
	public void TheKeyboardInADialog_StaysThere_AndComesBackToTheMovedTileAfter()
	{
		var (row, tiles, newer) = Make("review");
		var live = new LiveRow(row);
		live.Keyboard(tiles["like-z"]);

		row.Take(newer);
		live.OpenDialog();
		live.Settle(rounds: 5);
		Assert.Same(LiveRow.Dialog, live.Focus); // never pulled out

		live.CloseDialog(); // back on the card the repeater gave it (the neighbour)
		live.Settle(rounds: 2);
		Assert.Same(tiles["like-z"], live.Focus);
	}

	// #3 and #5: where the keyboard may be taken from, as behaviour
	[Theory]
	[InlineData("Nowhere", true, true)]
	[InlineData("InRow", true, true)]
	[InlineData("InMenu", false, true)]    // KeyboardBack waits for it; HandOn, after its wait, a gone card's menu
	[InlineData("InDialog", false, false)]
	[InlineData("OnPage", false, false)]   // another row, the top bar: the user is there
	[InlineData("Gone", false, true)]      // the gone card a menu gave the focus back to
	public void TheRowTakesTheKeyboard_OnlyFromNowhere_ItsOwnCards_OrAGoneCard(string where, bool back, bool handOn)
	{
		var place = Enum.Parse<RowMemory.Place>(where);
		Assert.Equal(back, RowMemory.KeyboardBackTakes(place));
		Assert.Equal(handOn, RowMemory.HandOnTakes(place));
		// both wait (never act) while a menu is open or the keyboard is in a dialog
		Assert.Equal(place == RowMemory.Place.InDialog, RowMemory.KeyboardBackWaits(place, menuOpen: false));
		Assert.Equal(place == RowMemory.Place.InDialog, RowMemory.HandOnWaits(place, menuOpen: false));
		Assert.True(RowMemory.KeyboardBackWaits(place, menuOpen: true));
		Assert.True(RowMemory.HandOnWaits(place, menuOpen: true));
	}

	// #1: a decision ends every earlier one; Forget (the row's items replaced) ends them all
	[Fact]
	public void TheLatestDecision_IsTheOnlyOneThatActs()
	{
		var tiles = new[] { Tile("a"), Tile("b"), Tile("c") };
		var items = new List<object>(tiles);
		var memory = new RowMemory();
		memory.Remember(2, tiles[2]);

		items.RemoveAt(2);
		var leaving = memory.Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, tiles[2], 2), items, keyboardHere: true);
		Assert.True(memory.IsCurrent(leaving));
		items.Insert(0, tiles[2]);
		var back = memory.Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, tiles[2], 0), items, keyboardHere: true);
		Assert.Equal((RowMemory.Act.Leaving, RowMemory.Act.KeyboardBack), (leaving.Act, back.Act));
		Assert.False(memory.IsCurrent(leaving));
		Assert.True(memory.IsCurrent(back));

		items.RemoveAt(1); // another card, not the remembered one: no decision, the latest stays
		Assert.Equal(RowMemory.Act.None, memory.Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, tiles[0], 1), items, keyboardHere: true).Act);
		Assert.True(memory.IsCurrent(back));

		memory.Forget();
		Assert.False(memory.IsCurrent(back));
	}

	// #2: the "[focus] ShelfRow" lines name the row and the element as UiTrail does (type, x:Name), never a card's or the row's
	// words (a Made by Nixie tile or row is named after what the user watched; the log goes into "Report a problem" issues)
	[Fact]
	public void TheRowsFocusLines_CarryNoCardOrRowWords()
	{
		var tile = CollectionTile.Made(new SmartCollection("x", SmartCollectionKind.Keyword, "More like The Private Show", "", false, [Guid.NewGuid()]));
		Assert.Equal(nameof(CollectionTile), FluentFin.Services.UiTrail.Describe(tile));

		var source = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("ui", "FluentFin", "Controls", "ShelfRow.xaml.cs")));
		var log = source[source.IndexOf("private void FocusLog(", StringComparison.Ordinal)..];
		log = log[..log.IndexOf(";", StringComparison.Ordinal)];
		Assert.Contains("[UiTrail.Describe(this), .. args]", log, StringComparison.Ordinal);
		Assert.DoesNotContain("Header", log, StringComparison.Ordinal);

		var calls = source.Split('\n').Where(l => l.Contains("FocusLog(\"", StringComparison.Ordinal)).ToList();
		Assert.NotEmpty(calls);
		foreach (var call in calls)
		{
			var args = call[(call.IndexOf("\",", StringComparison.Ordinal) + 2)..];
			// each argument a place, a number or a fixed word: no name, title, header or element description
			foreach (var word in new[] { "Name", "Title", "Header", "Describe", "ToString", "Item" })
			{
				Assert.DoesNotContain(word, args, StringComparison.Ordinal);
			}
		}

		Assert.DoesNotContain("AutomationProperties.GetName", source, StringComparison.Ordinal);
	}

	// #4: the row's timers held while they run, through UiDispatch.Tick (nothing once closing, never a throw), stopped when a
	// tick throws, and ended with the row (unloaded, its items replaced); each tick acts only while its decision is the latest
	// and the row is loaded (XamlRoot need not be null after Unloaded)
	[Fact]
	public void TheRowsTimers_AreHeld_NeverThrow_AndEndWithTheRow()
	{
		var source = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("ui", "FluentFin", "Controls", "ShelfRow.xaml.cs")));
		string Body(string start)
		{
			var body = source[source.IndexOf(start, StringComparison.Ordinal)..];
			return body[..body.IndexOf("\n\t}", StringComparison.Ordinal)];
		}

		var every = Body("private void Every60Ms(");
		Assert.Contains("_timers.Add(timer);", every, StringComparison.Ordinal);
		Assert.Contains("timer.Tick += UiDispatch.Tick(what, () =>", every, StringComparison.Ordinal);
		Assert.Contains("finally", every, StringComparison.Ordinal);
		Assert.Contains("StopTimer(timer);", every, StringComparison.Ordinal);
		foreach (var timed in new[] { Body("private void HandOn("), Body("private void KeyboardBack(") })
		{
			Assert.Contains("Every60Ms(\"", timed, StringComparison.Ordinal);
			Assert.DoesNotContain("CreateTimer", timed, StringComparison.Ordinal);
			Assert.Contains("!_memory.IsCurrent(decision) || !IsLoaded", timed, StringComparison.Ordinal);
		}

		Assert.DoesNotContain("tries", Body("private void KeyboardBack("), StringComparison.Ordinal); // a moved tile's menu is waited for
		Assert.Contains("_memory.IsCurrent(decision) && IsLoaded", Body("private void Refocus("), StringComparison.Ordinal);
		var ctor = Body("public ShelfRow()");
		Assert.Contains("StopTimers(); // Nixie 1.9.1", ctor[ctor.IndexOf("Unloaded +=", StringComparison.Ordinal)..], StringComparison.Ordinal);
		Assert.Contains("_memory.Forget(); StopTimers();", ctor, StringComparison.Ordinal);
	}
}
