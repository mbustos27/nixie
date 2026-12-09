using System.Collections.Concurrent;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.13 (silo2, #1): a native sign-in's Not interested marks, as its cards said them (<c>user_state.not_interested</c>), a mark Silo took
/// or a live update: the card's menu says the mark from them before the library index has the title.
/// </summary>
public sealed class SiloNotInterestedMarks
{
	/// <summary>The most titles whose mark is kept (past it they all go: the next card read brings each again).</summary>
	public const int Most = 300_000;

	private readonly ConcurrentDictionary<Guid, bool> _marked = new();

	/// <summary>Marked, not, or null: no card of this sign-in said.</summary>
	public bool? Of(Guid id) => _marked.TryGetValue(id, out var marked) ? marked : null;

	/// <summary>A card said so, a mark Silo took, or a live update.</summary>
	public void Seen(Guid id, bool marked)
	{
		if (_marked.Count >= Most)
		{
			_marked.Clear();
		}

		_marked[id] = marked;
	}
}
