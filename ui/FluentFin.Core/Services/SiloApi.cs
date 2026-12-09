using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Services;

/// <summary>What went wrong talking to Silo's own API (<see cref="SiloApi"/>), for the words that say it.</summary>
public enum SiloFailure
{
	/// <summary>No answer, or not Silo's JSON.</summary>
	Unreachable,

	/// <summary>401: a wrong name or password (or a session Silo no longer knows).</summary>
	Refused,

	/// <summary>429 or 503: a pause was asked for (<see cref="SiloException.RetryAfter"/>).</summary>
	Busy,

	/// <summary>Any other refusal.</summary>
	Other,

	/// <summary>An answer that is not what the contract says (not JSON, cut short, the wrong shape).</summary>
	Malformed,

	/// <summary>
	/// Nixie 1.11 (silo, S1): 426, or 410 <c>client_upgrade_required</c>: this Nixie is too old for the server; the words say "update Nixie"
	/// (<see cref="SiloContract.UpdateNixie"/>).
	/// </summary>
	UpgradeRequired,
}

public sealed class SiloException(SiloFailure failure, int status = 0, TimeSpan? retryAfter = null, Exception? inner = null, string? code = null)
	: Exception($"Silo's API answered {status} ({failure}{(code is null ? "" : ", " + code)})", inner)
{
	public SiloFailure Failure { get; } = failure;

	public int Status { get; } = status;

	public TimeSpan? RetryAfter { get; } = retryAfter;

	/// <summary>
	/// Nixie 1.10 (B0): the problem's identifier (auth-api.md: the last segment of its <c>type</c>, or the <c>code</c> member):
	/// <c>token_refresh_required</c>, <c>session_expired</c>, <c>password_change_required</c>...; null when the answer named none.
	/// </summary>
	public string? Code { get; } = code;
}

public sealed record SiloSystemInfo(string ServerVersion, int ApiMajor)
{
	/// <summary>Nixie 1.11 (silo, S1): the SHA-256 of the contract the server serves (diagnostic only: compared and logged, never a feature test).</summary>
	public string? ContractDigest { get; init; }

	/// <summary>Nixie 1.11 (silo, S1): the server answered <c>client_upgrade_required</c> (410 or 426): Silo, but too new for this Nixie.</summary>
	public bool UpgradeRequired { get; init; }
}

/// <summary>
/// A native sign-in's token pair (login, device-code collection, refreshSession). 1.10 (B0): the refresh token and how long the access
/// token lives are kept too: the session is kept and refreshed quietly (<see cref="SiloSessions"/>).
/// </summary>
public sealed record SiloSession(string AccessToken, string? RefreshToken = null, int ExpiresIn = 0)
{
	/// <summary>Nixie 1.11 (silo, S1): the account the tokens authenticate (the token pair's <c>user.id</c>); null when the answer named none (a refresh).</summary>
	public string? AccountId { get; init; }

	/// <summary>Nixie 1.11 (silo, S1): that account's login name (<c>user.username</c>); null when not named.</summary>
	public string? AccountName { get; init; }

	/// <summary>Never the tokens: a session's record in a log or a message says only whether it has a refresh token.</summary>
	public override string ToString() => $"SiloSession {{ refresh: {RefreshToken is { Length: > 0 }}, expires_in: {ExpiresIn} }}";
}

public sealed record SiloProfile(string Id, string Name, bool HasPin, bool IsPrimary)
{
	/// <summary>Nixie 1.11.2: the profile's age limits as listProfiles gave them; null when not read.</summary>
	public SiloProfileLimits? Limits { get; init; }
}

public sealed record SiloDeviceStart(string DeviceCode, string UserCode, string VerificationUri, string? VerificationUriComplete, int ExpiresIn, int Interval);

/// <summary>A device-code poll: <c>Status</c> is pending, approved, denied, consumed, canceled or expired; the token is set when it carries the session.</summary>
public sealed record SiloDevicePoll(string Status, int PollAfter, string? AccessToken, string? ProfileId, string? ProfileToken, string? RefreshToken = null, int ExpiresIn = 0)
{
	/// <summary>Nixie 1.11 (silo, S1): the account of the approved session (<c>tokens.user</c>); null when not named.</summary>
	public string? AccountId { get; init; }

