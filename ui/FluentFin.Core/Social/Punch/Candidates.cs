using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace FluentFin.Core.Social.Punch;

/// <summary>
/// Nixie 1.20 (hole punching): the addresses a friend could try to reach this PC at (the public one a STUN server saw, this PC's own network
/// addresses, a global IPv6 one) and the rules for the ones that come back from a friend. A candidate from outside is a stranger's input: Nixie
/// sends a small packet to each, so loopback, multicast, broadcast, "any", link-local addresses and port 0 are refused, and no more than
/// <see cref="Max"/> are kept.
/// </summary>
public static class CandidateRules
{
	public const int Max = 8;

	/// <summary>An address and port that could be a friend's: not loopback, not "any", not multicast, not broadcast, not link-local, not reserved; port 1 to 65535.</summary>
	public static bool IsUsable(IPAddress address, int port) => port is >= 1 and <= 65535 && IsUsableAddress(address);

	public static bool IsUsableAddress(IPAddress address)
	{
		if (address.IsIPv4MappedToIPv6)
		{
			address = address.MapToIPv4();
		}

		if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.None) || address.IsIPv6Multicast
			|| address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
		{
			return false;
		}

		if (address.AddressFamily == AddressFamily.InterNetwork)
		{
			var b = address.GetAddressBytes();
			return b[0] is not (0 or >= 224) && !(b[0] == 169 && b[1] == 254); // "this network", multicast, reserved and broadcast; link-local
		}

		return address.AddressFamily == AddressFamily.InterNetworkV6;
	}

	/// <summary>"203.0.113.5:49152" or "[2001:db8::1]:49152".</summary>
	public static string Format(IPEndPoint ep) => ep.Address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ep.Address}]:{ep.Port}" : $"{ep.Address}:{ep.Port}";

	/// <summary>Reads one candidate; null for anything that isn't an address and a port, or that isn't usable (unless <paramref name="allowLoopback"/>, which tests set).</summary>
	public static IPEndPoint? TryParse(string? text, bool allowLoopback = false)
	{
		if (string.IsNullOrEmpty(text) || text.Length > 60 || !IPEndPoint.TryParse(text, out var ep) || ep.Port == 0)
		{
			return null;
		}

		ep = PunchSocket.Plain(ep);
		return IsUsable(ep.Address, ep.Port) || (allowLoopback && ep.Port is >= 1 and <= 65535 && IPAddress.IsLoopback(ep.Address)) ? ep : null;
	}

	/// <summary>The usable candidates of a list, once each, in order, at most <see cref="Max"/>.</summary>
	public static List<IPEndPoint> Clean(IEnumerable<string?>? texts, bool allowLoopback = false)
	{
		var list = new List<IPEndPoint>();
		foreach (var text in texts ?? [])
		{
			if (list.Count < Max && TryParse(text, allowLoopback) is { } ep && !list.Contains(ep))
			{
				list.Add(ep);
			}
		}

		return list;
	}

	/// <summary>
	/// What this PC reaches the network by: its IPv4 addresses on the networks that are up (a friend on the same network or VPN connects to these) and
	/// its global IPv6 addresses, each with <paramref name="port"/>. Loopback and link-local addresses are not listed.
	/// </summary>
	public static List<IPEndPoint> Local(int port, bool ipv6)
	{
		var found = new List<IPEndPoint>();
		try
		{
			foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
			{
				foreach (var a in nic.GetIPProperties().UnicastAddresses.Select(u => u.Address))
				{
					var global6 = a.AddressFamily == AddressFamily.InterNetworkV6 && ipv6 && IsGlobalV6(a);
					if ((a.AddressFamily == AddressFamily.InterNetwork || global6) && IsUsableAddress(a))
					{
						found.Add(new IPEndPoint(a, port));
					}
				}
			}
		}
		catch (NetworkInformationException)
		{
			// no list of networks: only what a STUN server saw is offered
		}

		return found;
	}

	/// <summary>A global IPv6 address (2000::/3): not link-local, not a unique-local (fc00::/7) one.</summary>
	public static bool IsGlobalV6(IPAddress address) => address.AddressFamily == AddressFamily.InterNetworkV6 && (address.GetAddressBytes()[0] & 0xE0) == 0x20;

	/// <summary>The public IPv4 range check a hard-to-reach address shows in: a "public" address that is private or shared (100.64.0.0/10) is a carrier's or a VPN's.</summary>
	public static bool IsPrivateOrShared(IPAddress address)
	{
		if (address.AddressFamily != AddressFamily.InterNetwork)
		{
			return false;
		}

		var b = address.GetAddressBytes();
		return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and <= 127);
	}
}

/// <summary>The STUN servers a person typed: "host" or "host:port", one per line, at most four, each a name or an address.</summary>
public static class StunServers
{
	public const int Max = 4;
	public const string Default = "stun.l.google.com:19302\nstun.cloudflare.com:3478";

	/// <summary>The good lines (host and port), and the lines that were left out.</summary>
	public static (List<(string Host, int Port)> Good, List<string> Skipped) Parse(string? text)
	{
		var good = new List<(string, int)>();
		var skipped = new List<string>();
		foreach (var raw in (text ?? "").Split(['\n', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			var line = raw.StartsWith("stun:", StringComparison.OrdinalIgnoreCase) ? raw[5..] : raw;
			var one = TryOne(line);
			if (one is null || good.Count >= Max && !good.Contains(one.Value))
			{
				skipped.Add(raw.Length > 40 ? raw[..40] : raw);
			}
			else if (!good.Contains(one.Value))
			{
				good.Add(one.Value);
			}
		}

		return (good, skipped);
	}

	private static (string, int)? TryOne(string line)
	{
		var host = line;
		var port = 3478;
		if (line.StartsWith('['))
		{
			var close = line.IndexOf(']');
			if (close < 0)
			{
				return null;
			}

			host = line[1..close];
			if (close + 1 < line.Length && (line[close + 1] != ':' || !int.TryParse(line[(close + 2)..], out port)))
			{
				return null;
			}
		}
		else if (line.Count(c => c == ':') == 1)
		{
			var at = line.IndexOf(':');
			host = line[..at];
			if (!int.TryParse(line[(at + 1)..], out port))
			{
				return null;
			}
		}

		var ok = host.Length is > 0 and <= 253 && port is >= 1 and <= 65535
			&& (IPAddress.TryParse(host, out var ip) ? CandidateRules.IsUsableAddress(ip) : host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') && host.Contains('.'));
		return ok ? (host, port) : null;
	}

	/// <summary>The addresses of a server (an address as it is, a name through DNS: at most two IPv4 and two IPv6). Empty when it can't be found in time.</summary>
	public static async Task<List<IPEndPoint>> ResolveAsync((string Host, int Port) server, TimeSpan within, CancellationToken cancel)
	{
		if (IPAddress.TryParse(server.Host, out var literal))
		{
			return [new IPEndPoint(literal, server.Port)];
		}

		try
		{
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			limit.CancelAfter(within);
			var all = await Dns.GetHostAddressesAsync(server.Host, limit.Token).ConfigureAwait(false);
			var usable = all.Where(CandidateRules.IsUsableAddress).ToList();
			return usable.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Take(2).Concat(usable.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6).Take(2))
				.Select(a => new IPEndPoint(a, server.Port)).ToList();
		}
		catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
		{
			return [];
		}
	}
}
