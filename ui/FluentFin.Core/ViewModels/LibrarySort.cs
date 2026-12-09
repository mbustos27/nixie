using System.Globalization;
using DynamicData.Binding;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12.5 (the owner, 2026-12-08: the window froze for about 35 s right after a sort was picked on a library page, on a server of
/// 191,000 titles): a library's titles put in a sort's order behind the window, in the very order the grid's comparer gives (the
/// pages that come later are placed by it), but several times faster: each title's keys are read once, not twice in every comparison,
/// and a text key is compared by its culture's sort key, made once for a title the first time it's compared.
/// </summary>
public static class LibrarySort
{
	/// <summary>
	/// <paramref name="titles"/> in <paramref name="comparer"/>'s order, stable (titles it holds equal keep their order), compared in
	/// <paramref name="culture"/> (the UI thread's: a text key compares as it does there); null when <paramref name="stale"/> says a
	/// newer order took over before the sort began.
	/// </summary>
	public static List<BaseItemViewModel>? Sorted(IReadOnlyList<BaseItemViewModel> titles, IComparer<BaseItemViewModel> comparer, CultureInfo culture, Func<bool>? stale = null)
	{
		var was = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = culture;
		try
		{
			if (comparer is not SortExpressionComparer<BaseItemViewModel> { Count: > 0 } levels)
			{
				return stale?.Invoke() == true ? null : [.. titles.Order(comparer)];
			}

			var count = titles.Count;
			var keys = new IComparable?[levels.Count][];
			var descending = new bool[levels.Count];
			for (var level = 0; level < levels.Count; level++)
			{
				var key = levels[level].Expression;
				var column = keys[level] = new IComparable?[count];
				for (var i = 0; i < count; i++)
				{
					column[i] = key(titles[i]);
				}

				descending[level] = levels[level].Direction == SortDirection.Descending;
			}

			if (stale?.Invoke() == true)
			{
				return null;
			}

			var compareInfo = culture.CompareInfo;
			var textKeys = new SortKey?[levels.Count][];
			var order = new int[count];
			for (var i = 0; i < count; i++)
			{
				order[i] = i;
			}

			Array.Sort(order, Compare);
			var sorted = new List<BaseItemViewModel>(count);
			foreach (var i in order)
			{
				sorted.Add(titles[i]);
			}

			return sorted;

			int Compare(int a, int b)
			{
				if (a == b)
				{
					return 0;
				}

				for (var level = 0; level < keys.Length; level++)
				{
					var x = keys[level][a];
					var y = keys[level][b];
					if (x is null || y is null)
					{
						// (never so for the library's own keys) the comparer itself, whole
						var whole = comparer.Compare(titles[a], titles[b]);
						return whole != 0 ? whole : a.CompareTo(b);
					}

					var result = x is string && y is string ? SortKey.Compare(TextKey(level, a), TextKey(level, b)) : x.CompareTo(y);
					if (result != 0)
					{
						return descending[level] ? -result : result;
					}
				}

				return a.CompareTo(b); // equal by every key: as they came (LINQ's order is stable)
			}

			// string.CompareTo is the culture's comparison with no options: the same as comparing the culture's sort keys
			SortKey TextKey(int level, int i)
			{
				var column = textKeys[level] ??= new SortKey?[count];
				return column[i] ??= compareInfo.GetSortKey((string)keys[level][i]!, CompareOptions.None);
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = was;
		}
	}

	/// <summary>
	/// <paramref name="ordered"/> (in <paramref name="comparer"/>'s order) with <paramref name="later"/> (in any) placed in it: the titles of
	/// a big library's later pages folded into its order behind the window, compared in <paramref name="culture"/>; null when
	/// <paramref name="stale"/> says a newer order took over.
	/// </summary>
	public static List<BaseItemViewModel>? Folded(IReadOnlyList<BaseItemViewModel> ordered, IReadOnlyList<BaseItemViewModel> later, IComparer<BaseItemViewModel> comparer, CultureInfo culture, Func<bool>? stale = null)
	{
		if (Sorted(later, comparer, culture, stale) is not { } sorted || stale?.Invoke() == true)
		{
			return null;
		}

		var was = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = culture;
		try
		{
			return Merge(ordered, sorted, comparer);
		}
		finally
		{
			CultureInfo.CurrentCulture = was;
		}
	}

	/// <summary>
	/// Two lists in <paramref name="comparer"/>'s order made one, in it: <paramref name="first"/>'s before <paramref name="second"/>'s that it
	/// holds equal (as a stable sort of the two one after the other would put them). Each of <paramref name="second"/>'s is placed by a
	/// binary search (a page of a thousand into 190,000 titles: some 18,000 comparisons, not 190,000).
	/// </summary>
	public static List<T> Merge<T>(IReadOnlyList<T> first, IReadOnlyList<T> second, IComparer<T> comparer)
	{
		var merged = new List<T>(first.Count + second.Count);
		var from = 0;
		foreach (var item in second)
		{
			// after every one of first's it doesn't come before
			int low = from, high = first.Count;
			while (low < high)
			{
				var middle = low + ((high - low) / 2);
				if (comparer.Compare(first[middle], item) <= 0)
				{
					low = middle + 1;
				}
				else
				{
					high = middle;
				}
			}

			for (; from < low; from++)
			{
				merged.Add(first[from]);
			}

			merged.Add(item);
		}

		for (; from < first.Count; from++)
		{
			merged.Add(first[from]);
		}

		return merged;
	}
}
