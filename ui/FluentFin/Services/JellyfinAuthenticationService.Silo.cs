using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Helpers;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.11 (silo, S1): the native Silo sign-in as the app's session (docs\SILO-NATIVE.md, its notes for S1). No Jellyfin-layer request is made:
/// <list type="bullet">
/// <item><b>A new sign-in</b> (<see cref="SignInToSilo"/>): the panel's session, its account named, acts as its profile; the profile's user
/// is the layer's own (<see cref="SiloIds.ProfileUser"/>); its files are kept under the saved server's own address
/// (<see cref="HomeCache.FilesUnder"/>); "Remember me" saves it as one entry per account (<see cref="ServerSessionKind.Silo"/>).</item>
/// <item><b>A start</b> (<see cref="ResumeNative"/>): the saved entry's session is refreshed when due and checked with account/me.</item>
/// <item><b>A 1.10 sign-in through Silo's layer</b> (a server added at Silo's address) becomes native at its first start: its kept native
/// session (B0's) goes on, the layer's saved password or token is dropped on this PC (nothing is asked of the layer); with no kept session
/// the user is asked once to sign in to Silo (<see cref="NativeSignInNeeded"/>).</item>
/// <item><b>"Who's watching"</b> (<see cref="SwitchSiloProfile"/>): the same session as another profile, no new sign-in.</item>
/// </list>
/// </summary>
public partial class JellyfinAuthenticationService
{
	/// <inheritdoc/>
	public bool NativeSignInNeeded { get; private set; }

	/// <summary>A 1.10 sign-in through Silo's layer with no native session to go on with: why the Silo sign-in is asked for, once.</summary>
	internal static string NowSignsInToSilo(SavedServer server) => $"Nixie now signs in to Silo directly. Sign in to {NameOf(server)} once more.";

	/// <summary>
	/// Whether <paramref name="user"/>'s saved sign-in on <paramref name="server"/> is a native Silo one: saved by 1.11 as one, or a 1.10 one
	/// on a server added at Silo's own address (it has <see cref="SavedServer.SiloUrl"/>). A server added at its Jellyfin-layer address stays
	/// a Jellyfin one, exactly as in 1.10.
	/// </summary>
	internal static bool IsSiloNative(SavedServer server, SavedUser user) =>
		user.Kind == ServerSessionKind.Silo || !string.IsNullOrWhiteSpace(server.SiloUrl);

	/// <inheritdoc/>
	public async Task<string?> SignInToSilo(SavedServer server, SiloKept session, string savedName, bool remember)
	{
		ArgumentNullException.ThrowIfNull(server);
		ArgumentNullException.ThrowIfNull(session);
		NativeSignInNeeded = false;
		if (silo is null || session.AccountId is not { Length: > 0 } || string.IsNullOrWhiteSpace(savedName))
		{
			logger.LogWarning("[silo] the native sign-in has no account or name to keep it under");
			return "Nixie couldn't finish signing in to Silo. Try again; if it keeps happening, the app's log has the details.";
		}

		var name = savedName.Trim();
		var keep = remember ? silo.SavedNative(name, session) : null;
		// the entries it replaces (a sign-in of that name kept before, 1.10's through the layer included): their native sessions, ended
		// on Silo once the new sign-in is in place (the review's Minor 8: never before it, so a failed sign-in keeps the old one), never
		// left signed in with nothing on this PC to end them. An unticked box replaces nothing, so ends nothing
		var replaced = keep is null ? [] : server.Users.Where(x => SavedSignIns.SameUserName(x.Username, name)).Select(silo.ReadSaved)
			.OfType<SiloKept>().Where(x => x.AccessToken != session.AccessToken).ToList();
		try
		{
			await UseNative(server, session, name, remembered: keep is not null);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "The native Silo sign-in couldn't open its session");
			return "Nixie couldn't finish signing in to Silo. Try again; if it keeps happening, the app's log has the details.";
		}

