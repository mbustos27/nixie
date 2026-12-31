using System.Security.Cryptography;
using System.Text;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Sync;

/// <summary>Where the list of two friends stands, seen from this PC.</summary>
public enum OurListState
{
	/// <summary>Neither has begun one.</summary>
	None,

	/// <summary>The friend began one and asks. Nothing of this PC's is in it, and nothing goes to them until the person says yes.</summary>
	Invited,

	/// <summary>Begun here; the friend hasn't said yes yet.</summary>
	Waiting,

	/// <summary>Both are in.</summary>
	Shared,

	/// <summary>The friend left. The titles stay here; nothing more goes to them.</summary>
	TheyLeft,
}

/// <summary>The list with one friend: where it stands, and its titles, newest first.</summary>
public sealed record OurListNow(OurListState State, IReadOnlyList<ListEntry> Titles)
{
	public static OurListNow None { get; } = new(OurListState.None, []);
}

/// <summary>A list this person left, or an ask they said no to, at <paramref name="At"/>. <paramref name="Tell"/>: the friend is told they left; a no isn't told.</summary>
public sealed record ListLeft(string Id, string Friend, long At, bool Tell);

/// <summary>A friend's question about a list, kept until it is answered.</summary>
public sealed record ListAsk(string Friend, string Id, ListCopy Copy);

/// <summary>What came of adding a title.</summary>
public enum OurListAdd { Added, AlreadyThere, Full, NoId }

/// <summary>What adding a title did to the list itself, whether or not the title went on.</summary>
public enum OurListBegan
{
	/// <summary>It was there already.</summary>
	Nothing,

	/// <summary>The friend is asked, for the first time or once more after they left.</summary>
	Asked,

	/// <summary>The friend had asked: this was the yes.</summary>
	Joined,
}

/// <summary>
/// Nixie 1.24 (friends): one list for each two friends. Its id is made of both keys, so both PCs name the same list without a word between them:
/// two people who each begin one while the other is away have one list, not two. The id is a hash inside a sealed value; the relay never sees it.
/// </summary>
public static class OurList
{
	public static string IdOf(InboxAddress one, InboxAddress other)
	{
		string[] boxes = [one.BoxHash, other.BoxHash];
		Array.Sort(boxes, StringComparer.Ordinal);
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes($"nixie-our-list-v1|{boxes[0]}|{boxes[1]}")), 0, 16);
	}
}

/// <summary>The lists of two, by friend. Each call is one short step under the engine's lock; the app then wakes a step to send it.</summary>
public sealed partial class FriendSync
{
	private readonly Dictionary<string, ListLeft> _left = [];

	private string OursId(InboxAddress friend) => OurList.IdOf(_me.Me, friend);

	public OurListNow OursWith(InboxAddress friend)
	{
		var id = OursId(friend);
		lock (_lock)
		{
			return _lists.TryGetValue(id, out var list)
					? new(list.HasLeft(friend.Id) ? OurListState.TheyLeft : list.HasJoined(friend.Id) ? OurListState.Shared : OurListState.Waiting, list.Titles)
				: _invitations.TryGetValue((friend.Id, id), out var asked)
					? new(OurListState.Invited, SharedList.Join(id, _me.Me.Id, friend.Id, asked.Copy, _now()).Titles)
				: OurListNow.None;
		}
	}

	/// <summary>The friends (ids) this PC has something of a list for: they come first when the places in this box are given out.</summary>
	public IReadOnlySet<string> OursFriends
	{
		get
		{
			lock (_lock)
			{
				return _lists.Values.SelectMany(l => l.Members.Where(m => !l.HasLeft(m))).Concat(_left.Values.Where(l => l.Tell && l.At > (_now() - Keep).ToUnixTimeMilliseconds()).Select(l => l.Friend)).ToHashSet();
			}
		}
	}

	/// <summary>The friends (ids) who ask for a list and have no answer.</summary>
	public IReadOnlySet<string> OursAsking
	{
		get
		{
			lock (_lock)
			{
				return _invitations.Where(i => i.Key.Id == OursId(i.Value.From)).Select(i => i.Key.From).ToHashSet();
			}
		}
	}

