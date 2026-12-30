using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Sync;

/// <summary>
/// "Our list" (docs/FRIEND-INBOX.md): one list of titles for each two friends, kept on both PCs. It goes to that friend whatever they may see of this
/// person's status, and it says nothing of a status: only titles, who added each and when. Everything here needs Friends to be on; while it is off
/// the lists stay in this PC's file and what the relay held of them is taken back.
/// </summary>
public sealed partial class FriendPresence
{
	/// <summary>What came of adding a title.</summary>
	/// <param name="Title">Null when nothing was tried: <paramref name="Problem"/> says why.</param>
	/// <param name="Problem">Why nothing was tried, or <see cref="ListNotKeptText"/>.</param>
	public sealed record ListAdded(OurListAdd? Title, OurListBegan List, string? Problem);

	/// <summary>What the calls below say when the change counts now and couldn't be written down.</summary>
	public const string ListNotKeptText = "Nixie couldn't save our list on this PC, so this may be undone after Nixie restarts.";

	public const string ListOffText = "Turn on Friends to use our list.";

	/// <summary>Friends is on, and what the lists need isn't up yet (Nixie just started, or the file was only now free).</summary>
	public const string ListNotYetText = "Friends is still starting, so nothing was changed. Try again in a moment.";

	public OurListNow ListWith(InboxAddress friend) => IsOn && _sync is { } sync ? sync.OursWith(friend) : OurListNow.None;

	/// <summary>How many friends ask for a list and wait for an answer.</summary>
	public int ListsAsked => IsOn && _sync is { } sync && _inbox.Book is { } book && sync.OursAsking is { Count: > 0 } asking ? book.CanSuggestTo().Count(f => asking.Contains(f.Id)) : 0;

	/// <summary>A list can be kept with this friend: Friends is on, and they are added on both sides.</summary>
	public bool CanList(InboxAddress friend) => IsOn && _sync is not null && _inbox.IsMutual(friend);

	/// <summary>Adds a title. The first one asks the friend, who gets it once they say yes; with their question waiting, it is the yes to it.</summary>
	public async Task<ListAdded> AddToListAsync(InboxAddress friend, PackTitle title)
	{
		(OurListAdd Title, OurListBegan List)? came = null;
		var problem = await ChangeAsync(friend, sync =>
		{
			if (Contacts() is { Count: >= MaxFriends } contacts && contacts.All(c => c.Address.Id != friend.Id))
			{
				return $"Lists can be kept with {MaxFriends} friends at most.";
			}

			came = sync.AddToOurs(friend, title);
			return came is { Title: not OurListAdd.Added, List: OurListBegan.Nothing } ? "" : null; // nothing changed, so there is nothing to keep
		}).ConfigureAwait(false);
		return new ListAdded(came?.Title, came?.List ?? OurListBegan.Nothing, problem is "" ? null : problem);
	}

	/// <summary>Takes a title off for both. The entry is for <see cref="RestoreToListAsync"/>; null when it was gone already.</summary>
	public async Task<(ListEntry? Was, string? Problem)> RemoveFromListAsync(InboxAddress friend, PackTitle title)
	{
		ListEntry? was = null;
		var problem = await ChangeAsync(friend, sync =>
		{
			was = sync.RemoveFromOurs(friend, title);
			return null;
		}).ConfigureAwait(false);
		return (was, problem);
	}

	/// <summary>Puts a removed title back as it was, with who had added it.</summary>
	public Task<string?> RestoreToListAsync(InboxAddress friend, ListEntry was) =>
		ChangeAsync(friend, sync => sync.RestoreToOurs(friend, was) ? null : $"{was.Title.Name} couldn't go back: it is on the list already, or the list is full.");

	/// <summary>The yes to a friend's list: their titles come here, and this PC's changes go to them from now on.</summary>
	public Task<string?> AcceptListAsync(InboxAddress friend) => ChangeAsync(friend, sync => sync.AcceptOurs(friend) ? null : "That list isn't there any more.");

	/// <summary>The no. They aren't told, and aren't asked about again unless they start over after leaving.</summary>
	public Task<string?> DeclineListAsync(InboxAddress friend) => ChangeAsync(friend, sync =>
	{
		sync.DeclineOurs(friend);
		return null;
	});

	/// <summary>Leaves the list: it goes from this PC and from the relay, and the friend keeps their own copy.</summary>
	public Task<string?> LeaveListAsync(InboxAddress friend) => ChangeAsync(friend, sync =>
	{
		sync.LeaveOurs(friend);
		return null;
	});

	/// <param name="change">Runs under the lock; null, or why nothing changed.</param>
	private async Task<string?> ChangeAsync(InboxAddress friend, Func<FriendSync, string?> change)
	{
		if (!IsOn)
		{
			return ListOffText;
		}

		if (_sync is null)
		{
			await ApplyAsync().ConfigureAwait(false); // the file may be free again since it was last tried
		}

		if (_sync is not { } sync)
		{
			return !IsOn ? ListOffText : FileProblem is { Length: > 0 } unread ? unread : _inbox.Problem is { Length: > 0 } problemThere ? problemThere : ListNotYetText;
		}

		if (!_inbox.IsMutual(friend))
		{
			return $"{friend.Name} hasn't added you yet.";
		}

		var problem = await Task.Run(() =>
		{
			var said = change(sync);
			if (said is null)
			{
				sync.TryAgain(friend); // the person did something for them: a write their Nixie turned away is tried now
				lock (_lock)
				{
					if (!Keep(force: true))
					{
						said = ListNotKeptText;
					}
				}
			}

			return said;
		}).ConfigureAwait(false);
		Wake(urgent: true);
		Changed?.Invoke();
		return problem;
	}

	/// <summary>The lists of the file, for the people who are still friends.</summary>
	private static List<SharedListSave> ListsOf(StatusSaved saved, HashSet<string> friends) => [.. (saved.Lists ?? []).Where(l => l.Members.Any(friends.Contains))];
}