		SignedIn(server, name, keep); // saved as the layer named this profile's user: a 1.10 entry of it is replaced, its files' login kept
		foreach (var old in replaced)
		{
			await silo.EndAsync(old, server); // (the server: its address rule holds a session at an unencrypted home address away from its network)
		}

		setupNavigationService.NavigateTo<ShellViewModel>();
		return null;
	}

	/// <summary>
	/// A saved native sign-in (or a 1.10 one through Silo's layer) at a start, Sign in again, or picked: its kept session goes on. A session
	/// Silo ended (or none kept) is asked for once, on Silo's own sign-in (<see cref="NativeSignInNeeded"/>); anything else keeps it for the
	/// next try, and <see cref="SavedSignInProblem"/> says why.
	/// </summary>
	private async Task<bool> ResumeNative(SavedServer server, SavedUser user, CancellationToken cancellationToken)
	{
		var migrating = user.Kind != ServerSessionKind.Silo;
		if (silo is null || user.Silo.Length == 0 || silo.ReadSaved(user) is null)
		{
			logger.LogInformation("[silo] a saved sign-in of a Silo server has no native session to go on with: Silo's sign-in is asked for ({Which})", migrating ? "a 1.10 sign-in" : "a native one");
			NativeSignInNeeded = true;
			SavedSignInProblem = migrating ? NowSignsInToSilo(server) : NoLongerWorks(server);
			return false;
		}

		// 1.22 (the review of the recheck, Major): the gate before this judged the SERVER's address. The kept session goes to
		// Silo's own, which for a server with no Silo address of its own is the one kept with the session: an http home address
		// beside a public Jellyfin one got the kept token unasked, away from home, at every start. Judged here by the address
		// the token really goes to
		var goesTo = silo.ReadSaved(user) is { } kept ? SiloAddressOf(server, kept) : "";
		if (server.HoldsSecretAt(goesTo))
		{
			logger.LogInformation("[silo] a kept session was not sent by itself: Silo's address is an unencrypted local one, and this is not the network it was saved on");
			SavedSignInHeld = true;
			// (a server with no Silo address of its own too: its row asks about this address, the one the kept session goes
			// to, and the second press is the yes. It said "Add this server by its Silo address", which was no way to say yes:
			// such a server was held on every network, its own included when no network was saved with it)
			SavedSignInProblem = Core.ServerAddressChoice.NotByItself(NameOf(server), goesTo);
			return false;
		}

		var clock = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			var resumed = await silo.ResumeAsync(server, user, cancellationToken);
			if (migrating)
			{
				BecomeNative(server, user);
			}

			await UseNative(server, resumed.Session, user.Username, remembered: true);
			// (the review of f8d3c1e9, Major: this session went on at Silo's OWN address. That proves nothing about a Jellyfin
			// address typed for the server in this run: SignedInAgain would save it, with this network, and clear SiloUrl)
			Core.ServerAddressChoice.ForgetTyped(server.AddressKey());
			SignedInAgain(server, user);
			NoteKeptNetwork(server, goesTo);
			logger.LogInformation("[silo] the saved native sign-in went on in {Ms} ms{Migrated}", clock.ElapsedMilliseconds, migrating ? " (a 1.10 sign-in, now native)" : "");
			return true;
		}
		catch (SiloException ended) when (ended.Failure == SiloFailure.Refused && ended.Code == "no_session" && !server.SignInIsAway())
		{
			// (1.22: not from an address that may be another device here: that "no session" ends nothing, the catch below keeps it)
			NativeSignInNeeded = true;
			SavedSignInProblem = migrating ? NowSignsInToSilo(server) : NoLongerWorks(server);
			return false;
		}
		catch (SiloException ex)
		{
			SiloUpgrade.Notice(ex); // 410/426 client_upgrade_required: S2's signal too (the shell's "update Nixie")
			logger.LogWarning("[silo] the saved native sign-in didn't go on ({Failure} {Status}); it is kept for the next start", ex.Failure, ex.Status);
			SavedSignInProblem = $"Couldn't sign in to {NameOf(server)}. {ResumeWords(ex)}";
			return false;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			SavedSignInProblem = $"Couldn't sign in to {NameOf(server)}. It didn't answer in time; check that this PC can reach it (VPN, firewall), then try again.";
			return false;
		}
	}

	/// <summary>
	/// A kept session of a server with no Silo address of its own went on after the person's yes: the network is noted for
	/// the server list's offer, by the address the session went to (<see cref="SignedInAgain"/> notes it by the server's own
	/// addresses, which for such a server are not where the session goes). Nothing is trusted by this.
	/// </summary>
	private void NoteKeptNetwork(SavedServer server, string goesTo)
	{
		if (!string.IsNullOrWhiteSpace(server.SiloUrl) || !server.NoteChosenNetwork(SavedServerExtensions.NetworkNow(), goesTo))
		{
			return;
		}

		try
		{
			settings?.SaveServerDetails();
		}
		catch (Exception ex)
		{
			logger.LogWarning("The network of a chosen sign-in couldn't be saved ({Error})", ex.GetType().Name);
		}
	}

	/// <summary>Why a saved native sign-in didn't go on (a refusal that isn't its end: the session stays for the next try).</summary>
	internal static string ResumeWords(SiloException ex) => ex.Failure switch
	{
		SiloFailure.UpgradeRequired => SiloContract.UpdateNixie,
		SiloFailure.Busy => "The server is busy right now. Try again in a moment.",
		SiloFailure.Unreachable => "Can't reach it. Check that this PC can reach it (VPN, firewall), then try again.",
		_ => "Try again; if it keeps happening, the app's log has the details.",
	};

	/// <summary>
	/// A 1.10 sign-in through Silo's layer, now native: the entry is the account's native one from here on, its name kept (its files'
	/// login). Its layer password and token are dropped on this PC, with no request: on a native session Nixie never contacts Silo's
	/// Jellyfin layer, not even once (the coordinator's decision), so the old layer token stays valid on Silo, unused
	/// (docs\SILO-NATIVE.md, "Going back"). The review's Minor 5: both left empty, so 1.10.1 (whose start signs in only with a password or
	/// a token) passes the entry by: it sends no empty password, and never ends the native session.
	/// </summary>
	private void BecomeNative(SavedServer server, SavedUser user)
	{
		user.Kind = ServerSessionKind.Silo;
		user.Token = [];
		user.Password = [];
		try
		{
			settings?.SaveServerDetails();
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "The saved sign-in, now native, could not be saved in the settings");
		}

		logger.LogInformation("[silo] a 1.10 sign-in through Silo's layer is native now (no layer request)");
	}

	/// <summary>
	/// The native session is the app's: current in <see cref="SiloSessions"/> (keyed by the profile's user), the files kept under the saved
	/// server's own address, then the router's client is Silo's (<see cref="FinishSignIn"/> with <see cref="ServerSessionKind.Silo"/>).
	/// </summary>
	private async Task UseNative(SavedServer server, SiloKept session, string savedName, bool remembered)
	{
		var siloUrl = SiloAddressOf(server, session);
		var userId = SiloIds.ProfileUser(session.AccountId!, session.ProfileId);
		HomeCache.FilesUnder(siloUrl, FilesAddressOf(server, siloUrl));
		silo!.UseNative(siloUrl, userId, session with { SiloUrl = siloUrl }, savedName, remembered);
		SessionInfo.CurrentUserCrendentials = null!; // no password in memory (Sign in again goes on with the kept session)
		await FinishSignIn(siloUrl, new AuthenticationResult
		{
			AccessToken = "", // never a Silo token outside SiloSessions
			ServerId = server.Id,
			User = NativeUser(userId, DisplayNameOf(session, savedName), server.Id),
		}, ServerSessionKind.Silo);
		titleBarViewModel.CurrentServer = server;
	}

	/// <summary>
	/// The address a native sign-in's files are kept under: the saved server's own, by the rule every sign-in to it used (local on its
	/// network, else public), else whichever it has, else Silo's (a server added natively has Silo's as its own).
	/// </summary>
	internal static string FilesAddressOf(SavedServer server, string siloUrl) =>
		server.GetServerUrl() is { Length: > 0 } own ? own
		: !string.IsNullOrWhiteSpace(server.LocalUrl) ? server.LocalUrl
		: !string.IsNullOrWhiteSpace(server.PublicUrl) ? server.PublicUrl
		: siloUrl;

	private static string SiloAddressOf(SavedServer server, SiloKept session) =>
		(string.IsNullOrWhiteSpace(server.SiloUrl) ? session.SiloUrl : server.SiloUrl).Trim().TrimEnd('/');

	/// <summary>
	/// The signed-in profile as the pages know a user: the profile's user id, its name, and no administrator's rights (Silo's account roles
	/// are not Jellyfin's; its administration stays in Silo).
	/// </summary>
	internal static UserDto NativeUser(Guid userId, string name, string? serverId) => new()
	{
		Id = userId,
		Name = name,
		ServerId = serverId,
		Policy = new UserPolicy { IsAdministrator = false },
	};

	/// <summary>The profile's name as the title bar shows it: its own (the primary's when kept), else the account's.</summary>
	internal static string DisplayNameOf(SiloKept session, string savedName) =>
		session.ProfileName ?? session.PrimaryName ?? SiloLayerUser.Parse(savedName).Account;

	/// <summary>
	/// The name a native sign-in is saved under: the name Silo's layer gives the profile's user (the account's for its primary profile,
	/// <c>account#profile</c> for another), so a 1.10 sign-in of that profile through the layer is replaced by it and its files' login stays.
	/// </summary>
	public static string SavedNameFor(string accountName, SiloProfile? profile) =>
		profile is null || profile.IsPrimary || string.Equals(profile.Name.Trim(), accountName.Trim(), StringComparison.OrdinalIgnoreCase) || profile.Name.Trim().Length == 0
			? accountName.Trim()
			: $"{accountName.Trim()}#{profile.Name.Trim()}";

	/// <inheritdoc/>
	public async Task<bool> SwitchSiloProfile(SiloProfile profile, string? profileToken)
	{
		ArgumentNullException.ThrowIfNull(profile);
		if (jellyfinClient.BaseUrl is not { Length: > 0 } url)
		{
			return false; // nobody signed in
		}

		var key = HomeCache.FileKey(url, jellyfinClient.UserId);
		if (silo?.NativeOf(key) is not { AccountId: { Length: > 0 } account } native || titleBarViewModel.CurrentServer is not { } server)
		{
			return false;
		}

		var userId = SiloIds.ProfileUser(account, profile.Id);
		await silo.SwitchProfileAsync(key, userId, profile, profileToken);
		await FinishSignIn(url, new AuthenticationResult
		{
			AccessToken = "",
			ServerId = server.Id,
			User = NativeUser(userId, profile.Name.Trim() is { Length: > 0 } named ? named : SiloLayerUser.Parse(native.SavedName).Account, server.Id),
		}, ServerSessionKind.Silo);
		logger.LogInformation("[silo] Who's watching: another profile of the account, no new sign-in");
		// a new shell for the profile: a fresh parameter, as the shell shows already and an equal one (none) is never opened again
		setupNavigationService.NavigateTo<ShellViewModel>(new ProfileSwitch());
		return true;
	}
}

/// <summary>
/// Nixie 1.11 (silo, S1): the shell opened anew for another profile ("Who's watching"): a new instance each time, so the navigation
/// never takes it for the shell already shown. Home ignores it.
/// </summary>
public sealed class ProfileSwitch
{
	public override string ToString() => "another profile";
}
