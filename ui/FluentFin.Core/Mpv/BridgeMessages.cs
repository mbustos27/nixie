using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Mpv;

/// <summary>Names from the bridge protocol, docs/BRIDGE.md.</summary>
public static class Bridge
{
	public const int ProtocolVersion = 1;

	public static class Commands
	{
		public const string Ping = "ping";
		public const string Connect = "connect";
		public const string Play = "play";
		/// <summary>1.13 start: the rest of the queue of a play that said <c>queueFollows</c> (docs/BRIDGE.md §4).</summary>
		public const string SetQueue = "set_queue";
		public const string Pause = "pause";
		public const string Unpause = "unpause";
		public const string TogglePause = "toggle_pause";
		public const string Stop = "stop";
		public const string Next = "next";
		public const string Previous = "previous";
		public const string Seek = "seek";
		public const string SeekRelative = "seek_relative";
		public const string SetAudio = "set_audio";
		public const string SetSubtitle = "set_subtitle";
		public const string SetVolume = "set_volume";
		public const string SetMute = "set_mute";
		/// <summary>fluentfin-mpv: the subtitle text size in percent (docs/BRIDGE.md §4).</summary>
		public const string SetSubtitleSize = "set_subtitle_size";
		/// <summary>1.2.0: the playback speed, 0.5 to 2 (docs/BRIDGE.md §4).</summary>
		public const string SetSpeed = "set_speed";
		/// <summary>1.2.0: the subtitle delay in seconds, -30 to 30 (docs/BRIDGE.md §4).</summary>
		public const string SetSubtitleDelay = "set_subtitle_delay";
		public const string SetFullscreen = "set_fullscreen";
		public const string SetControls = "set_controls";
		/// <summary>fluentfin-mpv: the Skip intro settings (docs/BRIDGE.md §4): online lookups and learned intros.</summary>
		public const string SetSkipOptions = "set_skip_options";
		/// <summary>1.2.0: whether the backend plays the next queue item by itself at an item's end (docs/BRIDGE.md §4).</summary>
		public const string SetAutoPlay = "set_auto_play";
		/// <summary>fluentfin-mpv: skips the segment on offer (<see cref="BridgeSegments.Offered"/>); result <see cref="BridgeSkipResult"/> (docs/BRIDGE.md §4).</summary>
		public const string SkipSegment = "skip_segment";
		// 1.6 skip: skip rules (docs/BRIDGE.md §4)
		/// <summary>1.6 skip: the account's skip rules, <see cref="BridgeSkipRulesList"/>.</summary>
		public const string SkipRules = "skip_rules";
		/// <summary>1.6 skip: a part to skip in every episode of the show playing; result <c>{"ruleId"}</c>.</summary>
		public const string AddSkipRule = "add_skip_rule";
		/// <summary>1.6 skip: forgets one rule, one show's, or all.</summary>
		public const string ForgetSkipRules = "forget_skip_rules";
		/// <summary>1.6 skip: the answer to a <see cref="Events.SkipSuggestion"/>.</summary>
		public const string AnswerSkipSuggestion = "answer_skip_suggestion";
		// end 1.6 skip
		/// <summary>1.10 silo (B3): Silo's own markers of an item, read through the kept native session (docs/BRIDGE.md §4).</summary>
		public const string SetMarkers = "set_markers";
		public const string GetState = "get_state";
		public const string Shutdown = "shutdown";
		public const string PlayFile = "play_file";
		// 1.6 player
		/// <summary>1.6: the quality of the item playing (<see cref="QualityChoice"/>; docs/BRIDGE.md §4).</summary>
		public const string SetQuality = "set_quality";
		/// <summary>1.6: the default quality at home and away, before every play (docs/BRIDGE.md §4).</summary>
		public const string SetQualityDefaults = "set_quality_defaults";
		/// <summary>1.6: the Playback stats, read only while the panel is open (<see cref="BridgeStats"/>; docs/BRIDGE.md §4).</summary>
		public const string GetStats = "get_stats";
		// end 1.6 player
		/// <summary>Nixie 1.16 (memory limiter): the memory budget in MB, or null for none, before every play (docs/BRIDGE.md §4).</summary>
		public const string SetMemoryBudget = "set_memory_budget";
		// 1.11 silo
		/// <summary>1.11 (silo, S0): the answer to a <see cref="Events.ServerCall"/> (<see cref="BridgeCommands.ServerResult"/>; docs/BRIDGE.md §7).</summary>
		public const string ServerResult = "server_result";
		// end 1.11 silo
		// 1.11.1 silo
		/// <summary>1.11.1: the stream link of a Silo play session runs out soon: the backend restarts the item at its spot on a new plan (docs/BRIDGE.md §7).</summary>
		public const string RefreshStream = "refresh_stream";
		// end 1.11.1 silo
		// 1.12.3 play
		/// <summary>1.12.3: Settings changed the Subtitles mode: the account's kept subtitles choices go (<see cref="KeptTrackChoices"/>; docs/BRIDGE.md §4).</summary>
		public const string ForgetSubtitleChoices = "forget_subtitle_choices";
		// end 1.12.3 play
	}

