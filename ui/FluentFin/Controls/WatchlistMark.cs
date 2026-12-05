using System.Reactive.Linq;
using System.Runtime.CompilerServices;
using FluentFin.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.12 (Silo extras, B6): a card's "On your watchlist" mark. Set <c>WatchlistMark.ItemId</c> on the mark (a Border with
/// <c>NixieWatchlistBadgeStyle</c>) to the card's title: it shows only when the sign-in's watchlist has that title
/// (<see cref="Watchlists.Marked"/>; never on a Jellyfin server), and follows every change at once (<see cref="Watchlists.Changed"/>): an add
/// from the menu, a removal, Silo's own apps through live updates, a card read. One subscription for every mark; a mark that's gone is let go
/// (each is held weakly), so a card is never kept alive by it.
/// </summary>
public static class WatchlistMark
{
	public static readonly DependencyProperty ItemIdProperty =
		DependencyProperty.RegisterAttached("ItemId", typeof(object), typeof(WatchlistMark), new PropertyMetadata(null, OnItemIdChanged));

	public static object? GetItemId(DependencyObject element) => element.GetValue(ItemIdProperty);

	public static void SetItemId(DependencyObject element, object? value) => element.SetValue(ItemIdProperty, value);

	private static readonly Lock s_lock = new();
	private static readonly List<(WeakReference<FrameworkElement> Mark, DispatcherQueue? Queue)> s_marks = [];
	private static readonly ConditionalWeakTable<FrameworkElement, object> s_known = new();
	private static IDisposable? s_listening;

	/// <summary>Whether a mark for <paramref name="itemId"/> shows now (the cards' and the tests' one rule).</summary>
	public static Visibility VisibilityOf(object? itemId) => Watchlists.Marked(itemId as Guid?) ? Visibility.Visible : Visibility.Collapsed;

	private static void OnItemIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (d is not FrameworkElement mark)
		{
			return;
		}

		mark.Visibility = VisibilityOf(e.NewValue);
		lock (s_lock)
		{
			if (!s_known.TryGetValue(mark, out _))
			{
				s_known.Add(mark, new object());
				s_marks.Add((new WeakReference<FrameworkElement>(mark), DispatcherQueue.GetForCurrentThread()));
			}

			s_listening ??= Watchlists.Changed.Subscribe(Changed);
		}
	}

	// a change (on any thread): each mark of a changed title, on its own window's thread; the marks gone are let go
	private static void Changed(IReadOnlyCollection<Guid> changed)
	{
		var ids = changed as ISet<Guid> ?? new HashSet<Guid>(changed);
		List<(WeakReference<FrameworkElement> Mark, DispatcherQueue? Queue)> live;
		lock (s_lock)
		{
			s_marks.RemoveAll(x => !x.Mark.TryGetTarget(out _));
			live = [.. s_marks];
		}

		foreach (var group in live.GroupBy(x => x.Queue))
		{
			var marks = group.Select(x => x.Mark).ToList();
			void Update()
			{
				foreach (var weak in marks)
				{
					if (weak.TryGetTarget(out var mark) && GetItemId(mark) is Guid id && ids.Contains(id))
					{
						mark.Visibility = VisibilityOf(id);
					}
				}
			}

			if (group.Key is { } queue && !queue.HasThreadAccess)
			{
				queue.TryEnqueue(Update);
			}
			else
			{
				Update();
			}
		}
	}
}
