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
		text = HeadersObject().Replace(text, m => m.Groups["pre"].Value
			+ HeaderObjectValue().Replace(m.Groups["body"].Value, v => v.Groups["pre"].Value + v.Groups["q"].Value + Mask + v.Groups["q"].Value) + "}");

		// "accessToken": "x" / 'AccessToken': 'x' / "X-Emby-Token": "x" / "Authorization": "MediaBrowser ... Token=\"x\""
		text = QuotedKeyValue().Replace(text, m => m.Groups["pre"].Value + Mask + m.Groups["quote"].Value);

		// Authorization: MediaBrowser Client="FluentFin", ..., Token="x"  (header text, also inside other quotes)
		text = TokenAttribute().Replace(text, m => m.Groups["pre"].Value + Mask);

		// X-Emby-Token: x / X-MediaBrowser-Token=x / Authorization: Bearer x (header lines)
		text = HeaderValue().Replace(text, m => m.Groups["pre"].Value + Mask);

		// ?api_key=x / &ApiKey=x / accessToken=x
		text = QueryValue().Replace(text, Mask);

		return text;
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

	[GeneratedRegex("""(?<pre>(?<kq>["'])(?:access_?token|api_?key|x-emby-token|x-mediabrowser-token|x-profile-token|profile_?token|refresh_?token|authorization|token|st|sig|signature)\k<kq>\s*:\s*(?<quote>["']))(?:\\.|(?!\k<quote>).)*\k<quote>""", RegexOptions.IgnoreCase)]
	private static partial Regex QuotedKeyValue();

	[GeneratedRegex("""(?<pre>\bToken=\\?["']?)[^"'\\,\s]+""", RegexOptions.IgnoreCase)]
	private static partial Regex TokenAttribute();

	[GeneratedRegex("""(?<pre>\b(?:x-emby-token|x-mediabrowser-token|x-profile-token)\s*[:=]\s*|\bauthorization\s*[:=]\s*(?:bearer|basic)\s+)[^\s"',;&]+""", RegexOptions.IgnoreCase)]
	private static partial Regex HeaderValue();

	// 1.11 (silo): st= (a stream's signed reference) and token= too; "\b" keeps "list=" or "host=" as they are. devlogs (the
	// review's Major): and a signed link's sig= and signature=, and refresh_token=, as the backend's redaction has them
	[GeneratedRegex("""(?<=\b(?:api_?key|access_?token|refresh_?token|token|st|sig|signature)=)[^&\s'"]+""", RegexOptions.IgnoreCase)]
	private static partial Regex QueryValue();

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
	[GeneratedRegex("""(?<pre>(?<hq>["'])headers\k<hq>\s*:\s*\{)(?<body>[^{}]*)\}""", RegexOptions.IgnoreCase)]
	private static partial Regex HeadersObject();

	// one value in such an object: "name": "value" (the value masked)
	[GeneratedRegex("""(?<pre>:\s*)(?<q>["'])(?:\\.|(?!\k<q>).)*\k<q>""")]
	private static partial Regex HeaderObjectValue();
}