	// 1.11 silo
	/// <summary>1.11 (silo, S0): <c>connect.server.kind</c> and <c>hello.serverKinds</c> (docs/BRIDGE.md §7).</summary>
	public static class ServerKinds
	{
		/// <summary>A Jellyfin server (or Silo's Jellyfin layer): the backend talks to it itself. What an absent kind means.</summary>
		public const string Jellyfin = "jellyfin";

		/// <summary>Silo's own API: every server request is a <see cref="Events.ServerCall"/> the UI answers; the backend holds no token.</summary>
		public const string Silo = "silo";
	}

	/// <summary>1.11 (silo, S0): the ops of a <see cref="Events.ServerCall"/> (docs/BRIDGE.md §7).</summary>
	public static class ServerOps
	{
		public const string GetUser = "get_user";
		public const string GetItem = "get_item";
		public const string GetEpisodes = "get_episodes";
		public const string GetPlayInfo = "get_play_info";
		public const string SessionPlaying = "session_playing";
		public const string SessionProgress = "session_progress";
		public const string SessionStop = "session_stop";
		public const string ItemPlayed = "item_played";
		public const string Favorite = "favorite";
		public const string GetMediaSegments = "get_media_segments";
		public const string GetUserSettings = "get_user_settings";
		public const string GetAncestors = "get_ancestors";
		public const string CloseTranscode = "close_transcode";

		/// <summary>1.13 (silo2, #3): a show's audio kept on Silo (docs/BRIDGE.md §4, "Kept track choices", and §7).</summary>
		public const string GetAudioPref = "get_audio_pref";

		/// <summary>1.13 (silo2, #3): a show's audio pick, kept on Silo.</summary>
		public const string SetAudioPref = "set_audio_pref";

		/// <summary>Every op of protocol 1's server calls.</summary>
		public static IReadOnlyList<string> All { get; } =
			[GetUser, GetItem, GetEpisodes, GetPlayInfo, SessionPlaying, SessionProgress, SessionStop, ItemPlayed, Favorite, GetMediaSegments, GetUserSettings, GetAncestors, CloseTranscode,
			GetAudioPref, SetAudioPref];
	}

	/// <summary>1.11 (silo, S0): the codes of a failed server call (<see cref="BridgeServerError.Code"/>; docs/BRIDGE.md §7).</summary>
	public static class ServerErrors
	{
		public const string ServerUnreachable = "server_unreachable";
		public const string AuthFailed = "auth_failed";
		public const string NotFound = "not_found";
		public const string Busy = "busy";
		public const string Conflict = "conflict";
		public const string Refused = "refused";
		public const string UpdateRequired = "update_required";
		public const string NoSession = "no_session";
		public const string UnknownOp = "unknown_op";
		public const string BadArgs = "bad_args";

		/// <summary>The backend's own: no answer within the call's <see cref="BridgeServerCall.TimeoutMs"/>.</summary>
		public const string Timeout = "timeout";

		/// <summary>The backend's own: the call's connection was replaced, or the backend is shutting down.</summary>
		public const string Retired = "retired";

		/// <summary>The codes the UI sends.</summary>
		public static IReadOnlyList<string> FromUi { get; } = [ServerUnreachable, AuthFailed, NotFound, Busy, Conflict, Refused, UpdateRequired, NoSession, UnknownOp, BadArgs];
	}
	// end 1.11 silo

