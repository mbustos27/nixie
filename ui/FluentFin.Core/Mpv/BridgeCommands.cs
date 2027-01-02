using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Mpv;

/// <summary>Who the backend talks to the server as: FluentFin's own login and device (docs/BRIDGE.md §4).</summary>
public sealed record BridgeIdentity(
	string ServerUrl,
	string? ServerId,
	string? ServerName,
	string UserId,
	string? UserName,
	string AccessToken,
	string DeviceId,
	string DeviceName,
	string ClientName,
	string ClientVersion,
	string? ServerKind = null) // 1.11 (silo, S0): connect.server.kind (Bridge.ServerKinds); null = Jellyfin, sent as before (no kind)
{
	/// <summary>Never print the token (records print every member by default), nor credentials or a query in the server URL.</summary>
	public override string ToString() => $"{UserName} ({UserId}) on {ServerName} {BridgeRedaction.ServerForLog(ServerUrl)} as {ClientName} {ClientVersion} / {DeviceName}";
}

/// <summary>
/// Where mpv draws: <c>embedded</c> into a window FluentFin owns, <c>attached</c> (fluentfin-mpv player controls): the
/// backend attaches to an mpv FluentFin runs itself, listening on the pipe <see cref="Ipc"/>; or <c>standalone</c>.
/// </summary>
public sealed record BridgeWindow(string Mode, long? Hwnd, string? Ipc = null)
{
	/// <summary>
	/// HWNDs carry 32 significant bits; sent as an unsigned 32-bit number so it can never come out negative (mpv opens a
	/// detached window for a negative <c>--wid</c>, mpv #10189).
	/// </summary>
	public static BridgeWindow Embedded(nint hwnd) => new("embedded", unchecked((uint)hwnd));

	public static BridgeWindow Standalone { get; } = new("standalone", null);

	/// <summary>fluentfin-mpv player controls: FluentFin's own mpv, answering JSON IPC on <paramref name="pipe"/> (the name, without <c>\\.\pipe\</c>).</summary>
	public static BridgeWindow Attached(string pipe) => new("attached", null, pipe);
}

/// <summary>Arguments of <c>play</c>, mirroring the server's remote Play command.</summary>
public sealed record BridgePlayRequest(
	IReadOnlyList<string> ItemIds,
	int StartIndex = 0,
	long StartPositionTicks = 0,
	string? MediaSourceId = null,
	int? AudioStreamIndex = null,
	int? SubtitleStreamIndex = null,
	string? SubtitleMode = null, // 1.12.3 play: the profile's Subtitles mode, for the backend's kept track choices
	bool QueueFollows = false) // 1.13 start: the rest of the queue comes later, with set_queue (docs/BRIDGE.md §4)
{
	public string? StartItemId => StartIndex >= 0 && StartIndex < ItemIds.Count ? ItemIds[StartIndex] : null;

	/// <summary>
	/// The queue of a playlist that starts at <paramref name="startIndex"/>, with the choice made on an item page if any.
	/// <see cref="PlaybackSelection.NoSubtitles"/> (-1) is also the protocol's "subtitles off".
	/// </summary>
	public static BridgePlayRequest FromPlaylist(IEnumerable<Guid> itemIds, int startIndex, long startPositionTicks, PlaybackSelection? selection) =>
		new([.. itemIds.Select(ToBridgeId)], Math.Max(0, startIndex), Math.Max(0, startPositionTicks), null, selection?.AudioStreamIndex, selection?.SubtitleStreamIndex);

	/// <summary>Jellyfin ids as the web client sends them: 32 hex digits, no dashes.</summary>
	public static string ToBridgeId(Guid id) => id.ToString("N");
}

