namespace FluentFin.Core.Social.Inbox;

/// <summary>What an opened link comes to.</summary>
public enum AddKind
{
	/// <summary>No Nixie friend link.</summary>
	NotALink,

	/// <summary>This PC's own link.</summary>
	Yourself,

	/// <summary>Added on both sides already.</summary>
	Already,

	/// <summary>"Add Sam?": nothing is added until <see cref="FriendRequests.Accept"/>.</summary>
	Ask,
}

/// <summary>What to show for a link: a question (<see cref="AddKind.Ask"/>) or one line that says why there is none.</summary>
public sealed record AddQuestion(AddKind Kind, string Text, string? Detail = null, LinkedPerson? Person = null);

/// <summary>
/// Nixie 1.21 (friend inbox): adding a friend by link. Each side accepts once: Bob opens Sam's link and accepts, a sealed
/// <see cref="FriendHello"/> goes to Sam's box, Sam's Nixie asks "Add Bob?", and Sam's yes sends one back. What the user does is saved before it
/// counts, so a failed write leaves it undone; what arrives counts at once, and is written with the next change if the write fails. No network here: <see cref="InboxPoller"/> carries the hellos.
/// </summary>
public sealed class FriendRequests
{
	public const int MaxFriends = 100;

	/// <summary>At most this many people asking at once: whoever has the link can ask, and a link can end up anywhere.</summary>
	public const int MaxAsking = 10;

	public const string UnreadableText = "Nixie couldn't read this PC's key for Friends, so Friends is off. Nothing was changed. You can make a new key in Settings.";
	public const string BusyText = "Nixie can't open its file for Friends: another program is using it, or Windows doesn't allow it. Nixie keeps trying.";
	public const string NotSavedText = "Nixie couldn't save that on this PC. Check that the disk isn't full, then try again.";

	private readonly Lock _lock = new();
	private readonly IInboxStore _store;
	private readonly Func<Friend, bool>? _addFriendCode;
	private volatile InboxSaved _saved; // whole and never changed, only replaced: read without the lock, which is held while the disk is written

	private FriendRequests(IInboxStore store, InboxSaved saved, InboxIdentity me, Func<Friend, bool>? addFriendCode)
	{
		_store = store;
		_saved = saved;
		_addFriendCode = addFriendCode;
		Me = me;
	}

	public InboxIdentity Me { get; private set; }

	/// <summary>Raised on any thread when somebody was added, asked, answered or left.</summary>
	public event Action? Changed;

	/// <summary>
	/// Opens what is kept, or makes this PC's inbox key on first use. Null with the reason when a key is there but can't be read (it is never
	/// replaced: friends hold its address) or a new one can't be kept.
	/// </summary>
	/// <param name="addFriendCode">Adds a 1.19 friend code found in a link (<see cref="SocialStore.AddFriend"/>); such a friend has no inbox.</param>
	public static (FriendRequests? Requests, string? Problem) Open(IInboxStore store, string defaultName, Func<Friend, bool>? addFriendCode = null)
	{
		var load = store.Load();
		if (load.Saved is { } saved)
		{
			return InboxIdentity.Load(saved.Seed, saved.Name) is { } mine ? (new(store, saved, mine, addFriendCode), null) : (null, UnreadableText);
		}

		if (load.Busy)
		{
			return (null, BusyText);
		}

		if (load.Unreadable)
		{
			return (null, UnreadableText);
		}

		var made = InboxIdentity.Create(defaultName);
		var first = new InboxSaved(made.ExportSeed(), made.Me.Name, new Dictionary<string, DateTimeOffset>(), []);
		return store.Save(first) ? (new(store, first, made, addFriendCode), null) : (null, NotSavedText);
	}

	/// <summary>The name in this PC's link and in the hellos from now on; the key, and so the box, stays. False when it can't be saved.</summary>
	public bool Rename(string? name)
	{
		lock (_lock)
		{
			var clean = Friend.CleanName(name);
			if (clean.Length == 0 || clean == _saved.Name)
			{
				return clean.Length > 0;
			}

			var next = _saved with { Name = clean };
			if (!_store.Save(next))
			{
				return false;
			}

			_saved = next;
			Me = InboxIdentity.Load(next.Seed, clean)!;
			return true;
		}
	}

