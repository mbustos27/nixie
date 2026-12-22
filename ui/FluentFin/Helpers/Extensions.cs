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
	public static string AddressKey(this SavedServer server) =>
		server.Id is { Length: > 0 } id ? id : $"at:{server.LocalUrl}|{server.PublicUrl}|{server.SiloUrl}";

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
		return FluentFin.Core.ServerAddressChoice.Decide(server.LocalUrl, server.PublicUrl, server.LocalNetworkNames, now, FluentFin.Core.ServerAddressChoice.Allowed(server.AddressKey(), now));
	}

	/// <summary>
	/// 1.22: where a saved sign-in to this server goes now, and whether to ask first. A Silo server's goes to Silo's own
	/// address: one that isn't on the host of the server's public address is a local one, by the same rule.
	/// </summary>
	public static FluentFin.Core.AddressChoice SignInChoice(this SavedServer server, FluentFin.Core.NetworkFacts? at = null)
	{
		var now = at ?? NetworkNow();
		return string.IsNullOrWhiteSpace(server.SiloUrl)
			? server.GetAddressChoice(now)
			: new(server.SiloUrl, server.SignInIsAway(now) && !FluentFin.Core.ServerAddressChoice.Allowed(server.AddressKey(), now));
	}

	private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var address) ? address.Host : "";

	/// <summary>1.22: a refusal from where this server's sign-in goes now proves nothing (it may be another device there).</summary>
	public static bool SignInIsAway(this SavedServer server, FluentFin.Core.NetworkFacts? at = null)
	{
		var now = at ?? NetworkNow();
		if (!string.IsNullOrWhiteSpace(server.SiloUrl))
		{
			var onPublicHost = HostOf(server.SiloUrl) is { Length: > 0 } host && string.Equals(host, HostOf(server.PublicUrl), StringComparison.OrdinalIgnoreCase);
			return !onPublicHost && FluentFin.Core.ServerAddressChoice.IsAway(server.SiloUrl, server.LocalNetworkNames, now);
		}

		var url = FluentFin.Core.ServerAddressChoice.Decide(server.LocalUrl, server.PublicUrl, server.LocalNetworkNames, now, allowed: true).Url;
		return url == server.LocalUrl && FluentFin.Core.ServerAddressChoice.IsAway(url, server.LocalNetworkNames, now);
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

	public static bool IsLocalIpAddress(IPAddress ipAddress)
	{
		// 1.22 (the review's Minor 2): IPv6 too. A unique-local (fc00::/7), site-local or link-local address, or a .local
		// name that resolves only to one, counted as public, so a saved sign-in went to it on every network, unasked
		if (ipAddress.IsIPv4MappedToIPv6)
		{
			ipAddress = ipAddress.MapToIPv4();
		}

		if (ipAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
		{
			return ipAddress.IsIPv6LinkLocal || ipAddress.IsIPv6SiteLocal || ipAddress.IsIPv6UniqueLocal;
		}

		byte[] bytes = ipAddress.GetAddressBytes();
		// Check for local IP ranges (e.g., 192.168.x.x, 10.x.x.x, 172.16.x.x - 172.31.x.x), and link-local 169.254.x.x
		return (bytes[0] == 10) || (bytes[0] == 172 && (bytes[1] >= 16 && bytes[1] <= 31)) || (bytes[0] == 192 && bytes[1] == 168)
			|| (bytes[0] == 169 && bytes[1] == 254);
	}
}