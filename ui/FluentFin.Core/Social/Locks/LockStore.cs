using System.Text.Json;

namespace FluentFin.Core.Social.Locks;

/// <summary>What was read. With no flag and no entries there is no file.</summary>
/// <param name="Busy">In use or not allowed just now: it may be whole, so nothing is written over it, and it is worth another try.</param>
/// <param name="Newer">A newer Nixie wrote it: it stays as it is.</param>
public sealed record LockLoad(IReadOnlyList<LockEntry> Entries, bool Busy = false, bool Newer = false);

public interface ILockStore
{
	/// <summary>Never throws. After <see cref="LockLoad.Busy"/> or <see cref="LockLoad.Newer"/> nothing may be saved.</summary>
	LockLoad Read();

	bool Save(IReadOnlyList<LockEntry> entries);
}

/// <summary>
/// The locks as one small file in Nixie's data folder (<c>watch-locks.json</c>). Each write reaches the disk before it takes the old one's place, and the
/// last one is kept beside it: a damaged file is set aside and the copy used, so a lock is never lost to a power cut.
/// </summary>
public sealed class FileLockStore(string path) : ILockStore
{
	public const string FileName = "watch-locks.json";
	private const int Format = 1;
	private readonly string _copy = path + ".bak";

	private sealed record Saved(int Format, List<LockEntry?>? Locks);

	public LockLoad Read()
	{
		try
		{
			var (main, copy) = (Open(path), Open(_copy));
			if (main is { Format: > Format } || (main is null && copy is { Format: > Format }))
			{
				return new([], Newer: true);
			}

			if (main is null && File.Exists(path))
			{
				File.Move(path, $"{path}.unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}");
			}

			return new([.. ((main ?? copy)?.Locks ?? []).OfType<LockEntry>().Where(IsWhole)]);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new([], Busy: true);
		}
	}

	private static bool IsWhole(LockEntry e) => LockWord.IsId(e.Id) && e is { Friend: not null, FriendId: not null, FriendName: not null, Title.Name: not null, Mine.What: not null, Theirs.What: not null };

	private static Saved? Open(string file)
	{
		if (!File.Exists(file))
		{
			return null;
		}

		try
		{
			return JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is { Format: > 0 } saved && (saved.Format > Format || saved.Locks is not null) ? saved : null;
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException)
		{
			return null;
		}
	}

	public bool Save(IReadOnlyList<LockEntry> entries)
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			var temp = path + ".tmp";
			using (var file = File.Create(temp))
			{
				JsonSerializer.Serialize(file, new Saved(Format, [.. entries]));
				file.Flush(true);
			}

			if (File.Exists(path))
			{
				File.Replace(temp, path, _copy);
			}
			else
			{
				File.Move(temp, path);
			}

			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}
}
