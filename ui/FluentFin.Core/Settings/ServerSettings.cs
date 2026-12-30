using System.Collections.ObjectModel;

namespace FluentFin.Core.Settings;

public class SavedServer
{
	public string DisplayName { get; set; } = "";
	public string PublicUrl { get; set; } = "";
	public string LocalUrl { get; set; } = "";
	public List<string> LocalNetworkNames { get; set; } = [];

	/// <summary>
	/// 1.22: other networks (each by its names) the person chose to sign in on without being asked: a renamed Wi-Fi, the
	/// same home by cable. Only ever added by the person (the server list's offer, or typing the server's address there).
	/// Nixie 1.21 and earlier ignore it.
	/// </summary>
	public List<List<string>> TrustedNetworks { get; set; } = [];

	/// <summary>
	/// 1.22: the network (its names) of the last sign-in the person chose to make at this server's home address away from its
	/// known network, when it worked. The server list offers to remember that network; nothing is remembered by itself.
	/// </summary>
	public List<string> ChosenNetwork { get; set; } = [];
	public string Id { get; set; } = "";
	public ObservableCollection<SavedUser> Users { get; set; } = [];

	/// <summary>
	/// 174-sessions (BS-M2): the user of the last sign-in here when it was kept with "Remember me"; "" when none, or when the
	/// last one wasn't remembered. It stays when that sign-in goes (Sign out, a password the server refused): the sign-in page
	/// opens with it. Removing the user's saved sign-in in Settings takes it. Nixie 1.7.3 and earlier ignore it.
	/// </summary>
	public string LastUser { get; set; } = "";

	/// <summary>
	/// 174-sessions (BS-M2): when (UTC) the last sign-in here was, remembered or not. The start decides by the server with the
	/// latest one, and signs in only as its <see cref="LastUser"/> (<see cref="SavedSignIns.ForStart"/>); null on every server
	/// (a data folder from 1.7.3 or earlier) keeps the old rule: one server with one saved user.
	/// </summary>
	public DateTimeOffset? LastSignIn { get; set; }

	/// <summary>
	/// Nixie 1.9.1 (silo, step 2a): the Silo address this server was added from (the address Silo's own API answers at), "" for a server
	/// that was not. The server's own address is its Jellyfin-compatible layer; this one is kept for Silo's extras (step 2b). Older
	/// Nixie versions ignore it.
	/// </summary>
	public string SiloUrl { get; set; } = "";
}

public class SavedUser
{
	public string Username { get; set; } = "";
	public byte[] Password { get; set; } = [];

	/// <summary>
	/// 174-signin (a friend's report: Quick Connect signed them out at every start): a Quick Connect sign-in kept with "Remember
	/// me" has no password, so its token is kept instead, protected as a password is (DPAPI, the settings' entropy). Empty
	/// for a password sign-in. Such an entry's <see cref="Password"/> is an empty one, protected: Nixie 1.7.3 and earlier
	/// read every saved user's password at the start, and an empty array is no DPAPI blob (they stopped at "Startup failed").
	/// Sign out ends the token on the server and forgets it here (<see cref="SavedSignIns.Forget"/>); a token the server refuses
	/// (401) is forgotten too (<see cref="SavedSignIns.ForgetToken"/>). 1.7.5: Switch user keeps it, and its session on the
	/// server, so switching back signs in with it (<see cref="SavedSignIns.WithToken"/>), with no new code.
	/// </summary>
	public byte[] Token { get; set; } = [];

	/// <summary>
	/// Nixie 1.10 (silo, B0): the kept native Silo session of this user on this server (Silo's own API, beside the Jellyfin layer's
	/// sign-in): its address, token pair and profile, as JSON protected as <see cref="Token"/> is (DPAPI for the Windows user, the
	/// settings' entropy). Kept only with a sign-in that is (this entry exists only for "Remember me"); empty for none. Sign out ends it
	/// on Silo and forgets it with the entry (<see cref="Services.SiloSessions"/>). Older Nixie versions ignore it.
	/// </summary>
	public byte[] Silo { get; set; } = [];

	/// <summary>
	/// Nixie 1.11 (silo, S0): the kind of this saved sign-in: <see cref="ServerSessionKind.Jellyfin"/> (every one saved before 1.11, which has
	/// none and reads as Jellyfin) or <see cref="ServerSessionKind.Silo"/> (a native Silo sign-in, S1). Saved as its name; a name this version
	/// doesn't know reads as Jellyfin (<see cref="ServerSessionKindConverter"/>, named here: the settings' own enum converter would win over
	/// one on the type, and throw on an unknown name). Older Nixie versions ignore it.
	/// </summary>
	[System.Text.Json.Serialization.JsonConverter(typeof(ServerSessionKindConverter))]
	public ServerSessionKind Kind { get; set; }
}

