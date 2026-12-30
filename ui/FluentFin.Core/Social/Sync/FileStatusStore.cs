using System.Text.Json;

namespace FluentFin.Core.Social.Sync;

/// <summary>What was read. With none of the flags and nothing saved there is no file.</summary>
/// <param name="Busy">The file is in use or not allowed: it may be whole, so nothing takes its place, and it is worth trying again.</param>
/// <param name="Newer">A newer Nixie wrote it: it stays as it is.</param>
/// <param name="SetAside">Something in it was damaged: the damaged file was kept under another name.</param>
public sealed record StatusLoad(StatusSaved? Saved, bool Busy = false, bool Newer = false, bool SetAside = false);

/// <summary>Where <see cref="StatusSaved"/> is kept. Neither call throws.</summary>
public interface IStatusStore
{
	/// <summary>With nothing saved everyone gets nothing, which is the least shared. After <see cref="StatusLoad.Busy"/> or <see cref="StatusLoad.Newer"/> nothing may be saved.</summary>
	StatusLoad Read();

	bool Save(StatusSaved saved);
}

/// <summary>
/// <see cref="IStatusStore"/> as one small file in Nixie's data folder (<c>friend-status.json</c>), as <see cref="Inbox.FileInboxStore"/> keeps the
/// inbox: a file that can't be read is never written over. Its copy (<c>.bak</c>) is always what was saved last, never the one before: from an older
/// one, a friend would get back what the person had taken from them.
/// </summary>
public sealed class FileStatusStore(string path) : IStatusStore
{
	public const string FileName = "friend-status.json";

	private readonly string _copy = path + ".bak";

	/// <summary>What the file holds, when it can be read.</summary>
	public StatusSaved? Load() => Read().Saved;

	public StatusLoad Read()
	{
		try
		{
			var file = Open(path);
			if (file is { Newer: true } or { Saved: not null, SetAside: false })
			{
				return file;
			}

			if (file is { Saved: { } some })
			{
				// a list in it is damaged: the whole file is kept as it was, and goes on with the copy's, or without that list
				File.Copy(path, Aside(path));
				var whole = Open(_copy) is { Saved: { } other, SetAside: false } && IsSameSave(some, path, other, _copy) ? other : some;
				Save(whole);
				return new StatusLoad(whole, SetAside: true);
			}

			var copy = Open(_copy);
			if (copy is { Newer: true })
			{
				return copy;
			}

			var damaged = File.Exists(path);
			if (damaged)
			{
				File.Move(path, Aside(path));
			}

			if (copy.Saved is { } good)
			{
				File.Copy(_copy, path, true);
				return new StatusLoad(good, SetAside: true);
			}

			if (File.Exists(_copy))
			{
				File.Move(_copy, Aside(_copy));
				damaged = true;
			}

			return new StatusLoad(null, SetAside: damaged);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new StatusLoad(null, Busy: true);
		}
	}

	/// <summary>
	/// The copy is of the very save that is damaged: the same choices, and as many lists, lists left and questions, with every one that can still be
	/// read the same. Only then may it stand in. A copy of another save could hold a list the person left since, or a choice they took back.
	/// </summary>
	private static bool IsSameSave(StatusSaved damaged, string file, StatusSaved copy, string copyFile)
	{
		return Text(damaged with { Lists = null, Left = null, Asked = null }) == Text(copy with { Lists = null, Left = null, Asked = null })
			&& Counts(file).SequenceEqual(Counts(copyFile))
			&& Has(copy.Lists, damaged.Lists) && Has(copy.Left, damaged.Left) && Has(copy.Asked, damaged.Asked);

		static string Text<T>(T value) => JsonSerializer.Serialize(value);

		static bool Has<T>(IReadOnlyList<T>? all, IReadOnlyList<T>? some) => (some ?? []).Select(Text).All((all ?? []).Select(Text).ToHashSet().Contains);

		static List<int> Counts(string file)
		{
			using var json = JsonDocument.Parse(File.ReadAllText(file));
			var root = json.RootElement;
			return [.. new[] { nameof(StatusSaved.Lists), nameof(StatusSaved.Left), nameof(StatusSaved.Asked) }
				.Select(name => !root.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null ? 0 : array.ValueKind == JsonValueKind.Array ? array.GetArrayLength() : -1)];
		}
	}

