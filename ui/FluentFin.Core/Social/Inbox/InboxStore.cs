namespace FluentFin.Core.Social.Inbox;

/// <summary>Where an add stands with one person.</summary>
public enum InboxLink
{
	/// <summary>They added this PC's person, who hasn't answered yet ("Add Sam?").</summary>
	Asked,

	/// <summary>Added here; their Nixie hasn't said the same yet.</summary>
	Waiting,

	/// <summary>Added on both sides.</summary>
	Mutual,

	/// <summary>Asked and turned down: they aren't shown again.</summary>
	Ignored,

	/// <summary>Was a friend, removed here. Kept so an old hello of theirs can't ask again.</summary>
	Removed,
}

/// <summary>One person in the inbox's book. <c>HelloDue</c>: a hello to them hasn't reached the relay yet; <c>AskBack</c>: that hello wants an answer; <c>LastHello</c>: when their newest one was sealed; <c>Unsaid</c> (1.21.1): they ask, and the user hasn't been told yet.</summary>
public sealed record InboxContact(string Name, byte[] PublicKey, InboxLink Link, bool HelloDue = false, bool AskBack = false, DateTimeOffset LastHello = default, bool Unsaid = false)
{
	public InboxAddress Address => new(Name, PublicKey);
}

/// <summary>
/// All the friend inbox keeps on this PC. <c>Seed</c> is the inbox's private key: never logged, never sent. <c>Seen</c> is
/// <see cref="InboxPoller"/>'s: what it read already.
/// </summary>
public sealed record InboxSaved(byte[] Seed, string Name, IReadOnlyDictionary<string, DateTimeOffset> Seen, IReadOnlyList<InboxContact> Contacts)
{
	/// <summary>No names or keys: a record's own text would carry them into a log.</summary>
	public override string ToString() => $"InboxSaved ({Contacts.Count} contacts)";
}

/// <param name="Saved">Null when there is nothing yet, or it can't be read.</param>
/// <param name="Unreadable">Something is there but can't be read (damaged, or Windows can't decrypt its key): not the same as nothing, so no new key replaces it unless the user asks.</param>
/// <param name="Busy">Something is there and may be whole, but another program has it open or Windows doesn't allow it: it stays, and is read again later.</param>
public sealed record InboxLoad(InboxSaved? Saved, bool Unreadable = false, bool Busy = false);

/// <summary>
/// Nixie 1.21 (friend inbox): where the inbox key and its people are kept. The app's store protects the seed for this Windows user (DPAPI), as
/// <see cref="SocialStore"/> does the friend key. Neither call throws.
/// </summary>
public interface IInboxStore
{
	InboxLoad Load();

	/// <summary>Replaces everything at once; false when it couldn't be written, and then what was there before still is.</summary>
	bool Save(InboxSaved saved);

	/// <summary>1.21.1: puts what can't be read out of the way, kept, so a new key can be made. False when that couldn't be done.</summary>
	bool SetAside();
}
