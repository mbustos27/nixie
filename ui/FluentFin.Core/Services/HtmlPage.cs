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

	/// <summary>True when the page is clearly Silo's: its name in the markup (title, meta, asset paths).</summary>
	public bool IsSilo => Head is not null && Head.Contains("silo", StringComparison.OrdinalIgnoreCase);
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