/// <summary>The stream indices a play from an item page sends with the mpv player (docs/BRIDGE.md §4 <c>play</c>).</summary>
public static class MpvTrackPick
{
	/// <summary>
	/// None unless the user changed a picker on the page: the pickers start at FluentFin's own defaults, and sending those
	/// would override the backend's remembered tracks and language defaults with a "deliberate" pick nobody made. When the
	/// user did pick, both indices, so the backend takes them as a deliberate pick: the side without a choice on the page
	/// becomes the server default (what FluentFin's own players use), subtitles off if there is none. 1.25.3: the subtitles alone when only
	/// they were changed (<paramref name="audioPicked"/> false): the audio shown was nobody's pick, and sent as one it ended the commentary
	/// kept for the title.
	/// </summary>
	public static PlaybackSelection? ForPlay(Jellyfin.Sdk.Generated.Models.BaseItemDto dto, PlaybackSelection? selection, bool userPicked, bool audioPicked = true)
	{
		if (!userPicked || selection is null)
		{
			return null;
		}

		var source = dto.MediaSources is { Count: > 0 } sources ? sources[0] : null;
		var audio = !audioPicked ? null : selection.AudioStreamIndex
			?? AudioNames.Start([.. (source?.MediaStreams ?? dto.MediaStreams ?? []).Where(x => x.Type == Jellyfin.Sdk.Generated.Models.MediaStream_Type.Audio)], source?.DefaultAudioStreamIndex)?.Index // 1.25.3: not a commentary
			?? source?.DefaultAudioStreamIndex
			?? dto.MediaStreams?.FirstOrDefault(x => x.Type == Jellyfin.Sdk.Generated.Models.MediaStream_Type.Audio)?.Index;
		var subtitle = selection.SubtitleStreamIndex ?? source?.DefaultSubtitleStreamIndex ?? PlaybackSelection.NoSubtitles;
		return new PlaybackSelection(audio, subtitle);
	}
}

public static partial class BridgeCommands
{
	/// <summary>
	/// <c>connect</c> args. Without an identity only <c>protocol</c> and <c>window</c> are sent, which a backend started with
	/// <c>--dev</c> accepts for <c>play_file</c>. <paramref name="prewarm"/>: connected ahead of playback, mpv without its
	/// video window until the first play (docs/BRIDGE.md §4); sent only when true.
	/// </summary>
	public static JsonObject Connect(BridgeIdentity? identity, BridgeWindow window, bool prewarm = false)
	{
		var args = new JsonObject
		{
			["protocol"] = Bridge.ProtocolVersion,
		};

		if (identity is not null)
		{
			args["server"] = WithoutNulls(new JsonObject
			{
				["url"] = identity.ServerUrl,
				["id"] = identity.ServerId,
				["name"] = identity.ServerName,
				["kind"] = identity.ServerKind, // 1.11 (silo, S0): only when given (a Jellyfin connect is as before)
			});
			args["user"] = WithoutNulls(new JsonObject
			{
				["id"] = identity.UserId,
				["name"] = identity.UserName,
			});
			// 1.11 (silo, S0): the token goes to a Jellyfin connect only (no kind, or "jellyfin"); with any other kind the backend holds
			// none: every request it would make is a server_call the UI answers (§7)
			if (IsJellyfinKind(identity.ServerKind))
			{
				args["accessToken"] = identity.AccessToken;
			}

			args["device"] = new JsonObject
			{
				["id"] = identity.DeviceId,
				["name"] = identity.DeviceName,
			};
			args["client"] = new JsonObject
			{
				["name"] = identity.ClientName,
				["version"] = identity.ClientVersion,
			};
		}

		args["window"] = WithoutNulls(new JsonObject
		{
			["mode"] = window.Mode,
			["hwnd"] = window.Hwnd,
			["ipc"] = window.Ipc,
		});

		if (prewarm)
		{
			args["prewarm"] = true;
		}

		return args;
	}

	public static JsonObject Play(BridgePlayRequest request)
	{
		if (request.ItemIds.Count == 0)
		{
			throw new ArgumentException("play needs at least one item", nameof(request));
		}

		return WithoutNulls(new JsonObject
		{
			["itemIds"] = new JsonArray([.. request.ItemIds.Select(id => (JsonNode)JsonValue.Create(id))]),
			["startIndex"] = request.StartIndex,
			["startPositionTicks"] = request.StartPositionTicks,
			["mediaSourceId"] = request.MediaSourceId,
			["audioStreamIndex"] = request.AudioStreamIndex,
			["subtitleStreamIndex"] = request.SubtitleStreamIndex,
			["subtitleMode"] = request.SubtitleMode, // 1.12.3 play
			["queueFollows"] = request.QueueFollows ? true : null, // 1.13 start: sent only when true
		});
	}

