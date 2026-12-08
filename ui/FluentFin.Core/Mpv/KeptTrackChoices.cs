using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Mpv;

/// <summary>
/// 1.12.3 play (the owner: "save subtitles on/off between program restarts"): the mpv backend keeps the viewer's track picks
/// across restarts, per profile, in Nixie's own data (docs/BRIDGE.md §4, "Kept track choices"); it is their only writer. A
/// kept subtitles choice is the Subtitles mode's exception, so when Settings changes the mode or the preferred subtitle
/// language the account's kept subtitles go (<c>forget_subtitle_choices</c>): the backend is started for it if it is not
/// running (no mpv, no sign-in of its own: the account is named by the server's and the user's ids, no token), as for the
/// skip rules. Should that fail after a change of the mode, the next play still drops them, as it names the mode
/// (<see cref="BridgePlayRequest.SubtitleMode"/>); a change of the language alone is not seen there.
/// </summary>
public static class KeptTrackChoices
{
	/// <summary>How long the forget may take (a cold start of the backend included).</summary>
	public static readonly TimeSpan AskFor = TimeSpan.FromSeconds(20);

	/// <summary>Forgets the account's kept subtitles choices. Never throws; whether the backend took it.</summary>
	public static async Task<bool> ForgetSubtitlesAsync(IMpvBackend backend, string? serverId, string? userId, ILogger? logger = null)
	{
		if (string.IsNullOrEmpty(serverId) || string.IsNullOrEmpty(userId))
		{
			return false;
		}

		try
		{
			await backend.StartAsync();
			await backend.SendAsync(Bridge.Commands.ForgetSubtitleChoices, BridgeSkipCommands.Account(serverId, userId), AskFor);
			logger?.LogInformation("The Subtitles mode changed: the kept subtitles choices were forgotten");
			return true;
		}
		catch (Exception ex)
		{
			// the next play names the new mode, and the backend drops them then
			logger?.LogWarning("Couldn't forget the kept subtitles choices now ({Error}); the next play drops them", ex.GetType().Name);
			return false;
		}
	}
}
