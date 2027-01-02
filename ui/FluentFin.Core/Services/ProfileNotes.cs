using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.26: short notes kept on this PC by server and profile, one file a profile (nothing readable in its name): the newest
/// <paramref name="most"/>, written as they change.
/// </summary>
/// <param name="about">What they are, for the log's "couldn't be read" line.</param>
internal sealed class ProfileNotes<T>(string folder, int most, Func<T, bool> valid, string about, ILogger? logger)
{
	private readonly Lock _lock = new();
	private readonly Dictionary<string, List<T>> _profiles = new(StringComparer.Ordinal);

	public IReadOnlyList<T> All(string key)
	{
		lock (_lock)
		{
			return [.. Load(key)];
		}
	}

	/// <summary><paramref name="change"/> says whether it changed the list.</summary>
	public void Change(string key, Func<List<T>, bool> change)
	{
		lock (_lock)
		{
			var list = Load(key);
			if (change(list))
			{
				if (list.Count > most)
				{
					list.RemoveRange(most, list.Count - most);
				}

				Save(key, list);
			}
		}
	}

	// under _lock
	private List<T> Load(string key)
	{
		if (_profiles.TryGetValue(key, out var list))
		{
			return list;
		}

		list = [];
		try
		{
			if (File.Exists(PathOf(key)))
			{
				list = JsonSerializer.Deserialize<List<T>>(File.ReadAllText(PathOf(key))) ?? [];
				list.RemoveAll(x => x is null || !valid(x));
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			logger?.LogWarning("{About} couldn't be read ({Error})", about, ex.GetType().Name);
			list = [];
		}

		_profiles[key] = list;
		return list;
	}

	// under _lock; a temporary file moved over it, so a crash leaves the old notes or the new ones
	private void Save(string key, List<T> list)
	{
		var path = PathOf(key);
		try
		{
			if (list.Count == 0)
			{
				if (File.Exists(path))
				{
					File.Delete(path);
				}

				return;
			}

			Directory.CreateDirectory(folder);
			File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(list));
			File.Move(path + ".tmp", path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			logger?.LogWarning("{About} couldn't be saved ({Error})", about, ex.GetType().Name);
		}
	}

	private string PathOf(string key) => Path.Combine(folder, key + ".json");
}
