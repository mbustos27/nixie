namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.23 (settings pass): which of Settings' lists "Find a setting" opens and shuts. A list found by a row inside it opens, so
/// the setting typed is on screen; when the words go, the find shuts what it opened and nothing else.
/// <para>
/// The pass's review (m1): the person's own hand wins. A list they shut while words are in the box stays shut until the box is
/// emptied (the find opened it again at the next key), and it is no longer the find's: one they then open again themselves stays
/// open when the box is emptied.
/// </para>
/// The page tells it what happened (<see cref="PersonShut"/>) and does what it says (<see cref="Decide"/>, <see cref="Emptied"/>).
/// </summary>
public sealed class SettingsFindLists<T>
	where T : notnull
{
	/// <summary>The lists the find opened and may shut.</summary>
	private readonly HashSet<T> _opened = [];

	/// <summary>The lists the person shut while words were in the box: left alone until it is emptied.</summary>
	private readonly HashSet<T> _left = [];

	private bool _words;

	/// <summary>
	/// What to do with a list as the words narrow: true opens it, false shuts it, null leaves it as it is.
	/// <paramref name="wanted"/>: the words are in a row of it (and not in its own title); <paramref name="isOpen"/>: as it is now.
	/// </summary>
	public bool? Decide(T list, bool wanted, bool isOpen)
	{
		_words = true;
		if (wanted)
		{
			if (isOpen || _left.Contains(list))
			{
				return null; // open already (the person's, or ours), or shut by the person's own hand
			}

			_opened.Add(list);
			return true;
		}

		return _opened.Remove(list) && isOpen ? false : null;
	}

	/// <summary>The person shut a list themselves. With words in the box it is theirs from now on, and stays shut until the box is emptied.</summary>
	public void PersonShut(T list)
	{
		if (_words)
		{
			_opened.Remove(list);
			_left.Add(list);
		}
	}

	/// <summary>The box was emptied: the lists to shut (only those the find opened and the person didn't take over).</summary>
	public IReadOnlyList<T> Emptied()
	{
		List<T> shut = [.. _opened];
		_opened.Clear();
		_left.Clear();
		_words = false;
		return shut;
	}
}