	/// <summary>Nixie 1.11 (silo, S1): that account's login name.</summary>
	public string? AccountName { get; init; }

	/// <summary>1.10 (B0): never the tokens.</summary>
	public override string ToString() => $"SiloDevicePoll {{ status: {Status}, session: {AccessToken is { Length: > 0 }} }}";
}

public sealed record SiloConnectInfo(bool Enabled, string PublicUrl, bool PasswordLoginAvailable)
{
	/// <summary>
	/// 1.10 (silo, B2's review of B0): the account's username at the server's directory (LDAP), when a Jellyfin client's password sign-in
	/// goes there (<c>account.directory_username</c>): the account part of the layer's user name can be it.
	/// </summary>
	public string? DirectoryUsername { get; init; }
}

/// <summary>
/// Nixie 1.9.1 (silo, step 2a): Silo's own API (<c>/api/v2</c>), the few routes a sign-in and a handoff to its Jellyfin-compatible layer
/// need (briefs/silo: auth-api.md, device-login.md; the OpenAPI's operation ids named per method). Built from those docs. A password
/// is only ever the body of <see cref="LoginAsync"/>: it is never kept, logged or put in a message; the tokens live as long as the
/// handoff. Never throws anything but <see cref="SiloException"/> (or cancellation).
/// </summary>
public sealed partial class SiloApi(HttpClient http, string baseAddress, SiloBudget? budget = null)
{
	private readonly string _base = baseAddress.TrimEnd('/');

	/// <summary>Silo's own address this talks to (no trailing slash).</summary>
	public string BaseAddress => _base;

	/// <summary>
	/// Nixie 1.10 (B0): the account's one request budget (<see cref="SiloBudget"/>): each request waits out a pause the server asked
	/// for on either side (a native or a Jellyfin-layer 429 or 503), and a native one it asks for holds the Jellyfin side's reads too.
	/// </summary>
	public SiloBudget? Budget { get; } = budget;

	private static readonly JsonSerializerOptions s_json = new() { PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	/// <summary>
	/// The one request that recognises Silo's own address: <c>GET /api/v2/system/info</c> answers JSON with <c>api_major</c> and
	/// <c>server_version</c> (getSystemInfo). Null for anything else (a real Jellyfin answers 404). Throws only the cancellation of
	/// <paramref name="ct"/>. 1.11 (silo, S1; the owner's b1 test): every outcome is one line of <paramref name="log"/>: the status, not
	/// JSON, not Silo's shape, timed out, no answer, or Silo (never a body, a token or an address).
	/// </summary>
	public async Task<SiloSystemInfo?> DetectAsync(CancellationToken ct = default, Microsoft.Extensions.Logging.ILogger? log = null)
	{
		void Say(string outcome) => Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(log ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
			"[silo] Silo's own address check (system/info): {Outcome}", outcome);
		var moved = "";
		try
		{
			var asked = new Uri(_base + "/api/v2/system/info");
			var response = await http.GetAsync(asked, ct);
			try
			{
				var status = (int)response.StatusCode;
				// 1.11 (silo, S1; the review of b2): one redirect is followed, to the same host only (http to https, never https to http)
				if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
				{
					var next = location.IsAbsoluteUri ? location : new Uri(asked, location);
					if (!IsSameHostUpgrade(asked, next))
					{
						Say($"status {status}, redirected to another host or to plain http (not followed)");
						return null;
					}

					response.Dispose();
					response = await http.GetAsync(next, ct);
					status = (int)response.StatusCode;
					moved = ", redirected";
					const string Route = "/api/v2/system/info";
					RedirectedTo = next.AbsolutePath.EndsWith(Route, StringComparison.Ordinal)
						? next.GetLeftPart(UriPartial.Authority) + next.AbsolutePath[..^Route.Length].TrimEnd('/')
						: null;
				}

				if (status is 410 or 426 && await IsUpgradeRequired(response, ct))
				{
					Say($"Silo, asking for a newer Nixie (status {status}{moved})");
					return new SiloSystemInfo("", 0) { UpgradeRequired = true }; // 1.11 (silo, S1): Silo, but this Nixie is too old for it
				}

				if (!response.IsSuccessStatusCode)
				{
					Say($"status {status}{moved}");
					return null;
				}

				// the review of b2: Silo's shape is Silo's whatever the content type says (a proxy may label JSON text/plain)
				var json = response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true;
				await response.Content.LoadIntoBufferAsync(64 * 1024, ct); // system/info is small: a bigger body is no answer of Silo's
				var text = await response.Content.ReadAsStringAsync(ct);
				JsonDocument doc;
				try
				{
					doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "null" : text);
				}
				catch (JsonException)
				{
					Say($"status {status}{moved}, not JSON");
					return null;
				}

				using (doc)
				{
					var info = InfoOf(doc.RootElement);
					Say(info is null ? $"status {status}{moved}, not Silo's shape" : $"Silo (api_major {info.ApiMajor}{moved}{(json ? "" : ", not labelled JSON")})");
					return info;
				}
			}
			finally
			{
				response.Dispose();
			}
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			Say("timed out");
			throw;
		}
		catch (JsonException)
		{
			Say("not JSON");
			return null;
		}
		catch (TaskCanceledException)
		{
			Say("timed out"); // the client's own timeout
			return null;
		}
		catch (HttpRequestException ex)
		{
			Say($"no answer ({ex.HttpRequestError})");
			return null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Say($"no answer ({ex.GetType().Name})");
			return null;
		}
	}

