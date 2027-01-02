using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S1): <see cref="SiloClient"/>'s session: the native sign-in made the app's session (<see cref="Initialize"/>), its end
/// (<see cref="Logout"/>, <see cref="LeaveSession"/>), the user it is (the profile's), playback preferences kept on this PC, and another
/// device's code approved with it. And the other streams' one way to Silo's own API: <see cref="SendAsync"/> (and <see cref="GetJsonAsync"/>),
/// as the signed-in profile, refreshed and replayed by <see cref="SiloSessions"/>.
/// </summary>
public sealed partial class SiloClient
{
	private readonly SiloSessions? _sessions;
	private readonly HomeCache? _homeCache;
	private readonly string? _preferencesFolder;
	private readonly string? _idsFolder;

	/// <summary>The app's constructor (dependency injection takes the one with the most it can give).</summary>
	public SiloClient(SiloSessions sessions, HomeCache homeCache, KnownFolders folders, Settings.ISettings settings, ILogger<SiloClient>? logger = null)
		: this(sessions, homeCache, folders.ApplicationData, logger)
	{
		RewatchSettings = settings; // 1.25.3
	}

	/// <summary>Tests: a client with its own sessions and cache, its files (preferences, the catalog's id maps) under <paramref name="dataFolder"/>.</summary>
	internal SiloClient(SiloSessions? sessions, HomeCache? homeCache, string? dataFolder, ILogger<SiloClient>? logger = null)
		: this(logger)
	{
		_sessions = sessions;
		_homeCache = homeCache;
		_preferencesFolder = dataFolder is null ? null : Path.Combine(dataFolder, "SiloPreferences");
		_idsFolder = dataFolder is null ? null : SiloIds.FolderIn(dataFolder);
		if (sessions is not null)
		{
			// Nixie 1.22: the profile's PIN was entered again: the stops its refused proof kept from Silo are sent again, with the new proof
			// (the plays are this session's own: a renewal keeps the session, the profile and the key)
			// (the review of the PIN prompt: the stop is the one sender of a held place; what Silo took of it is told to RecentPlays)
			sessions.ResendHeldStops = async () => Plays is { } plays ? await plays.StopUnsentAsync().ConfigureAwait(false) : [];
			sessions.ProofRenewed += OnProofRenewed; // 1.23.10 (the review's Minor 2): a collections list refused for the PIN is asked again
		}

		if (homeCache is not null)
		{
			// another sign-in (a Jellyfin server, another Silo, Switch user's next one): this one's catalog goes (S2's EndCatalog)
			homeCache.SigningIn += (url, user) =>
			{
				if (BaseUrl.Length == 0 || HomeCache.FileKey(url, user) != SessionKey)
				{
					EndCatalog();
					_ = EndPlaybackAsync(); // 1.11 (S10): and its plays (let go, and stopped while the session may still take it)
				}
			};
		}
	}

	/// <summary>Tests: the catalog's pictures stay out of <see cref="ServerImages.Silo"/> (static) when false.</summary>
	internal bool UsePictures { get; set; } = true;

	/// <summary>
	/// The native session begins S2's catalog (<see cref="BeginCatalog"/>): its reads as this profile through <see cref="SiloSessions"/>
	/// (refreshed and replayed there), the account's budget, and the server's id map (<see cref="SiloIds"/>, keyed by Silo's own server id;
	/// the saved server's id until the first start reads it). No session: whatever catalog there was ends.
	/// </summary>
	private void BeginNativeCatalog(string? serverId)
	{
		var key = SessionKey;
		if (_sessions is not { } sessions || !sessions.IsNative(key) || _idsFolder is null)
		{
			EndCatalog();
			_ = EndPlaybackAsync(); // 1.11 (S10)
			return;
		}

		var serverKey = sessions.ServerIdOf(key) is { Length: > 0 } identity ? identity
			: !string.IsNullOrWhiteSpace(serverId) ? serverId
			: Uri.TryCreate(BaseUrl, UriKind.Absolute, out var address) ? address.Authority
			: BaseUrl;
		BeginCatalog((path, ct) => sessions.GetAsync(key, path, ct), sessions.Budget(key), new SiloIds(_idsFolder, serverKey, _logger), UsePictures);
		// 1.11 (S10, S5's HANDOFF): and S5's playback, one SiloPlays for this session: its requests as this profile, its items' content ids
		// from the catalog's id map just begun
		BeginPlayback(new SiloSessionTransport(sessions, () => key));
	}

	/// <summary>The native sign-in's key: its server's address and the profile's user (<see cref="HomeCache.FileKey"/>), as every per-user file has it.</summary>
	internal string SessionKey => HomeCache.FileKey(BaseUrl, UserId);

	/// <summary>
	/// Nixie 1.22: Silo asks for the signed-in profile's PIN again (the refusal in force, <see cref="SiloSessions.ProofRefusalOf"/>): the
	/// player's words say so in place of "the server refused"; null when it doesn't.
	/// </summary>
	public SiloProofRefusal? PinNeeded => _sessions?.ProofRefusalOf(SessionKey);

