using System.Text.RegularExpressions;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Removes access tokens from text that goes to a log: the backend's stderr and protocol lines FluentFin logs.
/// Covers the forms docs/BRIDGE.md names (<c>accessToken</c>, <c>api_key=</c>, <c>X-Emby-Token</c>, <c>Authorization</c>)
/// as JSON, Python reprs, query strings and HTTP headers. 1.11 (silo, S0; the review's Major): and Silo's (§1, §7): a stream's
/// signed reference <c>st=</c>, <c>token=</c>, <c>X-Profile-Token</c>, and every value of a <c>headers</c> object (a plan's stream headers).
/// </summary>
public static partial class BridgeRedaction
{
	public const string Mask = "***";

	public static string Redact(string? text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return text ?? "";
		}

		// devlogs (2026-12-06, the review's Major): mpv's http-header-fields as its v level echoes it (Set property:
		// http-header-fields=["X-Stream-Key: x"], Setting option 'http-header-fields' = '...'): the names only, nothing of a value
		text = HeaderFields().Replace(text, m => m.Groups["pre"].Value + "["
			+ string.Join(", ", m.Groups["rest"].Value.Split(',').Select(part => HeaderName().Match(part)).Where(n => n.Success).Select(n => $"{n.Groups["name"].Value}: {Mask}"))
			+ "]");

		// 1.11 (silo): "headers": {"X-Stream": "x", ...} / 'headers': {...}: every value, the names kept
		// 1.23.4: also an object or a value that is never closed on its line (a line cut short): to the line's end, never past it
		text = HeadersObject().Replace(text, m => m.Groups["pre"].Value
			+ HeaderObjectValue().Replace(m.Groups["body"].Value, v => v.Groups["pre"].Value + Opening(v) + Mask + Closing(v)) + m.Groups["close"].Value);

		// Authorization: MediaBrowser Client="FluentFin", ..., Token="x"  (header text, also inside other quotes)
		// 1.23.4: before the quoted pairs. A quoted Authorization value with this inside it in the same quotes
		// (Authorization="MediaBrowser Token="x"") ends, for the pair's pattern, at the quote after Token=, and the token stood after it
		text = TokenAttribute().Replace(text, m => m.Groups["pre"].Value + Mask);

		// "accessToken": "x" / 'AccessToken': 'x' / "X-Emby-Token": "x" / "Authorization": "MediaBrowser ... Token=\"x\""
		// 1.23.4: also inside escaped JSON ({\"token\": \"x\"}), and a bare key with a quoted value (token=\"x\")
		text = QuotedKeyValue().Replace(text, m => m.Groups["pre"].Value + Opening(m) + Mask + Closing(m));
		text = BareKeyQuotedValue().Replace(text, m => m.Groups["pre"].Value + Opening(m) + Mask + Closing(m));

		// X-Emby-Token: x / X-MediaBrowser-Token=x / Authorization: Bearer x (header lines)
		text = HeaderValue().Replace(text, m => m.Groups["pre"].Value + Mask);

		// ?api_key=x / &ApiKey=x / accessToken=x
		text = QueryValue().Replace(text, Mask);

		// 1.23.2: a play's own id, in a state event ("playSessionId": "x") or an address (PlaySessionId=x): its short name for a log
		text = PlayIdValue().Replace(text, m => m.Groups["pre"].Value + Opening(m) + PlayForLog(m.Groups["v"].Value) + Closing(m));
		text = PlayIdQuery().Replace(text, m => PlayForLog(m.Value));

		// and where Silo carries it in the path: /api/v2/stream/x, /api/v2/playback/transcode/x/..., /api/v2/playback/x/progress
		text = PlayIdPath().Replace(text, m => m.Groups["pre"].Value + (IsPlaybackWord(m.Groups["id"].Value) ? m.Groups["id"].Value : PlayForLog(m.Groups["id"].Value)));

