namespace FluentFin.Core;

/// <summary>What Windows says of the network now: whether it reports internet, and the connected networks' names.</summary>
public readonly record struct NetworkFacts(bool InternetAvailable, IReadOnlyList<string> Names);

/// <summary>
/// The address to use for a saved server now. <paramref name="AskFirst"/>: nothing secret (a saved password, a saved token)
/// may be sent there by itself: the person is asked first (<see cref="ServerAddressChoice"/>).
/// </summary>
public readonly record struct AddressChoice(string Url, bool AskFirst);

/// <summary>
/// 1.22 (S3, S4, redone): which of a saved server's two addresses (the one for its own network, the public one) is used now,
/// and whether a saved sign-in may be sent there without asking. The question behind every rule here: <b>where can this send
/// a password?</b>
/// <para>
/// A local address is a home-network address (192.168.1.20). On another network that address belongs to whatever device has
/// it there. So a saved password or token is sent to an unencrypted local address by itself only on the network the address
/// was saved on (by its names; a network that copies those names passes, as it always did). Anywhere else the person is asked
/// first, once per network and run. That holds with internet reported or not: until 1.22 "no internet reported" (a captive
/// or filtered network, some VPNs) used the local address on every network, without asking.
/// </para>
/// <para>
/// A matching server id from the address's public info is not proof: the id is public, and a hostile device can repeat it.
/// An https address is: its certificate is checked before anything is sent. An address of this PC itself (localhost) is
/// this PC on every network.
/// </para>
/// </summary>
public static class ServerAddressChoice
{
	private static readonly Lock Gate = new();
	private static readonly Dictionary<string, NetworkFacts> AllowedAt = new(StringComparer.Ordinal);
	private static readonly HashSet<string> ClosedOffers = new(StringComparer.Ordinal);

	/// <summary>The network a local address was saved on: the same names, and at least one (no names at all prove nothing).</summary>
	public static bool OnItsNetwork(IReadOnlyList<string> localNetworkNames, NetworkFacts now) =>
		localNetworkNames.Count > 0 && now.Names.SequenceEqual(localNetworkNames, StringComparer.Ordinal);

	/// <summary>
	/// The names to judge a server's local address by now: the current network's when the person chose to trust it
	/// (<paramref name="trusted"/>), else the names the address was saved with. A network with no name is never trusted.
	/// </summary>
	public static IReadOnlyList<string> KnownNames(IReadOnlyList<string> localNetworkNames, IEnumerable<IReadOnlyList<string>> trusted, NetworkFacts now) =>
		CanRemember(now) && trusted.Any(t => t.SequenceEqual(now.Names, StringComparer.Ordinal)) ? now.Names : localNetworkNames;

