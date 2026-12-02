namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.10 (silo, B2's review of B0): which household profile, on which account, a user of Silo's Jellyfin-compatible layer is.
/// Silo's jellycompat-api.md: "A Jellyfin user is one household profile on one account"; its name is what the layer's password sign-in
/// takes for that profile: <c>username#profile</c>, or the bare account name for the profile named like the account (auth-api.md: a
/// bare name, with no profile so named, is the primary profile when it has no PIN). The layer keeps the case typed ("ALICE#KID" is
/// alice's "Kid"), so names compare case aside. "Sign in to Silo too" keeps a native session only for this profile: a session of the
/// household's primary profile (or another account's) beside a Jellyfin sign-in as <c>name#Kid</c> would read and act as someone else.
/// </summary>
public static class SiloLayerUser
{
	/// <summary>The account and the profile a layer user name says: <c>(account, profile)</c>; a bare name: <c>(name, null)</c>.</summary>
	public static (string Account, string? Profile) Parse(string? jellyfinUser)
	{
		var name = (jellyfinUser ?? "").Trim();
		var hash = name.IndexOf('#');
		if (hash <= 0)
		{
			return (name, null);
		}

		var profile = name[(hash + 1)..].Trim();
		return (name[..hash].Trim(), profile.Length > 0 ? profile : null);
	}

	/// <summary>
	/// The profile of <paramref name="profiles"/> (the native account's) that <paramref name="jellyfinUser"/> is: the one named after the
	/// <c>#</c>; for a bare name, the one named like the account, else the primary one when it has no PIN. Null: none of them.
	/// </summary>
	public static SiloProfile? ProfileOf(IReadOnlyList<SiloProfile> profiles, string? jellyfinUser)
	{
		var (account, profile) = Parse(jellyfinUser);
		if (account.Length == 0)
		{
			return null;
		}

		return profile is not null
			? profiles.FirstOrDefault(x => Same(x.Name, profile))
			: profiles.FirstOrDefault(x => Same(x.Name, account)) ?? profiles.FirstOrDefault(x => x.IsPrimary && !x.HasPin);
	}

	/// <summary>
	/// Whether the native account <paramref name="accountName"/> (account/me's username; or <paramref name="directoryName"/>, its name at
	/// the server's directory, which a Jellyfin password sign-in can use) is the account of <paramref name="jellyfinUser"/>.
	/// </summary>
	public static bool IsAccountOf(string? jellyfinUser, string? accountName, string? directoryName = null)
	{
		var (account, _) = Parse(jellyfinUser);
		return account.Length > 0 && (Same(account, accountName) || Same(account, directoryName));
	}

	private static bool Same(string? a, string? b) =>
		a is not null && b is not null && b.Trim().Length > 0 && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
