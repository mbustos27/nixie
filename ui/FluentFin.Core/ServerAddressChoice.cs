namespace FluentFin.Core;

/// <summary>
/// 1.21.1 (S3, S4): which of a saved server's two addresses (the one for its own network, the public one) is used now. The rule
/// was the app's (SavedServerExtensions.GetServerUrl) and read Windows' network facts itself, so nothing could test it:
/// <list type="bullet">
/// <item>with no internet reported it answered the local address whatever that held: the server's own LAN address (unreachable
/// from here) or nothing, right after the public address had answered, so the sign-in failed with no way in;</item>
/// <item>away from home it answered an empty public address while the local one held the address that works.</item>
/// </list>
/// Now: the address that answered on this network in this run comes first; then the old preference (local with no internet or
/// on the server's own network, else public); and never an empty address while the other is filled.
/// </summary>
public static class ServerAddressChoice
{
	private static readonly Lock Gate = new();
	private static readonly Dictionary<string, (string Url, bool Internet, string[] Networks)> Answered = new(StringComparer.Ordinal);

	/// <summary>The address to use: see the class. "" only when the server has no address at all.</summary>
	/// <param name="answered">The address that answered on this network in this run (<see cref="AnsweredFor"/>), if any.</param>
	public static string Pick(string? localUrl, string? publicUrl, bool internetAvailable, IReadOnlyList<string> networkNames, IReadOnlyList<string> localNetworkNames,
		string? answered = null)
	{
		if (!string.IsNullOrWhiteSpace(answered))
		{
			return answered;
		}

		var local = localUrl ?? "";
		var open = publicUrl ?? "";
		var preferLocal = !internetAvailable || networkNames.SequenceEqual(localNetworkNames, StringComparer.Ordinal);
		var (first, other) = preferLocal ? (local, open) : (open, local);
		return !string.IsNullOrWhiteSpace(first) ? first : other;
	}

	/// <summary>
	/// <paramref name="url"/> just answered for the server <paramref name="serverId"/>, on this network: it is the one used until the
	/// network changes or Nixie closes (kept in memory only).
	/// </summary>
	public static void NoteAnswered(string? serverId, string? url, bool internetAvailable, IReadOnlyList<string> networkNames)
	{
		if (string.IsNullOrWhiteSpace(serverId) || string.IsNullOrWhiteSpace(url))
		{
			return;
		}

		lock (Gate)
		{
			Answered[serverId] = (url, internetAvailable, [.. networkNames]);
		}
	}

	/// <summary>The address that answered for this server on this very network in this run; null on another network, or when none did.</summary>
	public static string? AnsweredFor(string? serverId, bool internetAvailable, IReadOnlyList<string> networkNames)
	{
		if (string.IsNullOrWhiteSpace(serverId))
		{
			return null;
		}

		lock (Gate)
		{
			return Answered.TryGetValue(serverId, out var kept) && kept.Internet == internetAvailable && kept.Networks.SequenceEqual(networkNames, StringComparer.Ordinal)
				? kept.Url
				: null;
		}
	}

	/// <summary>Forgets what answered (a server removed; tests).</summary>
	public static void Forget(string? serverId = null)
	{
		lock (Gate)
		{
			if (serverId is null)
			{
				Answered.Clear();
			}
			else
			{
				Answered.Remove(serverId);
			}
		}
	}
}