	public static class Events
	{
		public const string Hello = "hello";
		public const string State = "state";
		public const string Position = "position";
		public const string Item = "item";
		public const string Tracks = "tracks";
		public const string Ended = "ended";
		/// <summary>The backend is done with a play session's Stopped report; any <c>outcome</c> closes it (docs/BRIDGE.md §5).</summary>
		public const string Reported = "reported";
		public const string FullscreenRequest = "fullscreen_request";
		public const string Error = "error";
		/// <summary>fluentfin-mpv: the item's media segments and the one on offer now, <see cref="BridgeSegments"/> (docs/BRIDGE.md §5).</summary>
		public const string Segments = "segments";
		/// <summary>fluentfin-mpv: the items <c>next</c> and <c>previous</c> would play, <see cref="BridgeNext"/> (docs/BRIDGE.md §5).</summary>
		public const string Next = "next";
		/// <summary>1.6 skip: the same skip in two episodes of a show, <see cref="BridgeSkipSuggestion"/> (docs/BRIDGE.md §5).</summary>
		public const string SkipSuggestion = "skip_suggestion";
		// 1.6 player
		/// <summary>1.6: how the item is served and the quality chosen for it, <see cref="BridgeStream"/> (docs/BRIDGE.md §5).</summary>
		public const string Stream = "stream";
		// end 1.6 player
		/// <summary>1.11 (silo, S0): a request the backend asks the UI to make for it on a Silo server, <see cref="BridgeServerCall"/> (docs/BRIDGE.md §7).</summary>
		public const string ServerCall = "server_call";
		/// <summary>1.12.3 play: the item's stream went silent and the backend reopens it where it is, <see cref="BridgeReconnecting"/> (docs/BRIDGE.md §5).</summary>
		public const string Reconnecting = "reconnecting";
	}

	/// <summary>1.12.3 play: the <c>error</c> event's code when reopening a silent stream 3 times in a row didn't bring it back (not fatal; docs/BRIDGE.md §5 <c>reconnecting</c>).</summary>
	public const string StreamLost = "stream_lost";

	/// <summary>fluentfin-mpv: what the backend's settings do with a segment type (<see cref="BridgeSegment.Action"/>).</summary>
	public static class SegmentActions
	{
		/// <summary>Offer a skip: the segment is <see cref="BridgeSegments.Offered"/> while it plays.</summary>
		public const string Ask = "ask";

		/// <summary>The backend skips it by itself, whoever draws the controls.</summary>
		public const string Always = "always";
	}

	public static class States
	{
		public const string Idle = "idle";
		public const string Opening = "opening";
		public const string Playing = "playing";
		public const string Paused = "paused";
		public const string Error = "error";
	}

	public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
	};
}

/// <summary>An event line from the backend, <c>{"event": name, "data": {...}}</c>.</summary>
public sealed record BridgeEvent(string Name, JsonNode? Data)
{
	public T? DataAs<T>() => Data is null ? default : Data.Deserialize<T>(Bridge.JsonOptions);
}

/// <summary>The <c>state</c> snapshot (event data and <c>get_state</c> result).</summary>
public sealed class BridgeState
{
	public string State { get; set; } = Bridge.States.Idle;
	public bool Connected { get; set; }
	public string? ItemId { get; set; }
	public string? MediaSourceId { get; set; }
	public string? PlaySessionId { get; set; }
	public string? PlayMethod { get; set; }
	public long PositionTicks { get; set; }
	public long? DurationTicks { get; set; }
	public int Volume { get; set; } = 100;
	public bool Muted { get; set; }
	public int? AudioStreamIndex { get; set; }
	public int? SubtitleStreamIndex { get; set; }
	public BridgeQueue? Queue { get; set; }
	public bool Fullscreen { get; set; }
	public string? Window { get; set; }

	public bool IsActive => State is Bridge.States.Opening or Bridge.States.Playing or Bridge.States.Paused;
}

public sealed class BridgeQueue
{
	public List<string> ItemIds { get; set; } = [];
	public int Index { get; set; }
}

/// <summary>The <c>hello</c> event. 1.11 (silo, S0): <see cref="ServerKinds"/>, the kinds the backend can connect as (null: Jellyfin only).</summary>
public sealed record BridgeHello(int Protocol, string? Backend, string? Version, string? Bridge, IReadOnlyList<string>? ServerKinds = null)
{
	/// <summary>Whether <c>connect.server.kind</c> may be <paramref name="kind"/> for this backend (an absent list is Jellyfin only).</summary>
	public bool Accepts(string kind) => kind == global::FluentFin.Core.Mpv.Bridge.ServerKinds.Jellyfin || (ServerKinds?.Contains(kind) ?? false);
}

