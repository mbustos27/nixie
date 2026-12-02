using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.10 (silo, B0): one kept native Silo session: Silo's own address, the token pair, and the household profile it acts as. Its
/// <see cref="ToString"/> never shows a token.
/// </summary>
public sealed record SiloKept
{
	public required string SiloUrl { get; init; }

	public required string AccessToken { get; init; }

	public string? RefreshToken { get; init; }

	/// <summary>When the access token runs out (UTC); <see cref="DateTimeOffset.MaxValue"/> when Silo didn't say.</summary>
	public DateTimeOffset AccessExpires { get; init; } = DateTimeOffset.MaxValue;

	public required string ProfileId { get; init; }

	/// <summary>A PIN profile's proof (verify-pin), sent as <c>X-Profile-Token</c>; null for a profile without a PIN.</summary>
	public string? ProfileToken { get; init; }

	/// <summary>The profile's name, for the words that name it ("Signed in to Silo as …"); null for the account's primary profile.</summary>
	public string? ProfileName { get; init; }

	/// <summary>A new token pair (a refresh): the profile stays.</summary>
	public SiloKept With(SiloSession pair, DateTimeOffset now) => this with
	{
		AccessToken = pair.AccessToken,
		RefreshToken = pair.RefreshToken is { Length: > 0 } refresh ? refresh : RefreshToken,
		AccessExpires = pair.ExpiresIn > 0 ? now.AddSeconds(pair.ExpiresIn) : DateTimeOffset.MaxValue,
	};

	/// <summary>A session from a sign-in's token pair, for <paramref name="profileId"/>.</summary>
	public static SiloKept From(string siloUrl, SiloSession pair, string profileId, string? profileToken, string? profileName, DateTimeOffset now) => new()
	{
		SiloUrl = siloUrl.TrimEnd('/'),
		AccessToken = pair.AccessToken,
		RefreshToken = pair.RefreshToken,
		AccessExpires = pair.ExpiresIn > 0 ? now.AddSeconds(pair.ExpiresIn) : DateTimeOffset.MaxValue,
		ProfileId = profileId,
		ProfileToken = string.IsNullOrEmpty(profileToken) ? null : profileToken,
		ProfileName = string.IsNullOrEmpty(profileName) ? null : profileName,
	};

	public override string ToString() => $"SiloKept {{ profile: {(ProfileName is null ? "primary" : "named")}, refresh: {RefreshToken is { Length: > 0 }} }}";
}

/// <summary>
/// Nixie 1.10 (silo, B0): the kept native Silo session of the signed-in server and user. 2a (1.9.1) signed out of the native session once
/// its Jellyfin-layer sign-in was made; 1.10 keeps it beside that sign-in for Silo's own data (the native catalog's keywords, critics and
/// box sets, <see cref="SmartCollections.SiloCatalogRead"/>).
/// <list type="bullet">
/// <item><b>Kept as the Jellyfin token is</b> (<see cref="SavedUser.Token"/>): with a sign-in kept by "Remember me", in that user's saved
/// entry, as JSON protected with DPAPI for the Windows user and the settings' entropy (<see cref="SavedUser.Silo"/>); else in memory for
/// the run only. Never logged, never in an address, a message or an event.</item>
/// <item><b>Refreshed quietly:</b> an access token about to run out, or one Silo answers <c>401</c> (<c>token_refresh_required</c> or
/// expired), is refreshed once (<c>POST /api/v2/auth/refresh</c>, one at a time) and the read asked again once. A refused refresh
/// (<c>401</c>) ends the session: it is forgotten here, and the Jellyfin sign-in goes on as it is. A <c>503</c> keeps the tokens
/// (auth-api.md: "it signs out only on a 401").</item>
/// <item><b>Per server and user:</b> a sign-in (<see cref="HomeCache.SigningIn"/>) makes that server and user's kept session the current
/// one; one kept for the run only, of another server or user, is ended on Silo then (nothing could use it again). Sign out ends both
/// sessions (<see cref="SignOutAsync"/>), Switch user keeps a remembered one (<see cref="LeaveAsync"/>), removing the server ends and forgets
/// every one of its users' (<see cref="ForgetServerAsync"/>).</item>
/// <item><b>One request budget</b> with the Jellyfin side (<see cref="SiloBudget"/>, keyed by the account).</item>
/// </list>
/// </summary>
public sealed class SiloSessions
{
	private static readonly HttpClient s_http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