/// <summary>174-signin: the saved sign-ins of a server: one per user, whatever the case of the name.</summary>
public static class SavedSignIns
{
	/// <summary>
	/// A sign-in kept for the next start, in place of every one saved before for the same user. Jellyfin's user names ignore
	/// case, and a password sign-in saves the name as typed ("Alice") while Quick Connect saves the server's ("alice"): two
	/// entries, and the start signs in by itself only with one. The new one takes the first one's place; the rest go.
	/// </summary>
	public static void Remember(SavedServer server, SavedUser user)
	{
		// replaced or removed, not changed in place, so the Users collection's change is saved (Settings.ListenToChanges)
		var same = server.Users.Where(x => SameUser(x.Username, user.Username)).ToList();
		if (same.Count == 0)
		{
			server.Users.Add(user);
			return;
		}

		// 1.10 (silo, B0): the user's kept native session belongs to the user, not to the Jellyfin sign-in it came with: signing in
		// again (a password typed, a new Quick Connect) keeps it
		if (user.Silo.Length == 0 && same.FirstOrDefault(x => x.Silo.Length > 0) is { } native)
		{
			user.Silo = native.Silo;
		}

		server.Users[server.Users.IndexOf(same[0])] = user;
		foreach (var older in same.Skip(1))
		{
			server.Users.Remove(older);
		}
	}

	/// <summary>
	/// The server refused the saved token of <paramref name="userName"/> on <paramref name="server"/> (401): that saved Quick
	/// Connect sign-in (<see cref="SavedUser.Token"/>; it has no password of its own) is forgotten. A saved password stays
	/// (174-sessions: Sign out forgets both, <see cref="Forget"/>; 1.7.5: Switch user forgets neither). True when something
	/// was forgotten.
	/// </summary>
	public static bool ForgetToken(SavedServer? server, string? userName)
	{
		if (server is null || string.IsNullOrEmpty(userName) ||
			server.Users.FirstOrDefault(x => SameUser(x.Username, userName) && x.Token.Length > 0) is not { } saved)
		{
			return false;
		}

		server.Users.Remove(saved);
		return true;
	}

	// ---- 174-sessions: the basics sweep's BS-M1, BS-M2, BS-M4, BS-m1 and BS-m3

	/// <summary>
	/// Whether a saved user can sign in by itself: a protected password (an empty password is one too: an account without a
	/// password) or a Quick Connect token. Nothing else is saved now (a forgotten sign-in goes from the list), but the start
	/// asks only such users.
	/// </summary>
	public static bool CanSignIn(SavedUser user) => user.Kind == ServerSessionKind.Silo
		? user.Silo.Length > 0 // 1.11 (silo, S1): a native sign-in signs in with its kept session alone (its password is an empty one)
		: user.Password.Length > 0 || user.Token.Length > 0;

	/// <summary>
	/// The saved sign-in of <paramref name="userName"/> on <paramref name="server"/> goes, whatever it holds (a password or a
	/// Quick Connect token), with every entry of that name: Sign out (BS-M1), a password the server refused (BS-M4), "Remember
	/// me" unticked for that name on the sign-in page (BS-m1). <see cref="SavedServer.LastUser"/> stays, so the sign-in page
	/// opens with the name (<see cref="ForgetName"/> takes it too). True when something went.
	/// </summary>
	public static bool Forget(SavedServer? server, string? userName)
	{
		if (server is null || string.IsNullOrWhiteSpace(userName))
		{
			return false;
		}

		var saved = server.Users.Where(x => SameUser(x.Username, userName)).ToList();
		foreach (var user in saved)
		{
			server.Users.Remove(user);
		}

		return saved.Count > 0;
	}

	/// <summary>
	/// A sign-in to <paramref name="server"/> as <paramref name="userName"/> worked: it is the latest of all
	/// (<see cref="SavedServer.LastSignIn"/>, later than every other server's even within one clock tick), so the next start
	/// decides by it (BS-M2). Kept ("Remember me", or a saved sign-in used again; the caller saves it, <see cref="Remember"/>):
	/// the server's <see cref="SavedServer.LastUser"/> is that user, and the next start signs in as them. Not kept: no name is
	/// kept, so the next start signs in as nobody (the review's m2: it signed in as the user remembered before) and the saved
	/// sign-ins stay as they are (the review's Major: an unticked box forgot the password of the user it signed in). Call it
	/// before the change to the server's users is saved, or save after.
	/// </summary>
	public static void SignedIn(IEnumerable<SavedServer> servers, SavedServer server, string userName, bool kept)
	{
		if (string.IsNullOrWhiteSpace(userName))
		{
			return;
		}

		server.LastUser = kept ? userName.Trim() : "";
		var now = DateTimeOffset.UtcNow;
		var latest = servers.Where(x => !ReferenceEquals(x, server)).Select(x => x.LastSignIn).Max();
		server.LastSignIn = latest is { } other && other >= now ? other.AddTicks(1) : now;
	}

