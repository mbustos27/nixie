using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.6: one JSON file per server and user in a folder of the data folder (the library index, the saved collections),
/// named as <see cref="HomeCache"/> names its files (hashed), carrying the saved login it was written for, and deleted
/// when that user signs out or that login is removed (with any file whose login is unknown, as HomeCache does).
/// </summary>
internal sealed class UserFiles
{
	private readonly string _folder;
	private readonly ILogger _logger;
	private readonly SemaphoreSlim _writing = new(1, 1);

	public UserFiles(string folder, HomeCache homeCache, ILogger logger)
	{
		_folder = folder;
		_logger = logger;
		homeCache.Forgetting += (url, user) =>
		{
			Forgot(HomeCache.FileKey(url, user), login: null); // 1.6.1: before the delete, so a write that waits for it is refused
			_ = Delete(path => Path.GetFileNameWithoutExtension(path).StartsWith(HomeCache.FileKey(url, user), StringComparison.OrdinalIgnoreCase));
		};
		homeCache.ForgettingLogin += login =>
		{
			Forgot(key: null, login);
			_ = Delete(path => SavedLogin(path) is not { } saved || saved == login);
		};
	}

	// Nixie 1.6.1 (the 1.6 review: "a write-back can race sign-out"): a read that began before a sign-out finished after it,
	// and its write, waiting for the sign-out's delete, wrote the signed-out user's file again. Each sign-out (and each removed
	// login) is numbered; a write says which number it began after (Generation) and is refused when its user or login was
	// forgotten since. A later sign-in reads again, with a newer number.
	private long _generation;
	private readonly List<(string? Key, string? Login, long At)> _forgotten = [];

	/// <summary>Nixie 1.6.1: the number of the last sign-out or removed login (a read takes it when it begins).</summary>
	public long Generation => Interlocked.Read(ref _generation);

	private void Forgot(string? key, string? login)
	{
		lock (_forgotten)
		{
			_forgotten.Add((key, login, Interlocked.Increment(ref _generation)));
		}
	}

	/// <summary>Whether <paramref name="key"/>'s user, or <paramref name="login"/>, was forgotten after <paramref name="since"/>.</summary>
	internal bool ForgottenSince(string key, string? login, long since)
	{
		lock (_forgotten)
		{
			return _forgotten.Any(f => f.At > since
				&& ((f.Key is { } k && key.StartsWith(k, StringComparison.OrdinalIgnoreCase)) || (f.Login is { } l && (login is null || l == login))));
		}
	}

	// 1.9 (stream text)
	/// <summary>
	/// Nixie 1.9 (rule 9): what was kept here is no longer wanted (Settings turned it off): every user's file goes, and a write
	/// that began before this is refused, as after a sign-out. <see cref="Deleted"/> is raised.
	/// </summary>
	internal Task ForgetAll()
	{
		Forgot(key: "", login: null); // "" starts every key: each write that began before is refused
		return Delete(_ => true);
	}
	// end 1.9 (stream text)

