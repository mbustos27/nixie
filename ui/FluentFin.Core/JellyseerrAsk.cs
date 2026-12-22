namespace FluentFin.Core;

/// <summary>
/// Whether Requests may sign in to Jellyseerr by itself. Jellyseerr's sign-in posts the Jellyfin user name and password to
/// the Jellyseerr address, and every later request carries the session it answers with. The question is the one behind
/// <see cref="ServerAddressChoice"/>: <b>where can this send a password?</b>
/// <para>
/// An address that is unencrypted and not this PC belongs, on another network, to whatever device has it there. Jellyseerr's
/// address has no "home network" saved with it (and the server it belongs to may be saved by a public address, with no
/// network names at all), so the rule is its own: on a network that isn't remembered FOR THAT ADDRESS, nothing is sent, and
/// the page asks. The person's press signs in; only once that worked is the network remembered for the address (and only a
/// network with a name of its own: <see cref="ServerAddressChoice.CanRemember"/>; elsewhere the yes holds for this run).
/// Connecting an address in the Jellyseerr form is the same yes. An https address, or this PC's own, is never asked about.
/// </para>
/// </summary>
public static class JellyseerrAsk
{
	/// <summary>The button under the question.</summary>
	public const string Button = "Sign in";

	/// <summary>An address as it is compared and kept: trimmed, no trailing slash, case aside.</summary>
	public static string Normal(string? url) => (url ?? "").Trim().TrimEnd('/').ToLowerInvariant();

	/// <summary>What this run's yes for an address is kept under (<see cref="ServerAddressChoice.Allow"/>).</summary>
	public static string KeyOf(string? url) => "jellyseerr:" + Normal(url);

	/// <summary>Whether a password sent to the address could reach another device on another network: unencrypted, and not this PC.</summary>
	public static bool Risky(string? url) =>
		!string.IsNullOrWhiteSpace(url) && !ServerAddressChoice.IsEncrypted(url) && !ServerAddressChoice.IsThisPc(url);

	/// <summary>Whether this network is remembered for the address (never a network with only a general name, or none).</summary>
	public static bool Remembered(string? url, IReadOnlyDictionary<string, List<List<string>>>? remembered, NetworkFacts now) =>
		ServerAddressChoice.CanRemember(now)
		&& remembered is not null
		&& remembered.TryGetValue(Normal(url), out var networks)
		&& networks.Any(names => names.SequenceEqual(now.Names, StringComparer.Ordinal));

	/// <summary>Whether nothing may be sent to the address now without the person's press.</summary>
	public static bool AsksFirst(string? url, IReadOnlyDictionary<string, List<List<string>>>? remembered, NetworkFacts now) =>
		Risky(url) && !Remembered(url, remembered, now) && !ServerAddressChoice.Allowed(KeyOf(url), now);

	/// <summary>The question on the Requests page.</summary>
	public static string Question(string url, NetworkFacts now) =>
		$"Sign in to {Name} at {url.Trim()} on this network? It isn't encrypted, so only do this on a network you trust."
		+ (ServerAddressChoice.CanRemember(now) ? "" : ServerAddressChoice.AskEachTime(now));

	/// <summary>The line when the sign-in the person asked for didn't work: nothing was remembered.</summary>
	public static string NotSignedIn(string url) =>
		$"Couldn't sign in to {Name} at {url.Trim()}. Check the address, then try again.";

	private const string Name = "Jellyseerr";

	/// <summary>
	/// A sign-in the person asked for worked: the yes holds for this network in this run, and a network with a name of its
	/// own is remembered for the address. True when <paramref name="remembered"/> changed (the caller saves it).
	/// </summary>
	public static bool Remember(string? url, IDictionary<string, List<List<string>>> remembered, NetworkFacts now)
	{
		if (!Risky(url))
		{
			return false;
		}

		ServerAddressChoice.Allow(KeyOf(url), now);
		if (!ServerAddressChoice.CanRemember(now))
		{
			return false;
		}

		var key = Normal(url);
		if (!remembered.TryGetValue(key, out var networks))
		{
			remembered[key] = networks = [];
		}

		if (networks.Any(names => names.SequenceEqual(now.Names, StringComparer.Ordinal)))
		{
			return false;
		}

		networks.Add([.. now.Names]);
		return true;
	}

	/// <summary>Every network remembered for the address is forgotten, and this run's yes. True when <paramref name="remembered"/> changed.</summary>
	public static bool Forget(string? url, IDictionary<string, List<List<string>>> remembered)
	{
		ServerAddressChoice.Forget(KeyOf(url));
		return remembered.Remove(Normal(url));
	}
}