		return text;
	}

	/// <summary>
	/// Nixie 1.23.2: a play's own id (<c>PlaySessionId</c>) as a log names it: "p-" and eight hex digits of its SHA-256. The id itself
	/// is of use to whoever holds it while the play lasts (a Silo server takes it alone for that play's video), and a log is sent to
	/// people; the short name still tells one play from another, and is the same on every line about a play. A name that is already
	/// one stays as it is (a line can pass here twice). Only for logs: every report to the server carries the real id.
	/// </summary>
	public static string PlayForLog(string? playSessionId)
	{
		if (string.IsNullOrEmpty(playSessionId))
		{
			return "(none)";
		}

		if (PlayName().IsMatch(playSessionId))
		{
			return playSessionId;
		}

		var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(playSessionId));
		return "p-" + Convert.ToHexStringLower(hash.AsSpan(0, 4));
	}

	/// <summary>
	/// devlogs (2026-12-06, the review's Major): one of mpv's own log lines (the in-process mpv's, at <c>v</c> in a detailed run):
	/// every URL's whole query masked, whatever its parameters are called (a signed link's <c>sig=</c>, <c>exp=</c>, a CDN's own),
	/// then <see cref="Redact"/> as for any line.
	/// </summary>
	public static string RedactMpv(string? text) =>
		string.IsNullOrEmpty(text) ? text ?? "" : Redact(UrlQuery().Replace(text, m => m.Groups["url"].Value + "?" + Mask));
	/// <summary>
	/// A server URL as a log may show it: scheme, host and port only. No user info (a URL may carry a password), no path, no
	/// query (it may carry an api_key). "(none)" for no URL, "(unreadable)" for one that does not parse.
	/// </summary>
	public static string ServerForLog(string? url) =>
		string.IsNullOrWhiteSpace(url) ? "(none)"
		: Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host) ? $"{uri.Scheme}://{uri.Authority}"
		: "(unreadable)";

	/// <summary>
	/// Nixie 1.23.4: a quoted value after its opening quote (the group <c>quote</c>), in the patterns below: to its closing quote, or, where
	/// its line has none (a line cut short, a text that ends inside the value), to the end of that line. A quote that was never closed
	/// used to match nothing, and the value stayed in the log. The value never runs past its line, and a backslash that ends the line or
	/// the text (nothing after it to escape) ends the value too. The backend's masking has the same rule (<c>_QUOTED_VALUE</c>).
	/// </summary>
	/// <remarks>
	/// JSON inside a JSON string (<c>{\"token\": \"abc\"}</c>: a body or an event logged as text) has backslashes before every quote
	/// (<c>bs</c>), and matched nothing either. Such a value ends at the same backslashes and quote that opened it, where no further
	/// backslash stands before them (a quote inside the value has more), or at the end of its line. Each character is looked at once: a
	/// long line of backslashes costs its length.
	/// </remarks>
	private const string QuotedValue = """(?:"""
		+ """(?<bs>\\+)(?<quote>["'])(?<v>(?:(?!(?<!\\)\k<bs>\k<quote>)[^\r\n])*)(?<end>\k<bs>\k<quote>|(?=[\r\n]|\z))"""
		+ """|(?<quote>["'])(?<v>(?:\\[^\r\n]|(?!\k<quote>)[^\\\r\n])*)(?<end>\k<quote>|\\?(?=[\r\n]|\z)))""";

	/// <summary>After a bare <c>key=</c>: not a quoted value, plain or escaped (the quoted patterns' own: the bare ones took the backslash alone and left the value).</summary>
	private const string NotQuoted = """(?!\\*["'])""";

	/// <summary>
	/// After a bare <c>key=</c> and before its quoted value: the quote is not one that closes a quote around the whole. A quote that
	/// follows <c>=</c> at once and has whitespace or the text's end after it opens no value (<c>"GET /x?api_key=" 200 in 35 ms</c>: an
	/// empty parameter at the end of a quoted address), and what follows it on the line (a status, a time) is nobody's secret.
	/// </summary>
	private const string NotClosingQuote = """(?!\\*["'](?:\s|\z))""";

	private const string SecretKeys = "access_?token|api_?key|x-emby-token|x-mediabrowser-token|x-profile-token|profile_?token|refresh_?token|authorization|token|st|sig|signature";

	/// <summary>The quote that opened a value, with the backslashes before it.</summary>
	private static string Opening(Match match) => match.Groups["bs"].Value + match.Groups["quote"].Value;

	/// <summary>The closing quote of a value that had one (with its backslashes); nothing for a value that ran to its line's end.</summary>
	private static string Closing(Match match) => match.Groups["end"].Value is { Length: > 0 } end && end.EndsWith(match.Groups["quote"].Value, StringComparison.Ordinal) ? end : "";

	[GeneratedRegex("""(?<pre>(?<kq>["'])(?:""" + SecretKeys + """)\\*\k<kq>\s*:\s*)""" + QuotedValue, RegexOptions.IgnoreCase)]
	private static partial Regex QuotedKeyValue();

	// 1.23.4: a bare key and a quoted value, plain or escaped: token=\"x\" / api_key="x"
	[GeneratedRegex("""(?<pre>(?<![\w-])(?:""" + SecretKeys + """)=)""" + NotClosingQuote + QuotedValue, RegexOptions.IgnoreCase)]
	private static partial Regex BareKeyQuotedValue();

	[GeneratedRegex("""(?<pre>\bToken=\\?["']?)[^"'\\,\s]+""", RegexOptions.IgnoreCase)]
	private static partial Regex TokenAttribute();

	[GeneratedRegex("""(?<pre>\b(?:x-emby-token|x-mediabrowser-token|x-profile-token)\s*[:=]\s*|\bauthorization\s*[:=]\s*(?:bearer|basic)\s+)[^\s"',;&]+""", RegexOptions.IgnoreCase)]
	private static partial Regex HeaderValue();

	// 1.11 (silo): st= (a stream's signed reference) and token= too; "\b" keeps "list=" or "host=" as they are. devlogs (the
	// review's Major): and a signed link's sig= and signature=, and refresh_token=, as the backend's redaction has them
	[GeneratedRegex("""(?<=\b(?:api_?key|access_?token|refresh_?token|token|st|sig|signature)=)""" + NotQuoted + """[^&\s'"]+""", RegexOptions.IgnoreCase)]
	private static partial Regex QueryValue();

	// 1.23.2: "playSessionId": "x" / 'PlaySessionId': 'x' / "play_session_id": "x"; 1.23.4: and PlaySessionId="x", the quotes plain or escaped
	[GeneratedRegex("""(?<pre>(?<kq>["'])play_?session_?id\\*\k<kq>\s*:\s*|\bplay_?session_?id=""" + NotClosingQuote + """)""" + QuotedValue, RegexOptions.IgnoreCase)]
	private static partial Regex PlayIdValue();

	// 1.23.2: ?PlaySessionId=x / &playSessionId=x
	[GeneratedRegex("""(?<=\bplay_?session_?id=)""" + NotQuoted + """[^&\s'"]+""", RegexOptions.IgnoreCase)]
	private static partial Regex PlayIdQuery();

	// 1.23.2: Silo's addresses with a play's id as a path segment. The segment after /playback/ is an id unless it is one of the
	// API's own words (IsPlaybackWord)
	[GeneratedRegex("""(?<pre>/api/v2/(?:stream|playback/transcode|playback)/)(?<id>[^/?#&\s"'<>,;)\]]+)""", RegexOptions.IgnoreCase)]
	private static partial Regex PlayIdPath();

	/// <summary>A segment after <c>/api/v2/playback/</c> that is a route of Silo's API, not a play's id.</summary>
	private static bool IsPlaybackWord(string segment) =>
		segment.ToLowerInvariant() is "start" or "capabilities" or "bandwidth-probe" or "transcode" or "..." || segment.StartsWith('{');

	// 1.23.2: a play's short name, whole
	[GeneratedRegex("^p-[0-9a-f]{8}$")]
	private static partial Regex PlayName();

	// devlogs: http-header-fields and what follows it on the line (mpv's echo of the option or property)
	[GeneratedRegex("""(?<pre>http[-_]header[-_]fields["']?\s*[:=]\s*)(?<rest>[^\r\n]*)""", RegexOptions.IgnoreCase)]
	private static partial Regex HeaderFields();

	// devlogs: a header's name at the start of one of that list's parts ("X-Stream-Key: x", ["X: y", 'X: y')
	[GeneratedRegex("""^\s*[\[(]?\s*["']?\s*(?<name>[A-Za-z][A-Za-z0-9-]*)\s*:""")]
	private static partial Regex HeaderName();

	// devlogs: a URL and its query (in one of mpv's lines)
	[GeneratedRegex("""(?<url>\b[a-z][a-z0-9+.-]*://[^\s'"?#<>\]]*)\?[^\s'"<>\]]*""", RegexOptions.IgnoreCase)]
	private static partial Regex UrlQuery();

	// 1.11 (silo): a "headers" object with no object inside it (a plan's stream headers), its body apart
	// 1.23.4: or, with no closing brace (a line cut short), its body to the end of its line
	[GeneratedRegex("""(?<pre>(?<hq>["'])headers\\*\k<hq>\s*:\s*\{)(?:(?<body>[^{}]*)(?<close>\})|(?<body>[^{}\r\n]*))""", RegexOptions.IgnoreCase)]
	private static partial Regex HeadersObject();

	// one value in such an object: "name": "value" (the value masked)
	[GeneratedRegex("""(?<pre>:\s*)""" + QuotedValue)]
	private static partial Regex HeaderObjectValue();
}