	/// <summary>
	/// 1.13 start: <c>set_queue</c> args (docs/BRIDGE.md §4): the whole queue of a play that said <c>queueFollows</c>, with the
	/// play's item at <paramref name="index"/>.
	/// </summary>
	public static JsonObject SetQueue(IReadOnlyList<string> itemIds, int index)
	{
		if (itemIds.Count == 0 || index < 0 || index >= itemIds.Count)
		{
			throw new ArgumentException("set_queue needs the play's item in its list", nameof(index));
		}

		return new JsonObject
		{
			["itemIds"] = new JsonArray([.. itemIds.Select(id => (JsonNode)JsonValue.Create(id))]),
			["index"] = index,
		};
	}

	public static JsonObject PlayFile(string url, string? title) => WithoutNulls(new JsonObject
	{
		["url"] = url,
		["title"] = title,
	});

	public static JsonObject Seek(long positionTicks) => new() { ["positionTicks"] = positionTicks };

	public static JsonObject SeekRelative(double seconds) => new() { ["seconds"] = seconds };

	public static JsonObject Index(int index) => new() { ["index"] = index };

	public static JsonObject Volume(int volume) => new() { ["volume"] = Math.Clamp(volume, 0, 100) };

	public static JsonObject SubtitleSize(int percent) => new() { ["percent"] = SubtitleSizes.Clamp(percent) };

	/// <summary>1.2.0: <c>set_speed</c>, on one of the offered steps (<see cref="PlaybackSpeeds"/>).</summary>
	public static JsonObject Speed(double speed) => new() { ["speed"] = PlaybackSpeeds.Clamp(speed) };

	/// <summary>1.2.0: <c>set_subtitle_delay</c>, in tenths of a second within ±30 s (<see cref="SubtitleDelays"/>).</summary>
	/// <param name="scale">1.21: what the file's times are multiplied by first (a file made for another frame rate); left out when 1.</param>
	public static JsonObject SubtitleDelay(double seconds, double scale = 1)
	{
		var args = new JsonObject { ["seconds"] = SubtitleDelays.Clamp(seconds) };
		if (scale != 1)
		{
			args["scale"] = scale;
		}

		return args;
	}

	public static JsonObject Mute(bool muted) => new() { ["muted"] = muted };

	/// <summary>1.2.0: <c>set_auto_play</c> (docs/BRIDGE.md §4).</summary>
	public static JsonObject AutoPlay(bool autoPlay) => new() { ["autoPlay"] = autoPlay };

	public static JsonObject Fullscreen(bool fullscreen) => new() { ["fullscreen"] = fullscreen };

	/// <summary>
	/// fluentfin-mpv: <c>set_controls</c> (docs/BRIDGE.md §4). <paramref name="ui"/>: FluentFin draws the controls, mpv's OSC
	/// is hidden, and the subtitles keep clear of the bottom <paramref name="subtitleInset"/> of the video's height (clamped
	/// to 0..0.5, rounded to 0.001 so a bar that did not really move sends the same value). Otherwise mpv's own controls.
	/// </summary>
	public static JsonObject Controls(bool ui, double subtitleInset = 0) => ui
		? new JsonObject { ["controls"] = "ui", ["subtitleInset"] = RoundInset(subtitleInset) }
		: new JsonObject { ["controls"] = "mpv" };

	/// <summary>fluentfin-mpv: <c>set_skip_options</c> (docs/BRIDGE.md §4): Settings > Playback's two switches for Skip intro.</summary>
	public static JsonObject SkipOptions(bool onlineLookup, bool learnIntros) => new() { ["onlineLookup"] = onlineLookup, ["learnIntros"] = learnIntros };

	/// <summary>
	/// 1.10 silo (B3): <c>set_markers</c> (docs/BRIDGE.md §4): Silo's markers of version <paramref name="mediaSourceId"/> of
	/// <paramref name="itemId"/> (none: an empty list, sent too), at most one per type, as the backend takes them (the first of each
	/// type; at most 8).
	/// </summary>
	public static JsonObject SetMarkers(string itemId, string mediaSourceId, IEnumerable<Services.SiloMarker> markers)
	{
		var list = new JsonArray();
		foreach (var marker in markers.DistinctBy(x => x.Type).Take(8))
		{
			list.Add(new JsonObject { ["type"] = marker.Type, ["startTicks"] = marker.StartTicks, ["endTicks"] = marker.EndTicks, ["by"] = marker.By });
		}

		return new JsonObject { ["itemId"] = itemId.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant(), ["mediaSourceId"] = mediaSourceId, ["markers"] = list };
	}