// 1.11 silo
/// <summary>
/// 1.11 (silo, S0): the <c>server_call</c> event (docs/BRIDGE.md §7): the backend asks the UI to make one server request for it, on a server
/// whose <c>connect.server.kind</c> is <c>silo</c>. Answered with exactly one <c>server_result</c> of the same <see cref="CallId"/> within
/// <see cref="TimeoutMs"/>. <see cref="Args"/> never carries a token.
/// </summary>
public sealed record BridgeServerCall(long CallId, string Op, JsonObject? Args, int TimeoutMs)
{
	/// <summary>The bounds of <see cref="TimeoutMs"/>.</summary>
	public const int LeastTimeoutMs = 1_000, MostTimeoutMs = 120_000;

	/// <summary>Whether the call is one the protocol allows (a positive id, an op, a timeout in bounds); an invalid one is answered <c>bad_args</c>.</summary>
	public bool IsValid => CallId > 0 && !string.IsNullOrEmpty(Op) && TimeoutMs is >= LeastTimeoutMs and <= MostTimeoutMs;

	/// <summary>Never the args (an item id is harmless, but a body is not for the log): the op and the id.</summary>
	public override string ToString() => $"server_call {{ callId: {CallId}, op: {Op}, timeoutMs: {TimeoutMs} }}";
}

/// <summary>1.11 (silo, S0): a failed server call's <c>error</c> (docs/BRIDGE.md §7): <see cref="Bridge.ServerErrors"/>, for the log only.</summary>
public sealed record BridgeServerError(string Code, string? Message = null, int? Status = null, long? RetryAfterMs = null,
	string? Words = null); // 1.11 (silo, S6): with refused, the plain words the viewer is shown (docs/BRIDGE.md §7, Errors)

/// <summary>1.11 (silo, S0): the backend's answer to a <c>server_result</c>: false when it no longer waited for that call (the answer was dropped).</summary>
public sealed record BridgeServerResultAck(bool Accepted);
// end 1.11 silo

/// <summary>fluentfin-mpv: the <c>item</c> event, when a queue item starts (docs/BRIDGE.md §5).</summary>
public sealed record BridgeItem(string? ItemId, string? Name, string? Type, string? SeriesName = null, int? SeasonNumber = null, int? EpisodeNumber = null, long? RunTimeTicks = null);

/// <summary>fluentfin-mpv: the <c>tracks</c> event, Jellyfin's own stream indices (docs/BRIDGE.md §5).</summary>
public sealed record BridgeTracks(IReadOnlyList<BridgeTrack>? Audio, IReadOnlyList<BridgeTrack>? Subtitle);

/// <summary>
/// One audio or subtitle stream. <see cref="Title"/> is the server's DisplayTitle; <see cref="StreamTitle"/> the stream's
/// own title tag only (absent from older backends).
/// </summary>
public sealed record BridgeTrack(int Index, string? Language = null, string? Title = null, string? StreamTitle = null, string? Codec = null, int? Channels = null,
	bool IsDefault = false, bool? IsForced = null, bool? IsHearingImpaired = null, bool IsExternal = false);

