using System.Text.Json.Serialization;

namespace FluentFin.Core.Social.Sync;

/// <summary>A title on a shared list, or the mark that it was taken off. <paramref name="By"/> is the id of who did it last; <paramref name="At"/> decides between two copies.</summary>
public sealed record ListEntry(
	[property: JsonPropertyName("t")] PackTitle Title,
	[property: JsonPropertyName("by")] string By,
	[property: JsonPropertyName("at")] long At,
	[property: JsonPropertyName("x")] bool Removed = false);

/// <summary>A vote for or against a title.</summary>
public sealed record ListVote(
	[property: JsonPropertyName("t")] PackTitle Title,
	[property: JsonPropertyName("y")] bool Yes);

/// <summary>
/// One member's whole copy of a list, as they publish it: the list, and only their own votes. <paramref name="Left"/>: they left it at
/// <paramref name="NameAt"/>, and the copy holds nothing else. <paramref name="StartedAt"/>: when somebody last asked for the list; an ask from
/// before a no, or before somebody left, isn't a new one. Nixie 1.21 to 1.23 neither write nor read these two.
/// </summary>
public sealed record ListCopy(
	[property: JsonPropertyName("n")] string Name,
	[property: JsonPropertyName("na")] long NameAt,
	[property: JsonPropertyName("e")] IReadOnlyList<ListEntry> Entries,
	[property: JsonPropertyName("v")] IReadOnlyList<ListVote> Votes,
	[property: JsonPropertyName("l")] bool Left = false,
	[property: JsonPropertyName("s")] long StartedAt = 0);

/// <summary>What this PC keeps of a list. <paramref name="Gone"/>: the members who left it, and when.</summary>
public sealed record SharedListSave(string Id, ListCopy Copy, IReadOnlyList<string> Members, IReadOnlyDictionary<string, IReadOnlyList<ListVote>> Votes, IReadOnlyDictionary<string, long>? Gone = null);

/// <summary>
/// Nixie 1.21 (friend sync): a watchlist several people edit with no server in charge. Everyone keeps the whole list and publishes their copy; copies
/// merge title by title, the later change wins, so all of them end up the same in whatever order they arrive. A removal is kept as a mark, or
/// an older copy would bring the title back. Votes are each member's own and count only from the copy that member signed.
/// Not thread safe: <see cref="FriendSync"/> holds the lock.
/// </summary>
public sealed class SharedList
{
	public const int MaxTitles = 100;
	public const int MaxMarks = 100;
	public const int MaxMembers = 8;
	public static readonly TimeSpan KeepMarks = TimeSpan.FromDays(180);

	/// <summary>A change stamped further ahead than this is ignored: it could never be edited again.</summary>
	public static readonly TimeSpan MaxAhead = TimeSpan.FromDays(1);

	private readonly string _me;
	private readonly Dictionary<string, List<ListVote>> _votes = [];
	private readonly Dictionary<string, long> _gone = [];
	private List<ListEntry> _entries = [];
	private long _nameAt;

	private SharedList(string id, string me, string name, long nameAt, IEnumerable<string> members)
	{
		Id = id;
		_me = me;
		Name = name;
		_nameAt = nameAt;
		Members = [.. members.Where(m => m != me).Distinct().Take(MaxMembers)];
	}

	public string Id { get; }

	public string Name { get; private set; }

	/// <summary>The ids of the people this PC sends its copy to.</summary>
	public IReadOnlyList<string> Members { get; }

	/// <summary>When somebody last asked for this list (<see cref="ListCopy"/>).</summary>
	public long StartedAt { get; private set; }

	/// <summary><paramref name="who"/> said yes: a copy of theirs came, and they haven't left since.</summary>
	public bool HasJoined(string who) => _votes.ContainsKey(who) && !_gone.ContainsKey(who);

	/// <summary><paramref name="who"/> left. They are sent nothing more.</summary>
	public bool HasLeft(string who) => _gone.ContainsKey(who);

	/// <summary>The titles on the list, newest first.</summary>
	public IReadOnlyList<ListEntry> Titles => [.. _entries.Where(e => !e.Removed).OrderByDescending(e => e.At).ThenBy(e => KeyOf(e.Title), StringComparer.Ordinal)];

