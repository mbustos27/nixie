using System.Net;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.WinUI.Helpers;
using FluentFin.Core.Settings;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Helpers;

public static class FrameExtensions
{
	public static object? GetPageViewModel(this Frame frame) => frame?.Content?.GetType().GetProperty("ViewModel")?.GetValue(frame.Content, null);
}


public static class SavedServerExtensions
{
	/// <summary>A test's network (this flow only); null: what Windows says.</summary>
	internal static readonly AsyncLocal<FluentFin.Core.NetworkFacts?> NetworkForTests = new();

	/// <summary>The network every test of the test project is on unless it says otherwise (set once, by that project); null in the app.</summary>
	internal static FluentFin.Core.NetworkFacts? NetworkWhenTesting { get; set; }

	/// <summary>What Windows says of the network now.</summary>
	public static FluentFin.Core.NetworkFacts NetworkNow() =>
		NetworkForTests.Value ?? NetworkWhenTesting ?? new FluentFin.Core.NetworkFacts(NetworkHelper.Instance.ConnectionInformation.IsInternetAvailable, [.. NetworkHelper.Instance.ConnectionInformation.NetworkNames]);

	/// <summary>What the person's yes to a server is kept under: its id, else its addresses (a server saved with no id).</summary>
	public static string AddressKey(this SavedServer server) => FluentFin.Core.ServerAddressChoice.KeyOf(server);

	/// <summary>
	/// 1.22 (S3, S4): the server's own address now, and whether a saved sign-in may go there without asking
	/// (<see cref="FluentFin.Core.ServerAddressChoice"/>). Until 1.22 "no internet reported" used the local address on every
	/// network, and a server with only one address filled could get the empty one.
	/// </summary>
	public static FluentFin.Core.AddressChoice GetAddressChoice(this SavedServer? server, FluentFin.Core.NetworkFacts? at = null)
	{
		if (server is null)
		{
			return new("", false);
		}

		var now = at ?? NetworkNow();
		if (FluentFin.Core.ServerAddressChoice.TypedFor(server.AddressKey(), now) is { } typed)
		{
			return new(typed.Url, false); // the address the person typed for it in this run, here: typing it was the yes
		}

		var (local, open) = server.Addresses();
		return FluentFin.Core.ServerAddressChoice.Decide(local, open, server.KnownNames(now), now, FluentFin.Core.ServerAddressChoice.Allowed(server.AddressKey(), now));
	}

	/// <summary>
	/// 1.22: the server's two addresses as they are judged now (<see cref="FluentFin.Core.ServerAddressChoice.Effective"/>): a
	/// public address written as a home-network IP address (a private IPv6 one saved before 1.22) is a local one. Read, never
	/// saved back.
	/// </summary>
	public static (string Local, string Public) Addresses(this SavedServer server) =>
		FluentFin.Core.ServerAddressChoice.Effective(server.LocalUrl, server.PublicUrl);

	/// <summary>1.22: the names the server's local address is judged by now (its saved network's, or this one when the person trusted it).</summary>
	public static IReadOnlyList<string> KnownNames(this SavedServer server, FluentFin.Core.NetworkFacts now) =>
		FluentFin.Core.ServerAddressChoice.KnownNames(server.LocalNetworkNames, server.TrustedNetworks, now);

	/// <summary>
	/// 1.22: the person's choice to sign in on this network without being asked (the server list's offer; typing the server's
	/// address here). False, and nothing saved, on a network with no name of its own (none, or only a general one such as
	/// "Network 2": <see cref="FluentFin.Core.ServerAddressChoice.CanRemember"/>).
	/// </summary>
	public static bool TrustNetwork(this SavedServer server, FluentFin.Core.NetworkFacts now)
	{
		if (!FluentFin.Core.ServerAddressChoice.CanRemember(now))
		{
			return false;
		}

		if (!server.TrustedNetworks.Any(t => t.SequenceEqual(now.Names)) && !server.LocalNetworkNames.SequenceEqual(now.Names))
		{
			server.TrustedNetworks.Add([.. now.Names]);
		}

		server.ChosenNetwork = [];
		return true;
	}