	/// <summary>
	/// 1.11 (silo, S1; the review of b2): where Silo's own address answered after the check's one redirect (its base: the redirect's
	/// scheme, host and port, and any path before /api/v2); null when the check wasn't redirected there.
	/// </summary>
	public string? RedirectedTo { get; private set; }

	// a redirect the check follows: the same host, and http to https or the same scheme (never https to http)
	internal static bool IsSameHostUpgrade(Uri from, Uri to) =>
		string.Equals(from.Host, to.Host, StringComparison.OrdinalIgnoreCase) && to.UserInfo.Length == 0
		&& (string.Equals(from.Scheme, to.Scheme, StringComparison.OrdinalIgnoreCase) || from.Scheme == Uri.UriSchemeHttp && to.Scheme == Uri.UriSchemeHttps);

	/// <summary>login: <c>POST /api/v2/auth/login</c> with the name and password; the access token.</summary>
	public async Task<SiloSession> LoginAsync(string username, string password, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, "/api/v2/auth/login", token: null, content: new { username, password }, ct: ct);
		return Pair(body.RootElement);
	}

	/// <summary>
	/// Nixie 1.10 (B0) refreshSession: <c>POST /api/v2/auth/refresh</c> with the refresh token; the new pair (each refresh token is used
	/// once). A 401 (<c>session_expired</c>) is the session's end; a 503 keeps it (auth-api.md "When the server cannot check a session").
	/// Never repeated by itself: a refresh answered but not received has spent its token.
	/// </summary>
	public async Task<SiloSession> RefreshAsync(string refreshToken, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, "/api/v2/auth/refresh", token: null, content: new { refresh_token = refreshToken }, ct: ct);
		return Pair(body.RootElement);
	}

	private static SiloSession Pair(JsonElement root) =>
		new(Text(root, "access_token") ?? throw new SiloException(SiloFailure.Malformed, 200), Text(root, "refresh_token"), Number(root, "expires_in") ?? 0)
		{
			AccountId = Account(root) is { ValueKind: JsonValueKind.Object } user ? Text(user, "id") : null, // 1.11 (silo, S1): the TokenPair's user
			AccountName = Account(root) is { ValueKind: JsonValueKind.Object } named ? Text(named, "username") : null,
		};

	private static JsonElement Account(JsonElement root) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty("user", out var user) ? user : default;

	/// <summary>
	/// Nixie 1.10 (B1): an authenticated read of Silo's own API (<paramref name="pathAndQuery"/> under the base address, <c>/api/v2/...</c>),
	/// as the profile (<c>X-Profile-Id</c>, and <c>X-Profile-Token</c> for a PIN profile). The answer's JSON object, to dispose.
	/// </summary>
	public Task<JsonDocument> GetAsync(string pathAndQuery, string token, string? profileId, string? profileToken, CancellationToken ct = default) =>
		SendAsync(HttpMethod.Get, pathAndQuery, token, profileId: profileId, profileToken: profileToken, ct: ct);

	/// <summary>
	/// Nixie 1.10 (B2): an authenticated write of Silo's own API with no body (<c>PUT</c> or <c>DELETE</c>: markNotInterested,
	/// unmarkNotInterested), as the profile. Silo's answer (204) is not read.
	/// </summary>
	public async Task WriteAsync(HttpMethod method, string pathAndQuery, string token, string? profileId, string? profileToken, CancellationToken ct = default)
	{
		using var _ = await SendAsync(method, pathAndQuery, token, profileId: profileId, profileToken: profileToken, ct: ct);
	}

	/// <summary>
	/// Nixie 1.10 (B3): an authenticated write of Silo's own API (setFileMarkers: <c>PUT /api/v2/markers/files/{id}</c>), as the
	/// profile, with <paramref name="body"/> as its JSON. Never repeated by itself (the contract marks it <c>non_retryable</c>).
	/// </summary>
	public Task<JsonDocument> PutAsync(string path, object body, string token, string? profileId, string? profileToken, CancellationToken ct = default) =>
		SendAsync(HttpMethod.Put, path, token, content: body, profileId: profileId, profileToken: profileToken, ct: ct);

	/// <summary>startDeviceLogin: <c>POST /api/v2/auth/device/start</c>; the code to show and the link to open.</summary>
	public async Task<SiloDeviceStart> StartDeviceAsync(CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, "/api/v2/auth/device/start", token: null,
			content: new { device_name = Environment.MachineName }, ct: ct);
		var root = body.RootElement;
		return new SiloDeviceStart(Text(root, "device_code") ?? throw new SiloException(SiloFailure.Other, 201), Text(root, "user_code") ?? "", Text(root, "verification_uri") ?? "",
			Text(root, "verification_uri_complete"), Number(root, "expires_in") ?? 900, Math.Max(1, Number(root, "interval") ?? 5));
	}

	/// <summary>pollDeviceLogin: <c>POST /api/v2/auth/device/poll</c>; a settled request carries the session.</summary>
	public async Task<SiloDevicePoll> PollDeviceAsync(string deviceCode, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, "/api/v2/auth/device/poll", token: null, content: new { device_code = deviceCode }, ct: ct);
		var root = body.RootElement;
		var pair = root.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Object ? tokens : default;
		string? access = pair.ValueKind == JsonValueKind.Object ? Text(pair, "access_token") : null;
		return new SiloDevicePoll(Text(root, "status") ?? "pending", Math.Max(1, Number(root, "poll_after") ?? 5), access, Text(root, "profile_id"), Text(root, "profile_token"),
			pair.ValueKind == JsonValueKind.Object ? Text(pair, "refresh_token") : null, pair.ValueKind == JsonValueKind.Object ? Number(pair, "expires_in") ?? 0 : 0) // 1.10 (B0)
		{
			AccountId = Account(pair) is { ValueKind: JsonValueKind.Object } user ? Text(user, "id") : null, // 1.11 (silo, S1)
			AccountName = Account(pair) is { ValueKind: JsonValueKind.Object } named ? Text(named, "username") : null,
		};
	}

	/// <summary>cancelDeviceLogin: <c>POST /api/v2/auth/device/cancel</c> withdraws a code nobody should approve any more; never throws.</summary>
	public async Task CancelDeviceAsync(string deviceCode, CancellationToken ct = default)
	{
		try
		{
			using var _ = await SendAsync(HttpMethod.Post, "/api/v2/auth/device/cancel", token: null, content: new { device_code = deviceCode }, ct: ct);
		}
		catch (Exception ex) when (ex is SiloException or OperationCanceledException)
		{
			// the code expires by itself
		}
	}

	/// <summary>listProfiles: <c>GET /api/v2/profiles</c> (the household's profiles; a PIN one needs <see cref="VerifyPinAsync"/>).</summary>
	public async Task<IReadOnlyList<SiloProfile>> ProfilesAsync(string token, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Get, "/api/v2/profiles", token, ct: ct);
		var list = new List<SiloProfile>();
		if (body.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
		{
			foreach (var item in items.EnumerateArray())
			{
				if (Text(item, "id") is { Length: > 0 } id)
				{
					list.Add(new SiloProfile(id, Text(item, "name") ?? "", Flag(item, "has_pin"), Flag(item, "is_primary")) { Limits = SiloProfileLimits.Of(item) });
				}
			}
		}

		return list;
	}

	/// <summary>verifyProfilePIN: <c>POST /api/v2/profiles/{id}/verify-pin</c>; the profile token, or null for a wrong PIN (200 with <c>valid: false</c>). Never repeated by itself: every check counts toward the lockout.</summary>
	public async Task<string?> VerifyPinAsync(string token, string profileId, string pin, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, $"/api/v2/profiles/{Uri.EscapeDataString(profileId)}/verify-pin", token, content: new { pin }, ct: ct, holdBudget: false);
		return Flag(body.RootElement, "valid") ? Text(body.RootElement, "profile_token") ?? "" : null;
	}

	/// <summary>getCompatConnectInfo: <c>GET /api/v2/compat/connect-info</c>: whether the Jellyfin layer is on, the address it tells apps to use (a hint, not validated), and whether the account's password works there.</summary>
	public async Task<SiloConnectInfo> ConnectInfoAsync(string token, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Get, "/api/v2/compat/connect-info", token, ct: ct);
		var root = body.RootElement;
		var jellyfin = root.TryGetProperty("jellyfin", out var j) && j.ValueKind == JsonValueKind.Object ? j : default;
		var account = root.TryGetProperty("account", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
		return new SiloConnectInfo(jellyfin.ValueKind == JsonValueKind.Object && Flag(jellyfin, "enabled"),
			jellyfin.ValueKind == JsonValueKind.Object ? Text(jellyfin, "public_url") ?? "" : "",
			account.ValueKind == JsonValueKind.Object && Flag(account, "password_login_available"))
		{
			DirectoryUsername = account.ValueKind == JsonValueKind.Object && Flag(account, "directory_login_available") ? Text(account, "directory_username") : null,
		};
	}

	/// <summary>
	/// getCurrentUser: <c>GET /api/v2/account/me</c>: the signed-in login account's username ("" when it names none). 1.10 (silo, B2's
	/// review of B0): whose account a native session is, for "Sign in to Silo too" (<see cref="SiloLayerUser"/>).
	/// </summary>
	public async Task<string> AccountNameAsync(string token, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Get, "/api/v2/account/me", token, ct: ct);
		return Text(body.RootElement, "username") ?? "";
	}

	/// <summary>approveDeviceHandoff: <c>POST /api/v2/auth/device/approve-handoff</c> approves a Jellyfin Quick Connect request (its <paramref name="code"/>) for the profile named in X-Profile-Id (device-login.md "Jellyfin Quick Connect").</summary>
	public async Task ApproveHandoffAsync(string token, string profileId, string? profileToken, string code, CancellationToken ct = default)
	{
		using var _ = await SendAsync(HttpMethod.Post, "/api/v2/auth/device/approve-handoff", token, content: new { code }, profileId: profileId, profileToken: profileToken, ct: ct);
	}

	/// <summary>logout: <c>POST /api/v2/auth/logout</c> (204); never throws, a session that can't be ended is left to expire.</summary>
	public async Task LogoutAsync(string token, CancellationToken ct = default)
	{
		try
		{
			using var _ = await SendAsync(HttpMethod.Post, "/api/v2/auth/logout", token, ct: ct);
		}
		catch (Exception ex) when (ex is SiloException or OperationCanceledException)
		{
			// left to expire
		}
	}

	// holdBudget false (1.11, S1; the review's Major 3): a 429 here is this request's own refusal (a PIN check's lockout: five wrong
	// PINs lock that profile for five minutes), not a pause the server asked of the account: nothing else is held for it
	private async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? token, object? content = null, string? profileId = null, string? profileToken = null, CancellationToken ct = default, bool holdBudget = true)
	{
		using var request = new HttpRequestMessage(method, _base + path);
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
		request.Headers.TryAddWithoutValidation("X-Silo-Device-Id", InstallDeviceId.Current);
		request.Headers.TryAddWithoutValidation("X-Silo-Device-Name", Environment.MachineName);
		if (token is not null)
		{
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		}

		if (profileId is not null)
		{
			request.Headers.TryAddWithoutValidation("X-Profile-Id", profileId);
		}

		if (!string.IsNullOrEmpty(profileToken))
		{
			request.Headers.TryAddWithoutValidation("X-Profile-Token", profileToken);
		}

		if (content is not null)
		{
			// 1.10 (silo): with its length, not chunked (JsonContent's is): a body any server or proxy reads; "application/json;
			// charset=utf-8" is the media type the contract takes (auth-api.md: 415 for anything else)
			request.Content = new StringContent(JsonSerializer.Serialize(content, s_json), System.Text.Encoding.UTF8, "application/json");
		}

		try
		{
			if (Budget is { } waiting)
			{
				await waiting.WaitAsync(ct); // 1.10 (B0): a pause either side was asked for holds this one too
			}

			var started = ServerRequestLog.Start(); // devlogs: each request, in a detailed log (0: none)
			HttpResponseMessage sent;
			try
			{
				sent = await http.SendAsync(request, ct);
			}
			catch (Exception ex)
			{
				ServerRequestLog.Failed(started, method, path, ex);
				throw;
			}

			using var response = sent;
			var status = (int)response.StatusCode;
			ServerRequestLog.Answered(started, method, path, status, response.Content.Headers.ContentLength);
			Budget?.Count();
			if (status is 429 or 503)
			{
				var asked = RetryAfterHeader.Parse(response.Headers.RetryAfter);
				if (holdBudget)
				{
					Budget?.HoldFor(asked ?? TimeSpan.FromSeconds(status == 503 ? 1 : 5)); // 1.10 (B0): the account's one budget
				}
				throw new SiloException(SiloFailure.Busy, status, asked, code: await ProblemCode(response, ct));
			}

			if (status == 401)
			{
				throw new SiloException(SiloFailure.Refused, status, code: await ProblemCode(response, ct));
			}

			if (status is 410 or 426)
			{
				// 1.11 (silo, S1): 426, or a 410 client_upgrade_required, is "update Nixie"; another 410 (an expired code, an ended play) is as before
				var gone = await ProblemCode(response, ct);
				throw new SiloException(status == 426 || gone == UpgradeCode ? SiloFailure.UpgradeRequired : SiloFailure.Other, status, code: gone);
			}

			if (!response.IsSuccessStatusCode)
			{
				throw new SiloException(SiloFailure.Other, status, code: await ProblemCode(response, ct));
			}

			// the body is read here too: a connection that drops mid-answer is a failure of this request, not a crash
			var text = await response.Content.ReadAsStringAsync(ct);
			var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
			if (doc.RootElement.ValueKind != JsonValueKind.Object)
			{
				doc.Dispose();
				throw new SiloException(SiloFailure.Malformed, status);
			}

			return doc;
		}
		catch (JsonException ex)
		{
			throw new SiloException(SiloFailure.Malformed, inner: ex);
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
		{
			throw new SiloException(SiloFailure.Unreachable, inner: ex);
		}
	}

	/// <summary>
	/// 1.10 (B0): a refusal's problem identifier: the last segment of the problem's <c>type</c> URI (the contract), else its <c>code</c>
	/// member; null for none. Reads at most 16 KB of the body; never throws (a body that can't be read names nothing).
	/// </summary>
	private static async Task<string?> ProblemCode(HttpResponseMessage response, CancellationToken ct)
	{
		try
		{
			if (response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true)
			{
				return null;
			}

			await using var stream = await response.Content.ReadAsStreamAsync(ct);
			var buffer = new byte[16 * 1024];
			var read = 0;
			while (read < buffer.Length && await stream.ReadAsync(buffer.AsMemory(read), ct) is > 0 and var n)
			{
				read += n;
			}

			using var doc = JsonDocument.Parse(buffer.AsMemory(0, read));
			return ProblemCodeOf(doc.RootElement);
		}
		catch (Exception ex) when (ex is JsonException or IOException or HttpRequestException or InvalidOperationException)
		{
			return null;
		}
	}

	internal static string? ProblemCodeOf(JsonElement root)
	{
		if (Text(root, "type") is { Length: > 0 } type && type != "about:blank" && type.TrimEnd('/') is var t && t[(t.LastIndexOfAny(['/', ':', '#']) + 1)..] is { Length: > 0 } last)
		{
			return last;
		}

		return Text(root, "code") is { Length: > 0 } code ? code : null;
	}

	private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private static int? Number(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

	private static bool Flag(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
