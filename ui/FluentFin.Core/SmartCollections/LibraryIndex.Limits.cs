using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.11.2: a Silo profile's age limits (<see cref="SiloProfileLimits"/>). Silo hides the titles over them from the profile, but an index
/// read before a limit was added kept them, and Made by Nixie's rows, the categories and Collections 2 showed their cards (a poster and a name;
/// opening one was a 404) until the day's read. So:
/// <list type="bullet">
/// <item>each read of every title keeps, beside the index, the limits it was read under (<c>LibraryIndex\Limits\</c>, forgotten with the
/// index);</item>
/// <item>at each sign-in, restore and profile switch (<see cref="HomeCache.SigningIn"/>) the profile's limits are read
/// (<see cref="SiloClient.ProfileLimitsAsync"/>); stricter than the index's, the saved index goes (as at a sign-out, for this user alone: its
/// file, a read under way, the rows made of it) and every title is read again at once;</item>
/// <item>until that check has answered (at most <see cref="LimitsWait"/>) the saved index and Home's saved Made by Nixie rows wait, so no card
/// of a hidden title shows.</item>
/// </list>
/// Nothing of this runs on a Jellyfin server: no limits are read there.
/// </summary>
public sealed partial class LibraryIndex
{
	private readonly UserFiles _limitsFiles;

	// whose limits check this run made, its answer: whether the saved rows may show (false: the index was dropped for stricter limits)
	private readonly Dictionary<string, Task<bool>> _limitsChecks = new(StringComparer.Ordinal);

	// the profile's limits as last read, by user: the next read of every title is kept with them
	private readonly Dictionary<string, SiloProfileLimits> _limitsNow = new(StringComparer.Ordinal);

	// the limits the index in memory was read under (null: they couldn't be read then), from before it is shown; its file comes once the index's own is
	// written, so a close between the two never leaves an older index beside stricter limits
	private readonly Dictionary<string, SiloProfileLimits?> _readUnder = new(StringComparer.Ordinal);

	// the limits every title was read again for since the sign-in: once for the same ones
	private readonly Dictionary<string, SiloProfileLimits> _readAgainFor = new(StringComparer.Ordinal);

	private void NoteReadUnder(string key, SiloProfileLimits? limits)
	{
		if (NativeForLimits())
		{
			lock (_lock)
			{
				_readUnder[key] = limits;
			}
		}
	}

	private Task<SiloProfileLimits?> ReadUnder(string key)
	{
		lock (_lock)
		{
			if (_readUnder.TryGetValue(key, out var limits))
			{
				return Task.FromResult(limits);
			}
		}

		return ReadLimits(key);
	}

	/// <summary>The signed-in profile's limits (tests give their own); by default the native sign-in's, null on Jellyfin.</summary>
	internal Func<CancellationToken, Task<SiloProfileLimits?>>? ProfileLimits { get; init; }

	/// <summary>How long the saved index and Home's saved rows wait for the limits check before they show (a check slower than this can't tell).</summary>
	internal TimeSpan LimitsWait { get; init; } = TimeSpan.FromSeconds(3);

	/// <summary>How long the limits' read may take.</summary>
	internal TimeSpan LimitsReadBound { get; init; } = TimeSpan.FromSeconds(10);

	/// <summary>Tests: the limits check of <paramref name="key"/>'s sign-in (done when none was begun).</summary>
	internal Task<bool> LimitsChecked(string key)
	{
		lock (_lock)
		{
			return _limitsChecks.TryGetValue(key, out var check) ? check : Task.FromResult(true);
		}
	}

	private Task<SiloProfileLimits?> ReadProfileLimits(CancellationToken cancellationToken) =>
		ProfileLimits is { } given ? given(cancellationToken)
		: NativeIndex() is { } native ? native.ProfileLimitsAsync(cancellationToken)
		: Task.FromResult<SiloProfileLimits?>(null);

	/// <summary>Whether the signed-in server is a native Silo one (its profile has limits to read); tests give their own.</summary>
	internal Func<bool>? NativeSignIn { get; init; }

	private bool NativeForLimits() => NativeSignIn is { } given ? given() : ProfileLimits is not null || NativeIndex() is not null;

	/// <summary>Friends' suggestions: the sign-in is a native Silo one, whose profile has limits to read (<see cref="LimitsForNamesAsync"/>).</summary>
	internal bool HasProfileLimits => NativeForLimits();

