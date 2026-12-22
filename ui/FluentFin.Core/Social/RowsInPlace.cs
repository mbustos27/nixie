using System.Collections.ObjectModel;

namespace FluentFin.Core.Social;

/// <summary>Nixie 1.21.1: brings a list on screen up to date without emptying it: a row that stays keeps its place and the keyboard's focus.</summary>
internal static class RowsInPlace
{
	/// <param name="key">What makes a row the same one.</param>
	/// <param name="keep">Takes the news into the row that is there, or says it shows them already; false replaces it.</param>
	public static void Update<T, TKey>(ObservableCollection<T> shown, IReadOnlyList<T> now, Func<T, TKey> key, Func<T, T, bool> keep)
	{
		var same = EqualityComparer<TKey>.Default;
		for (var i = shown.Count - 1; i >= 0; i--)
		{
			if (!now.Any(n => same.Equals(key(n), key(shown[i]))))
			{
				shown.RemoveAt(i);
			}
		}

		for (var i = 0; i < now.Count; i++)
		{
			var at = i;
			while (at < shown.Count && !same.Equals(key(shown[at]), key(now[i])))
			{
				at++;
			}

			if (at == shown.Count)
			{
				shown.Insert(i, now[i]);
				continue;
			}

			if (at != i)
			{
				shown.Move(at, i);
			}

			if (!keep(shown[i], now[i]))
			{
				shown[i] = now[i];
			}
		}

		while (shown.Count > now.Count)
		{
			shown.RemoveAt(shown.Count - 1); // two of one key became one
		}
	}
}
