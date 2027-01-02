using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Serialization.Json;

namespace FluentFin.Core.Services;

/// <summary>
/// What the home page showed: Continue Watching, Next Up and the "Recently added" rows, in order, and the libraries that
/// had nothing recent (no placeholder row for them next time, so the rows below do not jump when it goes).
/// </summary>
public sealed record HomeSnapshot(IReadOnlyList<BaseItemDto> ContinueItems, IReadOnlyList<BaseItemDto> NextUpItems, IReadOnlyList<HomeSnapshotRow> Rows, IReadOnlyList<Guid> EmptyLibraries)
{
	// 1.6 collections
	/// <summary>Nixie 1.6: Home's Made by Nixie rows (a saved page from before 1.6 has none).</summary>
	public IReadOnlyList<HomeSnapshotNixieRow> NixieRows { get; init; } = [];

	/// <summary>Nixie 1.12 (B6): Home's "Your watchlist" row (a Silo sign-in's only; a saved page from before 1.12 has none).</summary>
	public IReadOnlyList<BaseItemDto> WatchlistItems { get; init; } = [];

	/// <summary>Nixie 1.13 (silo2, #2/#7): Silo's rows on Home, in their order, each with its whole read (a Silo sign-in's only).</summary>
	public IReadOnlyList<HomeSnapshotSiloRow> SiloRows { get; init; } = [];

	/// <summary>Nixie 1.13 (silo2, #18): Home's rows the profile hid on Silo (a Silo sign-in's only).</summary>
	public IReadOnlyList<HomeRowKey> SiloHidden { get; init; } = [];

	/// <summary>Nixie 1.14 (D1 with silo2): the profile's Home layout on Silo as last read (a Silo sign-in's only): the saved page is placed by it at once.</summary>
	public IReadOnlyList<SiloSectionSetting> SiloSections { get; init; } = [];
}

/// <summary>Nixie 1.13 (silo2, #2/#7): one of Silo's rows on Home: its kind and its read's cards.</summary>
public sealed record HomeSnapshotSiloRow(SiloShelfKind Kind, IReadOnlyList<BaseItemDto> Items);

/// <summary>Nixie 1.6: a Made by Nixie row on Home: its collection and the cards it showed.</summary>
public sealed record HomeSnapshotNixieRow(SmartCollections.SmartCollection Collection, IReadOnlyList<BaseItemDto> Items);
// end 1.6 collections

public sealed record HomeSnapshotRow(BaseItemDto Library, IReadOnlyList<BaseItemDto> Items);

/// <summary>
/// Nixie 1.14.5 (BH-1123-m1; the review of wip/1145-minors, Minor 5): a "New in" row that failed on its own, and its place among the
/// page's rows. A snapshot keeps no failed row; the page saved in memory keeps these beside it, so a visit within five minutes shows
/// the row's line and Try again in its place and asks that row alone again (after its backoff), not the whole page.
/// </summary>
public sealed record HomeFailedRow(BaseItemDto Library, int Index);

/// <summary>Nixie 1.23.12: the parts of Home its "couldn't be loaded" warning is about.</summary>
[Flags]
public enum HomeParts
{
	None = 0,
	ContinueWatching = 1,
	NextUp = 2,
	Libraries = 4,
}

/// <summary>The snapshot to show at once (none when there is none), whether it is fresh enough to skip a refresh, and the server changes seen when it was read.</summary>
public sealed record CachedHome(HomeSnapshot? Snapshot, bool IsFresh, int ChangesSeen)
{
	/// <summary>
	/// Nixie 1.23.11 (the Home rows hunt, M1): the page was saved with a part of it unread (Continue watching, Up next or the libraries got
	/// no answer). A visit while it is fresh still says so, and asks the page again once its wait is over (<see cref="HomeCache.WholePage"/>):
	/// a failed read is never shown as an empty row.
	/// </summary>
	public bool Unread => UnreadWhy is not null;