	/// <summary>The signed-in profile's limits as last read in this run; null when they weren't, or are being read.</summary>
	internal SiloProfileLimits? LimitsLastRead
	{
		get
		{
			lock (_lock)
			{
				var key = CurrentKey;
				return _limitsChecks.TryGetValue(key, out var check) && !check.IsCompleted ? null : _limitsNow.GetValueOrDefault(key);
			}
		}
	}

	/// <summary>A read of the limits that answered too late (<see cref="LimitsForNamesAsync"/>) says that the profile has some.</summary>
	internal event Action? LateLimits;

	/// <summary>
	/// The profile's limits now (one read), and whether the index was read under limits as strict, so that all it holds is the profile's to see.
	/// A profile last known to have none still has none when they can't be read, or not within <paramref name="wait"/>; else null.
	/// </summary>
	/// <param name="readInThisRun">
	/// 1.23 (a title that goes to a friend): "last known" counts only from a read that answered in this run. What the saved index was read
	/// under is from an earlier run, and a limit added since would not be known: showing a name is one thing, sending one out another.
	/// </param>
	internal async Task<(SiloProfileLimits Limits, bool IndexKeepsThem)?> LimitsForNamesAsync(TimeSpan wait, CancellationToken cancellationToken, bool readInThisRun = false)
	{
		var key = CurrentKey;
		var before = await ReadUnder(key).ConfigureAwait(false);
		var last = LimitsLastRead;
		var hadNone = last is not null ? !last.Any : !readInThisRun && before is { Any: false };
		var reading = ReadLimitsAsync(key);
		SiloProfileLimits? now;
		try
		{
			now = await (hadNone ? reading.WaitAsync(wait, cancellationToken) : reading.WaitAsync(cancellationToken)).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			_ = SayIfLate();
			now = null;
		}

		if (key != CurrentKey)
		{
			return null;
		}

		if (now is null)
		{
			return hadNone ? (SiloProfileLimits.None, true) : null;
		}

		before = await ReadUnder(key).ConfigureAwait(false); // a read of every title may have come in meanwhile
		var keeps = !now.StricterThan(before);
		bool again;
		lock (_lock)
		{
			again = !keeps && _reading is not { IsCompleted: false }
				&& !(_readAgainFor.TryGetValue(key, out var done) && done == now)
				&& !(_limitsChecks.TryGetValue(key, out var check) && !check.IsCompleted);
		}

		if (again)
		{
			BeginLimitsCheck(key); // limits set since the sign-in: the titles are read again under them, as at a sign-in
		}

		return (now, keeps);

		async Task SayIfLate()
		{
			if (await reading.ConfigureAwait(false) is { Any: true } && key == CurrentKey)
			{
				LateLimits?.Invoke();
			}
		}
	}

	// kept as the last read; null when they can't be read
	private async Task<SiloProfileLimits?> ReadLimitsAsync(string key)
	{
		try
		{
			using var bound = new CancellationTokenSource(LimitsReadBound);
			var now = await ReadProfileLimits(bound.Token).WaitAsync(bound.Token).ConfigureAwait(false);
			if (now is not null && key == CurrentKey)
			{
				lock (_lock)
				{
					_limitsNow[key] = now;
				}
			}

			return now;
		}
		catch (Exception ex)
		{
			_logger.LogInformation("Library index: the profile's age limits couldn't be read for friends' suggestions ({Error})", ex.GetType().Name);
			return null;
		}
	}

	private void BeginLimitsCheck(string key, bool signIn = false)
	{
		if (!NativeForLimits())
		{
			return; // a Jellyfin sign-in: no limits to read
		}

		if (signIn)
		{
			lock (_lock)
			{
				_readAgainFor.Remove(key);
			}
		}

		var check = Task.Run(() => CheckLimitsAsync(key));
		lock (_lock)
		{
			_limitsChecks[key] = check;
		}
	}

	// whether the saved rows may show: true unless the index was read under looser limits than the profile's now (then it is dropped and read
	// again). True whenever it can't tell (no limits read, nothing saved yet)
	private async Task<bool> CheckLimitsAsync(string key)
	{
		try
		{
			using var bound = new CancellationTokenSource(LimitsReadBound);
			if (await ReadProfileLimits(bound.Token).ConfigureAwait(false) is not { } now)
			{
				return true;
			}

			bool known;
			lock (_lock)
			{
				_limitsNow[key] = now;
				known = _memoryKey == key && _memory is not null;
			}

			if (!known && !File.Exists(_files.PathOf(key)))
			{
				return true; // nothing read yet: the first read keeps them
			}

			var before = await ReadUnder(key).ConfigureAwait(false);
			if (!now.StricterThan(before) || key != CurrentKey)
			{
				return true;
			}

			lock (_lock)
			{
				if (_readAgainFor.TryGetValue(key, out var done) && done == now)
				{
					return false;
				}

				_readAgainFor[key] = now;
			}

			_logger.LogInformation("Library index: the profile's age limits are stricter than those it was read under: it is read again now, and its rows wait for it");
			await DropForLimitsAsync(key).ConfigureAwait(false);
			return false;
		}
		catch (Exception ex)
		{
			// the review's Minor 2: whatever went wrong (a request that failed, a file that couldn't be read), the saved index shows, as when
			// the check can't tell; never an error for Home
			_logger.LogInformation("Library index: the profile's age limits couldn't be checked ({Error}); the saved index shows", ex.GetType().Name);
			return true;
		}
	}

