using System.Text.Json.Serialization;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Locks;

/// <summary>Where a lock stands, as both PCs work it out from the same two words.</summary>
public enum LockState
{
	/// <summary>This side asked, and there is no answer yet. Nothing is locked.</summary>
	Asked,

	/// <summary>The friend asks. Nothing is locked.</summary>
	Question,

	/// <summary>Both agreed: it plays only together.</summary>
	Locked,

	/// <summary>Locked, and this side asked to end it.</summary>
	EndAsked,

	/// <summary>Locked, and the friend asks to end it.</summary>
	EndQuestion,

	/// <summary>It was never agreed: declined or taken back.</summary>
	Declined,

	Ended,
}

/// <summary>One side's word on a lock: what it said last, its counter, when, and the other side's newest <see cref="LockWord.End"/> it said no to.</summary>
public sealed record LockSide(string What = LockWord.Got, int No = 0, long At = 0, int Kept = 0)
{
	internal bool IsIn => What is LockWord.Ask or LockWord.Yes or LockWord.Keep or LockWord.End;

	internal bool IsOut => What is LockWord.No_ or LockWord.Back;

	/// <summary>Nothing comes after it.</summary>
	internal bool IsLast => IsOut || What == LockWord.Over;
}

/// <summary>
/// One lock between this PC and one friend. <see cref="Mine"/> changes here, <see cref="Theirs"/> only by the friend's own words, and <see cref="State"/> is
/// worked out from the two: once each PC has the other's last word, both stand at the same state, whatever was lost or overtaken on the way.
/// </summary>
/// <param name="Friend">The friend's address as a code: who it is, where words go, and the name to show.</param>
/// <param name="Profile">The server and user who agreed here; null while nobody did.</param>
/// <param name="Item">The film or the show on that server.</param>
public sealed record LockEntry(string Id, string Friend, string FriendId, string FriendName, PackTitle Title, LockSide Mine, LockSide Theirs, string? Profile = null, Guid? Item = null)
{
	public const int MostWords = 1_000_000;

	/// <summary>The newest word of mine the friend has seen.</summary>
	public int Acked { get; init; }

	/// <summary>The newest word waits to be sent, or to reach the relay.</summary>
	public bool Due { get; init; }

	/// <summary>When something was last sent, for the next try.</summary>
	public long SentAt { get; init; }

	/// <summary>The friend's other devices, by their own word.</summary>
	public IReadOnlyList<string>? Devices { get; init; }

	/// <summary>Whether somebody is this lock's friend, by any of their devices.</summary>
	internal bool IsWith(string? id) => id is not null && (FriendId == id || Devices?.Contains(id) == true);

	private bool Asks(LockSide side, LockSide other) => side.What == LockWord.End && side.No > other.Kept;

	[JsonIgnore]
	public LockState State =>
		Mine.What == LockWord.Over || Theirs.What == LockWord.Over ? LockState.Ended
		: Mine.IsOut || Theirs.IsOut ? LockState.Declined
		: !Theirs.IsIn ? LockState.Asked
		: !Mine.IsIn ? LockState.Question
		: (Asks(Mine, Theirs), Asks(Theirs, Mine)) switch
		{
			(true, true) => LockState.Ended,
			(true, false) => LockState.EndAsked,
			(false, true) => LockState.EndQuestion,
			_ => LockState.Locked,
		};

	[JsonIgnore]
	public bool IsLocked => State is LockState.Locked or LockState.EndAsked or LockState.EndQuestion;

	/// <summary>Something can still come of it: a page shows it.</summary>
	[JsonIgnore]
	public bool IsLive => IsLocked || State is LockState.Asked or LockState.Question;

	/// <summary>The friend has seen this side's last word.</summary>
	[JsonIgnore]
	public bool IsSeen => Acked >= Mine.No;

	/// <summary>The friend said no to this side's newest "end".</summary>
	[JsonIgnore]
	public bool EndDeclined => Mine.What == LockWord.End && Theirs.Kept >= Mine.No;