	internal static bool IsId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);

	public static SharedList Create(string name, string me, IEnumerable<string> members, DateTimeOffset now) =>
		new(Guid.NewGuid().ToString("N"), me, CleanName(name), now.ToUnixTimeMilliseconds(), members);

	/// <summary>The one list of two friends (<see cref="OurList"/>), asked for at <paramref name="startedAt"/>. It has no name of its own.</summary>
	internal static SharedList Between(string id, string me, string friend, long startedAt) => new(id, me, CleanName(null), 0, [friend]) { StartedAt = startedAt };

	/// <summary>Joins a list a friend shared: their copy, sent back to them from now on.</summary>
	internal static SharedList Join(string id, string me, string from, ListCopy copy, DateTimeOffset now)
	{
		var list = new SharedList(id, me, CleanName(copy.Name), 0, [from]);
		list.Merge(from, copy, now);
		return list;
	}

	/// <summary>Adds a title (or puts it back). False when the list is full, the title has no usable id, or it is already there.</summary>
	public bool Add(PackTitle title, DateTimeOffset now)
	{
		if (WatchedTitle.CleanTitle(title) is not { } clean || Find(clean) is { Removed: false } || _entries.Count(e => !e.Removed) >= MaxTitles)
		{
			return false;
		}

		Put(new ListEntry(clean, _me, Stamp(clean, now)));
		return true;
	}

	/// <summary>An Undo: puts a title back as it was, added by who added it. It counts as a change made now, so no older copy takes it off again.</summary>
	public bool Restore(ListEntry was, DateTimeOffset now)
	{
		if (Find(was.Title) is { Removed: false } || _entries.Count(e => !e.Removed) >= MaxTitles)
		{
			return false;
		}

		Put(was with { At = Stamp(was.Title, now), Removed = false });
		return true;
	}

	/// <summary><paramref name="who"/> left at <paramref name="at"/>. False when that is older than the last time somebody asked.</summary>
	internal bool MemberLeft(string who, long at) => at >= StartedAt && Members.Contains(who) && _gone.TryAdd(who, at);

	/// <summary>Asks <paramref name="who"/> again after they left; false when they hadn't.</summary>
	internal bool AskAgain(string who, DateTimeOffset now)
	{
		if (!_gone.Remove(who, out var at))
		{
			return false;
		}

		StartedAt = Math.Max(now.ToUnixTimeMilliseconds(), at + 1);
		_votes.Remove(who);
		return true;
	}

	public bool Remove(PackTitle title, DateTimeOffset now)
	{
		if (Find(title) is not { Removed: false } there)
		{
			return false;
		}

		Put(new ListEntry(there.Title, _me, Stamp(there.Title, now), Removed: true));
		Trim(now); // the marks, also while nobody else is on the list yet and no copy is merged
		return true;
	}

	public void Rename(string name, DateTimeOffset now)
	{
		if (CleanName(name) is var clean && clean != Name)
		{
			Name = clean;
			_nameAt = Math.Max(now.ToUnixTimeMilliseconds(), _nameAt + 1);
		}
	}

	/// <summary>This person's vote on a title; null takes it back.</summary>
	public void Vote(PackTitle title, bool? yes)
	{
		var mine = VotesOf(_me);
		mine.RemoveAll(v => WatchedTitle.SameIds(v.Title, title));
		if (yes is { } y && Find(title) is { Removed: false } there)
		{
			mine.Add(new ListVote(Bare(there.Title), y));
		}
	}

	/// <summary>Who voted for and against a title (ids).</summary>
	public (IReadOnlyList<string> For, IReadOnlyList<string> Against) VotesFor(PackTitle title)
	{
		var all = _votes.SelectMany(p => p.Value.Where(v => WatchedTitle.SameIds(v.Title, title)).Take(1).Select(v => (Who: p.Key, v.Yes))).ToList();
		return ([.. all.Where(v => v.Yes).Select(v => v.Who)], [.. all.Where(v => !v.Yes).Select(v => v.Who)]);
	}

	/// <summary>The titles everyone voted for: this person and every member.</summary>
	public IReadOnlyList<ListEntry> Matches => [.. Titles.Where(t => VotesFor(t.Title).For is { } yes && yes.Contains(_me) && Members.Count > 0 && Members.All(yes.Contains))];

	/// <summary>The copy to publish.</summary>
	public ListCopy Copy() => new(Name, _nameAt, [.. _entries.OrderBy(e => KeyOf(e.Title), StringComparer.Ordinal)], [.. VotesOf(_me)], StartedAt: StartedAt);

	/// <summary>
	/// The copy as it is sent. Over what one value may hold (long names), the oldest titles stay out of it: a copy never takes a title off
	/// by leaving it out, so nothing is lost, and a removal always goes.
	/// </summary>
	internal ListCopy CopyToSend()
	{
		var copy = Copy();
		while (!SyncValue.Fits(copy) && copy.Entries.Where(e => !e.Removed).OrderBy(e => e.At).Take(10).ToHashSet() is { Count: > 0 } oldest)
		{
			copy = copy with { Entries = [.. copy.Entries.Where(e => !oldest.Contains(e))] };
		}

		return copy;
	}

	/// <summary>1.25.2: <paramref name="theirs"/> has a title, or a removal, of <paramref name="mine"/> not at all or only as it was before.</summary>
	internal static bool Misses(ListCopy theirs, ListCopy mine)
	{
		var there = (theirs.Entries ?? []).Where(e => e?.Title is not null).ToList();
		return mine.Entries.Any(m => !there.Exists(t => WatchedTitle.SameIds(t.Title, m.Title) && t.At >= m.At));
	}

	/// <summary>Takes in <paramref name="from"/>'s copy. True when anything here changed.</summary>
	internal bool Merge(string from, ListCopy copy, DateTimeOffset now)
	{
		var latest = (now + MaxAhead).ToUnixTimeMilliseconds();
		var joins = !_votes.ContainsKey(from);
		if (_gone.TryGetValue(from, out var left))
		{
			if (copy.StartedAt <= left || copy.StartedAt > latest)
			{
				return false; // a copy from before they left
			}

			_gone.Remove(from); // they asked for the list again
			joins = true;
		}

		if (copy.StartedAt > StartedAt && copy.StartedAt <= latest)
		{
			StartedAt = copy.StartedAt;
		}

		var before = _entries.ToHashSet();
		var name = Name;
		foreach (var read in (copy.Entries ?? []).Take(MaxTitles + MaxMarks))
		{
			if (read is null || read.At < 0 || read.At > latest || CleanEntry(read) is not { } theirs)
			{
				continue;
			}

			if (Find(theirs.Title) is not { } here || Wins(theirs, here))
			{
				Put(theirs);
			}
		}

		if (copy.NameAt <= latest && CleanName(copy.Name) is var theirName && (copy.NameAt, theirName).CompareTo((_nameAt, Name)) > 0)
		{
			Name = theirName;
			_nameAt = copy.NameAt;
		}

		Trim(now);
		var votes = (copy.Votes ?? []).Take(MaxTitles).Where(v => v is not null && HasCleanIds(v.Title)).ToList();
		var votesChanged = !votes.SequenceEqual(VotesOf(from));
		_votes[from] = votes;
		return joins || votesChanged || Name != name || !before.SetEquals(_entries);
	}

	internal SharedListSave Save() => new(Id, Copy(), Members, _votes.Where(p => p.Key != _me).ToDictionary(p => p.Key, p => (IReadOnlyList<ListVote>)[.. p.Value]), new Dictionary<string, long>(_gone));

	internal static SharedList Load(SharedListSave save, string me)
	{
		var list = new SharedList(save.Id, me, save.Copy.Name, save.Copy.NameAt, save.Members) { _entries = [.. save.Copy.Entries], StartedAt = save.Copy.StartedAt };
		list._votes[me] = [.. save.Copy.Votes];
		foreach (var (who, votes) in save.Votes)
		{
			list._votes[who] = [.. votes];
		}

		foreach (var (who, at) in save.Gone ?? new Dictionary<string, long>())
		{
			list._gone[who] = at;
		}

		return list;
	}

	private List<ListVote> VotesOf(string who) => _votes.TryGetValue(who, out var v) ? v : _votes[who] = [];

	private ListEntry? Find(PackTitle title) => _entries.Find(e => WatchedTitle.SameIds(e.Title, title));

	/// <summary>The same answer on every PC: the later change; at the same moment the removal, then the higher id.</summary>
	private static bool Wins(ListEntry a, ListEntry b) => (a.At, a.Removed, a.By).CompareTo((b.At, b.Removed, b.By)) > 0;

	private void Put(ListEntry entry)
	{
		_entries.RemoveAll(e => WatchedTitle.SameIds(e.Title, entry.Title));
		_entries.Add(entry.Removed ? entry with { Title = Bare(entry.Title) } : entry);
	}

	/// <summary>Later than what is there, whatever this PC's clock says.</summary>
	private long Stamp(PackTitle title, DateTimeOffset now) => Math.Max(now.ToUnixTimeMilliseconds(), (Find(title)?.At ?? 0) + 1);

	/// <summary>Old marks go; over the limits the oldest go first, by the same order on every PC.</summary>
	private void Trim(DateTimeOffset now)
	{
		var oldest = (now - KeepMarks).ToUnixTimeMilliseconds();
		var order = _entries.OrderByDescending(e => e.At).ThenBy(e => KeyOf(e.Title), StringComparer.Ordinal).ToList();
		_entries = [.. order.Where(e => !e.Removed).Take(MaxTitles), .. order.Where(e => e.Removed && e.At >= oldest).Take(MaxMarks)];
	}

	private static ListEntry? CleanEntry(ListEntry read)
	{
		var by = Friend.Cut(Friend.Strip(read.By), 32);
		if (read.Removed)
		{
			return HasCleanIds(read.Title) ? read with { Title = Bare(read.Title), By = by } : null;
		}

		return WatchedTitle.CleanTitle(read.Title) is { } title ? read with { Title = title, By = by } : null;
	}

	/// <summary>Only the ids: a removed title's name isn't kept.</summary>
	private static PackTitle Bare(PackTitle t) => t with { Name = "", Year = null };

	private static bool HasCleanIds(PackTitle? t) => t is { Kind: PackTitle.Movie or PackTitle.Show, HasId: true }
		&& new[] { t.Tmdb, t.Imdb, t.Tvdb }.All(id => string.IsNullOrEmpty(id) || SuggestionPack.CleanId(id) is not null);

	private static string KeyOf(PackTitle t) => $"{t.Kind}|{t.Tmdb}|{t.Imdb}|{t.Tvdb}";

	private static string CleanName(string? name) => Friend.CleanName(name) is { Length: > 0 } clean ? clean : "Watchlist";
}
