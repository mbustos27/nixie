using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11.2: the signed-in profile's age limits, for the library index (<see cref="SmartCollections.LibraryIndex"/>), which drops what it
/// read under looser ones. One read of the account's profiles (<c>GET /api/v2/profiles</c>, the account's own route).
/// </summary>
public sealed partial class SiloClient
{
	// 1.13 (silo2, #13): the limits last read, and the sign-in and profile they're of
	private (string Key, string Profile, SiloProfileLimits Limits)? _limitsRead;

	/// <summary>
	/// 1.13 (silo2, #13): the limits of the profile this sign-in acts as, as last read (the library index reads them at each sign-in); null when
	/// they weren't read for it. Never asks.
	/// </summary>
	public SiloProfileLimits? LimitsKnown => LimitsKnownForTests ??
		(_limitsRead is { } read && HomeSession is not null && read.Key == SessionKey && _sessions?.ProfileIdOf(SessionKey) == read.Profile ? read.Limits : null);

	/// <summary>Tests: the limits known, where no native session reads them.</summary>
	internal SiloProfileLimits? LimitsKnownForTests { get; set; }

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
			var limits = profiles.FirstOrDefault(x => x.Id == profileId)?.Limits;
			_limitsRead = limits is null ? null : (SessionKey, profileId, limits); // 1.13 (silo2, #13): a title page Silo won't open says why
			return limits;
		}
		catch (SiloException ex)
		{
			_logger.LogInformation("[silo] the profile's age limits couldn't be read ({Status}, {Code})", ex.Status, ex.Code ?? ex.Failure.ToString());
			return null;
		}
	}
}
