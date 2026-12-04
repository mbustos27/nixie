using System.Text.Json;
using FluentFin.Core.SmartCollections;

namespace Nixie.Collections;

/// <summary>
/// A saved library index (LibraryIndex's file, format 1 or 2), read with the app's own IndexEntry: the titles, copies collapsed
/// as every builder counts them (CanonicalTitles), and the played-episodes pass. Read only; the census never writes it.
/// Nixie 1.10 (silo, B2): and Silo's native facts and recommendations, when the index has them (<see cref="Snapshot"/>: what the app's
/// lineup reads, for the shown rows' count).
/// </summary>
public sealed class IndexFile
{
	private sealed record Saved(int Version, List<IndexEntry>? Entries, Dictionary<Guid, SeriesPlays>? SeriesPlays, int Revision = 0, SiloIndex? Silo = null,
		bool HasPeople = false, DateTimeOffset ReadAt = default);

	private IndexFile(CanonicalTitles titles, IReadOnlyDictionary<Guid, SeriesPlays> plays, int revision, IndexSnapshot snapshot)
	{
		Titles = titles;
		Plays = plays;
		Revision = revision;
		Snapshot = snapshot;
	}

	public CanonicalTitles Titles { get; }

	public IReadOnlyDictionary<Guid, SeriesPlays> Plays { get; }

	/// <summary>The saved index's revision (0 when it says none): 4 and later keep every matchable keyword of a title's tags.</summary>
	public int Revision { get; }

	/// <summary>1.10 (silo, B2): the index as the app holds it (its entries, played episodes and Silo's facts and recommendations).</summary>
	public IndexSnapshot Snapshot { get; }

	/// <summary>
	/// What this index kept of a title's tags, so a rule on anything else is "unknown": revision 4 (1.9) keeps the allowlist,
	/// the seasonal ones and Data\keywords-matchable.json (<see cref="Keywords.Matchable"/>); before it, the allowlist and the
	/// six seasonal ones (<see cref="Keywords.KeptByRevision3"/>).
	/// </summary>
	public Func<string, bool> Kept => Revision >= 4
		? keyword => Keywords.Matchable.Contains(keyword.Trim().ToLowerInvariant())
		: Keywords.KeptByRevision3;

	/// <summary>Reads a saved index, sharing the file with whoever has it open (FileShare.ReadWrite).</summary>
	public static IndexFile Read(string path)
	{
		using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		var saved = JsonSerializer.Deserialize<Saved>(stream) ?? throw new JsonException("empty index");
		return Of(saved.Entries ?? [], saved.SeriesPlays, saved.Revision, saved.Silo, saved.HasPeople, saved.ReadAt);
	}

	public static IndexFile Of(IReadOnlyList<IndexEntry> entries, IReadOnlyDictionary<Guid, SeriesPlays>? plays = null, int revision = 0, SiloIndex? silo = null,
		bool hasPeople = false, DateTimeOffset readAt = default)
	{
		var played = plays ?? new Dictionary<Guid, SeriesPlays>();
		var snapshot = new IndexSnapshot([], [.. entries], played, hasPeople, readAt == default ? DateTimeOffset.Now : readAt)
		{
			Silo = silo,
			KeywordsKnown = revision >= 4 || revision == 0,
		};
		return new(CanonicalTitles.Of(entries), played, revision, snapshot);
	}
}
