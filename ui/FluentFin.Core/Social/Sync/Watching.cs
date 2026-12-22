using System.Text.Json.Serialization;

namespace FluentFin.Core.Social.Sync;

/// <summary>A film or one episode, by the ids every server shares.</summary>
public sealed record WatchedTitle(
	[property: JsonPropertyName("t")] PackTitle Title,
	[property: JsonPropertyName("s")] int? Season = null,
	[property: JsonPropertyName("e")] int? Episode = null)
{
	public bool IsSame(WatchedTitle other) => Season == other.Season && Episode == other.Episode && SameIds(Title, other.Title);

	/// <summary>Two servers may know different ids of one title: one id in common is enough. A film and a show can share a number, so the kind must match.</summary>
	public static bool SameIds(PackTitle a, PackTitle b) => a.Kind == b.Kind && (Same(a.Tmdb, b.Tmdb) || Same(a.Imdb, b.Imdb) || Same(a.Tvdb, b.Tvdb));

	private static bool Same(string? a, string? b) => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

	/// <summary>As read from someone else: real ids, a name that can be shown, an episode only on a show. Null when nothing is left of it.</summary>
	public static WatchedTitle? Clean(WatchedTitle? read)
	{
		if (read is null || CleanTitle(read.Title) is not { } title)
		{
			return null;
		}

		var episode = title.Kind == PackTitle.Show && read.Season is >= 0 and <= 10000 && read.Episode is >= 0 and <= 100000;
		return new WatchedTitle(title, episode ? read.Season : null, episode ? read.Episode : null);
	}

	internal const int MaxName = 80;

	internal static PackTitle? CleanTitle(PackTitle? t)
	{
		if (t is not { Kind: PackTitle.Movie or PackTitle.Show })
		{
			return null;
		}

		var clean = t with
		{
			Name = Friend.Cut(Friend.Strip(t.Name), MaxName),
			Tmdb = SuggestionPack.CleanId(t.Tmdb),
			Imdb = SuggestionPack.CleanId(t.Imdb),
			Tvdb = SuggestionPack.CleanId(t.Tvdb),
			Year = t.Year is >= 1850 and <= 2200 ? t.Year : null,
		};
		return clean.HasId && clean.Name.Length > 0 ? clean : null;
	}
}

/// <summary>Where a title was left: seconds in, how long it is, whether it was finished, and when (ms).</summary>
public sealed record WatchEntry(
	[property: JsonPropertyName("w")] WatchedTitle What,
	[property: JsonPropertyName("p")] int Position,
	[property: JsonPropertyName("r")] int Runtime,
	[property: JsonPropertyName("f")] bool Finished,
	[property: JsonPropertyName("at")] long At)
{
	internal const int MaxSeconds = 2 * 24 * 3600;

	internal static WatchEntry? Clean(WatchEntry? e) =>
		e is { Position: >= 0 and <= MaxSeconds, Runtime: >= 0 and <= MaxSeconds, At: >= 0 } && WatchedTitle.Clean(e.What) is { } what ? e with { What = what } : null;
}

/// <summary>What one device watched lately, newest first. Friends get the first <see cref="ForFriends"/>.</summary>
public sealed record WatchHistory([property: JsonPropertyName("h")] IReadOnlyList<WatchEntry> Entries)
{
	public const int Max = 20;
	public const int ForFriends = 10;

	public static WatchHistory Empty { get; } = new([]);

	/// <summary>With <paramref name="entry"/> at the front, in place of the same title's older one.</summary>
	public WatchHistory With(WatchEntry entry) =>
		new([entry, .. Entries.Where(e => !e.What.IsSame(entry.What)).Take(Max - 1)]);

	internal static WatchHistory Clean(WatchHistory? read) =>
		new([.. (read?.Entries ?? []).Take(Max * 2).Select(WatchEntry.Clean).OfType<WatchEntry>().OrderByDescending(e => e.At).Take(Max)]);
}

public enum PresenceState { Offline, Online, Away, Playing, Paused }

/// <summary>Whether someone is there and, when they share it, what they're watching and how many seconds in.</summary>
public sealed record Presence(
	[property: JsonPropertyName("s")] PresenceState State,
	[property: JsonPropertyName("w")] WatchedTitle? What = null,
	[property: JsonPropertyName("p")] int Position = 0)
{
	/// <summary>What a friend who may see presence but not titles gets.</summary>
	public Presence WithoutTitle() => new(State is PresenceState.Playing or PresenceState.Paused ? PresenceState.Online : State);

	/// <summary>
	/// 1.23: playing or paused with no title stays what it is: a profile with an age limit says that it watches, and never what. A title that
	/// can't be shown is dropped the same way.
	/// </summary>
	internal static Presence? Clean(Presence? read)
	{
		if (read is null || !Enum.IsDefined(read.State))
		{
			return null;
		}

		return read.State is PresenceState.Playing or PresenceState.Paused && WatchedTitle.Clean(read.What) is { } what
			? new Presence(read.State, what, Math.Clamp(read.Position, 0, WatchEntry.MaxSeconds))
			: new Presence(read.State);
	}
}

/// <summary>"Resume at 43:10 from Laptop".</summary>
public sealed record ResumeOffer(string Device, WatchEntry Entry)
{
	/// <summary>Closer than this to where this PC already is, there is nothing to offer.</summary>
	public static readonly TimeSpan Apart = TimeSpan.FromSeconds(30);

	/// <summary>
	/// The best place to resume <paramref name="title"/> from another of the user's devices: the newest one, when it is newer than what this PC knows,
	/// not finished, and somewhere else. Null when there is none. Nothing is written anywhere: the user picks.
	/// </summary>
	public static ResumeOffer? For(WatchedTitle title, TimeSpan here, DateTimeOffset? hereAt, IEnumerable<(string Device, WatchHistory History)> mine)
	{
		var newest = mine.SelectMany(d => d.History.Entries.Select(e => new ResumeOffer(d.Device, e))).Where(o => o.Entry.What.IsSame(title)).MaxBy(o => o.Entry.At);
		return newest is { Entry: { Finished: false } e }
			&& (hereAt is null || e.At > hereAt.Value.ToUnixTimeMilliseconds())
			&& (TimeSpan.FromSeconds(e.Position) - here).Duration() >= Apart ? newest : null;
	}
}