	/// <summary>One file: nothing saved when it isn't there or is damaged; <see cref="StatusLoad.SetAside"/> when only a part of it is.</summary>
	private static StatusLoad Open(string file)
	{
		if (!File.Exists(file))
		{
			return new StatusLoad(null);
		}

		try
		{
			using var json = JsonDocument.Parse(File.ReadAllText(file));
			var root = json.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return new StatusLoad(null);
			}

			if (root.TryGetProperty(nameof(StatusSaved.Format), out var format) && format.TryGetInt32(out var number) && number > StatusSaved.CurrentFormat)
			{
				return new StatusLoad(null, Newer: true);
			}

			var damaged = false;
			var lists = Each<SharedListSave>(root, nameof(StatusSaved.Lists), IsWhole, ref damaged);
			var left = Each<ListLeft>(root, nameof(StatusSaved.Left), l => l is { Id: not null, Friend: not null }, ref damaged);
			var asked = Each<ListAsk>(root, nameof(StatusSaved.Asked), a => a is { Friend: not null, Copy: not null } && SharedList.IsId(a.Id), ref damaged);
			return root.Deserialize<Rest>() is { Box: { } box, Shares: { } shares, Granted: { } granted, Sent: { } sent } rest
				? new StatusLoad(new StatusSaved(box, shares, rest.Stamp, [.. granted.OfType<string>()], [.. sent.OfType<SentSlot>().Where(s => s is { Box: not null, Tag: not null })], lists, left, asked), SetAside: damaged)
				: new StatusLoad(null);
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
		{
			return new StatusLoad(null);
		}
	}

	/// <summary>All but the lists, which are read one by one.</summary>
	private sealed record Rest(string? Box, Dictionary<string, int>? Shares, long Stamp, List<string?>? Granted, List<SentSlot?>? Sent);

	/// <summary>The whole ones of an array; null when there is none.</summary>
	private static List<T>? Each<T>(JsonElement root, string name, Func<T, bool> isWhole, ref bool damaged)
	{
		if (!root.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null)
		{
			return null;
		}

		if (array.ValueKind != JsonValueKind.Array)
		{
			damaged = true;
			return null;
		}

		List<T> whole = [];
		foreach (var item in array.EnumerateArray())
		{
			T? read = default;
			try
			{
				read = item.Deserialize<T>();
			}
			catch (JsonException)
			{
				// counted below
			}

			if (read is not null && isWhole(read))
			{
				whole.Add(read);
			}
			else
			{
				damaged = true;
			}
		}

		return whole.Count > 0 ? whole : null;
	}

	private static bool IsWhole(SharedListSave l) => l is { Copy: { Entries: { } entries, Votes: not null }, Members: { } members, Votes: { } votes } && SharedList.IsId(l.Id)
		&& entries.All(e => e?.Title is not null) && votes.Values.All(v => v is not null) && members.All(m => m is not null);

	public bool Save(StatusSaved saved)
	{
		var temp = path + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			using (var file = File.Create(temp))
			{
				JsonSerializer.Serialize(file, saved);
				file.Flush(true); // on the disk before it takes the old one's place: a power cut leaves one or the other
			}

			File.Delete(_copy); // from here to the end there is no copy: better none than one that shares what was taken back
			File.Move(temp, path, true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}

		try
		{
			var next = _copy + ".tmp";
			File.Copy(path, next, true);
			using (var file = new FileStream(next, FileMode.Open, FileAccess.ReadWrite))
			{
				file.Flush(true);
			}

			File.Move(next, _copy, true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// saved, and without a copy until the next time
		}

		return true;
	}

	private static string Aside(string file) => $"{file}.unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}";
}
