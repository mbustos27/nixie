using System.Security.Cryptography;
using System.Text;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): requests to the relay Worker (tools/friend-inbox/src/worker.js). Every request is signed: the text
/// signed is, one per line, <c>nixie-inbox-v1</c>, the relay's host, METHOD, the path with its query, the timestamp in ms and the body's
/// SHA-256 in hex, so a signature is good for one relay, one request and one body. The headers are <c>X-Key</c> (the Ed25519 key,
/// base64url), <c>X-Ts</c> and <c>X-Sig</c> (base64url). A timestamp more than 5 minutes off the relay's clock is refused.
/// </summary>
public static class InboxRequests
{
	public static string BoxPath(InboxAddress box) => $"/box/{box.BoxHash}";

	public static string PackPath(InboxAddress box, long id) => $"/box/{box.BoxHash}/{id}";

	/// <summary>The box's socket: signed as a GET of this path, so a listing's signature opens no socket.</summary>
	public static string LivePath(InboxAddress box) => $"/box/{box.BoxHash}/live";

	/// <summary>The three headers for a request by <paramref name="who"/>.</summary>
	public static IReadOnlyDictionary<string, string> Sign(InboxIdentity who, string method, Uri address, long timestampMs, byte[]? body = null)
	{
		var text = Encoding.UTF8.GetBytes($"nixie-inbox-v1\n{address.Authority}\n{method}\n{address.PathAndQuery}\n{timestampMs}\n{Convert.ToHexStringLower(SHA256.HashData(body ?? []))}");
		return new Dictionary<string, string>
		{
			["X-Key"] = Base64Url.Encode(who.Me.PublicKey),
			["X-Ts"] = timestampMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
			["X-Sig"] = Base64Url.Encode(who.Sign(text)),
		};
	}
}

/// <summary>
/// Nixie 1.21 (friend inbox): the add-friend link. The page at <c>https://&lt;site&gt;/f#&lt;code&gt;</c> keeps the code after the
/// <c>#</c> so the site never receives it, and offers "Open in Nixie" as <c>nixie://friend?code=&lt;code&gt;</c>; both give an
/// <see cref="InboxAddress"/> (or a 1.19 friend code, which is a <see cref="Friend"/>). Nothing here reaches the network.
/// </summary>
public static class FriendLink
{
	public const string Scheme = "nixie";

	/// <summary>Where the invite page is (site/).</summary>
	public const string Site = "https://nixie-app.pages.dev";

	/// <summary>The longest text looked at: a code is at most 400 characters.</summary>
	public const int MaxLength = 600;

	/// <summary>The address to share: <c>nixie://friend?code=...</c>. A code needs no escaping (base64url).</summary>
	public static string ToNixieLink(InboxAddress me) => $"{Scheme}://friend?code={me.ToCode()}";

	/// <summary>The page link for a site's address (<c>https://x.pages.dev</c>): the code after <c>#</c>.</summary>
	public static string ToPageLink(string site, InboxAddress me) => $"{site.TrimEnd('/')}/f#{me.ToCode()}";

	/// <summary>
	/// Reads a link, or a bare code, into who it names. None when it isn't one (never throws). Any web page can write one, so it is one of the two forms Nixie
	/// makes, to the letter: nothing is decoded, no other site is read, and a character no code has (a look-alike letter, a space, a %) refuses it whole.
	/// </summary>
	public static LinkedPerson? TryParse(string? link)
	{
		if (link is null || link.Length > MaxLength)
		{
			return null;
		}

		var text = link.Trim(' ', '\t', '\r', '\n');
		// Windows and some browsers put a slash after the host
		var code = After($"{Scheme}://friend?code=") ?? After($"{Scheme}://friend/?code=") ?? After($"{Site}/f#") ?? text;
		if (!code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
		{
			return null;
		}

		if (InboxAddress.TryParse(code) is { } address)
		{
			return new LinkedPerson(address, null);
		}

		return Friend.TryParse(code) is { } friend ? new LinkedPerson(null, friend) : null;

		string? After(string start) => text.StartsWith(start, StringComparison.OrdinalIgnoreCase) ? text[start.Length..] : null;
	}
}

/// <summary>Who a link names: an inbox address, or a 1.19 friend code (no inbox yet). The "Add Sam?" step shows <see cref="Name"/> and, because anyone can type that name, <see cref="Fingerprint"/>; nothing is added before the user accepts.</summary>
public sealed record LinkedPerson(InboxAddress? Inbox, Friend? Friend)
{
	public string Name => Inbox?.Name ?? Friend!.Name;

	/// <summary>What the friend can read out from their own Nixie to show the link is theirs.</summary>
	public string Fingerprint => KeyFingerprint.Of(Inbox?.PublicKey ?? Friend!.PublicKey);
}