	/// <summary>
	/// Nixie 1.11.2: one user's file goes (<paramref name="key"/>: <see cref="HomeCache.FileKey"/>), as at their sign-out but with nothing else of
	/// theirs: a write that began before this is refused, and <see cref="Deleted"/> is raised.
	/// </summary>
	internal Task ForgetUser(string key)
	{
		Forgot(key, login: null);
		return Delete(path => string.Equals(Path.GetFileNameWithoutExtension(path), key, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>Raised when files were deleted (a sign-out, a removed login): what is in memory for them goes too.</summary>
	public event Action? Deleted;

	public string PathOf(string key) => Path.Combine(_folder, key + ".json");

	/// <param name="since">1.6.1: the <see cref="Generation"/> the data was read after; null: written whatever came since.</param>
	/// <summary>
	/// 1.8 (BH-180-m2): as <see cref="Write"/>, a typed document streamed to the file (<paramref name="document"/> is given the
	/// login it carries): no tree of it, nor a byte array of the whole file, in memory first.
	/// </summary>
	public async Task WriteAs<T>(string key, Func<string?, T> document, JsonSerializerOptions options, string? login, long? since = null)
	{
		await _writing.WaitAsync().ConfigureAwait(false);
		try
		{
			if (since is { } began && ForgottenSince(key, login, began))
			{
				_logger.LogInformation("Not saving {File}: its user signed out while it was read", Path.GetFileName(_folder));
				return;
			}

			await Task.Run(async () =>
			{
				Directory.CreateDirectory(_folder);
				var path = PathOf(key);
				var temporary = path + ".tmp";
				await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
				{
					await JsonSerializer.SerializeAsync(stream, document(login), options).ConfigureAwait(false);
				}

				File.Move(temporary, path, overwrite: true);
			}).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not save {File}", Path.GetFileName(_folder));
		}
		finally
		{
			_writing.Release();
		}
	}

	/// <returns>
	/// Nixie 1.23.9 (the shipped-feature review's 4): whether the file was written. It answered nothing, so a full disk or a file held
	/// by another program read as "saved" to whoever asked (a pin, a saved filter), and was gone after a restart.
	/// </returns>
	public async Task<bool> Write(string key, JsonObject root, string? login, long? since = null)
	{
		root["Login"] = login;
		await _writing.WaitAsync().ConfigureAwait(false);
		try
		{
			if (since is { } began && ForgottenSince(key, login, began))
			{
				_logger.LogInformation("Not saving {File}: its user signed out while it was read", Path.GetFileName(_folder));
				return false;
			}

			await Task.Run(() =>
			{
				Directory.CreateDirectory(_folder);
				var path = PathOf(key);
				var temporary = path + ".tmp";
				File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(root));
				File.Move(temporary, path, overwrite: true);
			}).ConfigureAwait(false);
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not save {File}", Path.GetFileName(_folder));
			return false;
		}
		finally
		{
			_writing.Release();
		}
	}

	public async Task<JsonObject?> Read(string key) => (await TryRead(key).ConfigureAwait(false)).Root;

	/// <summary>
	/// Nixie 1.23.9 (the shipped-feature review's 4): the file, telling "there is none" (or a damaged one, which is ignored as before)
	/// from "it couldn't be read just now" (<c>Unreadable</c>: held by another program, a backup or a virus scan). The second is not
	/// "nothing saved": whoever reads it must not write an empty copy over the file.
	/// </summary>
	public async Task<(JsonObject? Root, bool Unreadable)> TryRead(string key)
	{
		var path = PathOf(key);
		try
		{
			if (!File.Exists(path))
			{
				return (null, false);
			}

			return (await Task.Run(() => JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject).ConfigureAwait(false), false);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not FileNotFoundException and not DirectoryNotFoundException)
		{
			_logger.LogInformation("A {File} file couldn't be read just now ({Error}): it is read again at the next use", Path.GetFileName(_folder), ex.GetType().Name);
			return (null, true);
		}
		catch (Exception ex)
		{
			_logger.LogInformation(ex, "Ignoring a damaged {File} file", Path.GetFileName(_folder));
			return (null, false);
		}
	}

	/// <summary>
	/// Nixie 1.23.9: what tells one written copy of the file from the next (its last write and its length); null when there is none or
	/// it can't be asked. A store compares it before it trusts what it holds in memory: another window of Nixie may have written since.
	/// </summary>
	public (DateTime Written, long Length)? Stamp(string key)
	{
		try
		{
			var file = new FileInfo(PathOf(key));
			return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>Nixie 1.7.1: the file's bytes, for a typed read (a 40 MB index parsed into a JSON tree first took seconds); null when there is none.</summary>
	public async Task<byte[]?> ReadBytes(string key)
	{
		var path = PathOf(key);
		if (!File.Exists(path))
		{
			return null;
		}

		try
		{
			return await File.ReadAllBytesAsync(path).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogInformation(ex, "Ignoring an unreadable {File} file", Path.GetFileName(_folder));
			return null;
		}
	}

	private async Task Delete(Func<string, bool> which)
	{
		await _writing.WaitAsync().ConfigureAwait(false);
		try
		{
			await Task.Run(() =>
			{
				if (!Directory.Exists(_folder))
				{
					return;
				}

				foreach (var path in Directory.GetFiles(_folder))
				{
					if (which(path))
					{
						File.Delete(path);
					}
				}
			}).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not delete a saved {File} file", Path.GetFileName(_folder));
		}
		finally
		{
			_writing.Release();
		}

		Deleted?.Invoke();
	}

	private static string? SavedLogin(string path)
	{
		try
		{
			using var document = JsonDocument.Parse(File.ReadAllBytes(path));
			return document.RootElement.TryGetProperty("Login", out var login) && login.ValueKind == JsonValueKind.String ? login.GetString() : null;
		}
		catch
		{
			return null;
		}
	}
}
