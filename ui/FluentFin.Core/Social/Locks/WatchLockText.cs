namespace FluentFin.Core.Social.Locks;

/// <summary>Something the person can do about a lock now: what it is called in the code, and on its button.</summary>
public sealed record LockOffer(string Verb, string Text);

/// <summary>The words of a lock and what can be done with it, one place for the title's page, its menu, the player and the Friends page.</summary>
public static class WatchLockText
{
	public const string Back = "back";
	public const string Yes = "yes";
	public const string No = "no";
	public const string End = "end";
	public const string Keep = "keep";
	public const string Alone = "alone";

	public static string AskText(string? friend) => $"Only watch with {friend ?? "a friend"}";

	public const string AskDetail = "It then plays for either of you only in a watch party together. Nothing is locked until they say yes.";

	public static string Together(LockEntry entry) => $"You and {entry.FriendName} watch this only together.";

	/// <summary>Two friends of one name: most often one who made a new key and was added again, and the lock is still with the old one.</summary>
	public static string Earlier(LockEntry entry) => $"You have two friends called {entry.FriendName}, and this is with the older one. If that is their old key, removing it in Friends ends this.";

	/// <summary>The friend's Nixie has given no sign of this lock for a day: an older one drops the question unread.</summary>
	public static bool NeedsNewer(LockEntry entry, DateTimeOffset now) =>
		entry is { State: LockState.Asked, Acked: 0 } && now.ToUnixTimeMilliseconds() - entry.Mine.At >= WatchLocks.SilentAfter.TotalMilliseconds;

	public static string Ended(LockEntry entry) => $"You and {entry.FriendName} can each watch this alone again.";

	/// <summary>Short, as a menu's line.</summary>
	public static string MenuLine(LockEntry entry) => entry.State switch
	{
		LockState.Asked => $"Asked {entry.FriendName} to only watch together",
		LockState.Question => $"{entry.FriendName} asks to only watch together",
		LockState.EndQuestion => $"{entry.FriendName} asks to end watching together",
		_ => $"Only with {entry.FriendName}",
	};

	/// <summary>Where it stands.</summary>
	public static string Line(LockEntry entry, DateTimeOffset now) => entry.State switch
	{
		LockState.Asked when NeedsNewer(entry, now) => $"{entry.FriendName} hasn't answered. They may need Nixie 1.26 or newer.",
		LockState.Asked => $"You asked {entry.FriendName} to watch this only together. Nothing is locked until they say yes.",
		LockState.Question => $"{entry.FriendName} wants to watch this only together. It would then play for either of you only in a watch party together.",
		LockState.EndAsked when CanEndAlone(entry, now) => $"{entry.FriendName} hasn't answered for 3 days. You can end it alone.",
		LockState.EndAsked => $"You asked {entry.FriendName} to end this. It holds until they say yes.",
		LockState.EndQuestion => $"{entry.FriendName} asks to end this. Then you can each watch it alone.",
		LockState.Locked when entry.EndDeclined => $"{Together(entry)} {entry.FriendName} wants to keep it that way.",
		LockState.Locked => Together(entry),
		_ => Ended(entry),
	};

	public static bool CanEndAlone(LockEntry entry, DateTimeOffset now) =>
		entry.State == LockState.EndAsked && now.ToUnixTimeMilliseconds() - entry.Mine.At >= LockEntry.EndAloneAfter.TotalMilliseconds;

	public static IReadOnlyList<LockOffer> Offers(LockEntry entry, DateTimeOffset now) => entry.State switch
	{
		LockState.Asked => [new(Back, "Take it back")],
		LockState.Question => [new(Yes, "Yes, only together"), new(No, "No")],
		LockState.Locked => [new(End, "Ask to end it")],
		LockState.EndAsked when CanEndAlone(entry, now) => [new(Alone, "End it now"), new(Back, "Keep it")],
		LockState.EndAsked => [new(Back, "Keep it")],
		LockState.EndQuestion => [new(End, "End it"), new(Keep, "Keep it")],
		_ => [],
	};
}