	/// <summary>
	/// A name Windows gives a network it knows nothing of: "Network", "Network 2" (any number), "Unidentified network",
	/// "Identifying...", or none. Many unrelated networks share these (a hotel's cable, a friend's router), so such a name
	/// says nothing about where this PC is. Only Windows' English names are known here.
	/// </summary>
	public static bool IsGenericName(string? name)
	{
		var text = (name ?? "").Trim();
		if (text.Length == 0 || text.Equals("Unidentified network", StringComparison.OrdinalIgnoreCase) || text.TrimEnd('.', '\u2026').Equals("Identifying", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		const string network = "Network";
		return text.StartsWith(network, StringComparison.OrdinalIgnoreCase)
			&& (text.Length == network.Length || (text[network.Length] == ' ' && text.Length > network.Length + 1 && text[(network.Length + 1)..].All(char.IsAsciiDigit)));
	}

	/// <summary>
	/// Whether this network can be remembered for a server: it has a name of its own. One with no name, or only general
	/// names (<see cref="IsGenericName"/>), never is: the person is asked each time there.
	/// </summary>
	public static bool CanRemember(NetworkFacts now) => now.Names.Any(name => !IsGenericName(name));

	/// <summary>Added to the question on a network that can't be remembered: why it is asked each time.</summary>
	public static string AskEachTime(NetworkFacts now) => now.Names.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) is { } name
		? $" Windows calls this network only “{name.Trim()}”, so {AppIdentity.Name} asks each time."
		: $" Windows gives no name for this network, so {AppIdentity.Name} asks each time.";

	/// <summary>
	/// The offer on the server list, after a sign-in the person chose here worked: said, never done by itself. It says what
	/// remembering means before the button is pressed (the security review: the warning came only after the press): the
	/// sign-in goes by itself here, to an address that isn't encrypted. It can be closed without choosing
	/// (<see cref="CloseOffer"/>).
	/// </summary>
	public static string RememberOffer(string serverName, string url) =>
		$"Sign in to {serverName} by itself on this network from now on? Its address, {url}, isn't encrypted, so only do this on a network you trust.";

	/// <summary>The offer's button.</summary>
	public const string RememberButton = "Remember this network";

	/// <summary>What the offer's button did.</summary>
	public static string Remembered(string serverName) =>
		$"{AppIdentity.Name} signs in to {serverName} by itself on this network now.";

	/// <summary>The offer was closed without choosing: it isn't shown again for this server on this network in this run.</summary>
	public static void CloseOffer(string? serverId, NetworkFacts now)
	{
		if (string.IsNullOrWhiteSpace(serverId))
		{
			return;
		}

		lock (Gate)
		{
			ClosedOffers.Add(OfferKey(serverId, now));
		}
	}

	public static bool OfferClosed(string? serverId, NetworkFacts now)
	{
		lock (Gate)
		{
			return !string.IsNullOrWhiteSpace(serverId) && ClosedOffers.Contains(OfferKey(serverId, now));
		}
	}

	/// <summary>A new run (tests): no offer was closed.</summary>
	internal static void ForgetClosedOffers()
	{
		lock (Gate)
		{
			ClosedOffers.Clear();
		}
	}

	private static string OfferKey(string serverId, NetworkFacts now) => serverId + "\n" + string.Join("\n", now.Names);

	/// <summary>The undo, in a saved server's menu: every network remembered for it is forgotten.</summary>
	public const string AskAgainButton = "Forget remembered networks";

	/// <summary>What the undo did.</summary>
	public static string AskAgainDone(string serverName) =>
		$"{AppIdentity.Name} asks before signing in to {serverName} on this network again.";

	/// <summary>
	/// Whether an IP address is a home-network one: IPv4 private (10/8, 172.16/12, 192.168/16) or link-local (169.254/16);
	/// IPv6 unique-local (fc00::/7), site-local or link-local; an IPv4 one written as IPv6 by its IPv4 form.
	/// </summary>
	public static bool IsHomeIp(System.Net.IPAddress address)
	{
		if (address.IsIPv4MappedToIPv6)
		{
			address = address.MapToIPv4();
		}

		if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
		{
			return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal;
		}

		var bytes = address.GetAddressBytes();
		return bytes.Length == 4 && (bytes[0] == 10 || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) || (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 169 && bytes[1] == 254));
	}

	/// <summary>Whether the address is written as a home-network IP address (no name is looked up: this is read on the start path).</summary>
	public static bool IsHomeLiteral(string? url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var address)
		&& System.Net.IPAddress.TryParse(address.Host.Trim('[', ']'), out var ip) && IsHomeIp(ip);

	/// <summary>
	/// A saved server's two addresses as they are judged now. Until 1.22 a private or link-local IPv6 address counted as
	/// public and was saved as the public one, with no network: a saved sign-in went to it on every network, unasked. Read
	/// now, a public address written as a home-network IP address is a local one: it takes the local address's place when
	/// that is empty, and is never the public one. The saved server itself is not rewritten (an older Nixie reads the same file).
	/// </summary>
	public static (string Local, string Public) Effective(string? localUrl, string? publicUrl)
	{
		var local = string.IsNullOrWhiteSpace(localUrl) ? "" : localUrl;
		var open = string.IsNullOrWhiteSpace(publicUrl) ? "" : publicUrl;
		return IsHomeLiteral(open) ? (local.Length > 0 ? local : open, "") : (local, open);
	}