	/// <summary>
	/// 1.22 (the security review's Major 2, the recheck): a sign-in at the address the person typed for this saved server
	/// worked. Only now is a new address saved: a home-network one as the server's own, with this network (as typing it
	/// always did, but before any sign-in); another as its public one. The address it already had, typed again, saves
	/// nothing (on another network the server list then offers to remember it). True when something saved changed.
	/// </summary>
	public static bool SettleTyped(this SavedServer server, FluentFin.Core.NetworkFacts now)
	{
		var key = server.AddressKey();
		if (FluentFin.Core.ServerAddressChoice.TypedFor(key, now) is not { } typed)
		{
			return false;
		}

		FluentFin.Core.ServerAddressChoice.ForgetTyped(key);
		// signed in at its plain Jellyfin address: it has no Silo address from here on (it may be another server now). Only
		// now: this was cleared when the address was typed, so a failed or left sign-in lost the server's Silo address, and
		// its kept Silo session was then judged by the server's other address
		var wasSilo = server.SiloUrl.Length > 0;
		server.SiloUrl = "";
		if (FluentFin.Core.ServerAddressChoice.SameAddress(typed.Url, server.LocalUrl) || FluentFin.Core.ServerAddressChoice.SameAddress(typed.Url, server.PublicUrl))
		{
			return wasSilo;
		}

		if (typed.Local)
		{
			server.LocalUrl = typed.Url;
			server.LocalNetworkNames = [.. now.Names];
			server.ChosenNetwork = [];
		}
		else
		{
			server.PublicUrl = typed.Url;
		}

		return true;
	}

	/// <summary>
	/// 1.22: a sign-in the person chose to make (the row's yes) at this server's home address away from its known network
	/// worked: the network is noted for the offer. True when something changed. Nothing is trusted by this.
	/// </summary>
	/// <param name="keptSiloUrl">
	/// The address the sign-in really went to when it isn't one the server has: a kept Silo session's own, for a server
	/// saved with no Silo address (<see cref="SecretIsAwayAt"/> judges it).
	/// </param>
	public static bool NoteChosenNetwork(this SavedServer server, FluentFin.Core.NetworkFacts now, string? keptSiloUrl = null)
	{
		if (!FluentFin.Core.ServerAddressChoice.CanRemember(now) || !server.AsksAt(keptSiloUrl, now) || !FluentFin.Core.ServerAddressChoice.Allowed(server.AddressKey(), now) || server.ChosenNetwork.SequenceEqual(now.Names))
		{
			return false;
		}

		server.ChosenNetwork = [.. now.Names];
		return true;
	}

	/// <summary>1.22: whether the server list may offer to remember this network for the server: the last sign-in chosen here worked, and it still asks.</summary>
	/// <param name="keptSiloUrl">As <see cref="NoteChosenNetwork"/>'s.</param>
	public static bool OffersToRemember(this SavedServer server, FluentFin.Core.NetworkFacts now, string? keptSiloUrl = null) =>
		FluentFin.Core.ServerAddressChoice.CanRemember(now) && server.ChosenNetwork.SequenceEqual(now.Names) && server.AsksAt(keptSiloUrl, now);

	// whether a sign-in to this server is asked about here: where its saved sign-in goes, or where a kept Silo session of it does
	// (the review's Major 2: not for a kept session of a server that has a public address and another home address too.
	// A network is remembered for the whole server, so remembering it for the kept session would also send the server's
	// saved sign-in to that home address there, unasked, where it went to the public one. Such a session is asked about
	// once a run)
	private static bool AsksAt(this SavedServer server, string? keptSiloUrl, FluentFin.Core.NetworkFacts now) =>
		server.SignInIsAway(now) || (!string.IsNullOrWhiteSpace(keptSiloUrl) && server.SecretIsAwayAt(keptSiloUrl, now) && !server.HasAnotherHomeAddress(keptSiloUrl));

	private static bool HasAnotherHomeAddress(this SavedServer server, string keptSiloUrl)
	{
		var (local, open) = server.Addresses();
		return !string.IsNullOrWhiteSpace(open) && !string.IsNullOrWhiteSpace(local) && !FluentFin.Core.ServerAddressChoice.SameAddress(local, keptSiloUrl);
	}

