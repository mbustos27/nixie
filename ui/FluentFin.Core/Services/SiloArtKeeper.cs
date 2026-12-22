using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.SmartCollections;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S9): Silo's signed, expiring pictures in Nixie's caches (docs\SILO-NATIVE.md "Images"). Silo hands out every picture's
/// URL signed (<c>?exp=…&amp;sig=…</c>), and an expired one is a 404. On Silo, Nixie draws its pictures from its own disk cache, not WinINet's:
/// <list type="bullet">
/// <item><b>Keys:</b> a picture is cached under its stable address (<see cref="KeyOf(Uri)"/>: the server, the path, any query parameter that
/// isn't the signature), never the signature, so a URL signed again finds the same file and the cache doesn't grow with each signature.</item>
/// <item><b>Saved pages:</b> every picture ServerImages hands out is noted (<see cref="Find"/>) under its owner, kind, tag and width, with its
/// unsigned address only (no signature is ever written to disk), per account (<see cref="UserFiles"/>: it goes when the user signs out). A
/// saved page's picture the store doesn't know this run (Home after a restart) is answered by that unsigned address: drawn from the disk at
/// once, or signed again first.</item>
/// <item><b>Signed again:</b> a picture not on disk whose URL expired (or that the server refused: an expired or rotated signature) takes a
/// newer URL the store has (a page's read brought one), else its owner is read again (<c>GetItem</c>, which notes the fresh URLs): once per
/// owner and expiry, <see cref="RereadsAtOnce"/> at a time, at most <see cref="RereadsHourlyMost"/> an hour, never once the account's
/// <see cref="SiloBudget"/> is spent. A failed load is tried once more; then the placeholder stays.</item>
/// <item><b>No token:</b> a picture's request carries no token and no Silo header (the signature is its own permission), and no log line has a
/// signed query string (<see cref="Unsigned"/>).</item>
/// <item><b>Public pictures (1.12.1):</b> Silo may hand a picture out with no signature: TMDb's and TVDB's own addresses on their hosts, its
/// own static pictures. Such a URL is asked as it is, never signed again and never the cause of a read of its item; the saved list says which
/// addresses were signed. A failed request is logged by its host and why, never its path or query.</item>
/// <item><b>1.12.2:</b> an address saved before 1.12.1 (signed or not, the list didn't say) is signed again on any refusal (a 4xx but 408
/// and 429), not only the four a signature's are; an address with no signature that was refused isn't asked again for
/// <see cref="RefusedHold"/>; each request says Nixie's own User-Agent.</item>
/// </list>
/// On Jellyfin none of this runs: ServerImages asks the keeper only on Silo, and the pictures load through WinINet as before.
/// </summary>
public sealed class SiloArtKeeper : ISiloArtworkKeeper, IDisposable
{
	/// <summary>The most bytes of pictures kept on disk; past it the least recently used go.</summary>
	public const long DiskMost = 512L * 1024 * 1024;

	/// <summary>The most owner pictures (an owner and a kind) one account's saved list keeps.</summary>
	public const int IndexMost = 40_000;

	/// <summary>The sizes one owner picture keeps in the saved list (each call site asks its own).</summary>
	public const int SizesMost = 4;

	/// <summary>Items read again at once for their pictures.</summary>
	public const int RereadsAtOnce = 2;

	/// <summary>Items read again for their pictures in an hour, at most (a tenth of <see cref="SiloBudget.HourlyMost"/>).</summary>
	public const int RereadsHourlyMost = SiloBudget.HourlyMost / 10;

	/// <summary>The largest picture taken (a bigger answer isn't a picture Nixie asked for).</summary>
	public const int PictureMostBytes = 20 * 1024 * 1024;

	/// <summary>A URL this close to its expiry is signed again before it is asked (this PC's clock and the server's differ a little).</summary>
	public static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(5);

	/// <summary>How long after a change the saved list is written (one write for a page's pictures).</summary>
	public static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(5);

	/// <summary>
	/// 1.12.2 (the 1.12.1 review's nit): how long an address with no signature that the server refused isn't asked again (a public picture's,
	/// or one saved before 1.12.1): a card drawn again in that time waits for a newer address, with no request.
	/// </summary>
	public static readonly TimeSpan RefusedHold = TimeSpan.FromMinutes(30);

	/// <summary>1.12.2 (the 1.12.1 review's nit): the User-Agent of every picture request, Nixie's own (as its outside requests').</summary>
	internal static string UserAgent { get; } = Outside.OutsideSources.UserAgent(AppVersion.Current);

	// the parameters of a signature, never part of a key nor of a saved address (Silo's exp and sig; the usual CDN ones)
	private static readonly HashSet<string> s_signature = new(StringComparer.OrdinalIgnoreCase)
	{
		"exp", "expires", "expiry", "sig", "signature", "st", "token", "policy", "key-pair-id", "hdnts",
	};