	/// <summary>Adds a title, beginning the list where there is none. With an ask from the friend waiting, it is the yes to it; after they left, it asks them again.</summary>
	public (OurListAdd Title, OurListBegan List) AddToOurs(InboxAddress friend, PackTitle title)
	{
		if (WatchedTitle.CleanTitle(title) is null)
		{
			return (OurListAdd.NoId, OurListBegan.Nothing);
		}

		var (id, now) = (OursId(friend), _now());
		lock (_lock)
		{
			var began = OurListBegan.Nothing;
			if (!_lists.TryGetValue(id, out var list))
			{
				list = JoinOurs(friend, id, now);
				began = list is null ? OurListBegan.Asked : OurListBegan.Joined;
				list ??= SharedList.Between(id, _me.Me.Id, friend.Id, Math.Max(now.ToUnixTimeMilliseconds(), (_left.GetValueOrDefault(id)?.At ?? 0) + 1));
				_lists[id] = list;
				_left.Remove(id);
			}

			if (list.AskAgain(friend.Id, now))
			{
				began = OurListBegan.Asked;
			}

			return (list.Titles.Any(t => WatchedTitle.SameIds(t.Title, title)) ? OurListAdd.AlreadyThere : list.Add(title, now) ? OurListAdd.Added : OurListAdd.Full, began);
		}
	}

	private SharedList? JoinOurs(InboxAddress friend, string id, DateTimeOffset now) =>
		_invitations.Remove((friend.Id, id), out var asked) ? SharedList.Join(id, _me.Me.Id, friend.Id, asked.Copy, now) : null;

	/// <summary>The yes to a friend's ask. False when it is no longer there.</summary>
	public bool AcceptOurs(InboxAddress friend)
	{
		var id = OursId(friend);
		lock (_lock)
		{
			if (_lists.ContainsKey(id) || JoinOurs(friend, id, _now()) is not { } list)
			{
				return false;
			}

			_lists[id] = list;
			_left.Remove(id);
			return true;
		}
	}

	/// <summary>The no to a friend's ask. They aren't told, and the same ask isn't shown again.</summary>
	public bool DeclineOurs(InboxAddress friend)
	{
		var id = OursId(friend);
		lock (_lock)
		{
			if (!_invitations.Remove((friend.Id, id), out var asked))
			{
				return false;
			}

			_left[id] = new ListLeft(id, friend.Id, asked.Copy.StartedAt, Tell: false); // the friend's own time: with this PC's clock ahead, their next question would be older than the no
			return true;
		}
	}

	/// <summary>Leaves the list: it goes from this PC, this PC's copy from the relay, and the friend is told that this person left. They keep their own copy.</summary>
	public bool LeaveOurs(InboxAddress friend)
	{
		var id = OursId(friend);
		lock (_lock)
		{
			if (!_lists.Remove(id, out var list))
			{
				return false;
			}

			_left[id] = new ListLeft(id, friend.Id, Math.Max(_now().ToUnixTimeMilliseconds(), list.StartedAt), Tell: !list.HasLeft(friend.Id));
			return true;
		}
	}

	/// <summary>Takes a title off for both; what it was, for an Undo. Null when it isn't there.</summary>
	public ListEntry? RemoveFromOurs(InboxAddress friend, PackTitle title)
	{
		lock (_lock)
		{
			return _lists.TryGetValue(OursId(friend), out var list) && list.Titles.FirstOrDefault(t => WatchedTitle.SameIds(t.Title, title)) is { } was && list.Remove(title, _now()) ? was : null;
		}
	}

	/// <summary>The Undo of <see cref="RemoveFromOurs"/>.</summary>
	public bool RestoreToOurs(InboxAddress friend, ListEntry was)
	{
		lock (_lock)
		{
			return _lists.TryGetValue(OursId(friend), out var list) && list.Restore(was, _now());
		}
	}

	/// <summary>A friend was removed for good: their list goes from this PC with them. Until they are a contact again, nothing they left on the relay is taken in.</summary>
	public void ForgetOurs(string friendId)
	{
		lock (_lock)
		{
			_forgotten.Add(friendId);
			foreach (var list in _lists.Values.Where(l => l.Members.Contains(friendId)).ToList())
			{
				_lists.Remove(list.Id);
			}

			foreach (var asked in _invitations.Keys.Where(k => k.From == friendId).ToList())
			{
				_invitations.Remove(asked);
			}

			foreach (var left in _left.Values.Where(l => l.Friend == friendId).ToList())
			{
				_left.Remove(left.Id);
			}
		}
	}
}
