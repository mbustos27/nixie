using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Services;

public class LocalSettingsService : ILocalSettingsService
{
	// Nixie 1.8.1 (BH-181-M1): one lock around every read and write. A first start's two threads read the missing
	// CollectionsKindsOff at once (the index's publish and Home's fill); both wrote the default into this one JsonObject, which
	// left a property with no name, and every later save and missing-key read threw for the rest of the run
	private readonly Lock _gate = new();
	private readonly JsonObject _settings = [];
	private readonly string _file;
	private readonly JsonSerializerOptions _options;

	// Nixie 1.11.1: every window of the copy (each its own process, each its own copy of the file in memory) writes this file
	// whole, so each write is a read, merge and write under one lock the windows share (SaveLocked)
	private Mutex? _fileLock;

	// Nixie 1.14.5 (the review of wip/1145-minors, Minors 1 and 2): keys this window's memory has right and the file doesn't yet: a
	// save whose write failed, and a removal (written with the next save). KeepFilesOthers leaves them as memory has them; cleared
	// when a write of the whole copy reaches the file. With _gate held.
	private readonly HashSet<string> _notInFile = new(StringComparer.Ordinal);

	/// <summary>Nixie 1.11.1: the name of the lock every window of the copy takes around a write of this file (tests hold it).</summary>
	internal string FileLockName { get; }

	/// <summary>Nixie 1.11.1: how long a write waits for another window's before it goes on without the lock.</summary>
	internal static TimeSpan FileLockWait { get; set; } = TimeSpan.FromSeconds(5);

