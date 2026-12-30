using System.Text.Json;

namespace FluentFin.Core.Social;

/// <summary>
/// Who the person has already answered "What does Sam see?" for, so a card asks once. Only that: what was picked is friend status' own
/// (<see cref="Sync.FriendPresence.ShareWith"/>), and a file that is lost or can't be written asks again, which shares nothing.
/// Kept as <c>friends-asked.json</c> in Nixie's data folder: friends' ids, no name and no key. Never throws.
/// </summary>
public sealed class FriendsAsked(string? path = null)
{
	public const string FileName = "friends-asked.json";

	private readonly Lock _lock = new();
	private HashSet<string>? _ids;

	private HashSet<string> Ids => _ids ??= Read();

	public bool Has(string friendId)
	{
		lock (_lock)
		{
			return Ids.Contains(friendId);
		}
	}

	public void Add(string friendId)
	{
		lock (_lock)
		{
			if (Ids.Add(friendId))
			{
				Write();
			}
		}
	}

	/// <summary>The friend was removed for good: added again, they are asked about again.</summary>
	public void Forget(string friendId)
	{
		lock (_lock)
		{
			if (Ids.Remove(friendId))
			{
				Write();
			}
		}
	}

	private HashSet<string> Read()
	{
		try
		{
			return path is not null && File.Exists(path) ? [.. (JsonSerializer.Deserialize<string?[]>(File.ReadAllText(path)) ?? []).OfType<string>()] : [];
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			return [];
		}
	}

	private void Write()
	{
		if (path is null)
		{
			return;
		}

		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_ids));
			File.Move(path + ".tmp", path, true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// asked again after a restart
		}
	}
}
