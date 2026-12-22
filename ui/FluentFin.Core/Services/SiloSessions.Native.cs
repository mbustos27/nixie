using System.Text.Json;
using FluentFin.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.11 (silo, S1): a saved native session read back and checked at a start (<see cref="SiloSessions.ResumeAsync"/>).</summary>
public sealed record SiloResumed(SiloKept Session, SiloAccount Account);

/// <summary>
/// Nixie 1.11 (silo, S1): the native sign-in as the app's one session (docs\SILO-NATIVE.md, its notes for S1). B0's session kept beside a Jellyfin
/// sign-in is unchanged; a native one is the current session itself (<see cref="UseNative"/>), with these rules:
/// <list type="bullet">
/// <item><b>Keyed by profile:</b> the key is the profile's user's (<see cref="HomeCache.FileKey"/> of Silo's address and
/// <see cref="SiloIds.ProfileUser"/>), so the profile's files, budget and reads are its own.</item>
/// <item><b>One stored session per account:</b> the token pair rotates at every refresh, so every profile of the account acts through the
/// same session (<see cref="SwitchProfileAsync"/> changes only the profile and its proof), saved in one entry
/// (<see cref="SavedUser.Silo"/>, <see cref="SavedUser.Kind"/> Silo) with "Remember me".</item>
/// <item><b>Refreshed</b> at about 80% of the token's life, one at a time; a <c>401</c> gets one refresh and one replay; only a <c>401</c>
/// on the refresh itself ends the session (then every page offers Sign in again, <see cref="SignInState"/>).</item>
/// </list>
/// </summary>
public sealed partial class SiloSessions
{
	/// <summary>
	/// A native sign-in to <paramref name="siloUrl"/> as <paramref name="userId"/> (the profile's user) is the current session from now on:
	/// before <c>Initialize</c>, so the sign-in's <see cref="HomeCache.SigningIn"/> finds it in place. <paramref name="remembered"/>: kept on
	/// this PC with the saved entry named <paramref name="savedName"/> (the caller saves it, <see cref="SavedNative"/>); else for the run only.
	/// A session of another sign-in that was for the run only is ended on Silo (nothing could use it again); a remembered one stays kept.
	/// </summary>
	public void UseNative(string siloUrl, Guid userId, SiloKept session, string? savedName, bool remembered)
	{
		ArgumentNullException.ThrowIfNull(session);
		var url = siloUrl.TrimEnd('/');
		var key = HomeCache.FileKey(url, userId);
		Current? before;
		lock (_lock)
		{
			before = _current;
			_current = new Current(key, url, session, remembered, savedName?.Trim()) { Native = true };
		}

		_logger.LogInformation("[silo] the native session is the sign-in ({Where})", remembered ? "kept on this PC" : "for this run");
		if (before is { Remembered: false } old && !SameTokens(old.Session, session))
		{
			_ = EndOnSiloAsync(old.Session, old.Key); // the run's own, of another sign-in
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>The server's own id (<c>system/identity</c>) of <paramref name="key"/>'s native sign-in; null when not known or not native.</summary>
	public string? ServerIdOf(string key)
	{
		lock (_lock)
		{
			return _current is { Native: true } c && c.Key == key ? c.Session.ServerId : null;
		}
	}

	/// <summary>Whether <paramref name="key"/>'s sign-in is a native one now.</summary>
	public bool IsNative(string key)
	{
		lock (_lock)
		{
			return _current is { Native: true } c && c.Key == key;
		}
	}

	/// <summary>
	/// The native sign-in of <paramref name="key"/>: its saved entry's name (the account's), whether it is kept on this PC, and the profile it
	/// acts as (no token); null when <paramref name="key"/>'s sign-in isn't native.
	/// </summary>
	public (string? SavedName, bool Remembered, string ProfileId, string? AccountId, string SiloUrl)? NativeOf(string key)
	{
		lock (_lock)
		{
			return _current is { Native: true } c && c.Key == key ? (c.UserName, c.Remembered, c.Session.ProfileId, c.Session.AccountId, c.Session.SiloUrl) : null;
		}
	}

	/// <summary>
	/// The saved entry of a native sign-in kept with "Remember me": the account's name, <see cref="ServerSessionKind.Silo"/>, and the session
	/// protected as a token is (DPAPI, the settings' entropy). No password and no token (the review's Minor 5): Nixie 1.10.1's start signs
	/// in only with one of those, so it passes the entry by and never sends an empty password (docs\SILO-NATIVE.md, "Going back").
	/// Not added anywhere: the sign-in's bookkeeping saves it.
	/// </summary>
	public SavedUser SavedNative(string userName, SiloKept session) => new()
	{
		Username = userName.Trim(),
		Kind = ServerSessionKind.Silo,
		Silo = Protect(JsonSerializer.Serialize(session, s_json)),
	};

	/// <summary>
	/// A session no saved entry holds any more (one a new sign-in replaced) is ended on Silo: bounded, never throws.
	/// <paramref name="server"/>: the server it was a session of. 1.22 (the review's Major): without it the address rule looked
	/// the server up by the session's address, found none for a server with no Silo address of its own, held nothing, and the
	/// replaced session's token was posted to an unencrypted home address from another network.
	/// </summary>
	public Task EndAsync(SiloKept session, SavedServer? server = null) => EndOnSiloAsync(session, null, server);

	/// <summary>A saved entry's kept native session, read back (null: none, or it can't be read on this PC).</summary>
	public SiloKept? ReadSaved(SavedUser user) => Read(user);

	/// <summary>
	/// A start (or a saved entry picked) with a kept native session: read back, refreshed when due (the new pair saved at once: the old
	/// refresh token is spent), and checked with account/me, which names the account (a session kept by 1.10 had no account id). Throws
	/// <see cref="SiloException"/>: <see cref="SiloFailure.Refused"/> with code <c>no_session</c> when nothing is kept or Silo refused its
	/// refresh (it is forgotten then); anything else as it comes (the session stays for the next try).
	/// </summary>
	public async Task<SiloResumed> ResumeAsync(SavedServer server, SavedUser user, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(server);
		ArgumentNullException.ThrowIfNull(user);
		var kept = Read(user) ?? throw new SiloException(SiloFailure.Refused, 0, code: "no_session");
		var url = server.SiloUrl is { Length: > 0 } address ? address.Trim().TrimEnd('/') : kept.SiloUrl.TrimEnd('/');
		kept = kept with { SiloUrl = url };
		var api = CreateApi(url, kept.AccountId is { Length: > 0 } accountId ? BudgetFor(AccountBudgetKey(url, accountId)) : BudgetFor("silo-sign-in:" + url.ToLowerInvariant()));
		if (kept.RefreshDue(Now()))
		{
			kept = await RefreshSavedAsync(api, server, user, kept, cancellationToken).ConfigureAwait(false);
		}

		SiloAccount account;
		try
		{
			account = await api.AccountAsync(kept.AccessToken, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException refused) when (refused.Failure == SiloFailure.Refused && kept.RefreshToken is { Length: > 0 })
		{
			kept = await RefreshSavedAsync(api, server, user, kept, cancellationToken).ConfigureAwait(false);
			account = await api.AccountAsync(kept.AccessToken, cancellationToken).ConfigureAwait(false); // one replay; a second 401 is not the session's end
		}

		var serverId = kept.ServerId;
		if (serverId is null)
		{
			try
			{
				serverId = await api.IdentityAsync(cancellationToken).ConfigureAwait(false); // public; once, then kept
			}
			catch (SiloException ex) when (ex.Failure != SiloFailure.UpgradeRequired)
			{
				_logger.LogInformation("[silo] the server's identity couldn't be read ({Status}); asked again at the next start", ex.Status);
			}
		}

		if (kept.AccountId != account.Id || kept.ServerId != serverId)
		{
			kept = kept with { AccountId = account.Id, ServerId = serverId };
			Write(server, user, kept); // a session kept by 1.10 knows its account and its server from now on
		}

		return new SiloResumed(kept, account);
	}

	// a saved session's refresh before it is in use: one at a time; refused (401), it is over and forgotten
	private async Task<SiloKept> RefreshSavedAsync(SiloApi api, SavedServer server, SavedUser user, SiloKept kept, CancellationToken cancellationToken)
	{
		await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
		// the review's Major 1: under its own bound to its end (the new pair saved), whatever the start's limit does to this wait
		return await RefreshSavedHeldAsync(api, server, user, kept).WaitAsync(cancellationToken).ConfigureAwait(false);
	}

	// the refresh with the one-at-a-time hold taken by the caller: it releases the hold when it ends
	private async Task<SiloKept> RefreshSavedHeldAsync(SiloApi api, SavedServer server, SavedUser user, SiloKept kept)
	{
		IDisposable? otherWindows = null;
		try
		{
			// the review's Major 4: under the lock every window takes, from the newest saved pair (another window may have refreshed it)
			otherWindows = await CrossWindowAsync(kept.SiloUrl, user.Username).ConfigureAwait(false);
			if (NewerOnDisk(server, user, kept) is { } newer)
			{
				KeepInMemory(user, newer);
				if (!newer.RefreshDue(Now()))
				{
					_logger.LogInformation("[silo] another window refreshed the kept native session: its new pair is used");
					return newer;
				}

				kept = newer;
			}

			using var bound = new CancellationTokenSource(RefreshBound);
			SiloSession pair;
			try
			{
				pair = await api.RefreshAsync(kept.RefreshToken!, bound.Token).ConfigureAwait(false);
			}
			catch (SiloException ended) when (ended.Failure == SiloFailure.Refused)
			{
				_logger.LogWarning("[silo] Silo refused the kept native session's refresh ({Code}): it ended, and is forgotten", ended.Code ?? ended.Status.ToString(System.Globalization.CultureInfo.InvariantCulture));
				user.Silo = [];
				try
				{
					_settings?.SaveServerDetails();
				}
				catch (Exception ex)
				{
					_logger.LogWarning("[silo] the ended native session couldn't be removed from this PC ({Error})", ex.GetType().Name);
				}

				throw new SiloException(SiloFailure.Refused, ended.Status, code: "no_session");
			}

			var refreshed = kept.With(pair, Now());
			Write(server, user, refreshed); // at once: the refresh token it replaces is spent
			_logger.LogInformation("[silo] the kept native session was refreshed");
			return refreshed;
		}
		finally
		{
			otherWindows?.Dispose(); // after the save
			_refreshing.Release();
		}
	}

	/// <summary>
	/// "Who's watching": the native session of <paramref name="key"/> acts as <paramref name="profile"/> from now on, with
	/// <paramref name="profileToken"/> (a PIN profile's proof): the same tokens (no new sign-in), saved in the account's one entry when it is
	/// kept. One at a time with the refreshes (a refresh meanwhile would lose its new pair). The new key, of the profile's user
	/// <paramref name="userId"/>. Throws <see cref="SiloException"/> (<c>no_session</c>) when <paramref name="key"/>'s sign-in isn't native now.
	/// </summary>
	public async Task<string> SwitchProfileAsync(string key, Guid userId, SiloProfile profile, string? profileToken, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(profile);
		await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
		Current switched;
		bool renewed; // 1.22: the same profile with a new proof in place of one Silo refused (Who's watching's PIN box for the profile in use)
		try
		{
			lock (_lock)
			{
				if (_current is not { Native: true } c || c.Key != key)
				{
					throw new SiloException(SiloFailure.Refused, 0, code: "no_session");
				}

				switched = c with { Key = HomeCache.FileKey(c.JellyfinUrl, userId), Session = c.Session.ActingAs(profile, profileToken) };
				renewed = switched.Key == key && switched.Session.ProfileId == c.Session.ProfileId && switched.Session.ProfileToken != c.Session.ProfileToken
					&& _proofRefused.TryGetValue(key, out var refused) && refused.InForce && (refused.Profile, refused.Proof) == (c.Session.ProfileId, c.Session.ProfileToken);
				_current = switched;
			}

			if (switched.Remembered && SavedUserOf(null, switched.JellyfinUrl, switched.UserName) is { } saved)
			{
				Write(saved.Server, saved.User, switched.Session);
			}
		}
		finally
		{
			_refreshing.Release();
		}

		_logger.LogInformation("[silo] the native session acts as another of the account's profiles ({Which})", profile.IsPrimary ? "the primary" : profile.HasPin ? "a PIN profile" : "another");
		Changed?.Invoke(this, EventArgs.Empty);
		if (renewed)
		{
			TellProofRenewed(key);
		}

		return switched.Key;
	}

	/// <summary>
	/// The account's profiles (listProfiles: <c>GET /api/v2/profiles</c>, the account's own route: no profile headers), for "Who's watching".
	/// Refreshed and replayed once as every read is.
	/// </summary>
	public async Task<IReadOnlyList<SiloProfile>> ProfilesAsync(string key, CancellationToken cancellationToken = default)
	{
		using var body = await SendCoreAsync(key, HttpMethod.Get, "/api/v2/profiles", null, asProfile: false, replay: true, cancellationToken).ConfigureAwait(false);
		var list = new List<SiloProfile>();
		if (body.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
		{
			foreach (var item in items.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } profileId)
				{
					list.Add(new SiloProfile(profileId, item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() ?? "" : "",
						item.TryGetProperty("has_pin", out var pin) && pin.ValueKind == JsonValueKind.True, item.TryGetProperty("is_primary", out var primary) && primary.ValueKind == JsonValueKind.True)
					{
						Limits = SiloProfileLimits.Of(item), // 1.11.2
					});
				}
			}
		}

		return list;
	}

	/// <summary>The signed-in account (getCurrentUser: the account's own route, no profile headers), refreshed and replayed once as every read is.</summary>
	public async Task<SiloAccount> AccountAsync(string key, CancellationToken cancellationToken = default)
	{
		using var body = await SendCoreAsync(key, HttpMethod.Get, "/api/v2/account/me", null, asProfile: false, replay: true, cancellationToken).ConfigureAwait(false);
		var root = body.RootElement;
		return new SiloAccount(root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } account ? account : throw new SiloException(SiloFailure.Malformed, 200),
			root.TryGetProperty("username", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() ?? "" : "");
	}

	/// <summary>
	/// A profile's PIN checked with the account's session (verifyProfilePIN). Sent once, never replayed, not even after a refresh: every
	/// check counts toward the lockout (five wrong ones lock the profile for five minutes). A token due for its refresh is refreshed first.
	/// </summary>
	public async Task<SiloPinCheck> CheckPinAsync(string key, string profileId, string pin, CancellationToken cancellationToken = default)
	{
		var session = SessionOf(key);
		if (session.RefreshDue(Now()))
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		return await CreateApi(session.SiloUrl, BudgetOf(key)).CheckPinAsync(session.AccessToken, profileId, pin, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Approves another device's sign-in code (approveDeviceLogin) with the account's session: an approval is a decision, sent once (a
	/// <c>401</c> is refreshed and replayed: it was not carried out).
	/// </summary>
	public async Task ApproveDeviceAsync(string key, string code, CancellationToken cancellationToken = default)
	{
		using var _ = await SendCoreAsync(key, HttpMethod.Post, "/api/v2/auth/device/approve", new { code }, asProfile: false, replay: true, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// The 1.11 streams' one way to Silo's own API: an authenticated request of <paramref name="key"/>'s session (any method, an optional JSON
	/// <paramref name="body"/>), as its profile (<c>X-Profile-Id</c>, and <c>X-Profile-Token</c> for a PIN profile). Refreshed at about 80% of
	/// the token's life; a <c>401</c> gets one refresh and one replay (a request answered 401 was not carried out, so a write is never done
	/// twice). The answer's JSON object, to dispose. Throws <see cref="SiloException"/> (<c>no_session</c> when there is no session).
	/// </summary>
	public Task<JsonDocument> SendAsync(string key, HttpMethod method, string pathAndQuery, object? body = null, CancellationToken cancellationToken = default) =>
		SendCoreAsync(key, method, pathAndQuery, body, asProfile: true, replay: true, cancellationToken);

	private async Task<JsonDocument> SendCoreAsync(string key, HttpMethod method, string pathAndQuery, object? body, bool asProfile, bool replay, CancellationToken cancellationToken)
	{
		var session = SessionOf(key);
		if (session.RefreshDue(Now()))
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		// 1.11 (S5's rule, kept here by S10: one SendAsync): Silo's quota leaves /playback out (start, replan, progress every 5 s, stop), so
		// those neither count against the account's budget nor wait out its pauses (a progress held past 45 s would end the play)
		var api = CreateApi(session.SiloUrl, IsPlaybackRoute(pathAndQuery) ? null : BudgetOf(key));
		try
		{
			var answer = await api.SendJsonAsync(method, pathAndQuery, body, session.AccessToken, asProfile ? session.ProfileId : null, asProfile ? session.ProfileToken : null, cancellationToken).ConfigureAwait(false);
			if (asProfile)
			{
				NoteProofTaken(key, session); // 1.22 (the review's Minor 3)
			}

			return answer;
		}
		catch (SiloException locked) when (asProfile && NoteProofRefusal(key, session, locked))
		{
			throw; // (never entered: the filter only notes a refused profile proof, S1)
		}
		catch (SiloException refused) when (replay && refused.Failure == SiloFailure.Refused && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
			var again = session;
			if (!asProfile)
			{
				return await api.SendJsonAsync(method, pathAndQuery, body, again.AccessToken, null, null, cancellationToken).ConfigureAwait(false);
			}

			// 1.22 (the review's Minor 1): the replay's own 403 for the proof is noted too
			return await NotingAsync(key, again, () => api.SendJsonAsync(method, pathAndQuery, body, again.AccessToken, again.ProfileId, again.ProfileToken, cancellationToken)).ConfigureAwait(false);
		}
	}
}