	/// <summary>This side says something new.</summary>
	internal LockEntry Say(string what, long now) => this with
	{
		Mine = new(what, Mine.No + 1, now, what == LockWord.Keep && Theirs.What == LockWord.End ? Theirs.No : Mine.Kept),
		Due = true,
	};

	/// <summary>What goes to the friend: all of this side's word.</summary>
	internal LockWord Word() => new(Id, Title, Mine.What, Mine.No, Theirs.No, Mine.At)
	{
		Reply = IsSeen ? null : 1,
		Kept = Mine.Kept == 0 ? null : Mine.Kept,
	};

	/// <summary>
	/// The friend's word taken in. The same entry when it changes nothing: an old one, or one after a last word. A last word (no, back, over) is always
	/// taken, whenever it comes: their Nixie says one only when it may, and refusing it here would hold this side alone to a lock the other is out of.
	/// <para>
	/// A PC can lose its file, or get an older copy back; the other side's word shows it. They have seen a higher counter than this side's: this side says its
	/// word again above it, or ends the lock when it knows of nothing it said. They say something new after their own last word: this side ends it for them.
	/// </para>
	/// </summary>
	internal LockEntry Take(LockWord word, long now = 0)
	{
		var behind = word.Seen > Mine.No;
		var next = behind && Mine.What != LockWord.Got ? this with { Mine = Mine with { No = Math.Min(word.Seen + 1, MostWords) }, Acked = word.Seen, Due = true }
			: !behind && word.Seen > Acked ? this with { Acked = word.Seen }
			: this;
		var isNew = word.No > Theirs.No || (word.No == Theirs.No && word.At > Theirs.At && word.No > 0); // the same counter said later: an older copy counted to it again
		if (isNew && word.Seen < next.Acked)
		{
			next = next with { Acked = word.Seen, Due = true }; // they had seen more: theirs is the older copy
		}

		if (Theirs.IsLast) // a lock is never agreed after a no
		{
			return isNew && word.What is not (LockWord.No_ or LockWord.Back or LockWord.Over) && Mine.What != LockWord.Over ? next.Say(LockWord.Over, now) : next;
		}

		if (isNew)
		{
			next = next with { Theirs = new(word.What, word.No, word.At, Math.Min(word.Kept ?? 0, next.Mine.No)), Devices = word.Devices ?? next.Devices };
		}

		return behind && Mine.What == LockWord.Got && next.IsLive ? (next with { Mine = Mine with { No = Math.Min(word.Seen, MostWords - 1) } }).Say(LockWord.Over, now) : next;
	}

	/// <summary>The first word heard of a lock. Null: nothing comes of it.</summary>
	internal static LockEntry? First(InboxAddress from, LockWord word, long now)
	{
		var entry = new LockEntry(word.Id, from.ToCode(), from.Id, from.Name, word.Title, new(), new()).Take(word, now);
		// agreed, as far as they know, or asked from here: this PC knows nothing of it (its file was lost, or nobody asked). They aren't left alone in it
		return word.What is LockWord.Over or LockWord.No_ ? null : word.What is LockWord.Ask or LockWord.Back || entry.Mine.What == LockWord.Over ? entry : entry.Say(LockWord.Over, now);
	}

	/// <summary>An "end" nobody answered for this long can be made the end by who asked.</summary>
	public static readonly TimeSpan EndAloneAfter = TimeSpan.FromDays(3);

	/// <summary>The same film or the same show: one shared id in common, and the same kind (their numbers overlap).</summary>
	internal static bool Same(PackTitle a, PackTitle b) => a.Kind == b.Kind
		&& ((a.Tmdb is { Length: > 0 } && a.Tmdb == b.Tmdb) || (a.Imdb is { Length: > 0 } && a.Imdb == b.Imdb) || (a.Tvdb is { Length: > 0 } && a.Tvdb == b.Tvdb));
}