	/// <summary>Everyone added here, whether or not they answered: whose packs are opened.</summary>
	public IReadOnlyList<InboxAddress> Friends() => With(c => c.Link is InboxLink.Waiting or InboxLink.Mutual);

	/// <summary>Who a suggestion can go to: someone who hasn't added this PC's person would drop it unread.</summary>
	public IReadOnlyList<InboxAddress> CanSuggestTo() => With(c => c.Link == InboxLink.Mutual);

	/// <summary>Who asks to be added, as questions ("Add Bob?") for <see cref="Accept"/> or <see cref="Decline"/>.</summary>
	public IReadOnlyList<AddQuestion> Asking() =>
		[.. With(c => c.Link == InboxLink.Asked).Select(a => new AddQuestion(AddKind.Ask, $"Add {a.Name}?",
			HasTwin(a.Name, a.PublicKey) ? $"You already have a friend called {a.Name}. This is someone else." : "They opened your link.", new LinkedPerson(a, null)))];

	/// <summary>1.21.1: someone asks and the user hasn't been told: kept, so a request that came during a film is said at the next start at the latest.</summary>
	public bool HasUnsaid => _saved.Contacts.Any(c => c is { Unsaid: true, Link: InboxLink.Asked });

	/// <summary>The names of those (<see cref="HasUnsaid"/>), which count as said from here on.</summary>
	public IReadOnlyList<string> TakeUnsaid()
	{
		lock (_lock)
		{
			List<string> names = [.. _saved.Contacts.Where(c => c is { Unsaid: true, Link: InboxLink.Asked }).Select(c => c.Name)];
			if (names.Count > 0)
			{
				_saved = _saved with { Contacts = [.. _saved.Contacts.Select(c => c.Unsaid ? c with { Unsaid = false } : c)] };
				_store.Save(_saved); // no Changed: nothing a page shows is different
			}

			return names;
		}
	}

	/// <summary>True when someone asked while <see cref="MaxAsking"/> others were waiting, and was dropped: opening that friend's link adds them all the same.</summary>
	public bool AskMissed { get; private set; }

	/// <summary>Raised when a hello is due, so it goes out now (<see cref="InboxLive"/> listens).</summary>
	public event Action? HelloDue;

	/// <summary>The packs already read, for the next <see cref="InboxPoller"/>.</summary>
	public InboxSeen Seen()
	{
		return new InboxSeen(_saved.Seen);
	}

	/// <summary>Keeps what <paramref name="poller"/> read, for the next start. Call it after each arrival and on close.</summary>
	public void Keep(InboxPoller poller)
	{
		lock (_lock)
		{
			var seen = poller.Seen.Entries;
			if (seen.Keys.Any(id => !_saved.Seen.ContainsKey(id)))
			{
				Note(_saved with { Seen = seen });
			}
		}
	}

	/// <summary>What to ask or say for a link from the clipboard, or from a page through Windows. Changes nothing; never throws.</summary>
	public AddQuestion Ask(string? link)
	{
		if (FriendLink.TryParse(link) is not { } person)
		{
			return new(AddKind.NotALink, "That isn't a Nixie friend link. Ask your friend to copy it again.");
		}

		var key = person.Inbox?.PublicKey;
		if (key is not null && Same(key, Me.Me.PublicKey))
		{
			return new(AddKind.Yourself, "That's your own link. Send it to a friend.");
		}

		var known = key is null ? null : Find(key);
		if (known?.Link == InboxLink.Mutual)
		{
			return new(AddKind.Already, $"You and {known.Name} are already friends.");
		}

		// anyone can make a link with any name, so a second Sam is said to be another person
		return new(AddKind.Ask, $"Add {person.Name}?", HasTwin(person.Name, key) ? $"You already have a friend called {person.Name}. This link is from someone else."
			: key is null ? "Their link is from an older Nixie, so suggestions won't arrive on their own."
			: known?.Link == InboxLink.Waiting ? "You added them before, and they haven't added you yet. This asks them again."
			: "Only add them if this link came from them.", person);
	}

