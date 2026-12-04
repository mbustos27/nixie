using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S1): the Silo contract this Nixie was built against, checked at every native sign-in (getSystemInfo). Only
/// <c>api_major</c> 2 is used. The server's <c>contract_digest</c> is compared with the one Nixie was built against and a difference is
/// logged (the contract says "diagnostic only: never feature-detect on it"), never refused. A server that wants a newer client (426, or 410
/// <c>client_upgrade_required</c>) or serves a newer major gets "update Nixie", in plain words.
/// </summary>
public static class SiloContract
{
	/// <summary>The native API major Nixie speaks.</summary>
	public const int ApiMajor = 2;

	/// <summary>The SHA-256 of the OpenAPI artifact Nixie 1.11 was built against (the local Silo QA server's, 2026-12-01).</summary>
	public const string BuiltAgainst = "d822beeecdb680ac7bd0b12f17b50bd4ff975de5c94d1c725c78c8150f7f8c87";

	/// <summary>A server that needs a newer Nixie (426, 410 client_upgrade_required, or a newer API major), on the sign-in.</summary>
	public const string UpdateNixie = "This Silo server needs a newer version of Nixie. Update Nixie, then sign in again.";

	/// <summary>The same, once signed in (a read or a play refused): where the update is.</summary>
	public const string UpdateNixieSignedIn = "This Silo server needs a newer version of Nixie. Update Nixie in Settings > Updates, then try again.";

	/// <summary>A server older than the API Nixie speaks (the fault is on the server's side, so its owner is named).</summary>
	public const string ServerTooOld = "This Silo server is older than this version of Nixie can use. Its owner may need to know.";

	public enum Verdict
	{
		/// <summary>The API Nixie speaks (the digest may differ: logged only).</summary>
		Usable,

		/// <summary>The server wants a newer Nixie.</summary>
		UpdateNixie,

		/// <summary>The server is older than Nixie's API.</summary>
		ServerTooOld,
	}

	/// <summary>What <paramref name="info"/> (getSystemInfo's answer) means for this Nixie; a digest that differs is logged, once per check.</summary>
	public static Verdict Check(SiloSystemInfo info, ILogger? log = null)
	{
		ArgumentNullException.ThrowIfNull(info);
		if (info.UpgradeRequired || info.ApiMajor > ApiMajor)
		{
			log?.LogWarning("[silo] the server wants a newer Nixie (api_major {Major}, upgrade asked: {Asked})", info.ApiMajor, info.UpgradeRequired);
			return Verdict.UpdateNixie;
		}

		if (info.ApiMajor < ApiMajor)
		{
			log?.LogWarning("[silo] the server's api_major {Major} is older than Nixie's {Ours}", info.ApiMajor, ApiMajor);
			return Verdict.ServerTooOld;
		}

		if (!string.Equals(info.ContractDigest, BuiltAgainst, StringComparison.OrdinalIgnoreCase))
		{
			// diagnostic only (the contract's rule): the server's build is named so a later report can tell which contract it served
			log?.LogInformation("[silo] the server's contract differs from the one Nixie was built against (server build {Build}); used as api_major {Major}",
				string.IsNullOrEmpty(info.ServerVersion) ? "unknown" : info.ServerVersion, info.ApiMajor);
		}

		return Verdict.Usable;
	}

	/// <summary>The words for a verdict that stops the sign-in; null for <see cref="Verdict.Usable"/>.</summary>
	public static string? Words(Verdict verdict) => verdict switch
	{
		Verdict.UpdateNixie => UpdateNixie,
		Verdict.ServerTooOld => ServerTooOld,
		_ => null,
	};
}
