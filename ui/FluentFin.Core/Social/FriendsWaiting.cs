using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Social;

/// <summary>How many things wait on the Friends page: suggestions not seen yet, people who ask to be added, and friends who ask for a list or to watch something only together. The page's tab says it.</summary>
public sealed class FriendsWaiting
{
	private readonly SocialStore _store;
	private readonly FriendInbox? _inbox;
	private readonly FriendPresence? _lists;
	private readonly Locks.WatchLocks? _locks;
	private int _said;

	public FriendsWaiting(SocialStore store, FriendInbox? inbox = null, FriendPresence? lists = null, Locks.WatchLocks? locks = null)
	{
		(_store, _inbox, _lists, _locks) = (store, inbox, lists, locks);
		if (locks is not null)
		{
			locks.Changed += Refresh;
		}

		if (lists is not null)
		{
			lists.Changed += Refresh;
		}

		store.Delivered += Refresh;
		if (inbox is not null)
		{
			inbox.Changed += Refresh;
		}
	}

	public int Count => _store.NewCount() + (_inbox?.Book?.Asking().Count ?? 0) + (_lists?.ListsAsked ?? 0) + (_locks?.Waiting ?? 0);

	/// <summary>The count is another one than was last said. On any thread.</summary>
	public event Action? Changed;

	/// <summary>Counted again: after the page was left (what it showed counts as seen), and when something came or was answered.</summary>
	public void Refresh()
	{
		var now = Count;
		if (Interlocked.Exchange(ref _said, now) != now)
		{
			Changed?.Invoke();
		}
	}
}
