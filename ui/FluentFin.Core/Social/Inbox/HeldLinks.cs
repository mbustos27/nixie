namespace FluentFin.Core.Social.Inbox;

/// <summary>Nixie 1.21.1: links other starts handed to this window, kept until it is up and can ask. A link clicked while Nixie starts used to be lost. Any thread.</summary>
public sealed class HeldLinks
{
	/// <summary>More than this many before the window is up are a page's doing: the newest stay.</summary>
	public const int Most = 3;

	private readonly Lock _lock = new();
	private readonly Queue<string?> _held = new();
	private Action<string?>? _open;

	/// <summary>A link came; null is one Nixie can't read, which is said.</summary>
	public void Put(string? link)
	{
		Action<string?>? open;
		lock (_lock)
		{
			open = _open;
			if (open is null)
			{
				_held.Enqueue(link);
				if (_held.Count > Most)
				{
					_held.Dequeue();
				}
			}
		}

		open?.Invoke(link);
	}

	/// <summary>The window is up: takes what came, and each one from here on.</summary>
	public void Open(Action<string?> open)
	{
		string?[] held;
		lock (_lock)
		{
			_open = open;
			held = [.. _held];
			_held.Clear();
		}

		foreach (var link in held)
		{
			open(link);
		}
	}
}