	// the saved index of this user goes, as at their sign-out (its file; a read under way ends and saves nothing; what was made of it, by
	// Forgotten), then every title is read again: Read with nothing in memory reads them all
	private async Task DropForLimitsAsync(string key)
	{
		// the review's Minor 4: the page size slow pages taught this user's reads is kept across the drop (Drop forgets every note), so a big
		// library's read again starts at it, not at the default
		await LoadReads(key).ConfigureAwait(false);
		Task reading;
		Reads? learned;
		lock (_lock)
		{
			learned = _reads.GetValueOrDefault(key);
			reading = _reading ?? Task.CompletedTask;
			if (_readingKey == key)
			{
				_readingCancel?.Cancel();
			}
		}

		await _files.ForgetUser(key).ConfigureAwait(false); // Deleted: Drop (memory, the presets)
		if (learned is not null)
		{
			lock (_lock)
			{
				_reads.TryAdd(key, learned);
			}
		}
		try
		{
			await reading.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); // the read it ended has unwound (it would be given back)
		}
		catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
		{
		}

		if (key == CurrentKey)
		{
			_ = Read(key, ReadKind.Whole);
		}
	}

	// the saved index, and Home's saved rows, wait for this user's limits check (at most LimitsWait)
	private async Task<bool> LimitsSettledAsync(string key)
	{
		var check = LimitsChecked(key);
		try
		{
			return await check.WaitAsync(LimitsWait).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			_logger.LogInformation("Library index: the profile's age limits didn't answer in {Seconds} s; the saved index shows", LimitsWait.TotalSeconds);
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogInformation("Library index: the profile's age limits check failed ({Error}); the saved index shows", ex.GetType().Name); // the review's Minor 2
			return true;
		}
	}

	// the review's Major: Home's saved page never waits: its Made by Nixie rows show only when this user's check is done and kept the index
	// (none begun: a Jellyfin sign-in, they show); under way, they wait for Home's own fill of them (SavedAsync waits, at most LimitsWait)
	private bool SavedRowsAllowed(string key) => LimitsChecked(key) is { IsCompletedSuccessfully: true, Result: true };

	private async Task<SiloProfileLimits?> ReadLimits(string key)
	{
		if (await _limitsFiles.Read(key).ConfigureAwait(false) is not { } saved)
		{
			return null;
		}

		return saved.Deserialize<SiloProfileLimits>();
	}

	/// <summary>
	/// The review's Minor 3: the limits a read of every title runs under, read as it begins (the sign-in's check may have failed, or the
	/// limits changed since); the last ones known when this read of them fails; null on a Jellyfin sign-in. Never throws but for
	/// <paramref name="cancellationToken"/>.
	/// </summary>
	private async Task<SiloProfileLimits?> LimitsAtReadAsync(string key, CancellationToken cancellationToken)
	{
		if (!NativeForLimits())
		{
			return null;
		}

		try
		{
			using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			bound.CancelAfter(LimitsReadBound);
			if (await ReadProfileLimits(bound.Token).ConfigureAwait(false) is { } now)
			{
				lock (_lock)
				{
					_limitsNow[key] = now;
				}

				return now;
			}
		}
		catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
		{
			_logger.LogInformation("Library index: the profile's age limits couldn't be read as a read began ({Error}); the last known are kept with it", ex.GetType().Name);
		}

		lock (_lock)
		{
			return _limitsNow.GetValueOrDefault(key);
		}
	}

	// a read of every title is in: the limits it ran under are kept beside it (none known: nothing written)
	private Task KeepLimits(string key, SiloProfileLimits? limits, string url, Guid user, long since) =>
		limits is null || JsonSerializer.SerializeToNode(limits) is not JsonObject root
			? Task.CompletedTask
			: _limitsFiles.Write(key, root, _homeCache.LoginKey(url, user), since);
}