/// <summary>
/// fluentfin-mpv: one media segment of the <c>segments</c> event: Jellyfin's <c>MediaSegmentType</c> (<c>Intro</c>,
/// <c>Outro</c>, <c>Commercial</c>, <c>Preview</c>, <c>Recap</c>), its span in ticks, and <see cref="Bridge.SegmentActions"/>.
/// </summary>
public sealed record BridgeSegment(string Type, long StartTicks, long EndTicks, string Action, string Source = "server",
	string? RuleId = null, string? Origin = null, string? Anchor = null, // 1.6 skip: a rule's (source "rule")
	string? By = null) // 1.10 silo (B3): who set Silo's marker (source "silo"): "manual" or "found"
{
	/// <summary>The quiet tooltip line for where the skip came from; null for the server's own segments and unknown sources.</summary>
	[JsonIgnore]
	public string? SourceNote => Source switch
	{
		"chapters" => "from chapters",
		"online" => "from an online source",
		"learned" => "from your earlier skips",
		// 1.6 skip: a show's skip rule, the viewer's own or a yes to a suggestion
		"rule" => Origin == "learned" ? "Learned from your skips" : "Your rule for this show",
		// 1.10 silo (B3): Silo's own marker, set by hand there or found by Silo
		"silo" => By == "manual" ? "marked on Silo" : "from Silo",
		_ => null,
	};

	/// <summary>1.6 skip: a skip rule's part that is not an intro or the credits: "Skip extra".</summary>
	[JsonIgnore]
	public bool IsExtra => Source == "rule" && Type is not ("Intro" or "Outro");

	/// <summary>The skip button's text, the backend's own words for the type ("Skip Credits" for an outro).</summary>
	[JsonIgnore]
	public string SkipLabel => IsExtra ? "Skip Extra" : Type switch // 1.6 skip: IsExtra
	{
		"Outro" => "Skip Credits",
		"Commercial" => "Skip Commercial",
		"Preview" => "Skip Preview",
		"Recap" => "Skip Recap",
		_ => "Skip Intro",
	};
}

/// <summary>
/// fluentfin-mpv: the <c>segments</c> event (docs/BRIDGE.md §5): the item's segments that are not set to off, and
/// <see cref="Current"/>, the index of the one on offer now (an <c>ask</c> segment playing), else null. Sent when an item
/// starts and whenever either changes; the offer follows the position at the backend's sampling (about every 0.5 s).
/// </summary>
public sealed record BridgeSegments(string? ItemId, IReadOnlyList<BridgeSegment>? Segments, int? Current)
{
	/// <summary>The segment to offer a skip for now (<see cref="Bridge.Commands.SkipSegment"/>), null when there is none.</summary>
	[JsonIgnore]
	public BridgeSegment? Offered => Current is int index && Segments is { } segments && index >= 0 && index < segments.Count ? segments[index] : null;
}

/// <summary>
/// fluentfin-mpv: the <c>next</c> event (docs/BRIDGE.md §5): the items <c>next</c> and <c>previous</c> would play now (null at
/// an end of the queue), and whether the backend plays <see cref="NextItemId"/> by itself when this item ends.
/// </summary>
/// <param name="QueueFollows">1.13 start: the rest of the item's queue is still coming (<c>play</c>'s <c>queueFollows</c>): Next
/// and Previous may be offered, and a press waits for it in the backend (docs/BRIDGE.md §5).</param>
public sealed record BridgeNext(string? ItemId, string? NextItemId = null, string? PreviousItemId = null, bool AutoPlay = false, bool QueueFollows = false);

/// <summary>fluentfin-mpv: the result of <c>skip_segment</c>: false when nothing was on offer (and nothing was done).</summary>
public sealed record BridgeSkipResult(bool Skipped);

/// <summary>The <c>position</c> event.</summary>
public sealed record BridgePosition(long PositionTicks, long? DurationTicks);

public sealed record BridgeEnded(string? ItemId, string? Reason);

public sealed record BridgeFullscreenRequest(bool Fullscreen);

public sealed record BridgeError(string? Code, string? Message, bool Fatal);

/// <summary>1.12.3 play: the <c>reconnecting</c> event: the reopen <see cref="Attempt"/> of <see cref="Of"/> in a row.</summary>
public sealed record BridgeReconnecting(string? ItemId, int Attempt, int Of);

public class BridgeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The backend answered <c>ok: false</c>.</summary>
public sealed class BridgeCommandException(string command, string code, string? detail)
	: BridgeException($"The backend refused '{command}': {code}{(string.IsNullOrEmpty(detail) ? "" : $" ({detail})")}")
{
	public string Command { get; } = command;
	public string Code { get; } = code;
	public string? Detail { get; } = detail;
}

/// <summary>No response arrived in time; the request is forgotten, a late response is ignored.</summary>
public sealed class BridgeTimeoutException(string command, TimeSpan timeout)
	: BridgeException($"The backend did not answer '{command}' within {timeout.TotalSeconds:0.#} s")
{
	public string Command { get; } = command;
}

/// <summary>The connection is gone (the backend exited or closed its output) before a response arrived.</summary>
public sealed class BridgeClosedException(string message, Exception? inner = null) : BridgeException(message, inner);
