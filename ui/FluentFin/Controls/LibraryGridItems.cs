using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.CompilerServices;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.14.5: the titles of a library's grid in Classic, Drive-in and Cinematic, as its ItemsRepeater reads them: the view model's own
/// list (<see cref="LibraryViewModel.Items"/>, its changes passed on as they come), each title with a key of its own
/// (<see cref="IKeyIndexMapping"/>). A big library's later pages folded into the grid's order behind the window land as one reset of
/// the list; with the keys the repeater keeps the cards it has drawn and moves each to where the new order puts its title (a stable
/// reset). Without them it made every card in view again, pictures and all: 150 to 260 ms on the window after each fold while a
/// Silo library of 12,500 shows loaded (1.14.4, each theme alone), where Editorial's lines took 3 to 12 ms. Any other reset (a sort, a
/// filter) keeps the cards of the titles still in view the same way.
/// </summary>
internal sealed partial class LibraryGridItems : IList, INotifyCollectionChanged, IKeyIndexMapping
{
	// a title's key, for as long as the title lives: the same object is the same title in every order (a fold moves the view model's
	// objects, it never makes them anew), and two titles never share one (a title with no id, or the same id in two libraries). The
	// view model's list holds each title once (LibraryViewModel.Add keeps a title once by its id), as the repeater's keys must be
	private static readonly ConditionalWeakTable<BaseItemViewModel, string> Keys = new();
	private static long _lastKey;

	private readonly ReadOnlyObservableCollection<BaseItemViewModel> _items;

	public LibraryGridItems(ReadOnlyObservableCollection<BaseItemViewModel> items)
	{
		_items = items;
		Forward(items, this);
	}

	/// <summary>The view model's changes, passed on as they come (in its order, before anything queued from them runs).</summary>
	public event NotifyCollectionChangedEventHandler? CollectionChanged;

	/// <summary>The view model's list (the page's index of a card is its index there too).</summary>
	public ReadOnlyObservableCollection<BaseItemViewModel> Source => _items;

	// weakly: a view model kept for Back is handed to a new page (Nixie 1.7.4), and the page it leaves must not live on in it through
	// this list; once the list is gone, the next change unhooks it
	private static void Forward(INotifyCollectionChanged source, LibraryGridItems target)
	{
		var weak = new WeakReference<LibraryGridItems>(target);
		NotifyCollectionChangedEventHandler? handler = null;
		handler = (_, e) =>
		{
			if (weak.TryGetTarget(out var items))
			{
				items.CollectionChanged?.Invoke(items, e);
			}
			else
			{
				source.CollectionChanged -= handler;
			}
		};
		source.CollectionChanged += handler;
	}

	/// <summary>The title's key: the same for as long as the title lives, and no other title's.</summary>
	public static string KeyOf(BaseItemViewModel item) =>
		Keys.GetValue(item, static _ => Interlocked.Increment(ref _lastKey).ToString(CultureInfo.InvariantCulture));

	public string KeyFromIndex(int index) => KeyOf(_items[index]);

	public int IndexFromKey(string key)
	{
		for (var i = 0; i < _items.Count; i++)
		{
			if (Keys.TryGetValue(_items[i], out var each) && string.Equals(each, key, StringComparison.Ordinal))
			{
				return i;
			}
		}

		return -1;
	}

	// ---- the list, read-only: the view model's ------------------------------------------------------------------------------

	public int Count => _items.Count;

	public bool IsFixedSize => false;

	public bool IsReadOnly => true;

	public bool IsSynchronized => false;

	public object SyncRoot => ((ICollection)_items).SyncRoot;

	public object? this[int index]
	{
		get => _items[index];
		set => throw new NotSupportedException();
	}

	public bool Contains(object? value) => ((IList)_items).Contains(value);

	public int IndexOf(object? value) => ((IList)_items).IndexOf(value);

	public void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);

	public IEnumerator GetEnumerator() => _items.GetEnumerator();

	public int Add(object? value) => throw new NotSupportedException();

	public void Clear() => throw new NotSupportedException();

	public void Insert(int index, object? value) => throw new NotSupportedException();

	public void Remove(object? value) => throw new NotSupportedException();

	public void RemoveAt(int index) => throw new NotSupportedException();
}
