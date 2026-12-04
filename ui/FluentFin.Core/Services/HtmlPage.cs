namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.9.1 (silo): what an address answered with when it gave a web page (HTML) where the server page asked for
/// <c>/System/Info/Public</c>'s JSON: the first part of the page, read from the answer itself (no request of its own), so the words
/// can say whose page it is. A Silo server serves its web app and native API on one port and its Jellyfin-compatible API on another
/// (the owner's first add typed the web app's address).
/// </summary>
public sealed class HtmlAnswer
{
	public const int Most = 16 * 1024;

	/// <summary>The start of the page, null when the answer was not a 2xx HTML page.</summary>
	public string? Head { get; internal set; }

	/// <summary>
	/// True when the page is clearly Silo's: the whole word "Silo" in its <c>&lt;title&gt;</c> (Silo's web app says
	/// <c>&lt;title&gt;Silo&lt;/title&gt;</c>), or Silo's own asset paths (<c>/assets/silo-…</c>). Nixie 1.11's review of b2: never "silo"
	/// anywhere in the page (a word like "silos" in another site's text).
	/// </summary>
	public bool IsSilo => Head is { } head && (TitleSaysSilo(head) || SiloAsset.IsMatch(head));

	private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(200);

	private static readonly System.Text.RegularExpressions.Regex Title = new(
		@"<title[^>]*>(?<t>[^<]*)</title>",
		System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, Budget);

	private static readonly System.Text.RegularExpressions.Regex Word = new(
		@"\bSilo\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, Budget);

	private static readonly System.Text.RegularExpressions.Regex SiloAsset = new(
		@"\b(?:src|href)\s*=\s*[""']?(?:[^""'\s>]*/)?silo[-_.][^""'\s>/]*\.(?:js|mjs|css)\b",
		System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, Budget);

	private static bool TitleSaysSilo(string head)
	{
		try
		{
			return Title.Match(head) is { Success: true } title && Word.IsMatch(title.Groups["t"].Value);
		}
		catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
		{
			return false;
		}
	}
}

/// <summary>Writes the start of a 2xx HTML answer into an <see cref="HtmlAnswer"/> (the body stays readable for the client).</summary>
public sealed class HtmlPageWatch(HtmlAnswer answer) : DelegatingHandler
{
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var response = await base.SendAsync(request, cancellationToken);
		if ((int)response.StatusCode is >= 200 and < 300
			&& response.Content?.Headers.ContentType?.MediaType is { } type
			&& (type.Equals("text/html", StringComparison.OrdinalIgnoreCase) || type.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase)))
		{
			try
			{
				await response.Content.LoadIntoBufferAsync(HtmlAnswer.Most);
				var text = await response.Content.ReadAsStringAsync(cancellationToken);
				answer.Head = text.Length > HtmlAnswer.Most ? text[..HtmlAnswer.Most] : text;
			}
			catch (Exception)
			{
				answer.Head = "";
			}
		}

		return response;
	}
}