	private static readonly JsonSerializerOptions s_json = new() { WriteIndented = false };

	private readonly ISettings? _settings;
	private readonly ILocalSettingsService? _local;
	private readonly ILogger _logger;
	private readonly Lock _lock = new();
	private readonly SemaphoreSlim _refreshing = new(1, 1);
	private Current? _current;

	/// <summary>The current session: whose (the account key), the Jellyfin address and user it goes with, and whether it is kept on this PC.</summary>
	private sealed record Current(string Key, string JellyfinUrl, SiloKept Session, bool Remembered, string? UserName);

	public SiloSessions(ISettings? settings, ILocalSettingsService? local, HomeCache? homeCache, ILogger<SiloSessions>? logger = null)
	{
		_settings = settings;
		_local = local;
		_logger = (ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
		// as the Jellyfin token is kept (SavedUser.Token): DPAPI for the Windows user, with the settings' entropy; nothing kept elsewhere
		Protect = text => OperatingSystem.IsWindows() ? text.Protect(_local?.GetEntropyBytes() ?? []) : throw new PlatformNotSupportedException();
		Unprotect = bytes => OperatingSystem.IsWindows() ? bytes.Unprotect(_local?.GetEntropyBytes() ?? []) : throw new PlatformNotSupportedException();
		if (homeCache is not null)
		{
			// the review's Major 1: only the switch here. Whose saved session to use is known once the sign-in has saved it (Restore,
			// from the auth service with the name it saved): here CurrentUserCrendentials can still be the last password sign-in's
			homeCache.SigningIn += (url, user) => _ = SigningInAsync(url, user);
		}
	}

	// ---- seams (tests) ----
	internal Func<string, SiloBudget?, SiloApi> CreateApi { get; set; } = (url, budget) => new SiloApi(s_http, url, budget);

	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	/// <summary>The account key's budget (tests give their own).</summary>
	internal Func<string, SiloBudget> BudgetFor { get; set; } = SiloBudget.For;

	/// <summary>The session's kept form, protected (DPAPI with the settings' entropy); tests give their own.</summary>
	internal Func<string, byte[]> Protect { get; set; }

	internal Func<byte[], string> Unprotect { get; set; }

	/// <summary>An access token this close to its end is refreshed before a read, not after its 401.</summary>
	public static readonly TimeSpan RefreshAhead = TimeSpan.FromSeconds(60);

	/// <summary>The current session changed: kept, ended, or another server's or user's. Never says a token.</summary>
	public event EventHandler? Changed;

	/// <summary>The current native session's account (<see cref="HomeCache.FileKey"/>); null when none.</summary>
	public string? CurrentKey
	{
		get
		{
			lock (_lock)
			{
				return _current?.Key;
			}
		}
	}

	/// <summary>Whether <paramref name="key"/>'s server and user (<see cref="HomeCache.FileKey"/>) have a native session now.</summary>
	public bool Has(string key)
	{
		lock (_lock)
		{
			return _current?.Key == key;
		}
	}

	/// <summary>The current session's Silo address and profile name (null: the primary profile), for the words that name it; null when none.</summary>
	public (string SiloUrl, string? ProfileName, bool Remembered)? Describe(string key)
	{
		lock (_lock)
		{
			return _current is { } c && c.Key == key ? (c.Session.SiloUrl, c.Session.ProfileName, c.Remembered) : null;
		}
	}

	/// <summary>Tests: the current session's tokens as kept now.</summary>
	internal SiloKept? Peek()
	{
		lock (_lock)
		{
			return _current?.Session;
		}
	}

	// ---- the sign-ins ----

	/// <summary>
	/// A Jellyfin sign-in to <paramref name="jellyfinUrl"/> as <paramref name="userId"/> (HomeCache.SigningIn): the current native session,
	/// when it is another server's or user's, goes out of use: one kept for the run only is ended on Silo (nothing could use it again), a
	/// remembered one stays kept for its user. Whose saved session comes in is <see cref="Restore"/>'s, once the sign-in has saved it.
	/// </summary>
	internal async Task SigningInAsync(string jellyfinUrl, Guid userId)
	{
		var key = HomeCache.FileKey(jellyfinUrl, userId);
		Current? before;
		lock (_lock)
		{
			before = _current;
			if (before is null || before.Key == key)
			{
				return; // none, or signing in again as the same user: it goes on
			}

			_current = null;
		}

		if (!before.Remembered)
		{
			await EndOnSiloAsync(before.Session, before.Key).ConfigureAwait(false); // the run's own, of another server or user
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// A remembered Jellyfin sign-in to <paramref name="server"/> as <paramref name="savedName"/> (exactly the name its saved sign-in has:
	/// the auth service after its bookkeeping: the start, Sign in again, a remembered sign-in) is in, as <paramref name="userId"/>: that
	/// saved sign-in's kept native session becomes the current one. The review's Major 1: one current for anyone else (another key, or
	/// another saved user's under this key) is replaced (a run-only one ended on Silo), never kept for the wrong user.
	/// </summary>
	public void Restore(SavedServer? server, string jellyfinUrl, Guid userId, string? savedName)
	{
		var key = HomeCache.FileKey(jellyfinUrl, userId);
		var saved = SavedUserOf(server, jellyfinUrl, savedName);
		var kept = saved is { } s ? Read(s.User) : null;
		Current? before;
		lock (_lock)
		{
			before = _current;
			if (before is { } c && c.Key == key && kept is not null && SameTokens(c.Session, kept))
			{
				return; // in use already
			}

			if (kept is null && before is { } same && same.Key == key && (!same.Remembered || SavedSignIns.SameUserName(same.UserName, savedName)))
			{
				return; // this sign-in's own (kept just now, or for the run): nothing saved to replace it with
			}

			_current = kept is null ? null : new Current(key, jellyfinUrl, kept, Remembered: true, saved!.Value.User.Username);
		}

		if (kept is not null)
		{
			_logger.LogInformation("[silo] the kept native session of this server and user is in use again");
		}

		if (before is { Remembered: false } old && (kept is null || !SameTokens(old.Session, kept)))
		{
			_ = EndOnSiloAsync(old.Session, old.Key); // the run's own, of another sign-in
		}

		if (before is not null || kept is not null)
		{
			Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>
	/// A native sign-in to keep beside the Jellyfin one of <paramref name="jellyfinUrl"/> and <paramref name="userId"/> (2a's sign-in kept,
	/// or "Sign in to Silo too"): the current session from now on, in place of any other (which is ended on Silo). Kept on this PC, as the
	/// Jellyfin token is, only when <paramref name="remember"/> (the panel's "Remember me", or a Jellyfin sign-in that was kept) and that
	/// sign-in is saved as <paramref name="savedName"/> (exactly); else for the run only, nothing written.
	/// </summary>
	public async Task KeepAsync(string jellyfinUrl, Guid userId, SiloKept session, string? savedName, bool remember, SavedServer? server = null)
	{
		var key = HomeCache.FileKey(jellyfinUrl, userId);
		var saved = remember ? SavedUserOf(server, jellyfinUrl, savedName) : null;
		var remembered = saved is not null && Write(saved.Value.Server, saved.Value.User, session);
		Current? before;
		lock (_lock)
		{
			before = _current;
			_current = new Current(key, jellyfinUrl, session, remembered, saved?.User.Username ?? savedName);
		}

		_logger.LogInformation("[silo] the native session is kept beside the Jellyfin sign-in ({Where})", remembered ? "on this PC, with the saved sign-in" : "for this run");
		if (before is { } old && !SameTokens(old.Session, session))
		{
			await EndOnSiloAsync(old.Session, old.Key).ConfigureAwait(false);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// Sign out (174-sessions: the saved sign-in goes too): the current native session is ended on Silo and forgotten here, its saved form
	/// with it. Never throws; bounded.
	/// </summary>
	public async Task SignOutAsync()
	{
		Current? gone;
		lock (_lock)
		{
			gone = _current;
			_current = null;
		}

		if (gone is null)
		{
			return;
		}

		ForgetSaved(gone);
		await EndOnSiloAsync(gone.Session, gone.Key).ConfigureAwait(false);
		_logger.LogInformation("[silo] signed out: the native session ended with the Jellyfin one");
		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// Switch user (1.7.5: the leaving user's saved sign-in stays, and its session on the server): a remembered native session stays kept
	/// for them (alive on Silo); one kept for the run only is ended (nothing could use it again).
	/// </summary>
	public async Task LeaveAsync()
	{
		Current? gone;
		lock (_lock)
		{
			gone = _current;
			_current = null;
		}

		if (gone is null)
		{
			return;
		}

		if (!gone.Remembered)
		{
			await EndOnSiloAsync(gone.Session, gone.Key).ConfigureAwait(false);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// "Sign out of Silo" (the server's details): the native session alone is ended and forgotten; the Jellyfin sign-in goes on as it is.
	/// </summary>
	public Task EndNativeAsync() => SignOutAsync();

	/// <summary>
	/// Removing a server (Settings, the server list): every kept native session of its users is ended on Silo and forgotten, and the
	/// current one when it is that server's. Bounded; never throws.
	/// </summary>
	public async Task ForgetServerAsync(SavedServer server)
	{
		Current? current;
		lock (_lock)
		{
			current = _current is { } c && IsUrlOf(server, c.JellyfinUrl) ? c : null;
			if (current is not null)
			{
				_current = null;
			}
		}

		var ended = new List<string>();
		foreach (var user in server.Users.Where(x => x.Silo.Length > 0).ToList())
		{
			if (Read(user) is { } kept)
			{
				ended.Add(kept.AccessToken);
				await EndOnSiloAsync(kept, null).ConfigureAwait(false);
			}

			user.Silo = [];
		}

		if (current is not null && !ended.Contains(current.Session.AccessToken))
		{
			await EndOnSiloAsync(current.Session, current.Key).ConfigureAwait(false);
		}

		if (current is not null || ended.Count > 0)
		{
			_logger.LogInformation("[silo] a server was removed: {Count} kept native sessions ended", ended.Count + (current is not null && !ended.Contains(current.Session.AccessToken) ? 1 : 0));
			Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>
	/// A saved sign-in removed in Settings (not the one in use): its kept native session is ended on Silo and goes with it. Bounded; never
	/// throws. The one in use stays for the run (the Jellyfin sign-in goes on).
	/// </summary>
	public async Task ForgetUserAsync(SavedServer server, SavedUser user)
	{
		if (user.Silo.Length == 0)
		{
			return;
		}

		bool inUse;
		lock (_lock)
		{
			// the review's Minor 5: the same user name on another server is another sign-in
			inUse = _current is { Remembered: true } c && SavedSignIns.SameUserName(c.UserName, user.Username) && IsUrlOf(server, c.JellyfinUrl);
		}

		if (!inUse && Read(user) is { } kept)
		{
			await EndOnSiloAsync(kept, null).ConfigureAwait(false);
		}

		if (inUse)
		{
			lock (_lock)
			{
				_current = _current is { } c ? c with { Remembered = false } : null; // for the run only from now on
			}
		}

		user.Silo = [];
	}

	/// <summary>
	/// The review's Minor 4: a saved sign-in about to be dropped (Sign out, a refused password or token, "Remember me" unticked): the
	/// native sessions saved with every entry of <paramref name="userName"/> on <paramref name="server"/> (with a token only, when
	/// <paramref name="tokenOnly"/>: the entries <see cref="SavedSignIns.ForgetToken"/> drops) are ended on Silo first, as
	/// <see cref="ForgetUserAsync"/> ends one. Never throws; bounded.
	/// </summary>
	public async Task ForgetUsersAsync(SavedServer? server, string? userName, bool tokenOnly = false)
	{
		if (server is null || string.IsNullOrWhiteSpace(userName))
		{
			return;
		}

		foreach (var user in server.Users.Where(x => x.Silo.Length > 0 && SavedSignIns.SameUserName(x.Username, userName) && (!tokenOnly || x.Token.Length > 0)).ToList())
		{
			await ForgetUserAsync(server, user).ConfigureAwait(false);
		}
	}

	// ---- reads ----

	/// <summary>
	/// An authenticated read of Silo's own API as the current session's profile (<c>X-Profile-Id</c>, <c>X-Profile-Token</c>), for
	/// <paramref name="key"/>'s account only: refreshed quietly before it when the access token is about to run out, and once after a
	/// <c>401</c>, then asked again once. Throws <see cref="SiloException"/>: <see cref="SiloFailure.Refused"/> with code
	/// <c>no_session</c> when there is none (or it ended meanwhile).
	/// </summary>
	public async Task<JsonDocument> GetAsync(string key, string pathAndQuery, CancellationToken cancellationToken = default)
	{
		var session = SessionOf(key);
		if (session.AccessExpires - Now() < RefreshAhead && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		var api = CreateApi(session.SiloUrl, BudgetFor(key));
		try
		{
			return await api.GetAsync(pathAndQuery, session.AccessToken, session.ProfileId, session.ProfileToken, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException refused) when (refused.Failure == SiloFailure.Refused && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
			return await api.GetAsync(pathAndQuery, session.AccessToken, session.ProfileId, session.ProfileToken, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>The account's budget (shared with its Jellyfin-layer reads).</summary>
	public SiloBudget Budget(string key) => BudgetFor(key);

	private SiloKept SessionOf(string key)
	{
		lock (_lock)
		{
			return _current is { } c && c.Key == key ? c.Session : throw new SiloException(SiloFailure.Refused, 0, code: "no_session");
		}
	}

	// one refresh at a time: a read that waited for another's uses its new pair (each refresh token is used once)
	private async Task<SiloKept> RefreshAsync(string key, SiloKept used, CancellationToken cancellationToken)
	{
		await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			var now = SessionOf(key);
			if (!SameTokens(now, used))
			{
				return now; // refreshed by another read meanwhile
			}

			SiloSession pair;
			try
			{
				pair = await CreateApi(used.SiloUrl, BudgetFor(key)).RefreshAsync(used.RefreshToken!, cancellationToken).ConfigureAwait(false);
			}
			catch (SiloException ended) when (ended.Failure == SiloFailure.Refused)
			{
				// a refused refresh ends the session (auth-api.md: "only a refused refresh ends the session"): forgotten here, its saved
				// form too; the Jellyfin sign-in goes on as it is
				Current? gone;
				lock (_lock)
				{
					gone = _current is { } c && c.Key == key && SameTokens(c.Session, used) ? c : null;
					if (gone is not null)
					{
						_current = null;
					}
				}

				if (gone is not null)
				{
					ForgetSaved(gone);
					_logger.LogWarning("[silo] Silo refused the native session's refresh ({Code}): it ended; the Jellyfin sign-in goes on", ended.Code ?? ended.Status.ToString(System.Globalization.CultureInfo.InvariantCulture));
					Changed?.Invoke(this, EventArgs.Empty);
				}

				throw new SiloException(SiloFailure.Refused, ended.Status, code: "no_session");
			}

			var refreshed = used.With(pair, Now());
			Current? kept;
			lock (_lock)
			{
				kept = _current is { } c && c.Key == key ? c with { Session = refreshed } : null;
				_current = kept ?? _current;
			}

			if (kept is null)
			{
				throw new SiloException(SiloFailure.Refused, 0, code: "no_session"); // signed out meanwhile: the new pair is let expire
			}

			if (kept.Remembered && SavedUserOf(null, kept.JellyfinUrl, kept.UserName) is { } saved)
			{
				Write(saved.Server, saved.User, refreshed);
			}

			_logger.LogInformation("[silo] the native session was refreshed");
			return refreshed;
		}
		finally
		{
			_refreshing.Release();
		}
	}

	// ---- keeping ----

	// the review's Major 1: the one saved sign-in named exactly so (as SavedSignIns keeps one a name), of that server (else of the
	// servers at that address); never "the first of two names"
	private (SavedServer Server, SavedUser User)? SavedUserOf(SavedServer? server, string jellyfinUrl, string? savedName)
	{
		if (string.IsNullOrWhiteSpace(savedName))
		{
			return null;
		}

		IEnumerable<SavedServer> candidates = server is not null ? [server] : _settings?.Servers.Where(x => IsUrlOf(x, jellyfinUrl)) ?? [];
		foreach (var s in candidates)
		{
			if (s.Users.FirstOrDefault(x => SavedSignIns.CanSignIn(x) && SavedSignIns.SameUserName(x.Username, savedName)) is { } user)
			{
				return (s, user);
			}
		}

		return null;
	}

	/// <summary>
	/// The review's Minor 9: whether the Silo at <paramref name="siloAddress"/> is the server signed in to at <paramref name="jellyfinUrl"/>
	/// (<paramref name="server"/>): its connect-info names that Jellyfin address (or one the saved server is known by), or the server was
	/// added from that very Silo address. Addresses compare by scheme, host and port, case aside.
	/// </summary>
	public static bool IsSameServer(string jellyfinUrl, SavedServer? server, string siloAddress, SiloConnectInfo info)
	{
		if (server is not null && SameAddress(server.SiloUrl, siloAddress))
		{
			return true;
		}

		return info.Enabled && (SameAddress(info.PublicUrl, jellyfinUrl) || server is not null && (SameAddress(info.PublicUrl, server.PublicUrl) || SameAddress(info.PublicUrl, server.LocalUrl)));
	}

	private static bool SameAddress(string? a, string? b) =>
		Uri.TryCreate(a?.Trim(), UriKind.Absolute, out var x) && Uri.TryCreate(b?.Trim(), UriKind.Absolute, out var y)
		&& string.Equals(x.Scheme, y.Scheme, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Host, y.Host, StringComparison.OrdinalIgnoreCase) && x.Port == y.Port
		&& string.Equals(x.AbsolutePath.TrimEnd('/'), y.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

	// ---- the review's Minor 6: whether a server, by sign-in, was asked whether it is Silo (one detail read a sign-in, at most)
	private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _probed = new(StringComparer.Ordinal);

	/// <summary>Whether this sign-in's server (<paramref name="key"/>) was probed for being Silo already (the run's, kept here: Settings pages come and go).</summary>
	public bool Probed(string key) => _probed.ContainsKey(key);

	/// <summary>The probe of this sign-in's server is made (once).</summary>
	public bool MarkProbed(string key) => _probed.TryAdd(key, true);

	private static bool IsUrlOf(SavedServer server, string url) =>
		SameUrl(server.LocalUrl, url) || SameUrl(server.PublicUrl, url);

	private static bool SameUrl(string? a, string? b) =>
		!string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim().TrimEnd('/'), b.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

	private static bool SameTokens(SiloKept a, SiloKept b) => string.Equals(a.AccessToken, b.AccessToken, StringComparison.Ordinal);

	private SiloKept? Read(SavedUser user)
	{
		if (user.Silo.Length == 0)
		{
			return null;
		}

		try
		{
			return JsonSerializer.Deserialize<SiloKept>(Unprotect(user.Silo), s_json) is { AccessToken.Length: > 0, ProfileId.Length: > 0, SiloUrl.Length: > 0 } kept ? kept : null;
		}
		catch (Exception ex) when (ex is JsonException or System.Security.Cryptography.CryptographicException or NotSupportedException or ArgumentException)
		{
			_logger.LogInformation("[silo] a kept native session couldn't be read on this PC ({Error}); it is not used", ex.GetType().Name);
			return null;
		}
	}

	private bool Write(SavedServer server, SavedUser user, SiloKept session)
	{
		try
		{
			user.Silo = Protect(JsonSerializer.Serialize(session, s_json));
			_settings?.SaveServerDetails();
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] the native session couldn't be kept on this PC ({Error}); it is kept for this run", ex.GetType().Name);
			return false;
		}
	}

	private void ForgetSaved(Current gone)
	{
		if (!gone.Remembered || SavedUserOf(null, gone.JellyfinUrl, gone.UserName) is not { } saved || saved.User.Silo.Length == 0)
		{
			return;
		}

		try
		{
			saved.User.Silo = [];
			_settings?.SaveServerDetails();
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] the ended native session couldn't be removed from this PC ({Error})", ex.GetType().Name);
		}
	}

	// logout on Silo, bounded; never throws (a session that can't be ended is left to expire)
	private async Task EndOnSiloAsync(SiloKept session, string? key)
	{
		using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		await CreateApi(session.SiloUrl, key is null ? null : BudgetFor(key)).LogoutAsync(session.AccessToken, bound.Token).ConfigureAwait(false);
	}
}