	private readonly string _pictures;
	private readonly UserFiles? _files;
	private readonly HomeCache? _homeCache;
	private readonly HttpClient _http;
	private readonly bool _ownsHttp;
	private readonly Func<ISiloArtwork> _store;
	private readonly Func<Guid, CancellationToken, Task> _reread;
	private readonly Func<SiloBudget?> _budget;
	private readonly Func<(string Url, Guid User)?> _account;
	private readonly Func<DateTimeOffset> _now;
	private readonly ILogger _logger;

	// every picture handed out this run, by key: its owner and what was asked, and the newest URL (signed, or a saved page's unsigned one)
	private readonly ConcurrentDictionary<string, Known> _known = new(StringComparer.Ordinal);

	// the loads running, by key (two cards with one picture share one)
	private readonly ConcurrentDictionary<string, Task<byte[]?>> _loading = new(StringComparer.Ordinal);

	// the re-reads asked, by owner and the expiry they were for: one each
	private readonly ConcurrentDictionary<(Guid Owner, long Expiry), Lazy<Task<bool>>> _rereads = new();
	private readonly SemaphoreSlim _rereadGate = new(RereadsAtOnce, RereadsAtOnce);
	private readonly Lock _hourLock = new();
	private DateTimeOffset _hourBegan = DateTimeOffset.MinValue;
	private int _rereadsThisHour;

	// the saved list of the account signed in
	private readonly Lock _indexLock = new();
	private SavedList? _index;
	private Timer? _saveTimer;

	private int _writes;
	private int _trimming;
	private int _disposed;

	/// <summary>The app's: pictures in <c>SiloArt</c> in the data folder; items read again through <paramref name="client"/>.</summary>
	public SiloArtKeeper(KnownFolders folders, HomeCache homeCache, IJellyfinClient client, ILogger<SiloArtKeeper> logger)
		: this(Path.Combine(folders.ApplicationData, "SiloArt"), homeCache, NewHttp(), ownsHttp: true, () => ServerImages.Silo,
			async (owner, _) => await client.GetItem(owner).ConfigureAwait(false),
			() => string.IsNullOrEmpty(client.BaseUrl) ? null : SiloBudget.ForClient(client),
			() => string.IsNullOrEmpty(client.BaseUrl) ? null : (client.BaseUrl, client.UserId), () => DateTimeOffset.UtcNow, logger)
	{
	}

	internal SiloArtKeeper(string folder, HomeCache? homeCache, HttpClient http, bool ownsHttp, Func<ISiloArtwork> store, Func<Guid, CancellationToken, Task> reread,
		Func<SiloBudget?> budget, Func<(string Url, Guid User)?> account, Func<DateTimeOffset> now, ILogger logger)
	{
		_pictures = Path.Combine(folder, "Pictures");
		_homeCache = homeCache;
		_http = http;
		_ownsHttp = ownsHttp;
		_store = store;
		_reread = reread;
		_budget = budget;
		_account = account;
		_now = now;
		_logger = logger;
		if (homeCache is not null)
		{
			_files = new UserFiles(Path.Combine(folder, "Index"), homeCache, logger);
			_files.Deleted += ForgetIndex;
			homeCache.SigningIn += OnSigningIn;
			homeCache.ReadingSaved += OnReadingSaved;
		}
	}

	// a picture's request: no cookies, no token, no Silo header; 6 at a time to a server, as WinINet's pictures (ImageDownloads). Internal
	// for 1.12.1's opt-in live check of TMDb's and TVDB's hosts (LiveSiloOutsideArtTests): the app's own client
	internal static HttpClient NewHttp() => new(new SocketsHttpHandler
	{
		MaxConnectionsPerServer = 6,
		UseCookies = false,
		AutomaticDecompression = DecompressionMethods.All,
		ConnectTimeout = TimeSpan.FromSeconds(10),
		PooledConnectionLifetime = TimeSpan.FromMinutes(5),
	})
	{
		Timeout = TimeSpan.FromSeconds(30),
	};

	// 1.12.1: Public is whether Silo handed the URL out with no signature (TMDb's and TVDB's own addresses, Silo's static pictures): true,
	// asked as it is and never signed again; false, signed; null, a saved address from a list written before 1.12.1, which didn't say
	private sealed record Known(Guid Owner, string Kind, string? Tag, int Width, string? BaseUrl, string Url, bool? Public);

	// ---------------------------------------------------------------------------------------------------- ServerImages' side

	/// <inheritdoc/>
	public string? Find(ISiloArtwork store, string? baseUrl, Guid owner, string kind, string? tag, int width)
	{
		if (store.Find(owner, kind, tag, width) is { } signed)
		{
			Note(baseUrl, owner, kind, tag, width, signed);
			return signed;
		}

		// none in the store this run (a saved page after a restart, or one the store let go): the picture this account saw before, by its
		// unsigned address, drawn from the disk or signed again where it is drawn
		if (SavedFor(owner, kind, tag, width) is { } saved && KeyOf(baseUrl, saved.Url) is { } key)
		{
			_known.AddOrUpdate(key, _ => new Known(owner, kind, tag, width, baseUrl, saved.Url, saved.Public), (_, before) => before);
			return saved.Url;
		}

		return null;
	}

