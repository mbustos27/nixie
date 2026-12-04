using System.Text.RegularExpressions;
using Flurl;

namespace FluentFin.Core;

public static partial class ApiKeyExtensions
{
	public const string Mask = "***";

	/// <summary>
	/// Sets the access token on a url. Any token already on it is replaced, Jellyfin puts one in the transcoding urls it
	/// returns and a second <c>ApiKey</c> makes the server read the token as "token,token" and answer 401.
	/// </summary>
	public static Uri WithApiKey(this Uri uri, string token)
		=> new Url(uri).RemoveQueryParams("ApiKey", "api_key").SetQueryParam("ApiKey", token).ToUri();

	/// <summary>
	/// Keeps the <c>ApiKey</c> parameter in urls and in text that contains urls (player error messages repeat the url),
	/// but replaces its value so that the access token does not end up in logs. Nixie 1.11 (silo, S5): Silo's signed stream reference
	/// (<c>st=</c>, a query parameter of its own) is masked the same way.
	/// </summary>
	public static string MaskApiKey(this string? text)
		=> string.IsNullOrEmpty(text) ? text ?? "" : SiloStreamReference().Replace(ApiKeyValue().Replace(text, Mask), Mask);

	public static string MaskApiKey(this Uri uri) => uri.ToString().MaskApiKey();

	[GeneratedRegex("(?<=(?:ApiKey|api_key)=)[^&\\s'\"]+", RegexOptions.IgnoreCase)]
	private static partial Regex ApiKeyValue();

	// 1.11 (S5): only the parameter named st (after ? or &), never a name that ends in "st"
	[GeneratedRegex("(?<=[?&]st=)[^&\\s'\"#]+", RegexOptions.IgnoreCase)]
	private static partial Regex SiloStreamReference();
}