	/// <summary>
	/// The sign-in the start makes by itself, or none. The server signed in to last (<see cref="SavedServer.LastSignIn"/>)
	/// decides: its <see cref="SavedServer.LastUser"/>, when that user's sign-in is still saved; otherwise none (signed out,
	/// refused, or not remembered: the start never signs in as someone else). With no sign-in recorded on any server (a
	/// data folder from 1.7.3 or earlier), the old rule: one server with one saved user. Only users that can sign in count.
	/// </summary>
	public static (SavedServer Server, SavedUser User)? ForStart(IReadOnlyCollection<SavedServer> servers)
	{
		if (servers.Where(x => x.LastSignIn is not null).MaxBy(x => x.LastSignIn) is { } last)
		{
			return last.Users.FirstOrDefault(x => CanSignIn(x) && SameUser(x.Username, last.LastUser)) is { } user ? (last, user) : null;
		}

		if (servers.Count == 1 && servers.First() is var only && only.Users.Count == 1 && CanSignIn(only.Users[0]))
		{
			return (only, only.Users[0]);
		}

		return null;
	}

	/// <summary>
	/// The username a server's sign-in page opens with (BS-m3, it opened empty): the last one remembered there (kept after
	/// Sign out), else its one saved user, else none.
	/// </summary>
	public static string UsernameFor(SavedServer? server) =>
		server is null ? ""
		: !string.IsNullOrWhiteSpace(server.LastUser) ? server.LastUser.Trim()
		: server.Users.Count == 1 ? server.Users[0].Username.Trim()
		: "";

	/// <summary>
	/// The review's m3: <paramref name="userName"/> is no longer the server's last user (Settings removed its saved sign-in, or
	/// "Remember me" was unticked for it): the sign-in page stops opening with the name, ticked.
	/// </summary>
	public static void ForgetName(SavedServer? server, string? userName)
	{
		if (server is not null && SameUser(server.LastUser, userName))
		{
			server.LastUser = "";
		}
	}

	/// <summary>Whether two user names are one user's: Jellyfin's names ignore case (and Nixie the spaces around them).</summary>
	public static bool SameUserName(string? a, string? b) => SameUser(a, b);

	/// <summary>Whether <paramref name="userName"/> was remembered on <paramref name="server"/>: its saved sign-in, or its last one.</summary>
	public static bool WasRemembered(SavedServer? server, string? userName) =>
		server is not null && !string.IsNullOrWhiteSpace(userName) &&
		(SameUser(server.LastUser, userName) || server.Users.Any(x => SameUser(x.Username, userName)));

	/// <summary>
	/// 1.7.5 (the basics gate: Switch user forgot a Quick Connect sign-in, so switching back needed a new code): the saved
	/// Quick Connect sign-in of <paramref name="userName"/> on <paramref name="server"/> (one with a token), whatever the case
	/// of the name; null when there is none.
	/// </summary>
	public static SavedUser? WithToken(SavedServer? server, string? userName) =>
		server?.Users.FirstOrDefault(x => SameUser(x.Username, userName) && x.Token.Length > 0);

	/// <summary>
	/// 1.7.5 (the review's Major): the saved sign-in of <paramref name="userName"/> on <paramref name="server"/> that can sign
	/// in by itself (a password or a Quick Connect token), whatever the case of the name; null when there is none.
	/// </summary>
	public static SavedUser? Saved(SavedServer? server, string? userName) =>
		server?.Users.FirstOrDefault(x => SameUser(x.Username, userName) && CanSignIn(x));

	private static bool SameUser(string? a, string? b) =>
		!string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}

public record CustomNavigationViewItem
{
	public string Name { get; set; } = "";
	public string Key { get; set; } = "";
	public Guid? Parameter { get; set; }
	public string? Glyph { get; set; } = "";
	public List<CommandModel> Commands { get; set; } = [];
	public bool Persistent { get; set; }

	/// <summary>The section has a tab of its own in the top bar (Friends), and then none in the account menu.</summary>
	public bool InBar { get; set; }
}

public record CommandModel
{
	public string Name { get; set; } = "";
	public string DisplayName { get; set; } = "";
	public string? Glyph { get; set; }
}