	/// <summary>1.26: a friend has a namesake here who came later: most often the same person with a new key.</summary>
	public bool HasNewerTwin(string id)
	{
		var friends = _saved.Contacts.Where(c => c.Link is InboxLink.Waiting or InboxLink.Mutual).ToList();
		return friends.FirstOrDefault(c => c.Address.Id == id) is { } friend
			&& friends.Any(c => c.LastHello > friend.LastHello && string.Equals(c.Name, friend.Name, StringComparison.CurrentCultureIgnoreCase));
	}

	private bool HasTwin(string name, byte[]? key)
	{
		return _saved.Contacts.Any(c => c.Link is InboxLink.Waiting or InboxLink.Mutual && (key is null || !Same(c.PublicKey, key))
			&& string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase));
	}

	/// <summary>Yes to a question of <see cref="Ask"/> or <see cref="Asking"/>. False when it was no question, the list is full or it couldn't be saved.</summary>
	public bool Accept(AddQuestion question) => question is { Kind: AddKind.Ask, Person: { } person }
		&& (person.Inbox is { } address ? Add(address) : person.Friend is { } old && _addFriendCode?.Invoke(old) == true);

	private bool Add(InboxAddress address)
	{
		lock (_lock)
		{
			var known = Find(address.PublicKey);
			if (known?.Link == InboxLink.Mutual)
			{
				return true; // became mutual while the question was open
			}

			if (Same(address.PublicKey, Me.Me.PublicKey)
				|| (known?.Link != InboxLink.Waiting && _saved.Contacts.Count(c => c.Link is InboxLink.Waiting or InboxLink.Mutual) >= MaxFriends))
			{
				return false;
			}

			// they asked first: this yes is the second one, and their Nixie needs no question back
			var mutual = known?.Link == InboxLink.Asked;
			return Put(new InboxContact(address.Name, address.PublicKey, mutual ? InboxLink.Mutual : InboxLink.Waiting,
				HelloDue: true, AskBack: !mutual, LastHello: known?.LastHello ?? default));
		}
	}

	/// <summary>No to someone in <see cref="Asking"/>: they aren't told, and don't ask again. Opening their link still adds them.</summary>
	public bool Decline(AddQuestion asking)
	{
		lock (_lock)
		{
			return asking.Person?.Inbox is { } address && Find(address.PublicKey) is { Link: InboxLink.Asked } known && Put(known with { Link = InboxLink.Ignored, HelloDue = false });
		}
	}

	/// <summary>Removes a friend. They aren't told; what they send from then on is dropped, unless they ask to be added again.</summary>
	public bool Remove(InboxAddress friend) => Remove(friend, out _);

	/// <summary>1.23: <see cref="Remove(InboxAddress)"/>, with the friend as they were kept until now in <paramref name="was"/>, for <see cref="PutBack"/>; null for someone unknown.</summary>
	public bool Remove(InboxAddress friend, out InboxContact? was)
	{
		lock (_lock)
		{
			was = Find(friend.PublicKey);
			return was is null || Put(was with { Link = InboxLink.Removed, HelloDue = false });
		}
	}

	/// <summary>
	/// 1.23: Undo of <see cref="Remove(InboxAddress, out InboxContact?)"/>: the friend is back as they were, whole: waiting or mutual, and with the
	/// request that hadn't reached the relay yet still to go out (they were never told of the removal, so nothing else is sent). A hello of
	/// theirs that came meanwhile still counts as seen. False when they aren't a removed one, or it couldn't be saved.
	/// </summary>
	public bool PutBack(InboxContact was)
	{
		lock (_lock)
		{
			return was.Link is InboxLink.Waiting or InboxLink.Mutual && Find(was.PublicKey) is { Link: InboxLink.Removed } known
				&& _saved.Contacts.Count(c => c.Link is InboxLink.Waiting or InboxLink.Mutual) < MaxFriends
				&& Put(was with { LastHello = known.LastHello > was.LastHello ? known.LastHello : was.LastHello });
		}
	}

	/// <summary>The hellos still to go out. They stay due across a restart until <see cref="HelloSent"/>.</summary>
	public IReadOnlyList<(InboxAddress To, FriendHello Hello)> Due()
	{
		return [.. _saved.Contacts.Where(c => c.HelloDue)
			.Select(c => (c.Address, new FriendHello(Me.Me.Name, c.AskBack)))];
	}

	/// <summary>The relay took it. One that was replaced meanwhile (an ask became an answer) stays due.</summary>
	public void HelloSent(InboxAddress to, FriendHello hello)
	{
		lock (_lock)
		{
			if (Find(to.PublicKey) is { HelloDue: true } c && c.AskBack == hello.WantsAnswer)
			{
				Note(With(c with { HelloDue = false }));
			}
		}
	}

	/// <summary>A hello from the box, sealed <paramref name="at"/>: one that isn't newer than the last from that person is ignored, so the relay can't bring one back.</summary>
	public void Received(InboxAddress from, FriendHello hello, DateTimeOffset at)
	{
		lock (_lock)
		{
			var known = Find(from.PublicKey);
			if (at <= (known?.LastHello ?? default))
			{
				return; // seen before: handed over again
			}

			if (known?.Link is InboxLink.Waiting or InboxLink.Mutual)
			{
				// they ask although they are a friend here: their Nixie doesn't know it (a new start, or the first hello was lost), so it is told
				var due = known.HelloDue || hello.WantsAnswer;
				Note(With(known with { Link = InboxLink.Mutual, HelloDue = due, AskBack = false, LastHello = at }));
				if (due)
				{
					HelloDue?.Invoke();
				}

				return;
			}

			if (known?.Link is InboxLink.Asked or InboxLink.Ignored || !hello.WantsAnswer || Same(from.PublicKey, Me.Me.PublicKey))
			{
				return; // asked already, turned down, or an answer nobody here waits for
			}

			if (_saved.Contacts.Count(c => c.Link == InboxLink.Asked) >= MaxAsking)
			{
				if (!AskMissed)
				{
					AskMissed = true;
					Changed?.Invoke(); // 1.21.1: the Friends page says so
				}

				return;
			}

			Note(With(new InboxContact(from.Name, from.PublicKey, InboxLink.Asked, LastHello: at, Unsaid: true)));
		}
	}

	private IReadOnlyList<InboxAddress> With(Func<InboxContact, bool> which)
	{
		return [.. _saved.Contacts.Where(which).Select(c => c.Address)];
	}

	private InboxContact? Find(byte[] key) => _saved.Contacts.FirstOrDefault(c => Same(c.PublicKey, key));

	/// <summary>Writes a change of the user's; false, and nothing changed, when it can't.</summary>
	private bool Put(InboxContact contact)
	{
		var next = With(contact);
		if (!_store.Save(next))
		{
			return false;
		}

		_saved = next;
		if (contact.HelloDue)
		{
			HelloDue?.Invoke();
		}

		Changed?.Invoke();
		return true;
	}

	/// <summary>Takes in what already happened (a hello came or went), written now or with the next change.</summary>
	private void Note(InboxSaved next)
	{
		var people = !ReferenceEquals(_saved.Contacts, next.Contacts);
		_saved = next;
		_store.Save(next);
		if (people)
		{
			Changed?.Invoke();
		}
	}

	private InboxSaved With(InboxContact contact)
	{
		List<InboxContact> all = [.. _saved.Contacts.Where(c => !Same(c.PublicKey, contact.PublicKey)), contact];
		if (all.Count(Gone) > MaxFriends)
		{
			all.Remove(all.First(Gone)); // the oldest
		}

		return _saved with { Contacts = all };

		static bool Gone(InboxContact c) => c.Link is InboxLink.Ignored or InboxLink.Removed;
	}

	private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);
}
