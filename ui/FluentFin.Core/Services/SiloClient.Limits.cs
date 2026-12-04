using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11.2: the signed-in profile's age limits, for the library index (<see cref="SmartCollections.LibraryIndex"/>), which drops what it
/// read under looser ones. One read of the account's profiles (<c>GET /api/v2/profiles</c>, the account's own route).
/// </summary>
public sealed partial class SiloClient
{
	/// <summary>
	/// The age limits of the profile this native sign-in acts as; null when there is no native session, the profile isn't listed, or the read
	/// failed (logged, never a token). Never throws but for <paramref name="cancellationToken"/>.
	/// </summary>
	public async Task<SiloProfileLimits?> ProfileLimitsAsync(CancellationToken cancellationToken = default)
	{
		if (_sessions is not { } sessions || sessions.ProfileIdOf(SessionKey) is not { } profileId)
		{
			return null;
		}

		try
		{
			var profiles = await sessions.ProfilesAsync(SessionKey, cancellationToken).ConfigureAwait(false);
			return profiles.FirstOrDefault(x => x.Id == profileId)?.Limits;
		}
		catch (SiloException ex)
		{
			_logger.LogInformation("[silo] the profile's age limits couldn't be read ({Status}, {Code})", ex.Status, ex.Code ?? ex.Failure.ToString());
			return null;
		}
	}
}