	/// <summary>The kept native sessions (the app's own; null only in tests that give none).</summary>
	internal SiloSessions Sessions => _sessions ?? throw new SiloException(SiloFailure.Refused, 0, code: "no_session");

	/// <summary>
	/// An authenticated request of Silo's own API as the signed-in profile (<see cref="SiloSessions.SendAsync"/>): any method, an optional
	/// JSON body; refreshed at about 80% of the token's life, a <c>401</c> refreshed and replayed once. The answer's JSON object, to dispose.
	/// Throws <see cref="SiloException"/>: <c>no_session</c> once the sign-in is over, <see cref="SiloFailure.UpgradeRequired"/> for
	/// "update Nixie" (<see cref="SiloContract.UpdateNixieSignedIn"/>).
	/// </summary>
	internal async Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body = null, CancellationToken cancellationToken = default)
	{
		if (_sessions is not { } sessions)
		{
			throw new SiloException(SiloFailure.Refused, 0, code: "no_session"); // in the task: a faulted task, never a throw at the call
		}

		try
		{
			return await sessions.SendAsync(SessionKey, method, pathAndQuery, body, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException refused) when (SiloUpgrade.Notice(refused))
		{
			throw; // S2's signal raised: the shell says "update Nixie"
		}
	}

	/// <summary>A read of Silo's own API as the signed-in profile (<see cref="SendAsync"/> with GET).</summary>
	internal Task<JsonDocument> GetJsonAsync(string pathAndQuery, CancellationToken cancellationToken = default) =>
		SendAsync(HttpMethod.Get, pathAndQuery, null, cancellationToken);

	/// <summary>
	/// The native sign-in is the app's session from now on: the auth service made its session current first
	/// (<see cref="SiloSessions.UseNative"/>), keyed by <paramref name="baseUrl"/> (Silo's own address) and the profile's user. Sets what the
	/// pages read of a sign-in (<see cref="SessionInfo"/>), with no token in it (the Silo token stays in <see cref="SiloSessions"/>: the
	/// backend never holds one, B3's rule), and tells the Home cache whose sign-in it is (its saved entry's name), so the user's files are found.
	/// </summary>
	public Task Initialize(string baseUrl, AuthenticationResult authResult)
	{
		ArgumentNullException.ThrowIfNull(authResult);
		ArgumentNullException.ThrowIfNull(authResult.User);
		ArgumentNullException.ThrowIfNull(authResult.User.Id);
		BaseUrl = baseUrl;
		UserId = authResult.User.Id.Value;
		BeginNativeCatalog(authResult.ServerId); // S2's catalog, for this profile (a new sign-in, a restored one, a profile switch)

		SessionInfo.CurrentUser = authResult.User;
		SessionInfo.BaseUrl = baseUrl;
		SessionInfo.ServerId = authResult.ServerId;
		SessionInfo.AccessToken = ""; // never a Silo token: the bridge's connect sends none on Silo (docs\BRIDGE.md §7)
		SessionInfo.SessionId = "";
		SessionInfo.GroupId = null; // 1.20.1: a Jellyfin SyncPlay group left behind sent every Play to a group Silo doesn't have: nothing played
		SessionInfo.Plugins = []; // no Jellyfin plugins on Silo
		SessionInfo.ClientName = AppIdentity.ClientName;
		SessionInfo.ClientVersion = AppVersion.Current;
		SessionInfo.DeviceName = Environment.MachineName;
		SessionInfo.DeviceId = InstallDeviceId.Current;

		// the login the user's files were saved for: the saved entry's name (the account's, or a 1.10 entry's layer name), not the profile's
		var saved = _sessions?.NativeOf(SessionKey)?.SavedName;
		_homeCache?.SignedIn(baseUrl, UserId, authResult.ServerId, saved ?? authResult.User.Name);
		ServerKind.Forget(baseUrl);
		RetryAfterHeader.Forget();
		SignInState.SignedIn();
		_logger.LogInformation("[silo] the native client is in use for this sign-in ({Kept})", _sessions?.IsNative(SessionKey) == true ? "its session in place" : "no session yet");
		_ = BeginProfileSettingsAsync(); // 1.21: the playback settings in force (they waited for Settings to be opened), then Silo's own
		return Task.CompletedTask;
	}

	/// <summary>
	/// Sign out (and Switch user from a sign-in that wasn't kept): the user's saved Home goes (their watch history doesn't outlive the
	/// session), and the native session is ended on Silo and forgotten, when the title bar hasn't already. Never throws.
	/// </summary>
	public async Task Logout()
	{
		EndCatalog(); // S2's: the id map saved, nothing of the catalog kept
		await EndPlaybackAsync(); // 1.11 (S10): S5's plays let go (the title bar stopped any open one while the session was good)
		if (_homeCache is not null)
		{
			await _homeCache.Forget(BaseUrl, UserId);
		}

		if (_sessions is not null)
		{
			await _sessions.SignOutAsync(); // nothing when the title bar ended it first
		}
	}

	/// <summary>Switch user from a kept native sign-in: the session stays kept on this PC and alive on Silo, for switching back.</summary>
	public void LeaveSession()
	{
		EndCatalog(); // the review's Minor 9: nothing of this sign-in's catalog stays for the next one
		_ = EndPlaybackAsync(); // 1.11 (S10): nor its plays (the title bar stopped any open one first)
		_logger.LogInformation("[silo] Switch user: the native session is kept for the saved sign-in");
	}

	/// <summary>
	/// The signed-in profile as the pages know a user (the sign-in's <see cref="UserDto"/>), asked of Silo first (account/me: a session that
	/// ended shows here, as a Jellyfin server's 401 does), with the playback preferences in force from what this PC keeps (<see cref="KeptProfileSettings"/>). Null
	/// when Silo can't be asked.
	/// </summary>
	public async Task<UserDto?> GetCurrentUser()
	{
		if (SessionInfo.CurrentUser is not { Id: { } id } me || id != UserId)
		{
			return null;
		}

		try
		{
			await Sessions.AccountAsync(SessionKey);
		}
		catch (SiloException ex)
		{
			SiloUpgrade.Notice(ex); // "update Nixie" in the shell when that's why
			_logger.LogInformation("[silo] the signed-in account couldn't be read ({Failure} {Status})", ex.Failure, ex.Status);
			return null;
		}

		return new UserDto
		{
			Id = me.Id,
			Name = me.Name,
			ServerId = me.ServerId,
			Policy = me.Policy,
			Configuration = (KeptProfileSettings(copyIsFresh: false) ?? SiloProfileSettings.Resolve(SiloKeptSettings.None, null)).ToConfiguration(),
		};
	}

	/// <summary>
	/// The playback preferences (Settings > Playback) of the signed-in profile, what differs from those in force kept for this PC only (Silo
	/// isn't told: <see cref="ISiloProfileSettings.SaveProfileSettingsAsync"/>). False when they couldn't be written.
	/// </summary>
	public async Task<bool> SaveUserConfiguration(Guid userId, UserConfiguration configuration)
	{
		ArgumentNullException.ThrowIfNull(configuration);
		if (userId != UserId || _preferencesFolder is null)
		{
			return false;
		}

		// 1.21: as this PC's own choices, over the Silo profile's (SiloProfileSettings.Resolve): only what differs from what is in force
		return KeptProfileSettings(copyIsFresh: false) is { } now && await KeepOnThisPcAsync(SessionKey, now.Changed(new SiloProfileValues(configuration.AudioLanguagePreference ?? "",
			configuration.SubtitleLanguagePreference ?? "", configuration.SubtitleMode ?? now.Values.SubtitleMode, configuration.EnableNextEpisodeAutoPlay ?? now.Values.NextEpisode)), SiloProfileValues.None);
	}

	/// <summary>Settings > Quick Connect: another device's code approved with this sign-in (<see cref="ApproveQuickConnect"/>).</summary>
	public async Task<bool> Authenticate(string code) => await ApproveQuickConnect(code) == QuickConnectApproval.Approved;

	/// <summary>
	/// Another device's sign-in code, approved with this sign-in: Silo's own device code ("ABCD-1234", approveDeviceLogin) for the account.
	/// Sent once. On a native session Nixie never contacts Silo's Jellyfin layer, so a Jellyfin-compatible app's Quick Connect code
	/// (approve-handoff, a call whose only use is the layer) isn't approved here: it is a code Silo has no device waiting with. A code nobody
	/// is waiting with is <see cref="QuickConnectApproval.NoSuchCode"/>; one this sign-in may not approve (an API key, a temporary session)
	/// is <see cref="QuickConnectApproval.Disabled"/>.
	/// </summary>
	public async Task<QuickConnectApproval> ApproveQuickConnect(string code)
	{
		var typed = (code ?? "").Trim();
		var bare = new string([.. typed.Where(char.IsLetterOrDigit)]);
		if (bare.Length == 0)
		{
			return QuickConnectApproval.NoSuchCode;
		}

		try
		{
			await Sessions.ApproveDeviceAsync(SessionKey, typed);

			_logger.LogInformation("[silo] another device's code was approved");
			return QuickConnectApproval.Approved;
		}
		catch (SiloException ex) when (ex.Status is 404 or 409 or 410 or 422)
		{
			_logger.LogInformation("[silo] no sign-in is waiting with that code ({Status})", ex.Status);
			return QuickConnectApproval.NoSuchCode;
		}
		catch (SiloException ex) when (ex.Status == 403)
		{
			_logger.LogInformation("[silo] this sign-in may not approve codes ({Code})", ex.Code ?? "403");
			return QuickConnectApproval.Disabled;
		}
		catch (SiloException ex)
		{
			_logger.LogWarning("[silo] approving the code failed ({Failure} {Status})", ex.Failure, ex.Status);
			return QuickConnectApproval.Failed;
		}
	}
}