	/// <summary>1.11.1 silo: <c>refresh_stream</c> (docs/BRIDGE.md §7, "A stream link that runs out"): the Silo play session whose link runs out.</summary>
	public static JsonObject RefreshStream(string playSessionId) => new() { ["playSessionId"] = playSessionId };

	// 1.11 silo
	/// <summary>1.11 (silo, S0; the review's Major): whether <c>connect.server.kind</c> is Jellyfin's: absent, or exactly <c>jellyfin</c>.</summary>
	public static bool IsJellyfinKind(string? kind) => kind is null || kind == Bridge.ServerKinds.Jellyfin;

	/// <summary>
	/// 1.11 (silo, S0): <c>server_result</c> for a call that worked (docs/BRIDGE.md §7): <paramref name="result"/> is the Jellyfin-shaped JSON
	/// of the op (an object or an array; null only for the ops answered with nothing). The review's Major: never a credential: a result
	/// that carries one (<see cref="CarriesCredential"/>) throws <see cref="ArgumentException"/>, and the call is to be answered
	/// <c>refused</c> instead.
	/// </summary>
	public static JsonObject ServerResult(long callId, JsonNode? result) => CarriesCredential(result)
		? throw new ArgumentException("A server result never carries a credential (docs/BRIDGE.md §7)", nameof(result))
		: new JsonObject
		{
			["callId"] = callId,
			["ok"] = true,
			["result"] = result,
		};

	/// <summary>1.11 (silo, S0): <c>server_result</c> for a call that failed (docs/BRIDGE.md §7). Its message is redacted (it is for the log).</summary>
	public static JsonObject ServerFailure(long callId, BridgeServerError error) => new()
	{
		["callId"] = callId,
		["ok"] = false,
		["error"] = WithoutNulls(new JsonObject
		{
			["code"] = error.Code,
			["message"] = error.Message is null ? null : BridgeRedaction.Redact(error.Message),
			["status"] = error.Status,
			["retryAfterMs"] = error.RetryAfterMs,
			["words"] = error.Words, // 1.11 (silo, S6): shown to the viewer as they are
		}),
	};

	// the names a credential goes by, as a key (any case, "-" or "_" or none between words)
	private static readonly HashSet<string> CredentialKeys = new(StringComparer.OrdinalIgnoreCase)
	{
		"accesstoken", "apikey", "token", "authorization", "xembytoken", "xmediabrowsertoken", "xprofiletoken", "profiletoken", "refreshtoken",
	};

	/// <summary>
	/// 1.11 (silo, S0; the review's Major): whether JSON bound for the backend carries a credential: a key that names one (an access,
	/// refresh or profile token, an API key, <c>Authorization</c>, <c>X-Profile-Token</c>; a stream header so named included), or a URL
	/// whose query has <c>token=</c>, <c>api_key=</c>, <c>ApiKey=</c> or <c>access_token=</c>. A stream's own signed reference
	/// (<c>st=</c>) is not one: it is how Silo authorises a plan's media without the session's token.
	/// </summary>
	public static bool CarriesCredential(JsonNode? node) => node switch
	{
		JsonObject o => o.Any(x => CredentialKeys.Contains(x.Key.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal))
			&& x.Value is not null && !(x.Value is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 0) || CarriesCredential(x.Value)),
		JsonArray a => a.Any(CarriesCredential),
		JsonValue v when v.TryGetValue<string>(out var text) => CredentialQuery().IsMatch(text),
		_ => false,
	};

	[System.Text.RegularExpressions.GeneratedRegex(@"[?&;](?:token|api_?key|access_?token)=", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
	private static partial System.Text.RegularExpressions.Regex CredentialQuery();
	// end 1.11 silo

	/// <summary>The inset as sent: 0..0.5, three decimals; anything not a number is 0.</summary>
	public static double RoundInset(double inset) => double.IsFinite(inset) ? Math.Round(Math.Clamp(inset, 0, MaxSubtitleInset), 3) : 0;

	/// <summary>The most of the video's height the bottom controls may claim (docs/BRIDGE.md §4).</summary>
	public const double MaxSubtitleInset = 0.5;

	private static JsonObject WithoutNulls(JsonObject value)
	{
		foreach (var key in value.Where(x => x.Value is null).Select(x => x.Key).ToList())
		{
			value.Remove(key);
		}

		return value;
	}
}
