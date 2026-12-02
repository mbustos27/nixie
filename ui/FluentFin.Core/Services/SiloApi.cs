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
}

public sealed class SiloException(SiloFailure failure, int status = 0, TimeSpan? retryAfter = null, Exception? inner = null)
	: Exception($"Silo's API answered {status} ({failure})", inner)
{
	public SiloFailure Failure { get; } = failure;

	public int Status { get; } = status;

	public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed record SiloSystemInfo(string ServerVersion, int ApiMajor);

public sealed record SiloSession(string AccessToken);

public sealed record SiloProfile(string Id, string Name, bool HasPin, bool IsPrimary);

public sealed record SiloDeviceStart(string DeviceCode, string UserCode, string VerificationUri, string? VerificationUriComplete, int ExpiresIn, int Interval);

/// <summary>A device-code poll: <c>Status</c> is pending, approved, denied, consumed, canceled or expired; the token is set when it carries the session.</summary>
public sealed record SiloDevicePoll(string Status, int PollAfter, string? AccessToken, string? ProfileId, string? ProfileToken);

public sealed record SiloConnectInfo(bool Enabled, string PublicUrl, bool PasswordLoginAvailable);

/// <summary>
/// Nixie 1.9.1 (silo, step 2a): Silo's own API (<c>/api/v2</c>), the few routes a sign-in and a handoff to its Jellyfin-compatible layer
/// need (briefs/silo: auth-api.md, device-login.md; the OpenAPI's operation ids named per method). Built from those docs. A password
/// is only ever the body of <see cref="LoginAsync"/>: it is never kept, logged or put in a message; the tokens live as long as the
/// handoff. Never throws anything but <see cref="SiloException"/> (or cancellation).
/// </summary>
public sealed class SiloApi(HttpClient http, string baseAddress)
{
	private readonly string _base = baseAddress.TrimEnd('/');

	private static readonly JsonSerializerOptions s_json = new() { PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	/// <summary>The one request that recognises Silo's own address: <c>GET /api/v2/system/info</c> answers JSON with <c>api_major</c> and <c>server_version</c> (getSystemInfo). Null for anything else (a real Jellyfin answers 404). Never throws.</summary>
	public async Task<SiloSystemInfo?> DetectAsync(CancellationToken ct = default)
	{
		try
		{
			using var response = await http.GetAsync(_base + "/api/v2/system/info", ct);
			if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true)
			{
				return null;
			}

			using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
			var root = doc.RootElement;
			return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("api_major", out var major) && major.ValueKind == JsonValueKind.Number && major.TryGetInt32(out var number)
				&& root.TryGetProperty("server_version", out var version) && version.ValueKind == JsonValueKind.String
				? new SiloSystemInfo(version.GetString() ?? "", number)
				: null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
		{
			return null;
		}
	}

	/// <summary>login: <c>POST /api/v2/auth/login</c> with the name and password; the access token.</summary>
	public async Task<SiloSession> LoginAsync(string username, string password, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, "/api/v2/auth/login", token: null, content: new { username, password }, ct: ct);
		var token = Text(body.RootElement, "access_token") ?? throw new SiloException(SiloFailure.Other, 200);
		return new SiloSession(token);
	}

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
		string? access = root.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Object ? Text(tokens, "access_token") : null;
		return new SiloDevicePoll(Text(root, "status") ?? "pending", Math.Max(1, Number(root, "poll_after") ?? 5), access, Text(root, "profile_id"), Text(root, "profile_token"));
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
					list.Add(new SiloProfile(id, Text(item, "name") ?? "", Flag(item, "has_pin"), Flag(item, "is_primary")));
				}
			}
		}

		return list;
	}

	/// <summary>verifyProfilePIN: <c>POST /api/v2/profiles/{id}/verify-pin</c>; the profile token, or null for a wrong PIN (200 with <c>valid: false</c>). Never repeated by itself: every check counts toward the lockout.</summary>
	public async Task<string?> VerifyPinAsync(string token, string profileId, string pin, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, $"/api/v2/profiles/{Uri.EscapeDataString(profileId)}/verify-pin", token, content: new { pin }, ct: ct);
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
			account.ValueKind == JsonValueKind.Object && Flag(account, "password_login_available"));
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

	private async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? token, object? content = null, string? profileId = null, string? profileToken = null, CancellationToken ct = default)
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
			request.Content = JsonContent.Create(content, options: s_json);
		}

		try
		{
			using var response = await http.SendAsync(request, ct);
			var status = (int)response.StatusCode;
			if (status is 429 or 503)
			{
				throw new SiloException(SiloFailure.Busy, status, RetryAfterHeader.Parse(response.Headers.RetryAfter));
			}

			if (status == 401)
			{
				throw new SiloException(SiloFailure.Refused, status);
			}

			if (!response.IsSuccessStatusCode)
			{
				throw new SiloException(SiloFailure.Other, status);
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

	private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private static int? Number(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

	private static bool Flag(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