	/// <summary>Whether the address is checked by its certificate before anything is sent (https).</summary>
	public static bool IsEncrypted(string? url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps;

	/// <summary>Whether the address is this PC itself (localhost, 127.0.0.1, [::1]): the same device on every network.</summary>
	public static bool IsThisPc(string? url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var address)
		&& (address.IsLoopback || (System.Net.IPAddress.TryParse(address.Host.Trim('[', ']'), out var ip) && System.Net.IPAddress.IsLoopback(ip)));

	/// <summary>
	/// Whether a saved sign-in sent to <paramref name="localUrl"/> now could reach another device than the server: an
	/// unencrypted local address, not this PC's own, on a network that isn't the one it was saved on.
	/// </summary>
	public static bool IsAway(string? localUrl, IReadOnlyList<string> localNetworkNames, NetworkFacts now) =>
		!string.IsNullOrWhiteSpace(localUrl) && !OnItsNetwork(localNetworkNames, now) && !IsEncrypted(localUrl) && !IsThisPc(localUrl);

	/// <summary>The address to use, and whether to ask before a saved sign-in is sent there. See the class.</summary>
	/// <param name="allowed">The person said yes to signing in at the local address on this network in this run (<see cref="Allowed"/>).</param>
	public static AddressChoice Decide(string? localUrl, string? publicUrl, IReadOnlyList<string> localNetworkNames, NetworkFacts now, bool allowed = false)
	{
		var local = string.IsNullOrWhiteSpace(localUrl) ? "" : localUrl;
		var open = string.IsNullOrWhiteSpace(publicUrl) ? "" : publicUrl;
		if (OnItsNetwork(localNetworkNames, now))
		{
			return new(local.Length > 0 ? local : open, false);
		}

		// another network: the public address when there is one (with no internet reported too: it is the one that can be
		// right here, and the local one is never tried by itself)
		if (open.Length > 0)
		{
			return new(open, false);
		}

		// only a local address: used, but nothing secret goes to an unencrypted one here without the person's yes
		return new(local, IsAway(local, localNetworkNames, now) && !allowed);
	}

	/// <summary>What the person's yes to a server is kept under: its id, else its addresses (a server saved with no id).</summary>
	public static string KeyOf(Settings.SavedServer server) =>
		server.Id is { Length: > 0 } id ? id : $"at:{server.LocalUrl}|{server.PublicUrl}|{server.SiloUrl}";

	/// <summary>The person said yes: sign in at this server's local address on this network (this run only, this network only).</summary>
	public static void Allow(string? serverId, NetworkFacts now)
	{
		if (string.IsNullOrWhiteSpace(serverId))
		{
			return;
		}

		lock (Gate)
		{
			AllowedAt[serverId] = now with { Names = [.. now.Names] };
		}
	}

	public static bool Allowed(string? serverId, NetworkFacts now)
	{
		lock (Gate)
		{
			return !string.IsNullOrWhiteSpace(serverId) && AllowedAt.TryGetValue(serverId, out var at) && Same(at, now);
		}
	}

	/// <summary>Forgets what was allowed: for a server removed from the list (null: everything; tests).</summary>
	public static void Forget(string? serverId = null)
	{
		lock (Gate)
		{
			if (serverId is null)
			{
				AllowedAt.Clear();
				TypedAt.Clear();
			}
			else
			{
				AllowedAt.Remove(serverId);
				TypedAt.Remove(serverId);
			}
		}
	}

	// ---- an address typed for a server that is already saved (the security review's Major, the recheck)

	private static readonly Dictionary<string, (string Url, bool Local, NetworkFacts At)> TypedAt = new(StringComparer.Ordinal);

	/// <summary>
	/// The person typed <paramref name="url"/> and it answered with a saved server's id. The id is public, so that proves
	/// nothing: the saved server keeps its addresses and its network. The typed address is where this run's sign-in to it
	/// goes, on this network only (memory only), and it is saved only once a sign-in there worked (<see cref="TypedFor"/>).
	/// </summary>
	public static void Typed(string? serverId, string url, bool local, NetworkFacts now)
	{
		if (string.IsNullOrWhiteSpace(serverId))
		{
			return;
		}

		lock (Gate)
		{
			TypedAt[serverId] = (url, local, now with { Names = [.. now.Names] });
		}
	}

	/// <summary>The address typed for this server in this run on this network, and whether it is a home-network one; null: none.</summary>
	public static (string Url, bool Local)? TypedFor(string? serverId, NetworkFacts now)
	{
		lock (Gate)
		{
			return !string.IsNullOrWhiteSpace(serverId) && TypedAt.TryGetValue(serverId, out var typed) && Same(typed.At, now) ? (typed.Url, typed.Local) : null;
		}
	}

	/// <summary>The typed address is dropped: the server's row was pressed, the sign-in was left, or it was settled.</summary>
	public static void ForgetTyped(string? serverId)
	{
		lock (Gate)
		{
			if (!string.IsNullOrWhiteSpace(serverId))
			{
				TypedAt.Remove(serverId);
			}
		}
	}

	/// <summary>
	/// Whether two addresses are one: the same scheme, host (whatever its case), port (written or the scheme's own:
	/// http://host is http://host:80) and path, a trailing slash or not.
	/// </summary>
	public static bool SameAddress(string? a, string? b)
	{
		if (!Uri.TryCreate(a?.Trim(), UriKind.Absolute, out var one) || !Uri.TryCreate(b?.Trim(), UriKind.Absolute, out var other))
		{
			return !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim().TrimEnd('/'), b?.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
		}

		return string.Equals(one.Scheme, other.Scheme, StringComparison.OrdinalIgnoreCase)
			&& string.Equals(one.Host, other.Host, StringComparison.OrdinalIgnoreCase)
			&& one.Port == other.Port
			&& string.Equals(one.AbsolutePath.TrimEnd('/'), other.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal);
	}

	/// <summary>The same network as far as Windows tells: the same names, the same internet state.</summary>
	public static bool Same(NetworkFacts a, NetworkFacts b) =>
		a.InternetAvailable == b.InternetAvailable && a.Names.SequenceEqual(b.Names, StringComparer.Ordinal);

	/// <summary>Why a saved sign-in wasn't sent by itself, and what the person can do (the server list shows it).</summary>
	public static string NotByItself(string serverName, string url) =>
		$"{AppIdentity.Name} didn't sign in to {serverName} by itself. Its saved address ({url}) is a home-network address without encryption, and this isn't the network it was saved on. Select {serverName} in the list to sign in here.";

	/// <summary>A typed password that was not sent, on the sign-in page: why, and what the person can do.</summary>
	public static string NotSentYet(string serverName, string url) =>
		$"The password wasn't sent. {serverName}'s saved address ({url}) is a home-network address without encryption, and this isn't the network it was saved on. Go back to the server list and select {serverName} to sign in here.";

	/// <summary>
	/// A refusal (401) from an address that may be another device: the saved sign-in is kept (a device at a borrowed address
	/// must not be able to make Nixie forget it).
	/// </summary>
	public static string RefusedAway(string serverName, string url) =>
		$"The device at {url} refused the sign-in to {serverName}. The saved sign-in is kept: this isn't the network that address was saved on, so it may be another device.";

	/// <summary>A kept Silo sign-in held away from home, for a server saved without a Silo address: its row can't ask.</summary>
	public const string AddBySiloAddress = "Add this server by its Silo address to sign in here.";

	/// <summary>The question, on the first press of the server's row: the second press is the yes.</summary>
	public static string AskWords(string serverName, string url) =>
		$"{serverName}'s saved address ({url}) is a home-network address without encryption, and this isn't the network it was saved on. Signing in sends the saved sign-in, or the password you type, to whatever device answers at that address here. Select {serverName} again to sign in anyway.";

}
