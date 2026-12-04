namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S7): <see cref="SiloClient"/>'s part in the live updates of a native sign-in (Silo's events socket, run by
/// <see cref="SiloLive"/>): whose updates they are. When Silo says a library changed, <see cref="SiloLive"/> calls S2's
/// <see cref="ForgetViews"/>.
/// </summary>
public sealed partial class SiloClient
{
	/// <summary>
	/// The native sign-in this client has now, as the events socket needs it: its key (<see cref="HomeCache.FileKey"/> of this client's address
	/// and user), Silo's own address, the profile and the user. Null when there is none to listen for: a Jellyfin sign-in, none yet, an ended
	/// one (<see cref="SignInState.Ended"/>), or one whose native session is over.
	/// </summary>
	internal SiloLiveTarget? LiveTarget(SiloSessions sessions)
	{
		if (SessionInfo.Kind != ServerSessionKind.Silo || SignInState.Ended || UserId == Guid.Empty || string.IsNullOrWhiteSpace(BaseUrl))
		{
			return null;
		}

		var key = HomeCache.FileKey(BaseUrl, UserId);
		return sessions.Describe(key) is { } kept && sessions.ProfileIdOf(key) is { Length: > 0 } profile ? new SiloLiveTarget(key, kept.SiloUrl, profile, UserId) : null;
	}
}
