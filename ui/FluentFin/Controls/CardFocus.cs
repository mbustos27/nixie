using Microsoft.UI.Dispatching;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.4.0 (the library UX review, X9): which card has the keyboard's focus, in every theme (the shared card, Cinematic's
/// still, Editorial's poster). While one has it, a card under a resting pointer only brightens: it never lifts, zooms or shows
/// its actions or a Play glyph, so the keyboard's card is the one card that looks current. One window, one owner.
/// Nixie 1.13 (cine, the Cinematic hunt's Feel #3, H8): a move from card to card is one change. WinUI tells the card that loses the
/// keyboard first (<see cref="Release"/>) and the one that gets it after (<see cref="Take"/>); each said <see cref="Changed"/>, so
/// every card drawn on the page (about 40 on Home, 60 or more in a 2560 grid) redrew twice for each arrow press, the "nobody"
/// between the two included. Now a release waits for the UI thread's next turn, and a card that takes the keyboard before then
/// hands it over in one step.
/// </summary>
internal static class CardFocus
{
	private static WeakReference<object>? _owner;

	// counts every Take and Release: a release waiting for the next turn lets go only when nothing came after it
	private static long _moves;

	/// <summary>The keyboard's card changed (another card took it, or it left the cards).</summary>
	public static event EventHandler? Changed;

	/// <summary>
	/// How a release waits for the UI thread's next turn (tests give their own); false: it could not wait, and lets go at once.
	/// Null: the calling thread's dispatcher queue, at low priority (after the focus events of the same move).
	/// </summary>
	internal static Func<Action, bool>? Later { get; set; }

	/// <summary>Whether a card other than <paramref name="card"/> has the keyboard's focus.</summary>
	public static bool IsElsewhere(object card) => Owner is { } owner && !ReferenceEquals(owner, card);

	internal static object? Owner => _owner is not null && _owner.TryGetTarget(out var owner) ? owner : null;

	/// <summary><paramref name="card"/> has the keyboard's focus now.</summary>
	public static void Take(object card)
	{
		_moves++; // a release still waiting (the card the keyboard came from) is part of this move
		if (ReferenceEquals(Owner, card))
		{
			return;
		}

		_owner = new WeakReference<object>(card);
		Changed?.Invoke(null, EventArgs.Empty);
	}

	/// <summary><paramref name="card"/> lost the keyboard's focus (to something that is not one of its own parts).</summary>
	public static void Release(object card)
	{
		if (!ReferenceEquals(Owner, card))
		{
			return;
		}

		var move = ++_moves;
		var weak = new WeakReference<object>(card);
		void LetGo()
		{
			if (move != _moves || !weak.TryGetTarget(out var still) || !ReferenceEquals(Owner, still))
			{
				return; // another card took the keyboard (one change, Take's), or this one took it back
			}

			_owner = null;
			Changed?.Invoke(null, EventArgs.Empty);
		}

		if (!(Later ?? NextTurn)(LetGo))
		{
			LetGo();
		}
	}

	// false with no dispatcher here (off the UI thread; a unit test, where WinUI is not started): the release is at once, as before
	private static bool NextTurn(Action action)
	{
		try
		{
			return DispatcherQueue.GetForCurrentThread() is { } queue && queue.TryEnqueue(DispatcherQueuePriority.Low, () => action());
		}
		catch (System.Runtime.InteropServices.COMException)
		{
			return false;
		}
	}
}
