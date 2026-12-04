using System.Web;
using Flurl;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

public static class SubtitleStreamExtensions
{
	/// <summary>
	/// Whether the subtitle has to be loaded from the url the server provides instead of from a track of the player.
	/// A transcode only contains the audio and video, so an embedded text subtitle that the device profile wants delivered
	/// as an external file is not available as a track and only exists as a download. Nixie 1.11 (silo, S5): so is any subtitle the
	/// server delivers from an absolute address of its own (<c>IsExternalUrl</c>: Silo's sidecar of a remux's embedded track, which the
	/// remux doesn't carry), whatever the play method.
	/// </summary>
	public static bool UsesDeliveryUrl(this MediaStream stream, PlaybackProgressInfo_PlayMethod playMethod)
	{
		if (stream.IsExternal == true)
		{
			return true;
		}

		var external = !string.IsNullOrEmpty(stream.DeliveryUrl) && string.Equals(stream.DeliveryMethod?.ToString(), "External", StringComparison.OrdinalIgnoreCase);
		return external && (playMethod == PlaybackProgressInfo_PlayMethod.Transcode || IsAbsoluteExternal(stream));
	}

	/// <summary>
	/// The address to load the subtitle from: the server's own path joined to <paramref name="baseUrl"/> (as Jellyfin hands it out), or, for
	/// one the server gives as an absolute address of its own (<c>IsExternalUrl</c>: Silo's signed sidecar), that address as it is: never
	/// joined to the base, never decoded (its signed reference must stay byte for byte).
	/// </summary>
	public static string DeliveryAddress(this MediaStream stream, string baseUrl) =>
		IsAbsoluteExternal(stream) ? stream.DeliveryUrl! : HttpUtility.UrlDecode(baseUrl.AppendPathSegment(stream.DeliveryUrl).ToString());

	private static bool IsAbsoluteExternal(MediaStream stream) =>
		stream.IsExternalUrl == true && Uri.TryCreate(stream.DeliveryUrl, UriKind.Absolute, out var url) && url.Scheme is "http" or "https";
}
