namespace FluentFin.Core;

/// <summary>Nixie 1.26: see <see cref="ItemUserData.Working"/>.</summary>
public sealed record ItemUserDataWork(string Text, Task Done);

/// <summary>
/// Nixie 1.26: the window's notice shows one thing at a time. What another one took away before its time was up, a promised Undo
/// (<see cref="UndoOffer.Return"/>) or the line of something still under way, comes back once that one closes. For the window's thread.
/// </summary>
public sealed class PromisedUndos
{
	private readonly List<UndoOffer> _offers = [];
	private ItemUserDataWork? _work;

	/// <summary>Another notice comes in place of this one (either may be null).</summary>
	public void Replaced(UndoOffer? offer, ItemUserDataWork? work)
	{
		if (offer?.Return is not null)
		{
			_offers.Add(offer);
		}

		_work = work ?? _work;
	}

	/// <summary>What shows after a notice closed: what is under way, else the newest offer with time left, saying how much.</summary>
	public (UndoOffer? Offer, ItemUserDataWork? Work) Next()
	{
		var work = _work;
		_work = null;
		if (work is { Done.IsCompleted: false })
		{
			return (null, work);
		}

		while (_offers.Count > 0)
		{
			var offer = _offers[^1];
			_offers.RemoveAt(_offers.Count - 1);
			if (offer.Return?.Invoke() is { } now)
			{
				return (offer with { Message = now.Message, ShowFor = now.Left }, null);
			}
		}

		return (null, null);
	}

	/// <summary>Somebody else signs in.</summary>
	public void Clear()
	{
		_offers.Clear();
		_work = null;
	}
}