	/// <summary>Why that part couldn't be read, in the words Home said then (the server's own error isn't this PC's connection); null: all read.</summary>
	public string? UnreadWhy { get; init; }

	/// <summary>Nixie 1.23.12: which parts those are, so reads that answer for all of them end the warning.</summary>
	public HomeParts UnreadParts { get; init; }

	/// <summary>Nixie 1.14.5: the rows that had failed on their own when a fresh page was saved (none from disk: that page is refreshed whole).</summary>
	public IReadOnlyList<HomeFailedRow> FailedRows { get; init; } = [];

	/// <summary>Nixie 1.25.1: the load its rows were read by (0: from disk, or not known). A Home whose own rows are of an earlier one isn't saved over it.</summary>
	public long Load { get; init; }
}

/// <summary>
/// fluentfin-mpv: the last home page, per server address and user, so Home shows at once instead of placeholders.
/// In memory for the session and in the data folder across starts (the lean item records the server sent: names, ids,
/// image tags and blur hashes, watch state; no token, no file paths). A snapshot read from disk is always refreshed; one
/// in memory is refreshed when it is older than <see cref="FreshFor"/>, or something may have changed it since: the server
/// reported a watch-state or library change (UserDataChanged, LibraryChanged), someone signed in, or a player page was
/// opened or left (<see cref="MarkStale"/>: Continue Watching and Next Up change without a word from a server whose
/// websocket is not connected). So Back to Home after opening an item asks the server nothing.
/// <para>
/// A user's page goes when they sign out (<see cref="Forget"/>) or their saved login is removed (<see cref="ForgetLogin"/>,
/// found by the login it was saved for); a refresh asked for before either is not saved.
/// </para>
/// </summary>
public sealed class HomeCache : IDisposable
{
	public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);

	// 2: the login the page was saved for, no file paths (a version 1 file is not read)
	private const int FormatVersion = 2;

	private readonly string _folder;
	private readonly ILogger<HomeCache> _logger;
	private readonly TimeProvider _time;
	private readonly IDisposable _subscription;
	private readonly Lock _lock = new();
	private readonly SemaphoreSlim _writing = new(1, 1);
	private Remembered? _memory;
	private int _changes;

	// the login each page of this run is for (SignedIn), written into its file so ForgetLogin can find it
	private readonly Dictionary<string, string> _logins = [];

	// the pages whose user signed out or whose saved login was removed, with _changes then: a refresh that read the cache
	// before that is not saved
	private readonly Dictionary<string, int> _forgotten = [];

	private sealed record Remembered(string Key, HomeSnapshot Snapshot, long SavedAt, bool Changed)
	{
		public string? UnreadWhy { get; init; } // 1.23.11 (M1)

		public HomeParts UnreadParts { get; init; } // 1.23.12

		public IReadOnlyList<HomeFailedRow> FailedRows { get; init; } = [];

		public long Load { get; init; } // 1.25.1
	}

	// Nixie 1.14.5 (the review of wip/1145-minors, Minor 5): a row's reads that failed in a row (the page's key and the row's id), and
	// when the last did: the next is asked only after RowBackoff, so a server answering Busy (Silo's 429 or 503) is not asked on every visit
	private readonly Dictionary<(string Key, Guid Row), (long At, int Count)> _rowFailures = [];

	/// <summary>Nixie 1.14.5: how long after its <paramref name="failures"/>-th failure in a row a row is asked again by a visit: 15 s, doubling, at most <see cref="FreshFor"/>.</summary>
	public static TimeSpan RowBackoff(int failures) =>
		TimeSpan.FromSeconds(Math.Min(FreshFor.TotalSeconds, 15 * Math.Pow(2, Math.Clamp(failures - 1, 0, 16))));

	/// <summary>
	/// Nixie 1.23.11 (the Home rows hunt, M1): the row id the page's own failures are counted under (Continue watching, Up next, the
	/// libraries), so a page saved with a part unread is asked again by a visit after the same wait as a row (<see cref="RowBackoff"/>).
	/// </summary>
	public static readonly Guid WholePage = new("7b0e0c1e-5f0a-4a54-9d3b-2f6a1c23110a");

	private long _loadsBegun;
	private readonly Dictionary<string, long> _lastLoadEnded = [];

	/// <summary>Nixie 1.23.12 (the 1.23.11 Home review, H6): a load of a page begins; its number, for <see cref="LoadEnded"/>.</summary>
	public long LoadBegins() => Interlocked.Increment(ref _loadsBegun);

	/// <summary>
	/// Nixie 1.23.12 (H6): a load of this page has its answers. False when one begun after it ended first: what this one found is older
	/// than what is kept, and is not kept over it (a Home left while it loaded failed last, and the next visit said a well page
	/// couldn't be loaded).
	/// </summary>
	public bool LoadEnded(string serverUrl, Guid userId, long load)
	{
		var key = Key(serverUrl, userId);
		lock (_lock)
		{
			if (_lastLoadEnded.TryGetValue(key, out var last) && last > load)
			{
				return false;
			}

			_lastLoadEnded[key] = load;
			return true;
		}
	}

	/// <summary>Nixie 1.14.5: a row's read failed (on a load, a visit's ask or its Try again).</summary>
	public void RowFailed(string serverUrl, Guid userId, Guid rowId)
	{
		var key = (Key(serverUrl, userId), rowId);
		lock (_lock)
		{
			_rowFailures[key] = (_time.GetTimestamp(), _rowFailures.TryGetValue(key, out var was) ? was.Count + 1 : 1);
		}
	}

	/// <summary>Nixie 1.14.5: a row's read answered: its backoff is over.</summary>
	public void RowAnswered(string serverUrl, Guid userId, Guid rowId)
	{
		lock (_lock)
		{
			_rowFailures.Remove((Key(serverUrl, userId), rowId));
		}
	}

	/// <summary>Nixie 1.14.5: whether a visit may ask a row that failed again now (its backoff over); a Try again always asks.</summary>
	public bool MayAskRowAgain(string serverUrl, Guid userId, Guid rowId)
	{
		lock (_lock)
		{
			return !_rowFailures.TryGetValue((Key(serverUrl, userId), rowId), out var failed) || _time.GetElapsedTime(failed.At) >= RowBackoff(failed.Count);
		}
	}

	public HomeCache(KnownFolders folders, IObservable<IOutboundWebSocketMessage> serverMessages, ILogger<HomeCache> logger)
		: this(Path.Combine(folders.ApplicationData, "HomeCache"), serverMessages, logger, TimeProvider.System, static _ => true)
	{
	}

	/// <param name="hearsMark">
	/// 1.23.11 (m3): which marks made in Nixie (<see cref="ItemUserData.Changed"/>) make the page stale: all of them in the app (it has
	/// one cache). None by default: that event is the process's, so a cache made by a test heard every other test class's marks while
	/// they ran beside it, and its saved page went stale under it (two tests of other classes failed so in a full run).
	/// </param>
	internal HomeCache(string folder, IObservable<IOutboundWebSocketMessage> serverMessages, ILogger<HomeCache> logger, TimeProvider time,
		Func<ItemUserDataChangedEventArgs, bool>? hearsMark = null)
	{
		_hearsMark = hearsMark;
		_folder = folder;
		_logger = logger;
		_time = time;
		_subscription = serverMessages.Subscribe(message =>
		{
			if (message is UserDataChangedMessage or LibraryChangedMessage)
			{
				MarkStale();
			}
		});
		if (hearsMark is not null)
		{
			ItemUserData.Changed += OnMarkedHere;
			HomeReads.Late += _ => MarkStale(); // 1.25.3: the saved page's Next up is older than what a late lookup found
		}
	}

	private readonly Func<ItemUserDataChangedEventArgs, bool>? _hearsMark;

	// Nixie 1.23.11 (the Home rows hunt, m3): a watched mark or a favorite made in Nixie changes what Home shows whether or not the
	// server says so afterwards (its live updates can be down): the next visit asks again. A mark the server didn't take changed nothing,
	// nor (1.23.12, H5) does one told again to a page Back shows
	private void OnMarkedHere(object? sender, ItemUserDataChangedEventArgs e)
	{
		if (!e.Failed && !e.ToldAgain && _hearsMark?.Invoke(e) == true)
		{
			MarkStale();
		}
	}

	/// <summary>
	/// 1.2.0 (items stream): how many times something may have changed what the server has (a watch-state or library change, a
	/// sign-in, a player page opened or left). Another cache (SeriesEpisodes) keeps what it read only while this stays put.
	/// </summary>
	public int ChangeCount
	{
		get
		{
			lock (_lock)
			{
				return _changes;
			}
		}
	}

	/// <summary>Something may have changed the page (a player page opened or left): the next visit asks the server again.</summary>
	public void MarkStale()
	{
		lock (_lock)
		{
			Changed();
		}
	}

	// under _lock: counts a change (a refresh running now is saved stale) and makes the page in memory stale
	private void Changed()
	{
		_changes++;
		if (_memory is { } memory)
		{
			_memory = memory with { Changed = true };
		}
	}

	/// <summary>
	/// A sign-in (JellyfinClient.Initialize): the page in memory is stale, and this user's page is saved with the login it is
	/// for (<paramref name="serverId"/>, <paramref name="userName"/>), so removing that saved login can find it.
	/// </summary>
	public void SignedIn(string serverUrl, Guid userId, string? serverId, string? userName)
	{
		SigningIn?.Invoke(serverUrl, userId); // 1.7.1 (BH-171-m7): the library index asks again
		var key = Key(serverUrl, userId);
		lock (_lock)
		{
			Changed();
			if (LoginOf(serverId, userName) is { } login)
			{
				_logins[key] = login;
			}
			else
			{
				_logins.Remove(key);
			}
		}
	}

	/// <summary>
	/// The user signs out: their page goes, from memory and from disk, and a refresh that read the cache before this is not
	/// saved (it would bring the file back). Never throws.
	/// </summary>
	public async Task Forget(string serverUrl, Guid userId)
	{
		Forgetting?.Invoke(serverUrl, userId); // 1.6 collections
		var key = Key(serverUrl, userId);
		lock (_lock)
		{
			Changed();
			_forgotten[key] = _changes;
			if (_memory?.Key == key)
			{
				_memory = null;
			}
		}

		var file = Path.GetFileName(PathOf(key));
		await Delete(path => Path.GetFileName(path) is var name &&
			(name.Equals(file, StringComparison.OrdinalIgnoreCase) || name.Equals(file + ".tmp", StringComparison.OrdinalIgnoreCase)));
	}

	/// <summary>
	/// A saved login was removed (Settings): the page saved for it goes, found by the login it was written with, and so does
	/// any page whose login is not known (a file from before logins were written into it): a page costs one refresh, a
	/// forgotten one keeps a watch history on disk. Never throws.
	/// </summary>
	public async Task ForgetLogin(string serverId, string userName)
	{
		if (LoginOf(serverId, userName) is not { } login)
		{
			return;
		}

		ForgettingLogin?.Invoke(login); // 1.6 collections
		lock (_lock)
		{
			Changed();
			foreach (var key in _logins.Where(x => x.Value == login).Select(x => x.Key))
			{
				_forgotten[key] = _changes;
				if (_memory?.Key == key)
				{
					_memory = null;
				}
			}
		}

		await Delete(path => SavedLogin(path) is not { } saved || saved == login);
	}

	/// <summary>Deletes the saved pages <paramref name="which"/> picks, once no write is running; off the UI thread.</summary>
	private async Task Delete(Func<string, bool> which)
	{
		await _writing.WaitAsync();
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
			});
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not delete a saved home page");
		}
		finally
		{
			_writing.Release();
		}
	}

	// the login a saved page was written for; null when it has none or cannot be read
	private string? SavedLogin(string path)
	{
		try
		{
			using var document = JsonDocument.Parse(File.ReadAllBytes(path));
			return document.RootElement.TryGetProperty("Login", out var login) && login.ValueKind == JsonValueKind.String ? login.GetString() : null;
		}
		catch (Exception ex)
		{
			_logger.LogInformation(ex, "A saved home page could not be read");
			return null;
		}
	}

	/// <summary>The last home page of this server and user, if there is one.</summary>
	public async Task<CachedHome> Get(string serverUrl, Guid userId)
	{
		var key = Key(serverUrl, userId);
		int changes;
		lock (_lock)
		{
			changes = _changes;
			if (_memory is { } memory && memory.Key == key)
			{
				return new CachedHome(memory.Snapshot, !memory.Changed && _time.GetElapsedTime(memory.SavedAt) < FreshFor, changes) { FailedRows = memory.FailedRows, UnreadWhy = memory.UnreadWhy, UnreadParts = memory.UnreadParts, Load = memory.Load };
			}
		}

		// the first visit since the start (or another user): the snapshot saved on disk, refreshed whatever its age; read
		// off the UI thread, and not at all on a first start
		var path = PathOf(key);
		var snapshot = File.Exists(path) ? await Task.Run(() =>
		{
			try
			{
				ReadingSaved?.Invoke(serverUrl, userId); // 1.11 (silo, S9): the saved pictures' list first, so the saved cards find their pictures
			}
			catch (Exception ex)
			{
				_logger.LogInformation(ex, "What goes with the saved home page could not be read");
			}

			return Read(path);
		}) : null;

		// 1.11.2: the saved Made by Nixie rows show only once the library index has checked the profile's age limits and kept the index;
		// while that check is under way, or it dropped the index, the page shows at once without them (the review's Major: the whole page
		// waited for the check), and Home's own fill of those rows brings them from the index
		if (snapshot is { NixieRows.Count: > 0 } && SavedNixieRows is { } allowed && !allowed(key))
		{
			snapshot = snapshot with { NixieRows = [] };
		}

		return new CachedHome(snapshot, IsFresh: false, changes);
	}

	/// <summary>
	/// Nixie 1.11.2: asked (with <see cref="FileKey"/>) before a saved home page's Made by Nixie rows are shown, at once, never waited for: false
	/// while the profile's age limits are being checked, or when the rows were made under looser ones (<see cref="SmartCollections.LibraryIndex"/>
	/// sets it). Null: they show.
	/// </summary>
	public Func<string, bool>? SavedNixieRows { get; set; }

	/// <summary>
	/// Keeps what the page now shows. <paramref name="changesSeen"/> is from the <see cref="Get"/> that started the refresh:
	/// a change during the refresh keeps the snapshot stale, and a sign-out (or the removal of the saved login) during it
	/// drops it. Nixie 1.14.5 (BH-1123-m1; the review of wip/1145-minors, Minor 5): <paramref name="failedRows"/>, the rows that failed
	/// on their own (a snapshot keeps none), kept beside it in memory: a visit while it is fresh shows them in their places and asks
	/// only them again (<see cref="MayAskRowAgain"/>). The file keeps none: a page read from disk is refreshed whole.
	/// Nixie 1.23.11 (M1): <paramref name="unreadWhy"/>, a part of the page got no answer and why (<see cref="CachedHome.UnreadWhy"/>), in memory only too;
	/// 1.23.12: <paramref name="unreadParts"/>, which. 1.25.1: <paramref name="load"/>, the load (<see cref="LoadBegins"/>) the rows were read by (<see cref="CachedHome.Load"/>).
	/// </summary>
	public async Task Save(string serverUrl, Guid userId, HomeSnapshot snapshot, int changesSeen, IReadOnlyList<HomeFailedRow>? failedRows = null, string? unreadWhy = null,
		HomeParts unreadParts = HomeParts.None, long load = 0)
	{
		var key = Key(serverUrl, userId);
		string? login;
		lock (_lock)
		{
			if (ForgottenSince(key, changesSeen))
			{
				return;
			}

			_memory = new Remembered(key, snapshot, _time.GetTimestamp(), Changed: _changes != changesSeen) { FailedRows = failedRows ?? [], UnreadWhy = unreadWhy, UnreadParts = unreadParts, Load = load };
			_logins.TryGetValue(key, out login);
		}

		await _writing.WaitAsync();
		try
		{
			// again, now that no deletion runs: one that came while this waited has the last word
			lock (_lock)
			{
				if (ForgottenSince(key, changesSeen))
				{
					return;
				}
			}

			await Task.Run(() => Write(PathOf(key), snapshot, login));
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not save the home page for the next start");
		}
		finally
		{
			_writing.Release();
		}
	}

	// 1.6 collections: what else is kept per server and user (the library index, the saved collections) goes with the home page
	/// <summary>Nixie 1.6: a user signs out (<see cref="Forget"/>): their server address and id.</summary>
	public event Action<string, Guid>? Forgetting;

	/// <summary>Nixie 1.7.1 (BH-171-m7): a user signs in (the server and the user): what a sign-out stopped may ask again.</summary>
	public event Action<string, Guid>? SigningIn;

	/// <summary>Nixie 1.6: a saved login is removed (<see cref="ForgetLogin"/>): the login as <see cref="LoginKey"/> writes it.</summary>
	public event Action<string>? ForgettingLogin;

	/// <summary>
	/// Nixie 1.11 (silo, S9): a saved page is about to be read from disk (the server and the user), off the UI thread: what its cards need
	/// that is saved apart (<see cref="SiloArtKeeper"/>'s list of saved pictures) is read first. A handler never throws and waits briefly.
	/// </summary>
	public event Action<string, Guid>? ReadingSaved;

	/// <summary>Nixie 1.6: the file name this cache uses for a server and user (hashed: nothing readable about either).</summary>
	public static string FileKey(string serverUrl, Guid userId) => Key(serverUrl, userId);

	/// <summary>
	/// Nixie 1.12.3 (the review's Minor: kept choices leaked between two Silo servers, whose library "1" and profile ids give the same
	/// ids on each): a server's key for what is kept on this PC per server (<see cref="ViewModels.KeptChoices"/>), hashed as the files' are,
	/// and the same address as theirs (<see cref="FilesUnder"/>). No address (tests): one key for all.
	/// </summary>
	public static string ServerKey(string? serverUrl) => Hash($"server|{(string.IsNullOrWhiteSpace(serverUrl) ? "" : FilesAddressOf(serverUrl))}");

	/// <summary>Nixie 1.6: the saved login a server and user signed in with this run (hashed), for files that go with it.</summary>
	public string? LoginKey(string serverUrl, Guid userId)
	{
		lock (_lock)
		{
			return _logins.TryGetValue(Key(serverUrl, userId), out var login) ? login : null;
		}
	}
	// end 1.6 collections

	// under _lock
	private bool ForgottenSince(string key, int changesSeen) => _forgotten.TryGetValue(key, out var at) && changesSeen < at;

	private string PathOf(string key) => Path.Combine(_folder, key + ".json");

	// the server address and user, hashed: a file name, and nothing readable about either. 1.11 (silo, S1): a native Silo sign-in's
	// address is the one its server's files are kept under (FilesUnder)
	private static string Key(string serverUrl, Guid userId) => Hash($"{FilesAddressOf(serverUrl)}|{userId:N}");

	// ---- Nixie 1.11 (silo, S1): which address keys a native Silo sign-in's files

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> s_filesUnder = new(StringComparer.Ordinal);

	private static string Normal(string url) => url.TrimEnd('/').ToLowerInvariant(); // exactly the key's form before 1.11 (files keep their names)

	private static string FilesAddressOf(string serverUrl) => s_filesUnder.TryGetValue(Normal(serverUrl), out var files) ? files : Normal(serverUrl);

	/// <summary>
	/// Nixie 1.11 (silo, S1): the files of a sign-in at <paramref name="address"/> (Silo's own address, a native sign-in's) are the ones kept
	/// under <paramref name="filesAddress"/>: the saved server's own address. A server added through Silo in 1.10 has its Jellyfin layer's
	/// there, and its users' saved Home, library index and collections were written under it; the layer's user id is the profile's user
	/// (<see cref="SiloIds.ProfileUser"/>), so with this they are found. Every per-user file goes by <see cref="FileKey"/>, so all follow.
	/// The same address (a server added natively) changes nothing. For the run; set at each native sign-in.
	/// </summary>
	public static void FilesUnder(string address, string filesAddress)
	{
		if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(filesAddress))
		{
			return;
		}

		if (Normal(address) == Normal(filesAddress))
		{
			s_filesUnder.TryRemove(Normal(address), out _);
			return;
		}

		s_filesUnder[Normal(address)] = Normal(filesAddress);
	}

	// a saved login (the server's id and the user name, which Jellyfin compares without case), hashed; null if either is missing
	private static string? LoginOf(string? serverId, string? userName) =>
		string.IsNullOrWhiteSpace(serverId) || string.IsNullOrWhiteSpace(userName)
			? null
			: Hash($"login|{serverId.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant()}|{userName.ToLowerInvariant()}");

	private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];

	private void Write(string path, HomeSnapshot snapshot, string? login)
	{
		Directory.CreateDirectory(_folder);
		var root = new JsonObject
		{
			["Version"] = FormatVersion,
			["Login"] = login,
			["Continue"] = Kiota(snapshot.ContinueItems),
			["NextUp"] = Kiota(snapshot.NextUpItems),
			["Rows"] = new JsonArray([.. snapshot.Rows.Select(row => new JsonObject { ["Library"] = Kiota(row.Library), ["Items"] = Kiota(row.Items) })]),
			["EmptyLibraries"] = new JsonArray([.. snapshot.EmptyLibraries.Select(id => JsonValue.Create(id.ToString("N")))]),
			// 1.6 collections: the Made by Nixie rows (their collections without the covers: the cards are the items)
			["Nixie"] = new JsonArray([.. snapshot.NixieRows.Select(row => new JsonObject
			{
				["Collection"] = JsonSerializer.SerializeToNode(row.Collection with { Cover = [] }),
				["Items"] = Kiota(row.Items),
			})]),
			["Watchlist"] = Kiota(snapshot.WatchlistItems), // 1.12 (B6)
			// 1.13 (silo2): Silo's rows, by their kind's name, and the rows the profile hid on Silo
			["Silo"] = new JsonArray([.. snapshot.SiloRows.Select(row => new JsonObject { ["Kind"] = row.Kind.ToString(), ["Items"] = Kiota(row.Items) })]),
			["SiloHidden"] = new JsonArray([.. snapshot.SiloHidden.Select(key => JsonValue.Create(key.ToString()))]),
			["SiloSections"] = JsonSerializer.SerializeToNode(snapshot.SiloSections), // 1.14 (D1 with silo2)
		};

		var temporary = path + ".tmp";
		File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(root));
		File.Move(temporary, path, overwrite: true);
	}

	private HomeSnapshot? Read(string path)
	{
		try
		{
			using var document = JsonDocument.Parse(File.ReadAllBytes(path));
			var root = document.RootElement;
			if (!root.TryGetProperty("Version", out var version) || version.GetInt32() != FormatVersion)
			{
				return null;
			}

			return new HomeSnapshot(
				Items(root.GetProperty("Continue")),
				Items(root.GetProperty("NextUp")),
				[.. root.GetProperty("Rows").EnumerateArray().Select(row => new HomeSnapshotRow(
					new JsonParseNode(row.GetProperty("Library")).GetObjectValue(BaseItemDto.CreateFromDiscriminatorValue),
					Items(row.GetProperty("Items"))))],
				[.. root.GetProperty("EmptyLibraries").EnumerateArray().Select(x => Guid.Parse(x.GetString()!))])
			{
				// 1.6 collections: none in a page saved before 1.6
				NixieRows = root.TryGetProperty("Nixie", out var nixie)
					? [.. nixie.EnumerateArray().Select(row => new HomeSnapshotNixieRow(row.GetProperty("Collection").Deserialize<SmartCollections.SmartCollection>()!, Items(row.GetProperty("Items"))))]
					: [],
				WatchlistItems = root.TryGetProperty("Watchlist", out var watchlist) ? Items(watchlist) : [], // 1.12 (B6): none before 1.12
				// 1.13 (silo2): none before 1.13; a kind this Nixie doesn't know (a later one's) is left out
				SiloRows = root.TryGetProperty("Silo", out var silo)
					? [.. silo.EnumerateArray().Where(row => Enum.TryParse<SiloShelfKind>(row.GetProperty("Kind").GetString(), out _))
						.Select(row => new HomeSnapshotSiloRow(Enum.Parse<SiloShelfKind>(row.GetProperty("Kind").GetString()!), Items(row.GetProperty("Items"))))]
					: [],
				SiloHidden = root.TryGetProperty("SiloHidden", out var hidden)
					? [.. hidden.EnumerateArray().Select(x => Enum.TryParse<HomeRowKey>(x.GetString(), out var key) ? key : (HomeRowKey?)null).OfType<HomeRowKey>()]
					: [],
				// 1.14 (D1 with silo2): none before 1.14
				SiloSections = root.TryGetProperty("SiloSections", out var sections) && sections.ValueKind == JsonValueKind.Array
					? sections.Deserialize<List<SiloSectionSetting>>() ?? []
					: [],
			};
		}
		catch (Exception ex)
		{
			// a damaged or old file: the page loads as if there were none
			_logger.LogInformation(ex, "Ignoring the saved home page");
			return null;
		}
	}

	private static List<BaseItemDto> Items(JsonElement array) =>
		[.. new JsonParseNode(array).GetCollectionOfObjectValues(BaseItemDto.CreateFromDiscriminatorValue) ?? []];

	private static JsonNode? Kiota(IEnumerable<BaseItemDto> items)
	{
		using var writer = new JsonSerializationWriter();
		writer.WriteCollectionOfObjectValues(null, items);
		return Content(writer);
	}

	private static JsonNode? Kiota(BaseItemDto item)
	{
		using var writer = new JsonSerializationWriter();
		writer.WriteObjectValue(null, item);
		return Content(writer);
	}

	private static JsonNode? Content(JsonSerializationWriter writer) => WithoutPaths(JsonNode.Parse(writer.GetSerializedContent()));

	// the records as the server sent them, but no file paths: Next Up asks for the item's (Fields=Path), and nothing on Home
	// shows one; a saved page is not a list of where the server keeps its files
	private static JsonNode? WithoutPaths(JsonNode? node)
	{
		switch (node)
		{
			case JsonObject item:
				item.Remove("Path");
				foreach (var (_, value) in item)
				{
					WithoutPaths(value);
				}
				break;
			case JsonArray list:
				foreach (var value in list)
				{
					WithoutPaths(value);
				}
				break;
		}
		return node;
	}

	public void Dispose()
	{
		ItemUserData.Changed -= OnMarkedHere;
		_subscription.Dispose();
		_writing.Dispose();
	}
}