	public LocalSettingsService(KnownFolders knownFolders)
	{
		_options = new JsonSerializerOptions()
		{
			WriteIndented = true,
			Converters =
			{
				new JsonStringEnumConverter()
			},
			NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
		};

		_file = Path.Combine(knownFolders.ApplicationData, KnownFolders.SettingsFileName);
		FileLockName = @"Local\Nixie.Settings." + Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(_file).ToLowerInvariant())))[..32];
		try
		{
			if (File.Exists(_file) && JsonNode.Parse(File.ReadAllText(_file)) is { } jsonNode)
			{
				_settings = jsonNode.AsObject();
				// Nixie 1.8.1 (BH-181-M1): a parsed JsonObject builds its dictionary on first use, and two first uses at once race
				// too: build it here (Count builds it), before any other thread can see this service
				_ = _settings.Count;
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException)
		{
			// keep the unreadable file for recovery and start with defaults instead of failing every launch
			File.Copy(_file, _file + ".corrupt", true);
		}
	}

	public T ReadSetting<T>(string key, T defaultValue)
	{
		// Nixie 1.8.1 (BH-181-M1): under the lock; a missing key's default is still written, under the same lock
		lock (_gate)
		{
			if (!_settings.TryGetPropertyValue(key, out var node))
			{
				SaveLocked(key, Parse(defaultValue));
				return defaultValue;
			}

			return node.Deserialize<T>(_options) ?? defaultValue;
		}
	}

	public JsonNode? ReadSettingRaw(string key)
	{
		// Nixie 1.8.1 (BH-181-M1): a copy, taken under the lock, so a caller reads it on its own thread while another saves
		lock (_gate)
		{
			return _settings.TryGetPropertyValue(key, out var node) ? node?.DeepClone() : null;
		}
	}

	/// <inheritdoc/>
	public JsonNode? ReadSettingFromDisk(string key)
	{
		// 1.11.1 (the review's Minor 6): under the lock every window's write takes (SaveLocked), so a read never meets another window's
		// replace of the file half-way (a sharing violation read as "nothing written": a refresh with the spent token)
		lock (_gate)
		{
			var held = TakeFileLock();
			try
			{
				return ReadFromDisk(key);
			}
			finally
			{
				if (held)
				{
					_fileLock!.ReleaseMutex();
				}
			}
		}
	}

	// the file as it is now, with _gate and (when it could be had) the file's lock held
	private JsonNode? ReadFromDisk(string key)
	{
		try
		{
			return File.Exists(_file) && JsonNode.Parse(File.ReadAllText(_file)) is JsonObject root && root.TryGetPropertyValue(key, out var node) ? node?.DeepClone() : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
		{
			return null; // mid-replace, or unreadable: as if no other window had written
		}
	}

	public void RemoveSetting(string key)
	{
		lock (_gate)
		{
			_settings.Remove(key);
			_notInFile.Add(key); // 1.14.5: the next write leaves it out, not back from the file
		}
	}

	public void SaveSetting<T>(string key, T value)
	{
		var node = Parse(value);
		lock (_gate)
		{
			SaveLocked(key, node);
		}
	}

	private JsonNode? Parse<T>(T value) => JsonNode.Parse(JsonSerializer.Serialize(value, _options));

	// Nixie 1.8.1 (BH-181-M1): with _gate held. Each write has its own temp file (a second window of the app shares this
	// file), and the replace stays one atomic move
	private void SaveLocked(string key, JsonNode? node)
	{
		_settings[key] = node;
		// Nixie 1.11.1: under the windows' shared lock, the file's newer Silo token pairs are kept (KeepNewerSiloPairs) before it is written;
		// 1.12.3: and the file's kept choices (KeepFilesKeptChoices)
		var held = TakeFileLock();
		try
		{
			KeepFilesOthers(key); // 1.14.5 (BH-1123-m3)
			KeepNewerSiloPairs();
			KeepFilesKeptChoices(key);
			// write then rename, so a crash mid-write can't leave a truncated settings file
			var tempFile = $"{_file}.{Guid.NewGuid():N}.tmp";
			try
			{
				File.WriteAllText(tempFile, _settings.ToJsonString(_options));
				File.Move(tempFile, _file, true);
				_notInFile.Clear(); // 1.14.5: the whole copy is in the file now
			}
			catch
			{
				TryDelete(tempFile);
				_notInFile.Add(key); // 1.14.5: memory has it right; the next write must not take the file's older value back
				throw;
			}
		}
		finally
		{
			if (held)
			{
				_fileLock!.ReleaseMutex();
			}
		}
	}

	// ---- Nixie 1.11.1: two windows of one copy, one settings file

	// with _gate held, so one thread of this window at a time: taken and let go on that thread (a mutex is the thread's). False: not
	// held (another window held it too long, or none can be had here): the write goes on as before
	private bool TakeFileLock()
	{
		if (!OperatingSystem.IsWindows())
		{
			return false;
		}

		try
		{
			_fileLock ??= new Mutex(false, FileLockName);
			return _fileLock.WaitOne(FileLockWait);
		}
		catch (AbandonedMutexException)
		{
			return true; // a window that ended mid-write left it: it's this one's now
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or PlatformNotSupportedException)
		{
			return false;
		}
	}

	/// <summary>
	/// Nixie 1.14.5 (BH-1123-m3): a write is of its own key; every other key is written as the file holds it. Each window writes the file
	/// at once on each save (under the windows' lock), so the file's value of a key is its latest from any window; a window's memory may
	/// predate another window's save (a sign-in, a setting), and a write of anything (a window move writes its place each time) wrote that
	/// older copy back over it. A key only this window holds is kept. With _gate and the file's lock held; the file unreadable (none yet,
	/// mid-replace, damaged): this window's are written, as before.
	/// </summary>
	private void KeepFilesOthers(string key)
	{
		JsonObject? disk;
		try
		{
			disk = File.Exists(_file) ? JsonNode.Parse(File.ReadAllText(_file)) as JsonObject : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
		{
			return;
		}

		if (disk is null)
		{
			return;
		}

		foreach (var (name, value) in disk)
		{
			// 1.14.5 (the review's Minors 1 and 2): not a key whose own write failed, nor one removed here since the last write
			if (name != key && !_notInFile.Contains(name))
			{
				_settings[name] = value?.DeepClone();
			}
		}
	}

	/// <summary>
	/// The server list about to be written keeps the file's newer native Silo token pairs (<see cref="SiloSessions.KeepNewerPairs"/>): another
	/// window may have refreshed the session and saved its new pair since this one read the file, and the pair this window has is spent then.
	/// With _gate and the file's lock held. Only when the list holds a native session; never throws (the list is written as it is).
	/// </summary>
	private void KeepNewerSiloPairs()
	{
		var servers = Settings.SettingKeys.Servers.Name;
		if (!OperatingSystem.IsWindows() || !_settings.TryGetPropertyValue(servers, out var mine) || !SiloSessions.HoldsPairs(mine)
			|| !_settings.TryGetPropertyValue("Entropy", out var saved) || saved is null)
		{
			return;
		}

		try
		{
			var entropy = saved.Deserialize<byte[]>(_options) ?? [];
			if (ReadFromDisk(servers) is { } disk
				&& SiloSessions.KeepNewerPairs(mine, disk, bytes => bytes.Unprotect(entropy), text => text.Protect(entropy)) is { } merged)
			{
				_settings[servers] = merged;
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or System.Security.Cryptography.CryptographicException)
		{
			// written as it is
		}
	}

	/// <summary>
	/// Nixie 1.12.3 (the review's Minor: a second window wrote its older kept choices over another window's newer ones): any write but the
	/// kept choices' own keeps them as the file holds them. A window keeps a choice by reading the file's and writing it at once
	/// (<see cref="ViewModels.KeptChoices.Save"/>), so the file's are never older than this window's copy, which may predate a choice
	/// another window kept, changed or forgot. With _gate and the file's lock held. When the file can't say (none yet, or mid-replace),
	/// this window's are written.
	/// </summary>
	private void KeepFilesKeptChoices(string key)
	{
		var kept = ViewModels.KeptChoices.Key;
		if (key != kept && !_notInFile.Contains(kept) && ReadFromDisk(kept) is { } onDisk)
		{
			_settings[kept] = onDisk;
		}
	}

	private static void TryDelete(string file)
	{
		try
		{
			File.Delete(file);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// a temp file left behind holds no setting; the next write has its own
		}
	}

	public byte[] GetEntropyBytes()
	{
		return ReadSetting("Entropy", RandomNumberGenerator.GetBytes(20));
	}
}
