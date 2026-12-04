using System.Text.Json;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.11 (silo, S1): the signed-in account (getCurrentUser): its id and login name.</summary>
public sealed record SiloAccount(string Id, string Username);

/// <summary>
/// Nixie 1.11 (silo, S1): a PIN check's answer (verifyProfilePIN): whether the PIN matched, the proof to send as <c>X-Profile-Token</c>
/// ("" when the server issued none), and when the proof stops working (null: it doesn't, or none was issued).
/// </summary>
public sealed record SiloPinCheck(bool Valid, string? ProfileToken, DateTimeOffset? ExpiresAt)
{
	/// <summary>Never the proof.</summary>
	public override string ToString() => $"SiloPinCheck {{ valid: {Valid} }}";
}

/// <summary>
/// Nixie 1.11 (silo, S1): the routes the native sign-in, its profiles and its session need beyond 2a's and B0's: the contract check
/// (getSystemInfo), the server's identity, the account, a device code approved here, the PIN check with its expiry, and one authenticated
/// request of any method for the other streams (<see cref="SiloSessions.SendAsync"/>).
/// </summary>
public sealed partial class SiloApi
{
	/// <summary>The problem a client too old for the server gets (410 or 426).</summary>
	internal const string UpgradeCode = "client_upgrade_required";

	/// <summary>
	/// getSystemInfo: <c>GET /api/v2/system/info</c> (public): the native API's major, the server's build and the contract's digest. Throws
	/// <see cref="SiloException"/>: <see cref="SiloFailure.UpgradeRequired"/> for 426 or 410 <c>client_upgrade_required</c>,
	/// <see cref="SiloFailure.Malformed"/> for an answer without <c>api_major</c>.
	/// </summary>
	public async Task<SiloSystemInfo> SystemInfoAsync(CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Get, "/api/v2/system/info", token: null, ct: ct);
		return InfoOf(body.RootElement) ?? throw new SiloException(SiloFailure.Malformed, 200);
	}

	/// <summary>getServerIdentity: <c>GET /api/v2/system/identity</c> (public): the server's own id, the same at every address; null when it names none.</summary>
	public async Task<string?> IdentityAsync(CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Get, "/api/v2/system/identity", token: null, ct: ct);
		return Text(body.RootElement, "server_id") is { Length: > 0 } id ? id : null;
	}

	/// <summary>getBranding: <c>GET /api/v2/theme/branding</c> (public): the name the server goes by (<c>server_name</c>); null when it names none.</summary>
	public async Task<string?> ServerNameAsync(CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Get, "/api/v2/theme/branding", token: null, ct: ct);
		return Text(body.RootElement, "server_name") is { } name && name.Trim().Length > 0 ? name.Trim() : null;
	}

	/// <summary>getCurrentUser: <c>GET /api/v2/account/me</c>: the account's id and login name (no profile: the account's own route).</summary>
	public async Task<SiloAccount> AccountAsync(string token, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Get, "/api/v2/account/me", token, ct: ct);
		return new SiloAccount(Text(body.RootElement, "id") is { Length: > 0 } id ? id : throw new SiloException(SiloFailure.Malformed, 200), Text(body.RootElement, "username") ?? "");
	}

	/// <summary>
	/// approveDeviceLogin: <c>POST /api/v2/auth/device/approve</c>: the code another device shows ("ABCD-1234") is approved for this account.
	/// Sent once (an approval is a decision, never repeated by itself).
	/// </summary>
	public async Task ApproveDeviceAsync(string token, string code, CancellationToken ct = default)
	{
		using var _ = await SendAsync(HttpMethod.Post, "/api/v2/auth/device/approve", token, content: new { code }, ct: ct);
	}

	/// <summary>
	/// verifyProfilePIN with its expiry: <c>POST /api/v2/profiles/{id}/verify-pin</c>. Never repeated by itself: every check counts toward
	/// the profile's lockout (five wrong ones lock it for five minutes: 429 with Retry-After, <see cref="SiloFailure.Busy"/>).
	/// </summary>
	public async Task<SiloPinCheck> CheckPinAsync(string token, string profileId, string pin, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, $"/api/v2/profiles/{Uri.EscapeDataString(profileId)}/verify-pin", token, content: new { pin }, ct: ct, holdBudget: false); // a lockout holds nothing else (the review's Major 3)
		var root = body.RootElement;
		var expires = Text(root, "expires_at") is { Length: > 0 } at && DateTimeOffset.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var when) ? when : (DateTimeOffset?)null;
		return Flag(root, "valid") ? new SiloPinCheck(true, Text(root, "profile_token") ?? "", expires) : new SiloPinCheck(false, null, null);
	}

	/// <summary>
	/// An authenticated request of Silo's own API with any method, as the profile, with <paramref name="body"/> as its JSON (null: none).
	/// The answer's JSON object ("{}" for an empty one), to dispose. Throws <see cref="SiloException"/>.
	/// </summary>
	public Task<JsonDocument> SendJsonAsync(HttpMethod method, string pathAndQuery, object? body, string token, string? profileId, string? profileToken, CancellationToken ct = default) =>
		SendAsync(method, pathAndQuery, token, content: body, profileId: profileId, profileToken: profileToken, ct: ct);

	// getSystemInfo's answer: api_major and server_version, the digest when given; null for anything else
	private static SiloSystemInfo? InfoOf(JsonElement root) =>
		root.ValueKind == JsonValueKind.Object && root.TryGetProperty("api_major", out var major) && major.ValueKind == JsonValueKind.Number && major.TryGetInt32(out var number)
		&& root.TryGetProperty("server_version", out var version) && version.ValueKind == JsonValueKind.String
			? new SiloSystemInfo(version.GetString() ?? "", number) { ContractDigest = Text(root, "contract_digest") }
			: null;

	// the detection's test (an address not known to be Silo yet): a 410 or 426 whose problem is client_upgrade_required, so a plain
	// "426 Upgrade Required" of some other server is not taken for Silo; never throws
	private static async Task<bool> IsUpgradeRequired(HttpResponseMessage response, CancellationToken ct) =>
		await ProblemCode(response, ct) == UpgradeCode;
}