	/// <summary>
	/// 1.22: where a saved sign-in to this server goes now, and whether to ask first. A Silo server's goes to Silo's own
	/// address: one that isn't on the host of the server's public address is a local one, by the same rule.
	/// </summary>
	public static FluentFin.Core.AddressChoice SignInChoice(this SavedServer server, FluentFin.Core.NetworkFacts? at = null)
	{
		var now = at ?? NetworkNow();
		// (an address typed for it in this run comes before its Silo address: SiloUrl stays until a Jellyfin sign-in works)
		return string.IsNullOrWhiteSpace(server.SiloUrl) || FluentFin.Core.ServerAddressChoice.TypedFor(server.AddressKey(), now) is not null
			? server.GetAddressChoice(now)
			: new(server.SiloUrl, server.SignInIsAway(now) && !FluentFin.Core.ServerAddressChoice.Allowed(server.AddressKey(), now));
	}

	private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var address) ? address.Host : "";

	/// <summary>1.22: a refusal from where this server's sign-in goes now proves nothing (it may be another device there).</summary>
	public static bool SignInIsAway(this SavedServer server, FluentFin.Core.NetworkFacts? at = null)
	{
		var now = at ?? NetworkNow();
		var (local, open) = server.Addresses();
		if (FluentFin.Core.ServerAddressChoice.TypedFor(server.AddressKey(), now) is { } typed)
		{
			return FluentFin.Core.ServerAddressChoice.IsAway(typed.Url, [], now); // a typed address not yet proven by a sign-in: its refusal forgets nothing
		}

		if (!string.IsNullOrWhiteSpace(server.SiloUrl))
		{
			var onPublicHost = HostOf(server.SiloUrl) is { Length: > 0 } host && string.Equals(host, HostOf(open), StringComparison.OrdinalIgnoreCase);
			return !onPublicHost && FluentFin.Core.ServerAddressChoice.IsAway(server.SiloUrl, server.KnownNames(now), now);
		}

		var url = FluentFin.Core.ServerAddressChoice.Decide(local, open, server.KnownNames(now), now, allowed: true).Url;
		return url == local && FluentFin.Core.ServerAddressChoice.IsAway(url, server.KnownNames(now), now);
	}

	/// <summary>
	/// 1.22 (the review's Major 1): whether a kept session's token must not be sent by itself to <paramref name="url"/>, an
	/// address of this server (Silo's own, where its logout goes): an unencrypted one that isn't on the host of the server's
	/// public address, away from the server's known networks, before the person's yes. Asked of the server itself, so it
	/// answers for one already taken off the saved list too.
	/// </summary>
	public static bool HoldsSecretAt(this SavedServer server, string? url, FluentFin.Core.NetworkFacts? at = null)
	{
		var now = at ?? NetworkNow();
		return server.SecretIsAwayAt(url, now) && !FluentFin.Core.ServerAddressChoice.Allowed(server.AddressKey(), now);
	}

	/// <summary>
	/// 1.22: <see cref="HoldsSecretAt"/> before the person's yes is counted: whether <paramref name="url"/>, an address of
	/// this server, may be another device here. The question, the offer to remember the network and the note of a chosen
	/// sign-in judge a kept Silo session's own address by it, as the server's own are judged by <see cref="SignInIsAway"/>.
	/// </summary>
	public static bool SecretIsAwayAt(this SavedServer server, string? url, FluentFin.Core.NetworkFacts? at = null)
	{
		var now = at ?? NetworkNow();
		var onPublicHost = HostOf(url ?? "") is { Length: > 0 } host && string.Equals(host, HostOf(server.Addresses().Public), StringComparison.OrdinalIgnoreCase);
		return !onPublicHost && FluentFin.Core.ServerAddressChoice.IsAway(url, server.KnownNames(now), now);
	}

	public static string GetServerUrl(this SavedServer? server) => server.GetAddressChoice().Url;

	public static bool IsLocalUrl(this string url)
	{
		Uri uri = new(url);
		var addresses = Dns.GetHostAddresses(uri.Host);
		foreach (var address in addresses)
		{
			if (IsLocalIpAddress(address))
			{
				return true;
			}
		}
		return false;
	}

	// 1.22 (the review's Minor 2): IPv6 too. A unique-local (fc00::/7), site-local or link-local address, or a .local name
	// that resolves only to one, counted as public, so a saved sign-in went to it on every network, unasked. One rule with
	// the reading of a saved server (ServerAddressChoice.Effective)
	public static bool IsLocalIpAddress(IPAddress ipAddress) => FluentFin.Core.ServerAddressChoice.IsHomeIp(ipAddress);
}