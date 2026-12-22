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

	/// <summary>
	/// 1.11 base (B2 on B0's rule): the primary profile's own name, when the session is the primary's (<see cref="ProfileName"/> null),
	/// so a Jellyfin user named <c>account#Main</c> is known to be it (<see cref="SiloLayerUser.ProfileOf"/>). Null for another profile,
	/// or for a session kept before 1.11 (such a primary session matches only the bare account name). Never in the words.
	/// </summary>
	public string? PrimaryName { get; init; }

	/// <summary>
	/// The profile as <see cref="SiloLayerUser"/> takes it: the session's id, its own name (a primary's when kept, else ""), a PIN when the
	/// session holds a PIN proof, and primary when no name is kept.
	/// </summary>
	public SiloProfile AsProfile() => new(ProfileId, ProfileName ?? PrimaryName ?? "", HasPin: ProfileToken is not null, IsPrimary: ProfileName is null);

	/// <summary>
	/// Nixie 1.11 (silo, S1): the account the session is (account/me's id): with the profile, the user Nixie keys this profile's files by
	/// (<see cref="SiloIds.ProfileUser"/>). Null for a session kept by 1.10, until the first native start reads it.
	/// </summary>
	public string? AccountId { get; init; }

	/// <summary>
	/// Nixie 1.11 (silo, S1): the server's own id (<c>system/identity</c>: the same at every address), which keys the catalog's id map
	/// (<see cref="SiloIds"/>); null for a session kept by 1.10, until the first native start reads it.
	/// </summary>
	public string? ServerId { get; init; }

	/// <summary>Nixie 1.11 (silo, S1): when the access token was issued (UTC), for the refresh at about 80% of its life; null for one kept by 1.10.</summary>
	public DateTimeOffset? AccessIssued { get; init; }

	/// <summary>
	/// Nixie 1.11.1 (the review's Minor 1): how many refreshes this sign-in's pair has had (each one rotates it), so which of two saved pairs is
	/// newer is known whatever this PC's clock did meanwhile (<see cref="SiloSessions.IsNewer"/>). 0 for a sign-in's own pair and one kept by 1.11.0.
	/// </summary>
	public long Rotation { get; init; }

	/// <summary>
	/// Nixie 1.11.1: the sign-in this pair comes from (made at the sign-in, kept by every refresh and profile switch): rotations compare only within
	/// one sign-in. Null for one kept by 1.11.0 or earlier. Never shown, nothing secret.
	/// </summary>
	public string? Lineage { get; init; }

	/// <summary>
	/// Nixie 1.11 (silo, S1): whether the access token is due for its refresh at <paramref name="now"/>: 80% of its life gone, or less than
	/// <see cref="SiloSessions.RefreshAhead"/> left (a token kept by 1.10 knows only the second). Never without a refresh token.
	/// </summary>
	public bool RefreshDue(DateTimeOffset now)
	{
		if (RefreshToken is not { Length: > 0 } || AccessExpires == DateTimeOffset.MaxValue)
		{
			return false;
		}

		if (AccessExpires - now < SiloSessions.RefreshAhead)
		{
			return true;
		}

		return AccessIssued is { } issued && AccessExpires > issued && now >= issued + (AccessExpires - issued) * SiloSessions.RefreshAt;
	}

	/// <summary>A new token pair (a refresh): the profile stays.</summary>
	public SiloKept With(SiloSession pair, DateTimeOffset now) => this with
	{
		AccessToken = pair.AccessToken,
		RefreshToken = pair.RefreshToken is { Length: > 0 } refresh ? refresh : RefreshToken,
		AccessExpires = pair.ExpiresIn > 0 ? now.AddSeconds(pair.ExpiresIn) : DateTimeOffset.MaxValue,
		AccessIssued = now,
		Rotation = Rotation + 1, // 1.11.1: newer whatever the clock says
	};

	/// <summary>
	/// Nixie 1.11 (silo, S1): the same session (its tokens: the account's one stored session) acting as another of the account's profiles:
	/// its proof (a PIN profile's), and its name (null: the primary, whose own name goes in <see cref="PrimaryName"/>).
	/// </summary>
	public SiloKept ActingAs(SiloProfile profile, string? profileToken) => this with
	{
		ProfileId = profile.Id,
		ProfileToken = string.IsNullOrEmpty(profileToken) ? null : profileToken,
		ProfileName = profile.IsPrimary ? null : profile.Name,
		PrimaryName = profile.IsPrimary ? profile.Name : null,
	};

	/// <summary>A session from a sign-in's token pair, for <paramref name="profileId"/>.</summary>
	public static SiloKept From(string siloUrl, SiloSession pair, string profileId, string? profileToken, string? profileName, DateTimeOffset now) => new()
	{
		SiloUrl = siloUrl.TrimEnd('/'),
		AccessToken = pair.AccessToken,
		RefreshToken = pair.RefreshToken,
		AccessExpires = pair.ExpiresIn > 0 ? now.AddSeconds(pair.ExpiresIn) : DateTimeOffset.MaxValue,
		AccessIssued = now,
		ProfileId = profileId,
		ProfileToken = string.IsNullOrEmpty(profileToken) ? null : profileToken,
		ProfileName = string.IsNullOrEmpty(profileName) ? null : profileName,
		AccountId = string.IsNullOrEmpty(pair.AccountId) ? null : pair.AccountId,
		Lineage = Guid.NewGuid().ToString("N"), // 1.11.1: this sign-in's, kept by its refreshes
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
public sealed partial class SiloSessions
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
	private sealed record Current(string Key, string JellyfinUrl, SiloKept Session, bool Remembered, string? UserName)
	{
		/// <summary>
		/// Nixie 1.11 (silo, S1): the native sign-in's own session (the app's one session on this server: <see cref="JellyfinUrl"/> is then Silo's
		/// own address, and the key its profile's), not one kept beside a Jellyfin sign-in.
		/// </summary>
		public bool Native { get; init; }
	}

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
	/// <summary>
	/// 1.22: whether nothing secret may be sent by itself to this Silo address now (the app's rule, <c>ServerAddressChoice</c>:
	/// it knows the network). The server is the one the session is of, when the caller has it: a server being removed is
	/// already off the saved list, so looking it up by its address there found nothing and held nothing (the review's Major 1).
	/// Null server: the rule finds it by the address. Null: nothing is held.
	/// </summary>
	public Func<SavedServer?, string, bool>? HeldAt { get; set; }

	internal Func<string, SiloBudget?, SiloApi> CreateApi { get; set; } = (url, budget) => new SiloApi(s_http, url, budget);

	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	/// <summary>The account key's budget (tests give their own).</summary>
	internal Func<string, SiloBudget> BudgetFor { get; set; } = SiloBudget.For;

	/// <summary>The session's kept form, protected (DPAPI with the settings' entropy); tests give their own.</summary>
	internal Func<string, byte[]> Protect { get; set; }

	internal Func<byte[], string> Unprotect { get; set; }

	/// <summary>An access token this close to its end is refreshed before a read, not after its 401.</summary>
	public static readonly TimeSpan RefreshAhead = TimeSpan.FromSeconds(60);

	/// <summary>Nixie 1.11 (silo, S1): the share of an access token's life after which it is refreshed before a read (Moonfin's 80%).</summary>
	public const double RefreshAt = 0.8;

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

	/// <summary>
	/// 1.10 (silo, B2; the review's Major 3): whether the native session of <paramref name="key"/>'s account acts as the profile the Jellyfin
	/// user <paramref name="jellyfinUserName"/> is (jellycompat-api.md: Silo's layer names a profile's user <c>account#profile</c>, or the bare
	/// account name for the profile named after the account): its recommendations and Not interested marks are that user's only then.
	/// True or false; null when there is no native session for the account, or the Jellyfin user's name isn't known yet.
	/// </summary>
	public bool? ActsAs(string key, string? jellyfinUserName)
	{
		SiloKept? session;
		lock (_lock)
		{
			session = _current is { } c && c.Key == key ? c.Session : null;
		}

		return session is null || string.IsNullOrWhiteSpace(jellyfinUserName) ? null : IsProfileOf(session, jellyfinUserName);
	}

	/// <summary>
	/// 1.11 base (B2 on B0's rule): whether a kept session's profile is the one the layer's user <paramref name="jellyfinUserName"/> is, by
	/// B0's own rule (<see cref="SiloLayerUser.ProfileOf"/>, which "Sign in to Silo too" checked before keeping it): <c>account#profile</c>
	/// is the profile so named, the primary one too when its name is kept; a bare account name, the profile named like the account, else the
	/// primary one without a PIN. The account part is B0's to check at the sign-in (account/me), as the session holds no account name.
	/// </summary>
	internal static bool IsProfileOf(SiloKept session, string jellyfinUserName) =>
		SiloLayerUser.ProfileOf([session.AsProfile()], jellyfinUserName) is { } own && own.Id == session.ProfileId;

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
		// 1.22: a kept session at an address that may be another device on this network is not put in use: every later read,
		// its refresh and its events ticket would carry its token there. It stays on this PC, and Settings has the yes
		var held = kept is not null && HeldAt?.Invoke(saved!.Value.Server, kept.SiloUrl) == true ? new KeptHeld(saved.Value.Server, key, jellyfinUrl, userId, savedName, kept.SiloUrl) : null;
		if (held is not null)
		{
			kept = null;
			_logger.LogInformation("[silo] the kept native session of this server and user is not in use: its address is an unencrypted local one, and this is not the network it was saved on");
		}

		Current? before;
		lock (_lock)
		{
			_held = held;
			_chosen = held is null ? _chosen : null;
			before = _current;
			if (before is { } c && c.Key == key && kept is not null && SameTokens(c.Session, kept))
			{
				return; // in use already
			}

			if (kept is null && before is { } same && same.Key == key && (!same.Remembered || SavedSignIns.SameUserName(same.UserName, savedName)))
			{
				return; // this sign-in's own (kept just now, or for the run): nothing saved to replace it with
			}

			_current = kept is null ? null : new Current(key, jellyfinUrl, kept, Remembered: true, saved!.Value.User.Username) { Native = saved.Value.User.Kind == ServerSessionKind.Silo }; // 1.11 (S1)
		}

		if (kept is not null)
		{
			_logger.LogInformation("[silo] the kept native session of this server and user is in use again");
		}

		if (before is { Remembered: false } old && (kept is null || !SameTokens(old.Session, kept)))
		{
			_ = EndOnSiloAsync(old.Session, old.Key); // the run's own, of another sign-in
		}

		if (before is not null || kept is not null || held is not null)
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
				await EndOnSiloAsync(kept, null, server).ConfigureAwait(false);
			}

			user.Silo = [];
		}

		if (current is not null && !ended.Contains(current.Session.AccessToken))
		{
			await EndOnSiloAsync(current.Session, current.Key, server).ConfigureAwait(false);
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
			await EndOnSiloAsync(kept, null, server).ConfigureAwait(false);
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
		if (session.RefreshDue(Now())) // 1.11 (silo, S1): at about 80% of its life, or under a minute left
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		var api = CreateApi(session.SiloUrl, BudgetOf(key));
		try
		{
			var answer = await api.GetAsync(pathAndQuery, session.AccessToken, session.ProfileId, session.ProfileToken, cancellationToken).ConfigureAwait(false);
			if (ChecksProof(pathAndQuery))
			{
				NoteProofTaken(key, session); // 1.22 (the review's Minor 3)
			}

			return answer;
		}
		catch (SiloException locked) when (NoteProofRefusal(key, session, locked))
		{
			throw; // (never entered: the filter only notes a refused profile proof, S1)
		}
		catch (SiloException refused) when (refused.Failure == SiloFailure.Refused && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
			var again = session; // 1.22 (the review's Minor 1): the replay's own 403 for the proof is noted too
			return await NotingAsync(key, again, () => api.GetAsync(pathAndQuery, again.AccessToken, again.ProfileId, again.ProfileToken, cancellationToken), ChecksProof(pathAndQuery)).ConfigureAwait(false);
		}
	}

	/// <summary>
	/// Nixie 1.22 (the review of the PIN prompt): whether Silo checks the profile's proof on that read. The live updates' capabilities
	/// (<see cref="SiloEventsSocket.CapabilitiesPath"/>) take none, so their 200 says nothing about the proof: it lifted a refusal that
	/// was still real, and the PIN was no longer asked for while every page stayed refused.
	/// </summary>
	internal static bool ChecksProof(string pathAndQuery) => !pathAndQuery.StartsWith(SiloEventsSocket.CapabilitiesPath, StringComparison.Ordinal);

	/// <summary>
	/// Nixie 1.10 (B2): an authenticated write with no body (<c>PUT</c>, <c>DELETE</c>) as the current session's profile, for
	/// <paramref name="key"/>'s account only, refreshed as <see cref="GetAsync"/> is. Throws <see cref="SiloException"/>.
	/// </summary>
	public async Task WriteAsync(string key, HttpMethod method, string pathAndQuery, CancellationToken cancellationToken = default)
	{
		var session = SessionOf(key);
		if (session.RefreshDue(Now())) // 1.11 (silo, S1): at about 80% of its life, or under a minute left
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		var api = CreateApi(session.SiloUrl, BudgetOf(key));
		try
		{
			await api.WriteAsync(method, pathAndQuery, session.AccessToken, session.ProfileId, session.ProfileToken, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException locked) when (NoteProofRefusal(key, session, locked))
		{
			throw; // (never entered: the filter only notes a refused profile proof, S1)
		}
		catch (SiloException refused) when (refused.Failure == SiloFailure.Refused && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
			var again = session; // 1.22 (the review's Minor 1)
			await NotingAsync(key, again, async () =>
			{
				await api.WriteAsync(method, pathAndQuery, again.AccessToken, again.ProfileId, again.ProfileToken, cancellationToken).ConfigureAwait(false);
				return true;
			}).ConfigureAwait(false);
		}
	}

	/// <summary>
	/// Nixie 1.10 (B3): an authenticated write of Silo's own API as the current session's profile, for <paramref name="key"/>'s
	/// account only (a manual marker the viewer said yes to). Refreshed as <see cref="GetAsync"/> is: a <c>401</c> was not
	/// carried out, so after a refresh it is asked once more; any other answer is never repeated. Throws <see cref="SiloException"/>.
	/// </summary>
	public async Task<JsonDocument> PutAsync(string key, string path, object body, CancellationToken cancellationToken = default)
	{
		var session = SessionOf(key);
		if (session.RefreshDue(Now())) // 1.11 (silo, S1): at about 80% of its life, or under a minute left
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		var api = CreateApi(session.SiloUrl, BudgetOf(key));
		try
		{
			return await api.PutAsync(path, body, session.AccessToken, session.ProfileId, session.ProfileToken, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException locked) when (NoteProofRefusal(key, session, locked))
		{
			throw; // (never entered: the filter only notes a refused profile proof, S1)
		}
		catch (SiloException refused) when (refused.Failure == SiloFailure.Refused && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
			var again = session; // 1.22 (the review's Minor 1)
			return await NotingAsync(key, again, () => api.PutAsync(path, body, again.AccessToken, again.ProfileId, again.ProfileToken, cancellationToken)).ConfigureAwait(false);
		}
	}

	// ---- 1.21.1 (S1): a PIN profile whose proof Silo no longer takes ----

	/// <summary>Silo's problem code for a read or write as a PIN profile without a proof it takes (a 403).</summary>
	public const string ProofRefusedCode = "profile_verification_required";

	// the profile and the proof Silo refused, by session key: "refused" lasts only while that very profile and proof are in use
	// 1.22: with a number (one per profile and proof refused: what a prompt asked once for is known by it, never by the proof)
	// 1.22 (the review's Minor 3): and whether it is in force: a later request Silo takes with that proof lifts it (the number stays)
	private readonly Dictionary<string, (string? Profile, string? Proof, long Number, bool InForce)> _proofRefused = new(StringComparer.Ordinal);
	private long _proofRefusals;

	/// <summary>Silo said so in as many words: 403 <c>profile_verification_required</c>. Never a network error, a 401 or another 403.</summary>
	public static bool IsProofRefusal(SiloException? ex) => ex is { Status: 403, Code: ProofRefusedCode };

	/// <summary>
	/// 1.21.1 (S1): whether Silo refused the proof the session of <paramref name="key"/> is using now (the proof expired or was revoked, or
	/// a PIN was added to the profile while it was in use). Every page then fails with that answer, and a restart doesn't help (the
	/// resume reads the account, which needs no profile). Nothing is signed out or forgotten for it: "Who's watching" asks for the
	/// PIN of the profile in use (SiloProfilePickerViewModel), and the proof it gets replaces the refused one
	/// (<see cref="SwitchProfileAsync"/>).
	/// </summary>
	public bool ProofRefused(string key)
	{
		lock (_lock)
		{
			return _current is { } c && c.Key == key && _proofRefused.TryGetValue(key, out var refused) && refused.InForce
				&& refused.Profile == c.Session.ProfileId && refused.Proof == c.Session.ProfileToken;
		}
	}

	/// <summary>
	/// Nixie 1.22 (the review of S1, Minor 1): a request sent again after a <c>401</c>'s refresh runs inside a catch block, where the
	/// first try's filter no longer looks: a <c>403</c> for the proof there went unnoted (no words, no prompt). The replay is sent
	/// through here, with the same filter that never catches.
	/// </summary>
	private async Task<T> NotingAsync<T>(string key, SiloKept session, Func<Task<T>> send, bool checksProof = true)
	{
		try
		{
			var answer = await send().ConfigureAwait(false);
			if (checksProof)
			{
				NoteProofTaken(key, session); // 1.22 (the review's Minor 3)
			}

			return answer;
		}
		catch (SiloException locked) when (NoteProofRefusal(key, session, locked))
		{
			throw; // (never entered)
		}
	}

	/// <summary>
	/// Nixie 1.22 (the review of S1, Minor 3): Silo took a request as the profile with this proof: a refusal noted for that very profile
	/// and proof is over (Silo's own state changed back; nothing was entered here). It stayed for the whole run before: the pages'
	/// words went with the next load, but Who's watching kept asking for a PIN nothing needed.
	/// </summary>
	private void NoteProofTaken(string key, SiloKept session)
	{
		lock (_lock)
		{
			if (_proofRefused.TryGetValue(key, out var refused) && refused.InForce && (refused.Profile, refused.Proof) == (session.ProfileId, session.ProfileToken))
			{
				_proofRefused[key] = refused with { InForce = false };
				_logger.LogInformation("[silo] Silo takes the profile's proof again: the PIN is no longer asked for");
			}
		}
	}

	// an exception filter that never catches: it notes an explicit refusal of the proof, and tells the page's words (AnswerTrace)
	private bool NoteProofRefusal(string key, SiloKept session, SiloException ex)
	{
		if (!IsProofRefusal(ex))
		{
			return false;
		}

		bool first;
		lock (_lock)
		{
			var known = _proofRefused.TryGetValue(key, out var before) && (before.Profile, before.Proof) == (session.ProfileId, session.ProfileToken);
			first = !known || !before.InForce;
			if (first)
			{
				// 1.22 (Minor 3): the same profile and proof refused again after Silo took it for a while keeps its number: a prompt the
				// person closed for it doesn't open by itself again
				_proofRefused[key] = (session.ProfileId, session.ProfileToken, known ? before.Number : ++_proofRefusals, true);
			}
		}

		AnswerTrace.Current?.Withhold(AnswerWithheld.ProfileLocked, session.ProfileName ?? session.PrimaryName); // (the name: for the page's words)
		if (first)
		{
			_logger.LogWarning("[silo] Silo asks for the profile's PIN again (403 {Code}): Who's watching takes it; nothing was signed out", ProofRefusedCode);
			TellProofRefused(key); // 1.22: once per profile and proof, however many requests were refused (a Home page fires dozens)
		}

		return false;
	}

	/// <summary>Nixie 1.10 (B3): the household profile the current session of <paramref name="key"/> acts as (its id; no token); null when none.</summary>
	public string? ProfileIdOf(string key)
	{
		lock (_lock)
		{
			return _current is { } c && c.Key == key ? c.Session.ProfileId : null;
		}
	}

	/// <summary>The account's budget (shared with its Jellyfin-layer reads).</summary>
	public SiloBudget Budget(string key) => BudgetOf(key);

	/// <summary>
	/// The review's Minor 7: Silo's quota is the account's, so a native session's budget is its account's, whichever profile acts (a
	/// switch keeps it); a session beside a Jellyfin sign-in keeps the sign-in's (shared with its layer reads), as in 1.10.
	/// </summary>
	private SiloBudget BudgetOf(string key)
	{
		lock (_lock)
		{
			if (_current is { Native: true } c && c.Key == key && c.Session.AccountId is { Length: > 0 } account)
			{
				return BudgetFor(AccountBudgetKey(c.Session.SiloUrl, account));
			}
		}

		return BudgetFor(key);
	}

	/// <summary>The account's budget key on that Silo (nothing readable: the address and the account's id, as every key here is).</summary>
	internal static string AccountBudgetKey(string siloUrl, string accountId) => "silo-account:" + siloUrl.Trim().TrimEnd('/').ToLowerInvariant() + "|" + accountId;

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
		SiloKept now;
		try
		{
			now = SessionOf(key);
		}
		catch
		{
			_refreshing.Release();
			throw;
		}

		if (!SameTokens(now, used))
		{
			_refreshing.Release();
			return now; // refreshed by another read meanwhile
		}

		// 1.11 (silo, S1; the review's Major 1): the refresh runs to its end under its own bound, whatever the caller does: a refresh
		// Silo answered has spent the old refresh token, so its new pair is kept even when the read that asked for it was cancelled (a
		// page left, the start's 10 s); only this caller's wait ends early
		// 1.22 (the review of the PIN prompt): from the session in use NOW, not the caller's copy from before its request: the same
		// tokens, but a PIN entered meanwhile gave it a new proof, and the refresh of an old request's late 401 saved the old one over it
		return await RefreshHeldAsync(key, now).WaitAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Nixie 1.11 (silo, S1): how long a refresh may take, whatever the read that asked for it (its own bound, the review's Major 1).</summary>
	internal TimeSpan RefreshBound { get; set; } = TimeSpan.FromSeconds(30);

	// the refresh itself, with the one-at-a-time hold taken by the caller: it releases the hold when it ends
	private async Task<SiloKept> RefreshHeldAsync(string key, SiloKept used)
	{
		IDisposable? otherWindows = null;
		try
		{
			// the review's Major 4: a kept session's refresh under the lock every window of the app takes, from the newest saved pair
			Current? current;
			lock (_lock)
			{
				current = _current is { } c && c.Key == key ? c : null;
			}

			var keptAt = current is { Remembered: true } ? SavedUserOf(null, current.JellyfinUrl, current.UserName) : null;
			var source = used;
			if (keptAt is { } entry)
			{
				otherWindows = await CrossWindowAsync(used.SiloUrl, current!.UserName).ConfigureAwait(false);
				if (NewerOnDisk(entry.Server, entry.User, used) is { } newer)
				{
					KeepInMemory(entry.User, newer);
					if (!newer.RefreshDue(Now()))
					{
						lock (_lock)
						{
							_current = _current is { } c && c.Key == key ? c with { Session = newer } : _current;
						}

						_logger.LogInformation("[silo] another window refreshed the native session: its new pair is used");
						return newer;
					}

					source = newer;
				}
			}

			using var bound = new CancellationTokenSource(RefreshBound);
			SiloSession pair;
			try
			{
				pair = await CreateApi(used.SiloUrl, BudgetOf(key)).RefreshAsync(source.RefreshToken!, bound.Token).ConfigureAwait(false);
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
					_logger.LogWarning("[silo] Silo refused the native session's refresh ({Code}): it ended{Then}", ended.Code ?? ended.Status.ToString(System.Globalization.CultureInfo.InvariantCulture),
						gone.Native ? "; the pages ask for a sign-in again" : "; the Jellyfin sign-in goes on");
					if (gone.Native)
					{
						SignInState.MarkEnded(); // 1.11 (silo, S1): the native session was the sign-in: every page offers Sign in again
					}

					Changed?.Invoke(this, EventArgs.Empty);
				}

				throw new SiloException(SiloFailure.Refused, ended.Status, code: "no_session");
			}

			var refreshed = source.With(pair, Now());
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
			otherWindows?.Dispose(); // after the save: the other window reads the new pair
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

	// 1.11 (silo, S1): a native sign-in's address is the server's Silo address (a 1.10 server added through Silo keeps its layer's as its own)
	private static bool IsUrlOf(SavedServer server, string url) =>
		SameUrl(server.LocalUrl, url) || SameUrl(server.PublicUrl, url) || SameUrl(server.SiloUrl, url);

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
	private async Task EndOnSiloAsync(SiloKept session, string? key, SavedServer? server = null)
	{
		// 1.22 (the review's M1): not at an address that may be another device on this network (an unencrypted home address,
		// away from its network, before the person's yes): the token would go to that device. Forgotten on this PC all the same
		if (HeldAt?.Invoke(server, session.SiloUrl) == true)
		{
			_logger.LogInformation("[silo] a native session was not ended on Silo: its address is an unencrypted local one, and this is not the network it was saved on");
			return;
		}

		using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		var budget = session.AccountId is { Length: > 0 } account ? BudgetFor(AccountBudgetKey(session.SiloUrl, account)) : key is null ? null : BudgetFor(key);
		await CreateApi(session.SiloUrl, budget).LogoutAsync(session.AccessToken, bound.Token).ConfigureAwait(false);
	}
}