	/// <inheritdoc/>
	public bool HasSaved(string? baseUrl, Guid owner, string kind, string? tag) =>
		SavedOf(owner, kind, tag).Any(x => (tag is null || x.Tag == tag) // not the older picture SavedOf falls back to: a changed one is asked for
			&& (x.Public == true || KeyOf(baseUrl, x.Url) is { } key && File.Exists(PathOf(key))));

	/// <summary>Whether <paramref name="uri"/> is a Silo picture ServerImages handed out this run (drawn from this cache).</summary>
	public bool Knows(Uri? uri) => uri is not null && KeyOf(uri) is { } key && _known.ContainsKey(key);

	// the newest URL of a picture handed out, and its unsigned address in the account's saved list (1.12.1: with whether it was signed)
	private void Note(string? baseUrl, Guid owner, string kind, string? tag, int width, string signed)
	{
		if (KeyOf(baseUrl, signed) is not { } key)
		{
			return;
		}

		var open = !IsSigned(signed);
		_known[key] = new Known(owner, kind, tag, width, baseUrl, signed, open);
		Remember(owner, kind, tag, width, Unsigned(signed), open);
	}

	// 1.12.1: a URL with no signature that Silo handed out so (now, or as the saved list says): there is nothing to sign again
	private bool IsOpen(Known known, string url) => !IsSigned(url) && (known.Public == true || Current(known) == url);

	// ---------------------------------------------------------------------------------------------------- the bytes

	/// <summary>
	/// The picture at <paramref name="uri"/> (one ServerImages handed out): from the disk, else from the server by its newest signed URL,
	/// signed again when it expired or was refused, and kept on disk. Null when it can't be had (the placeholder stays). Never throws.
	/// </summary>
	public Task<byte[]?> GetBytesAsync(Uri uri)
	{
		if (KeyOf(uri) is not { } key || !_known.TryGetValue(key, out var known))
		{
			return Task.FromResult<byte[]?>(null);
		}

		// on the thread pool: the disk, the store and the server, never on the caller's thread (the UI's: a Task.Yield there would come
		// back to its DispatcherQueue)
		var load = _loading.GetOrAdd(key, k => Task.Run(() => LoadAsync(k, known)));
		_ = load.ContinueWith(_ => _loading.TryRemove(new KeyValuePair<string, Task<byte[]?>>(key, load)), CancellationToken.None,
			TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		return load;
	}

	/// <summary>A picture that couldn't be drawn (its bytes are no picture): its file goes, so the next time it is asked again.</summary>
	public void Forget(Uri uri)
	{
		if (KeyOf(uri) is { } key)
		{
			try
			{
				File.Delete(PathOf(key));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				_logger.LogInformation("[silo-art] a damaged picture could not be deleted ({Error})", ex.GetType().Name);
			}
		}
	}

	private async Task<byte[]?> LoadAsync(string key, Known known)
	{
		try
		{
			if (ReadDisk(key) is { } kept)
			{
				return kept;
			}

			// the newest URL: the store's when it has a newer one than this picture's (a page's read noted it)
			var url = Newer(known, known.Url) ?? known.Url;
			var reread = false;     // one read of the item a load, at most
			var fromReread = false; // the URL came from that read

			// 1.12.1: a URL with no signature is asked as it is when Silo handed it out so (a public picture: TMDb's, TVDB's, Silo's static
			// ones; 1.11 and 1.12.0 took each for a saved address and never asked it), or when its saved list predates 1.12.1 and can't say
			// (signed again only if refused). Only a signed picture's saved address is signed again before it is asked.
			var open = IsOpen(known, url);

			// 1.12.2 (the 1.12.1 review's nit): one with no signature that the server refused lately isn't asked again: a newer URL the store
			// has, or (one not known to be public) signed again; else the placeholder stays, with no request
			var held = !IsSigned(url) && RefusedLately(url);
			if (held || (IsSigned(url) ? Expired(url) : known.Public == false && !open))
			{
				// signed again; else, a signed one as it is: the server judges an expiry this PC's clock may misread
				var (fresh, didRead) = await Fresh(known, url, mayReread: !open).ConfigureAwait(false);
				reread = didRead;
				fromReread = didRead && fresh is not null;
				url = fresh ?? (IsSigned(url) ? url : null);
				if (url is null)
				{
					return null;
				}

				open = IsOpen(known, url); // 1.12.2 (the 1.12.1 review's Minor d): worked out again for the address it is now
			}

			for (var attempt = 0; ; attempt++)
			{
				// 1.12.2 (the 1.12.1 review's Minor a): an address with no signature not known to be public (saved before 1.12.1, which
				// didn't say) is refused by any 4xx (Silo's answer to a missing signature need not be one of the four), and signed again
				var (bytes, refused) = await Fetch(known.BaseUrl, url, anyRefusal: !IsSigned(url) && !open).ConfigureAwait(false);
				if (refused)
				{
					Refused(url);
					if (fromReread)
					{
						_gone[(known.Owner, known.Kind)] = 0; // refused right after the server signed it: gone, not expired
					}
				}

				if (bytes is not null)
				{
					// kept under the picture asked for, and under the size that came when it was another (a page's, signed again)
					WriteDisk(key, bytes);
					if (KeyOf(known.BaseUrl, url) is { } fetched && fetched != key)
					{
						WriteDisk(fetched, bytes);
					}

					return bytes;
				}

				if (attempt > 0 || (ServerImages.Resolve(known.BaseUrl, url) is { } at && PauseLeft(at) is not null)) // 1.22: nor at once when it asked for a pause
				{
					return null; // tried once more: the placeholder stays
				}

				// refused (an expired or rotated signature) or cut off: once more, signed again when it was refused or has expired since (a
				// newer URL the store has; a read of the item only when this load hasn't read it yet)
				string? next;
				if (open && refused)
				{
					// 1.12.1: a public picture refused: no signature to renew, and a read of its item can't make one; only another URL the
					// store has for it now
					next = Newer(known, url);
					fromReread = false;
				}
				else if (refused || Expired(url))
				{
					var (fresh, didRead) = await Fresh(known, url, mayReread: !reread).ConfigureAwait(false);
					reread |= didRead;
					fromReread = didRead && fresh is not null;
					next = fresh;
				}
				else
				{
					next = Current(known) ?? url;
					fromReread = false;
				}

				if (next is null)
				{
					return null;
				}

				url = next;
				open = IsOpen(known, url); // 1.12.2 (the 1.12.1 review's Minor d)
			}
		}
		catch (Exception ex)
		{
			_logger.LogInformation("[silo-art] a picture could not be loaded ({Error})", ex.GetType().Name);
			return null;
		}
	}

	// the store's URL for the picture now (it may be newer than the one handed out); null when it has none. On S2's store an item read
	// again notes its page's size (image_size=large) while the list's size it had stays as it was: when the asked size is stale (expired,
	// or refused here), the widest size the store has (Find with no width), which the read signed again; drawn at the asked width all the same
	private string? Current(Known known)
	{
		try
		{
			var store = _store();
			var asked = store.Find(known.Owner, known.Kind, known.Tag, known.Width);
			if (asked is null || !Stale(asked))
			{
				return asked;
			}

			return store.Find(known.Owner, known.Kind, known.Tag, 0) is { } widest && !Stale(widest) ? widest : asked;
		}
		catch (Exception)
		{
			return null;
		}
	}

	// the URLs the server refused this run (bounded), and when (1.12.2: RefusedLately): never newer than anything
	private readonly ConcurrentDictionary<string, DateTimeOffset> _refused = new(StringComparer.Ordinal);

	private bool Stale(string url) => Expired(url) || _refused.ContainsKey(url);

	private void Refused(string url)
	{
		if (_refused.Count > 10_000)
		{
			_refused.Clear();
		}

		_refused[url] = _now();
	}

	// 1.12.2: refused within RefusedHold (this PC's clock; set back past the refusal, it is asked again)
	private bool RefusedLately(string url) => _refused.TryGetValue(url, out var at) && _now() - at is var since && since >= TimeSpan.Zero && since < RefusedHold;

	/// <summary>
	/// A URL for <paramref name="known"/> newer than <paramref name="stale"/>: the store's when it has one, else, when
	/// <paramref name="mayReread"/>, after its owner is read again (once per owner and expiry, within the budget; never for a picture the
	/// server refused right after signing it). Null when there is none; and whether this asked for the item's read.
	/// </summary>
	private async Task<(string? Url, bool Reread)> Fresh(Known known, string? stale, bool mayReread)
	{
		if (Newer(known, stale) is { } newer)
		{
			return (newer, false);
		}

		if (!mayReread || _gone.ContainsKey((known.Owner, known.Kind)))
		{
			return (null, false);
		}

		if (_rereads.Count > 50_000)
		{
			_rereads.Clear(); // a long run's old marks: at worst one more read of an item
		}

		var mark = (known.Owner, ExpiryOf(stale) ?? 0);
		var reread = _rereads.GetOrAdd(mark, _ => new Lazy<Task<bool>>(() => Reread(known, stale)));
		if (!await reread.Value.ConfigureAwait(false))
		{
			// not read (the budget, the hour's most, a failure): a later load may ask again; this one doesn't
			_rereads.TryRemove(new KeyValuePair<(Guid Owner, long Expiry), Lazy<Task<bool>>>(mark, reread));
		}

		return (Newer(known, stale), true);
	}

	// the pictures (an owner and a kind) the server refused right after signing them again: gone for the run, never read again for
	private readonly ConcurrentDictionary<(Guid Owner, string Kind), byte> _gone = new();

	// the store's URL for the picture when it is not <paramref name="stale"/> and, signed, expires no sooner (noted); else null. 1.12.1: or
	// one with no signature (Silo hands the picture out public now), never stale; 1.11 and 1.12.0 took only a signed one
	private string? Newer(Known known, string? stale)
	{
		if (Current(known) is { } current && current != stale && (IsSigned(current) || !_refused.ContainsKey(current))
			&& !(ExpiryOf(current) is { } now && ExpiryOf(stale) is { } before && now < before))
		{
			Note(known.BaseUrl, known.Owner, known.Kind, known.Tag, known.Width, current);
			return current;
		}

		return null;
	}

	private async Task<bool> Reread(Known known, string? stale)
	{
		if (_budget() is { Spent: true })
		{
			_logger.LogInformation("[silo-art] not reading an item again for its pictures: this hour's requests are spent");
			return false;
		}

		await _rereadGate.WaitAsync().ConfigureAwait(false);
		try
		{
			// a page's own read may have brought a newer URL while this waited
			if (Newer(known, stale) is not null)
			{
				return true;
			}

			if (!TakeHourly())
			{
				_logger.LogInformation("[silo-art] not reading an item again for its pictures: {Most} this hour already", RereadsHourlyMost);
				return false;
			}

			var started = Stopwatch.GetTimestamp();
			await _reread(known.Owner, CancellationToken.None).ConfigureAwait(false);
			_logger.LogDebug("[silo-art] an item read again for its pictures in {Ms} ms", (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogInformation("[silo-art] an item could not be read again for its pictures ({Error})", ex.GetType().Name);
			return false;
		}
		finally
		{
			_rereadGate.Release();
		}
	}

	private bool TakeHourly()
	{
		lock (_hourLock)
		{
			var now = _now();
			if (now - _hourBegan >= TimeSpan.FromHours(1) || now < _hourBegan)
			{
				_hourBegan = now;
				_rereadsThisHour = 0;
			}

			if (_rereadsThisHour >= RereadsHourlyMost)
			{
				return false;
			}

			_rereadsThisHour++;
			return true;
		}
	}

	/// <summary>Items read again for their pictures this hour (tests, the log).</summary>
	public int RereadsThisHour
	{
		get
		{
			lock (_hourLock)
			{
				return _rereadsThisHour;
			}
		}
	}

	// the picture's bytes, and whether the server refused it (an expired or rotated signature: 401, 403, 404 or 410; 1.12.2, with
	// anyRefusal: any 4xx but a timeout's 408 and a pause's 429, which say nothing about the address)
	private async Task<(byte[]? Bytes, bool Refused)> Fetch(string? baseUrl, string url, bool anyRefusal = false)
	{
		if (ServerImages.Resolve(baseUrl, url) is not { } absolute)
		{
			return (null, false);
		}

		try
		{
			// the URL exactly as Silo signed it: no token added, no Silo header; 1.12.2: Nixie's own User-Agent
			using var request = new HttpRequestMessage(HttpMethod.Get, absolute);
			request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
			using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
			var status = (int)response.StatusCode;
			if (status is 401 or 403 or 404 or 410 || (anyRefusal && status is >= 400 and <= 499 and not (408 or 429)))
			{
				Failed(absolute, status.ToString(CultureInfo.InvariantCulture));
				return (null, true);
			}

			if (status == 429 && RetryAfterHeader.Parse(response.Headers.RetryAfter) is { } asked && asked > TimeSpan.Zero)
			{
				_pauses[absolute.Authority] = _now() + (asked < RetryAfterHeader.Most ? asked : RetryAfterHeader.Most); // 1.22
			}

			if (status != 200 || response.Content.Headers.ContentLength is > PictureMostBytes)
			{
				Failed(absolute, status != 200 ? status.ToString(CultureInfo.InvariantCulture) : "too big");
				return (null, false);
			}

			await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
			using var buffer = new MemoryStream();
			var chunk = new byte[81920];
			int read;
			while ((read = await stream.ReadAsync(chunk).ConfigureAwait(false)) > 0)
			{
				if (buffer.Length + read > PictureMostBytes)
				{
					Failed(absolute, "too big");
					return (null, false);
				}

				buffer.Write(chunk, 0, read);
			}

			if (response.Content.Headers.ContentLength is { } length && length != buffer.Length)
			{
				Failed(absolute, "cut off");
				return (null, false); // cut off mid-way
			}

			if (buffer.Length == 0)
			{
				Failed(absolute, "empty");
				return (null, false);
			}

			return (buffer.ToArray(), false);
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or OperationCanceledException)
		{
			Failed(absolute, ex is HttpRequestException { HttpRequestError: var error and not HttpRequestError.Unknown }
				? $"{nameof(HttpRequestException)} {error}" : ex.GetType().Name);
			return (null, false);
		}
	}

	// 1.22: until when a host asked to be left alone (a 429's Retry-After, a minute at most)
	private readonly ConcurrentDictionary<string, DateTimeOffset> _pauses = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>1.22: how long the host of <paramref name="uri"/> still asks for no more requests; null: it doesn't.</summary>
	public TimeSpan? PauseLeft(Uri uri) => _pauses.TryGetValue(uri.Authority, out var until) && until - _now() is var left && left > TimeSpan.Zero ? left : null;

	// 1.12.1: the picture requests that failed this run, by host and why (the review: 1.12.0's failures were silent)
	private readonly ConcurrentDictionary<string, int> _failed = new(StringComparer.Ordinal);

	// a failed picture request in the log: its host (and port) and why (a status, or the error's kind), never its path, query or signature.
	// The first of each host and why at Information, then every hundredth (a page of 400 cards is one line, not 400); the rest at Debug
	private void Failed(Uri absolute, string why)
	{
		if (_failed.Count > 1000)
		{
			_failed.Clear();
		}

		var host = absolute.Authority;
		var times = _failed.AddOrUpdate(host + " " + why, 1, (_, n) => n + 1);
		_logger.Log(times == 1 || times % 100 == 0 ? LogLevel.Information : LogLevel.Debug,
			"[silo-art] a picture could not be had from {Host}: {Why} ({Times} this run)", host, why, times);
	}

	// ---------------------------------------------------------------------------------------------------- the disk

	private string PathOf(string key) => Path.Combine(_pictures, key);

	private byte[]? ReadDisk(string key)
	{
		try
		{
			var path = PathOf(key);
			if (!File.Exists(path))
			{
				return null;
			}

			var bytes = File.ReadAllBytes(path);
			if (bytes.Length == 0)
			{
				return null;
			}

			// used: the trim keeps it (its time moves once a day at most, not at every draw)
			var now = _now().UtcDateTime;
			if (File.GetLastWriteTimeUtc(path) < now - TimeSpan.FromDays(1))
			{
				File.SetLastWriteTimeUtc(path, now);
			}

			return bytes;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private void WriteDisk(string key, byte[] bytes)
	{
		try
		{
			Directory.CreateDirectory(_pictures);
			var path = PathOf(key);
			var temporary = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
			File.WriteAllBytes(temporary, bytes);
			File.Move(temporary, path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogInformation("[silo-art] a picture could not be kept on disk ({Error})", ex.GetType().Name);
			return;
		}

		if (Interlocked.Increment(ref _writes) % 64 == 1)
		{
			_ = Task.Run(Trim);
		}
	}

	/// <summary>The pictures on disk past <see cref="DiskMost"/> go, the least recently used first, down to three quarters of it.</summary>
	internal void Trim()
	{
		if (Interlocked.Exchange(ref _trimming, 1) == 1)
		{
			return;
		}

		try
		{
			if (!Directory.Exists(_pictures))
			{
				return;
			}

			var files = new DirectoryInfo(_pictures).EnumerateFiles().ToList();
			var total = files.Sum(f => f.Length);
			if (total <= DiskLimit)
			{
				return;
			}

			foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc))
			{
				if (total <= DiskLimit * 3 / 4)
				{
					break;
				}

				try
				{
					var length = file.Length;
					file.Delete();
					total -= length;
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					// in use: the next trim
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogInformation("[silo-art] the pictures on disk could not be trimmed ({Error})", ex.GetType().Name);
		}
		finally
		{
			Volatile.Write(ref _trimming, 0);
		}
	}

	/// <summary>Tests: the disk's most (<see cref="DiskMost"/> in the app).</summary>
	internal long DiskLimit { get; set; } = DiskMost;

	// ---------------------------------------------------------------------------------------------------- keys and addresses

	/// <summary>
	/// A picture's key on disk: the first 32 hex digits of SHA-256 over its absolute address without the signature (scheme, host and port,
	/// path, and any other query parameter in order). The same for every signature of one picture; another for each size (the path names it).
	/// </summary>
	public static string? KeyOf(Uri uri)
	{
		if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
		{
			return null;
		}

		var stable = uri.GetLeftPart(UriPartial.Path) + StableQuery(uri.Query);
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(stable)))[..32];
	}

	/// <summary>The key of <paramref name="url"/> (absolute, or root-relative on <paramref name="baseUrl"/>); null when it makes no address.</summary>
	public static string? KeyOf(string? baseUrl, string url) => ServerImages.Resolve(baseUrl, url) is { } absolute ? KeyOf(absolute) : null;

	/// <summary>
	/// <paramref name="url"/> without its signature: the path and any other query parameter, as Silo gave them. What the saved list keeps and
	/// what a log may show.
	/// </summary>
	public static string Unsigned(string url)
	{
		var hash = url.IndexOf('#');
		if (hash >= 0)
		{
			url = url[..hash];
		}

		var query = url.IndexOf('?');
		return query < 0 ? url : url[..query] + StableQuery(url[query..]);
	}

	// "?a=1&b=2" without the signature's parameters ("" when none is left)
	private static string StableQuery(string query)
	{
		if (string.IsNullOrEmpty(query) || query == "?")
		{
			return "";
		}

		var kept = query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(part =>
		{
			var equals = part.IndexOf('=');
			var name = Uri.UnescapeDataString(equals < 0 ? part : part[..equals]);
			return !s_signature.Contains(name) && !name.StartsWith("x-amz-", StringComparison.OrdinalIgnoreCase)
				&& !name.StartsWith("x-goog-", StringComparison.OrdinalIgnoreCase);
		}).ToList();
		return kept.Count == 0 ? "" : "?" + string.Join('&', kept);
	}

	// whether a URL carries a signature (a saved page's unsigned address doesn't: it is signed again before it is asked)
	private static bool IsSigned(string url) => Unsigned(url) != StripFragment(url);

	private static string StripFragment(string url) => url.IndexOf('#') is var hash and >= 0 ? url[..hash] : url;

	/// <summary>The expiry a signed URL names (<c>exp</c> or <c>expires</c>, Unix seconds); null when it names none.</summary>
	public static long? ExpiryOf(string? url)
	{
		if (url is null || url.IndexOf('?') is var at && at < 0)
		{
			return null;
		}

		foreach (var part in StripFragment(url)[(at + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			var equals = part.IndexOf('=');
			if (equals > 0 && part[..equals] is var name && (name.Equals("exp", StringComparison.OrdinalIgnoreCase) || name.Equals("expires", StringComparison.OrdinalIgnoreCase))
				&& long.TryParse(part[(equals + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
			{
				return seconds;
			}
		}

		return null;
	}

	/// <summary>Whether <paramref name="url"/>'s signature has expired, or will within <see cref="ExpiryMargin"/>; false when it names no expiry.</summary>
	public bool Expired(string? url) => ExpiryOf(url) is { } seconds && DateTimeOffset.FromUnixTimeSeconds(seconds) <= _now() + ExpiryMargin;

	// ---------------------------------------------------------------------------------------------------- the saved list (per account)

	// 1.12.1: Public as Known's (null: saved before 1.12.1)
	private sealed record Saved(string? Tag, int Width, string Url, long Used, bool? Public);

	private sealed class SavedList(string key, string url, Guid user)
	{
		public string Key { get; } = key;
		public string ServerUrl { get; } = url;
		public Guid User { get; } = user;
		public Dictionary<(Guid Owner, string Kind), List<Saved>> Pictures { get; } = [];
		public Task Loaded { get; set; } = Task.CompletedTask;
		public long Generation { get; set; }
		public bool Changed { get; set; }
	}

	private sealed record SavedFile(
		[property: JsonPropertyName("Version")] int Version,
		[property: JsonPropertyName("Login")] string? Login,
		[property: JsonPropertyName("Pictures")] List<SavedEntry> Pictures);

	private sealed record SavedEntry(
		[property: JsonPropertyName("o")] Guid Owner,
		[property: JsonPropertyName("k")] string Kind,
		[property: JsonPropertyName("t")] string? Tag,
		[property: JsonPropertyName("w")] int Width,
		[property: JsonPropertyName("u")] string Url,
		[property: JsonPropertyName("a")] long Used,
		[property: JsonPropertyName("p")] bool? Public = null); // 1.12.1: absent in an older list (and an older Nixie skips it)

	private const int SavedVersion = 1;

	private static readonly JsonSerializerOptions s_json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	// the account signed in now's list, made (and read from disk in the background) on its first use
	private SavedList? Current()
	{
		if (_files is null || _account() is not { } account)
		{
			return null;
		}

		return ListFor(account.Url, account.User);
	}

	private SavedList ListFor(string url, Guid user)
	{
		// every card asks: the open list when the account is the same (no hash)
		if (Volatile.Read(ref _index) is { } open && open.User == user && string.Equals(open.ServerUrl, url, StringComparison.Ordinal))
		{
			return open;
		}

		var key = HomeCache.FileKey(url, user);
		lock (_indexLock)
		{
			if (_index?.Key == key)
			{
				return _index;
			}

			var list = new SavedList(key, url, user) { Generation = _files!.Generation };
			_index = list;
			list.Loaded = Task.Run(() => Load(list));
			return list;
		}
	}

	private void Load(SavedList list)
	{
		try
		{
			var path = _files!.PathOf(list.Key);
			if (!File.Exists(path))
			{
				return;
			}

			var file = JsonSerializer.Deserialize<SavedFile>(File.ReadAllBytes(path), s_json);
			if (file is null || file.Version != SavedVersion)
			{
				return;
			}

			lock (_indexLock)
			{
				foreach (var entry in file.Pictures.Where(x => x.Owner != Guid.Empty && !string.IsNullOrEmpty(x.Kind) && !string.IsNullOrEmpty(x.Url)))
				{
					// what this run noted first stays first (it is newer)
					var sizes = list.Pictures.TryGetValue((entry.Owner, entry.Kind), out var found) ? found : list.Pictures[(entry.Owner, entry.Kind)] = [];
					if (sizes.Count < SizesMost && !sizes.Any(x => x.Tag == entry.Tag && x.Width == entry.Width))
					{
						sizes.Add(new Saved(entry.Tag, entry.Width, Unsigned(entry.Url), entry.Used, entry.Public));
					}
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
		{
			_logger.LogInformation("[silo-art] ignoring a damaged list of saved pictures ({Error})", ex.GetType().Name);
		}
	}

	// a saved page's picture: the asked size of the tag asked (else the newest), else the nearest size; null when none is saved
	private Saved? SavedFor(Guid owner, string kind, string? tag, int width) =>
		SavedOf(owner, kind, tag) is { Count: > 0 } same ? same.FirstOrDefault(x => x.Width == width) ?? same.FirstOrDefault(x => x.Width >= width) ?? same[^1] : null;

	// the sizes saved of the picture tagged so (else of the newest one), narrowest first
	private List<Saved> SavedOf(Guid owner, string kind, string? tag)
	{
		if (Current() is not { } list || !list.Loaded.IsCompleted)
		{
			return [];
		}

		lock (_indexLock)
		{
			if (!list.Pictures.TryGetValue((owner, kind), out var sizes) || sizes.Count == 0)
			{
				return [];
			}

			var pick = tag is not null && sizes.Any(x => x.Tag == tag) ? tag : sizes[0].Tag;
			return [.. sizes.Where(x => x.Tag == pick).OrderBy(x => x.Width)];
		}
	}

	private void Remember(Guid owner, string kind, string? tag, int width, string url, bool open)
	{
		if (Current() is not { } list)
		{
			return;
		}

		var used = _now().ToUnixTimeSeconds();
		lock (_indexLock)
		{
			var sizes = list.Pictures.TryGetValue((owner, kind), out var found) ? found : list.Pictures[(owner, kind)] = [];
			var at = sizes.FindIndex(x => x.Tag == tag && x.Width == width);
			if (at == 0 && sizes[0].Url == url && sizes[0].Public == open)
			{
				sizes[0] = sizes[0] with { Used = used };
				return; // nothing new to write (1.12.1: a list saved before it is written again once, to say which were signed)
			}

			if (at >= 0)
			{
				sizes.RemoveAt(at);
			}

			sizes.Insert(0, new Saved(tag, width, url, used, open));
			if (sizes.Count > SizesMost)
			{
				sizes.RemoveRange(SizesMost, sizes.Count - SizesMost);
			}

			list.Changed = true;
			_saveTimer ??= new Timer(_ => _ = Save(), null, SaveAfter, Timeout.InfiniteTimeSpan);
		}
	}

	/// <summary>Writes the saved list of the account signed in (when something changed); the oldest go past <see cref="IndexMost"/>.</summary>
	internal async Task Save()
	{
		SavedList? list;
		lock (_indexLock)
		{
			_saveTimer?.Dispose();
			_saveTimer = null;
			list = _index;
		}

		if (list is null || _files is null)
		{
			return;
		}

		await list.Loaded.ConfigureAwait(false); // never over a list not read yet: what it had is in it first
		List<SavedEntry> entries;
		lock (_indexLock)
		{
			if (!list.Changed)
			{
				return;
			}

			list.Changed = false;
			var owners = list.Pictures.Count > IndexMost
				? list.Pictures.OrderByDescending(x => x.Value.Count > 0 ? x.Value.Max(s => s.Used) : 0).Take(IndexMost).ToList()
				: [.. list.Pictures];
			if (owners.Count < list.Pictures.Count)
			{
				list.Pictures.Clear();
				foreach (var (k, v) in owners)
				{
					list.Pictures[k] = v;
				}
			}

			entries = [.. owners.SelectMany(x => x.Value.Select(s => new SavedEntry(x.Key.Owner, x.Key.Kind, s.Tag, s.Width, s.Url, s.Used, s.Public)))];
		}

		var login = _homeCache?.LoginKey(list.ServerUrl, list.User);
		await _files.WriteAs(list.Key, l => new SavedFile(SavedVersion, l, entries), s_json, login, list.Generation).ConfigureAwait(false);
	}

	private void ForgetIndex()
	{
		lock (_indexLock)
		{
			_index = null; // read again from what is left on disk at the next use
		}
	}

	private void OnSigningIn(string url, Guid user)
	{
		if (SessionInfo.Kind == ServerSessionKind.Silo && !string.IsNullOrEmpty(url))
		{
			_ = ListFor(url, user); // read in the background before the first page asks
		}
	}

	// HomeCache reads a saved page (off the UI thread): its pictures' list is read first, so the saved cards find theirs
	private void OnReadingSaved(string url, Guid user)
	{
		if (SessionInfo.Kind != ServerSessionKind.Silo || string.IsNullOrEmpty(url) || _files is null)
		{
			return;
		}

		ListFor(url, user).Loaded.Wait(TimeSpan.FromSeconds(2));
	}

	/// <summary>Tests: the saved list of the account signed in is read.</summary>
	internal Task ListLoaded() => Current()?.Loaded ?? Task.CompletedTask;

	/// <summary>The app's close (after its services stop): the saved list written (at most 2 s), then everything let go.</summary>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 1)
		{
			return;
		}

		try
		{
			// what was noted in the last seconds (the save waits SaveAfter) is kept for the next start
			Task.Run(Save).Wait(TimeSpan.FromSeconds(2));
		}
		catch (Exception ex)
		{
			_logger.LogInformation("[silo-art] the list of saved pictures could not be written at the close ({Error})", ex.GetType().Name);
		}

		lock (_indexLock)
		{
			_saveTimer?.Dispose();
			_saveTimer = null;
		}

		if (_homeCache is not null)
		{
			_homeCache.SigningIn -= OnSigningIn;
			_homeCache.ReadingSaved -= OnReadingSaved;
		}

		if (_ownsHttp)
		{
			_http.Dispose();
		}
	}
}
