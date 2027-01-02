using System.Diagnostics;
using System.Reactive.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Serialization.Json;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.11 (silo, S6): the UI's half of the bridge's server calls (docs\BRIDGE.md §7). On a native Silo sign-in the mpv backend holds no
/// token and makes no request: each one it needs comes as a <c>server_call</c> event, and this answers it with exactly one
/// <c>server_result</c>. Reads go through the app's client (<see cref="IJellyfinClient"/>, the router: <see cref="SiloClient"/> on a native
/// session); playback goes through S5's <see cref="SiloPlays"/>, the same one the built-in players and the crash rule use
/// (<see cref="SiloClient.Plays"/>), which keeps the play sessions and maps a plan to the <c>PlaybackInfoResponse</c> the backend reads.
/// Errors become the contract's codes; a call's <c>timeoutMs</c> bounds it, and a read's Retry-After is waited out only within it. On a
/// Jellyfin sign-in no call comes; one that comes anyway is answered <c>no_session</c>.
/// <para>
/// One reporter: the backend decides every report. This only carries out what it asks (Playing is no request on Silo: the start is the
/// report). The log gets each call's op, id, duration and outcome code, never its args or answer (an answer holds a signed URL).
/// </para>
/// </summary>
public sealed class BridgeServerDispatcher : IDisposable
{
	/// <summary>How much of a call's <c>timeoutMs</c> the answer may take: the rest is for the answer's way back.</summary>
	private static readonly TimeSpan s_answerMargin = TimeSpan.FromMilliseconds(250);

	/// <summary>How long the <c>server_result</c> command itself may take.</summary>
	private static readonly TimeSpan s_sendTimeout = TimeSpan.FromSeconds(10);

	/// <summary>How many times a busy read is waited out and asked again (within the call's time).</summary>
	private const int BusyTries = 2;

	private readonly IMpvBackend _backend;
	private readonly IJellyfinClient _client;
	private readonly Func<SiloPlays?> _plays;
	private readonly ILogger _logger;
	private readonly Func<bool> _isSilo;
	private readonly Func<UserDto?> _currentUser;
	private readonly TimeProvider _time;
	private IDisposable? _calls;
	private IDisposable? _statuses;
	private IDisposable? _reports;
	private long _generation;

	/// <param name="plays">Silo's playback of the session in use (<see cref="SiloClient.Plays"/>): null until it is wired.</param>
	public BridgeServerDispatcher(IMpvBackend backend, IJellyfinClient client, Func<SiloPlays?> plays, ILogger<BridgeServerDispatcher> logger,
		Func<bool>? isSilo = null, Func<UserDto?>? currentUser = null, TimeProvider? time = null)
	{
		_backend = backend;
		_client = client;
		_plays = plays;
		_logger = logger;
		_isSilo = isSilo ?? (() => SessionInfo.Kind == ServerSessionKind.Silo);
		_currentUser = currentUser ?? (() => SessionInfo.CurrentUser);
		_time = time ?? TimeProvider.System;
	}

	/// <summary>Starts answering the backend's server calls. Once.</summary>
	public void Start()
	{
		if (_calls is not null)
		{
			return;
		}

		// a backend that restarts numbers its calls from 1 again: an answer to the old one's must never reach the new one
		_statuses = _backend.StatusChanged.Subscribe(status =>
		{
			if (status.State != MpvBackendState.Running)
			{
				Interlocked.Increment(ref _generation);
			}
		});
		_calls = _backend.Events.Where(e => e.Name == Bridge.Events.ServerCall).Subscribe(OnCall);
		_reports = _backend.Events.Where(e => e.Name == Bridge.Events.Reported).Subscribe(OnReported); // 1.11.2
	}

	public void Dispose()
	{
		_calls?.Dispose();
		_statuses?.Dispose();
		_reports?.Dispose();
		lock (_hearing)
		{
			if (_heard is not null)
			{
				_heard.StreamRefreshed -= OnStreamRefreshed;
				_heard = null;
			}
		}
	}

	private void OnCall(BridgeEvent e)
	{
		BridgeServerCall? call;
		try
		{
			call = e.DataAs<BridgeServerCall>();
		}
		catch (JsonException)
		{
			call = null;
		}

		if (call is null || call.CallId <= 0)
		{
			_logger.LogWarning("A server call from the mpv backend could not be read; it has no id to answer");
			return;
		}

		var generation = Interlocked.Read(ref _generation);
		_ = Task.Run(() => HandleAsync(call, generation));
	}

	private async Task HandleAsync(BridgeServerCall call, long generation)
	{
		var watch = Stopwatch.StartNew();
		var answer = await AnswerAsync(call);
		var outcome = answer["ok"]?.GetValue<bool>() == true ? "ok" : answer["error"]?["code"]?.GetValue<string>() ?? "?";
		if (Interlocked.Read(ref _generation) != generation)
		{
			_logger.LogInformation("Server call {Op} ({CallId}): {Outcome} in {Ms} ms, not answered: the mpv backend restarted meanwhile", call.Op, call.CallId,
				outcome, watch.ElapsedMilliseconds);
			return;
		}

		var level = call.Op == Bridge.ServerOps.SessionProgress && outcome == "ok" ? LogLevel.Debug : LogLevel.Information;
		_logger.Log(level, "Server call {Op} ({CallId}): {Outcome} in {Ms} ms", call.Op, call.CallId, outcome, watch.ElapsedMilliseconds);
		try
		{
			await _backend.SendAsync(Bridge.Commands.ServerResult, answer, s_sendTimeout);
		}
		catch (Exception ex)
		{
			_logger.LogInformation("The answer to server call {Op} ({CallId}) could not be sent: {Kind}", call.Op, call.CallId, ex.GetType().Name);
		}
	}

	/// <summary>The <c>server_result</c> args for <paramref name="call"/>: exactly one answer, whatever happens. Never throws.</summary>
	public async Task<JsonObject> AnswerAsync(BridgeServerCall call, CancellationToken cancellationToken = default)
	{
		if (!call.IsValid)
		{
			return BridgeCommands.ServerFailure(Math.Max(call.CallId, 0), new BridgeServerError(Bridge.ServerErrors.BadArgs, "not a call the protocol allows"));
		}

		if (!_isSilo())
		{
			return BridgeCommands.ServerFailure(call.CallId, new BridgeServerError(Bridge.ServerErrors.NoSession, "this sign-in is not a native Silo one"));
		}

		var budget = TimeSpan.FromMilliseconds(call.TimeoutMs) - s_answerMargin;
		var deadline = _time.GetUtcNow() + budget;
		using var timeout = new CancellationTokenSource(budget, _time);
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
		JsonNode? result;
		try
		{
			result = await RunAsync(call, deadline, linked.Token).WaitAsync(linked.Token);
		}
		catch (Exception ex)
		{
			return BridgeCommands.ServerFailure(call.CallId, ErrorOf(ex, timeout.IsCancellationRequested));
		}

		try
		{
			return BridgeCommands.ServerResult(call.CallId, result);
		}
		catch (ArgumentException)
		{
			// docs\BRIDGE.md §7: a result never carries a credential; the call is refused instead
			return BridgeCommands.ServerFailure(call.CallId, new BridgeServerError(Bridge.ServerErrors.Refused, "the answer would carry a credential"));
		}
	}

	private Task<JsonNode?> RunAsync(BridgeServerCall call, DateTimeOffset deadline, CancellationToken cancellationToken)
	{
		var args = call.Args ?? [];
		return call.Op switch
		{
			Bridge.ServerOps.GetUser => Task.FromResult(Kiota(_currentUser() ?? throw Failure(Bridge.ServerErrors.NoSession, "no user is signed in"))),
			Bridge.ServerOps.GetItem => GetItemAsync(args, deadline, cancellationToken),
			Bridge.ServerOps.GetEpisodes => GetEpisodesAsync(args, deadline, cancellationToken),
			Bridge.ServerOps.GetPlayInfo => PlayInfoAsync(args, cancellationToken),
			Bridge.ServerOps.SessionPlaying => Task.FromResult<JsonNode?>(null), // Silo's start is the report
			Bridge.ServerOps.SessionProgress => ProgressAsync(args, cancellationToken),
			Bridge.ServerOps.SessionStop => StopAsync(args, cancellationToken),
			Bridge.ServerOps.ItemPlayed => UserDataAsync(args, "played", SetPlayedAsync),
			Bridge.ServerOps.Favorite => UserDataAsync(args, "favorite", (dto, value) => _client.SetIsFavorite(dto, value)),
			Bridge.ServerOps.GetMediaSegments => Task.FromResult<JsonNode?>(new JsonObject { ["Items"] = new JsonArray() }), // set_markers brings Silo's
			Bridge.ServerOps.GetUserSettings => Task.FromResult<JsonNode?>(new JsonObject { ["CustomPrefs"] = new JsonObject() }), // this PC's
			Bridge.ServerOps.GetAncestors => AncestorsAsync(args, deadline, cancellationToken),
			Bridge.ServerOps.CloseTranscode => Task.FromResult<JsonNode?>(null), // the stop ends it
			Bridge.ServerOps.GetAudioPref => GetAudioPrefAsync(args, cancellationToken), // 1.13 (silo2, #3)
			Bridge.ServerOps.SetAudioPref => SetAudioPrefAsync(args, cancellationToken),
			_ => throw Failure(Bridge.ServerErrors.UnknownOp, "no answer for this op"),
		};
	}

	// ---- reads ----

	private async Task<JsonNode?> GetItemAsync(JsonObject args, DateTimeOffset deadline, CancellationToken cancellationToken)
	{
		var id = IdOf(args, "itemId");
		var item = await BusyAsync(() => _client.GetItem(id), deadline, cancellationToken);
		return Kiota(item ?? throw Failure(Bridge.ServerErrors.NotFound, "no such item"));
	}

	private async Task<JsonNode?> GetEpisodesAsync(JsonObject args, DateTimeOffset deadline, CancellationToken cancellationToken)
	{
		var id = IdOf(args, "seriesId");
		var episodes = await BusyAsync(() => _client.GetSeriesEpisodes(id), deadline, cancellationToken);
		return Kiota(episodes ?? throw Failure(Bridge.ServerErrors.NotFound, "no such series"));
	}

	private async Task<JsonNode?> AncestorsAsync(JsonObject args, DateTimeOffset deadline, CancellationToken cancellationToken)
	{
		var id = IdOf(args, "itemId");
		var list = new JsonArray();
		foreach (var ancestor in await BusyAsync(() => _client.GetAncestors(id), deadline, cancellationToken) ?? [])
		{
			list.Add(Kiota(ancestor));
		}

		return list;
	}

	/// <summary>watched and favourites: writes Silo marks non-retryable, so each is sent once (no busy retry).</summary>
	// the player's own mark, by hand as the pages' are
	private async Task<UserItemDataDto?> SetPlayedAsync(BaseItemDto dto, bool played)
	{
		var answer = await _client.SetPlayed(dto, played);
		if (answer is not null)
		{
			ItemUserData.SayMarked(dto); // 1.26
		}

		return answer;
	}

	private async Task<JsonNode?> UserDataAsync(JsonObject args, string flag, Func<BaseItemDto, bool, Task<UserItemDataDto?>> write)
	{
		var id = IdOf(args, "itemId");
		if (args[flag] is not JsonValue value || !value.TryGetValue<bool>(out var on))
		{
			throw Failure(Bridge.ServerErrors.BadArgs, flag + " must be true or false");
		}

		return Kiota(await write(new BaseItemDto { Id = id }, on));
	}

	// ---- 1.13 (silo2, #3): a show's audio kept on Silo (docs\BRIDGE.md §4 and §7) ----

	/// <summary>The most characters of a string of a show's audio (the signature's language, title, codec; the language).</summary>
	internal const int AudioTextMost = 200;

	private ISiloAudioPrefs AudioPrefs => SiloAudioPrefs.Of(_client) ?? throw Failure(Bridge.ServerErrors.UnknownOp, "no native session keeps a show's audio");

	private async Task<JsonNode?> GetAudioPrefAsync(JsonObject args, CancellationToken cancellationToken)
	{
		var series = IdOf(args, "seriesId");
		var (read, pref) = await AudioPrefs.GetAudioPrefAsync(series, cancellationToken);
		if (!read)
		{
			throw Failure(Bridge.ServerErrors.ServerUnreachable, "the show's audio couldn't be read");
		}

		return pref is null ? null : AudioPrefJson(pref);
	}

	private async Task<JsonNode?> SetAudioPrefAsync(JsonObject args, CancellationToken cancellationToken)
	{
		var series = IdOf(args, "seriesId");
		var pref = AudioPrefOf(args);
		return await AudioPrefs.SetAudioPrefAsync(series, pref, cancellationToken)
			? null
			: throw Failure(Bridge.ServerErrors.ServerUnreachable, "Silo didn't keep the show's audio");
	}

	/// <summary>The contract's answer for a kept audio: <c>{audioLanguage, audioTrackIndex, trackSignature?, updatedAt?}</c> (updatedAt in Unix seconds).</summary>
	internal static JsonObject AudioPrefJson(SiloAudioPref pref)
	{
		var json = new JsonObject
		{
			["audioLanguage"] = pref.Language ?? "",
			["audioTrackIndex"] = pref.TrackIndex,
			["updatedAt"] = pref.UpdatedAt is { } at ? at.ToUnixTimeSeconds() : null,
		};
		if (pref.Track is { } track)
		{
			var signature = new JsonObject();
			Add(signature, "language", track.Language);
			Add(signature, "title", track.Title);
			Add(signature, "codec", track.Codec);
			if (track.Default is { } isDefault)
			{
				signature["default"] = isDefault;
			}

			json["trackSignature"] = signature;
		}

		return json;

		static void Add(JsonObject o, string name, string? text)
		{
			if (!string.IsNullOrEmpty(text))
			{
				o[name] = text.Length > AudioTextMost ? text[..AudioTextMost] : text;
			}
		}
	}

	/// <summary><c>set_audio_pref</c>'s args as a pref; <c>bad_args</c> for what the contract doesn't allow.</summary>
	internal static SiloAudioPref AudioPrefOf(JsonObject args)
	{
		var language = args["audioLanguage"] switch
		{
			null => "",
			JsonValue v when v.TryGetValue<string>(out var text) && text.Length <= AudioTextMost => text,
			_ => throw Failure(Bridge.ServerErrors.BadArgs, "audioLanguage must be a short string"),
		};
		if (args["audioTrackIndex"] is not JsonValue indexValue || !indexValue.TryGetValue<int>(out var index) || index < -1)
		{
			throw Failure(Bridge.ServerErrors.BadArgs, "audioTrackIndex must be an integer from -1");
		}

		SiloAudioTrack? track = null;
		switch (args["trackSignature"])
		{
			case null:
				break;
			case JsonObject signature:
				if (signature.Any(x => x.Key is not ("language" or "title" or "codec" or "default")))
				{
					throw Failure(Bridge.ServerErrors.BadArgs, "trackSignature has a key the contract doesn't name");
				}

				track = new SiloAudioTrack(Text(signature, "language"), Text(signature, "title"), Text(signature, "codec"), Default: signature["default"] switch
				{
					null => null,
					JsonValue d when d.TryGetValue<bool>(out var on) => on,
					_ => throw Failure(Bridge.ServerErrors.BadArgs, "trackSignature.default must be true or false"),
				});
				break;
			default:
				throw Failure(Bridge.ServerErrors.BadArgs, "trackSignature must be an object");
		}

		return new SiloAudioPref(language, index, track);

		static string? Text(JsonObject o, string name) => o[name] switch
		{
			null => null,
			JsonValue v when v.TryGetValue<string>(out var text) && text.Length <= AudioTextMost => text.Length == 0 ? null : text,
			_ => throw Failure(Bridge.ServerErrors.BadArgs, $"trackSignature.{name} must be a short string"),
		};
	}

	// ---- playback: S5's SiloPlays ----

	private SiloPlays Plays => Hear(_plays() ?? throw Failure(Bridge.ServerErrors.UnknownOp, "Silo playback isn't wired to this sign-in"));

	// ---- 1.11.2: a play the backend let go (docs\BRIDGE.md §7, "One reporter") ----

	/// <summary>
	/// 1.11.2: the backend is done with a play session's Stopped (<c>reported</c>) but didn't get it through (<c>failed</c>, <c>none</c>: a load
	/// that failed after Silo planned it sends no stop): when Silo's playback here still holds that session open, it is stopped here, with its
	/// one <c>stop_id</c> (<see cref="SiloPlays.StopLetGoAsync"/>). A <c>sent</c> one, one already stopped, and one Silo ended itself get
	/// nothing; nothing on Jellyfin.
	/// </summary>
	private void OnReported(BridgeEvent e)
	{
		if (!_isSilo() || _plays() is not { } plays || e.Data is not JsonObject data
			|| data["playSessionId"] is not JsonValue id || !id.TryGetValue<string>(out var sessionId) || sessionId.Length == 0)
		{
			return;
		}

		var outcome = data["outcome"] is JsonValue o && o.TryGetValue<string>(out var said) ? said : null;
		if (outcome == "sent" || plays.Session(sessionId) is not { Ended: SiloPlayEnd.None or SiloPlayEnd.Stopped })
		{
			return;
		}

		_ = StopLetGoAsync(plays, sessionId, outcome);
	}

	private async Task StopLetGoAsync(SiloPlays plays, string sessionId, string? outcome)
	{
		_logger.LogInformation("[silo] the mpv backend let a play session go without its stop ({Outcome}): Nixie stops it on Silo", outcome ?? "?");
		try
		{
			await plays.StopLetGoAsync(sessionId).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is SiloException or OperationCanceledException)
		{
			_logger.LogInformation("[silo] that stop didn't get through ({Error}); Silo ends the session by itself", ex is SiloException s ? $"{s.Status}, {s.Code ?? s.Failure.ToString()}" : "cancelled");
		}
	}

	// ---- 1.11.1: a stream link that runs out (docs\BRIDGE.md §7) ----

	// the plays whose StreamRefreshed this hears: the ones it carries the backend's reports to (a new sign-in's are others)
	private readonly Lock _hearing = new();
	private SiloPlays? _heard;

	private SiloPlays Hear(SiloPlays plays)
	{
		lock (_hearing)
		{
			if (!ReferenceEquals(_heard, plays))
			{
				if (_heard is not null)
				{
					_heard.StreamRefreshed -= OnStreamRefreshed;
				}

				plays.StreamRefreshed += OnStreamRefreshed;
				_heard = plays;
			}
		}

		return plays;
	}

	// an mpv session's link runs out within 90 s (SiloPlays decides when, from the reports this carries): the backend restarts the item
	// at its spot on a new plan. A built-in player's is its own (SiloClient.StreamDue)
	private void OnStreamRefreshed(object? sender, SiloStreamRefreshed e)
	{
		if (e.Player == SiloPlayer.Mpv && e.Credentials is null && _isSilo())
		{
			_ = RefreshStreamAsync(e.SessionId);
		}
	}

	/// <summary>
	/// 1.11.1: <c>refresh_stream</c> for <paramref name="playSessionId"/> (docs\BRIDGE.md §7, "A stream link that runs out"): the backend
	/// restarts the item playing on it where the viewer is, asking a <c>seek_reanchor</c> replan this answers with a new plan. Never throws;
	/// the outcome is logged (never a URL).
	/// </summary>
	internal async Task RefreshStreamAsync(string playSessionId)
	{
		if (_plays() is { } plays && plays.Session(playSessionId) is { Ended: not SiloPlayEnd.None })
		{
			// 1.12.2 hotfix (docs\BRIDGE.md §7, "A session Silo ended"): Silo ended that play (a long pause) as its link came due: a restart
			// would open a new session by itself and, paused or not, nobody asked for one. The next Play or seek in the backend opens it
			_logger.LogInformation("[silo] the play's stream link runs out soon, but Silo has ended that play: no restart asked");
			return;
		}

		try
		{
			var answer = await _backend.SendAsync(Bridge.Commands.RefreshStream, BridgeCommands.RefreshStream(playSessionId), s_sendTimeout);
			_logger.LogInformation("[silo] the play's stream link runs out soon: {Outcome}",
				answer?["restarted"] is JsonValue r && r.TryGetValue<bool>(out var restarted) && restarted
					? "the mpv backend restarts it at its spot on a new plan"
					: "nothing plays on that session in the mpv backend now");
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] the mpv backend couldn't be asked to play on a new stream link ({Error}); the play stops when its link runs out",
				ex is BridgeCommandException command ? command.Code : ex.GetType().Name);
		}
	}

	/// <summary>
	/// A start or (with <c>replan</c>) a restart, carried out by <see cref="SiloPlays.PlayInfoAsync"/>: its <c>PlaybackInfoResponse</c>, or
	/// <c>refused</c> with the refusal's reason (Silo's own words stay in the log; a plan that isn't signed is <c>header_authenticated</c>).
	/// Silo's own retries are <see cref="SiloPlayback"/>'s.
	/// </summary>
	private async Task<JsonNode?> PlayInfoAsync(JsonObject args, CancellationToken cancellationToken)
	{
		var itemId = IdOf(args, "itemId");
		var body = args["body"] as JsonObject ?? throw Failure(Bridge.ServerErrors.BadArgs, "body must be an object");
		var plays = Plays;
		var info = await plays.PlayInfoAsync(itemId, SiloPlays.AskOf(body, args["replan"] as JsonObject), cancellationToken);
		if (info.Response is not { } response)
		{
			// docs\BRIDGE.md §7: the reason for the log, and SiloPlays' plain words for the viewer (the backend shows them)
			throw new BridgeCallFailure(new BridgeServerError(Bridge.ServerErrors.Refused, info.Refusal?.Reason ?? "adaptation_unavailable",
				Words: info.Refusal?.Words));
		}

		return response.DeepClone();
	}

	/// <summary>
	/// A progress report, carried out by <see cref="SiloPlays.ProgressAsync(JsonObject, CancellationToken)"/> (the next sequence, a conflict
	/// resent once). A session Silo has ended, or one this app never opened, is <c>not_found</c>: the backend logs it.
	/// </summary>
	private async Task<JsonNode?> ProgressAsync(JsonObject args, CancellationToken cancellationToken)
	{
		var body = BodyOf(args);
		var plays = Plays;
		return await plays.ProgressAsync(body, cancellationToken) switch
		{
			// an administrator's end is left as it is (SiloPlays never starts it again): refused, which the backend only logs; a session
			// Silo forgot or ended for a long pause is not_found, and the backend restarts the item from there while it plays, or (1.12.2
			// hotfix) leaves a paused one paused until Play or a seek (docs\BRIDGE.md §7)
			SiloProgressOutcome.Ended when plays.Session(body["PlaySessionId"]!.GetValue<string>())?.Ended == SiloPlayEnd.AdminEnded =>
				throw new BridgeCallFailure(new BridgeServerError(Bridge.ServerErrors.Refused, "playback_session_ended", 410)),
			SiloProgressOutcome.Ended => throw Failure(Bridge.ServerErrors.NotFound, "the play session has ended"),
			SiloProgressOutcome.Unknown => throw Failure(Bridge.ServerErrors.NotFound, "no such play session"),
			_ => null,
		};
	}

	/// <summary>The Stopped report, carried out by <see cref="SiloPlays.StopAsync(JsonObject, CancellationToken)"/> with the session's one <c>stop_id</c>.</summary>
	private async Task<JsonNode?> StopAsync(JsonObject args, CancellationToken cancellationToken)
	{
		await Plays.StopAsync(BodyOf(args), cancellationToken);
		return null;
	}

	private static JsonObject BodyOf(JsonObject args)
	{
		var body = args["body"] as JsonObject ?? throw Failure(Bridge.ServerErrors.BadArgs, "body must be an object");
		return body["PlaySessionId"] is JsonValue id && id.TryGetValue<string>(out var text) && text.Length > 0
			? body
			: throw Failure(Bridge.ServerErrors.BadArgs, "the report names no play session");
	}

	// ---- waits and errors ----

	/// <summary>
	/// <paramref name="ask"/>, and on a busy answer (429, 503) whose Retry-After fits before <paramref name="deadline"/>, after that wait once
	/// more (at most <see cref="BusyTries"/> times). A longer one is the caller's <c>busy</c> at once.
	/// </summary>
	private async Task<T> BusyAsync<T>(Func<Task<T>> ask, DateTimeOffset deadline, CancellationToken cancellationToken)
	{
		for (var tries = 0; ; tries++)
		{
			try
			{
				return await ask();
			}
			catch (SiloException ex) when (tries < BusyTries && IsBusy(ex) && ex.RetryAfter is { } wait && wait >= TimeSpan.Zero
				&& _time.GetUtcNow() + wait < deadline)
			{
				await Task.Delay(wait, _time, cancellationToken);
			}
		}
	}

	private static bool IsBusy(SiloException ex) => ex.Failure == SiloFailure.Busy || ex.Status is 429 or 503;

	/// <summary>The contract's error for what went wrong (docs\BRIDGE.md §7, Errors). Its message is for the log: never a URL or a body.</summary>
	public static BridgeServerError ErrorOf(Exception ex, bool timedOut = false)
	{
		switch (ex)
		{
			case BridgeCallFailure failure:
				return failure.Error;
			case SiloNotNativeYet notYet:
				return new(Bridge.ServerErrors.UnknownOp, notYet.Message);
			case SiloException silo:
				return ErrorOf(silo);
			case OperationCanceledException:
				return new(Bridge.ServerErrors.ServerUnreachable, timedOut ? "no answer in time" : "cancelled");
			case FormatException or ArgumentException or JsonException:
				return new(Bridge.ServerErrors.BadArgs, ex.GetType().Name);
			default:
				return new(Bridge.ServerErrors.ServerUnreachable, ex.GetType().Name);
		}
	}

	private static BridgeServerError ErrorOf(SiloException ex)
	{
		var status = ex.Status;
		long? retry = ex.RetryAfter is { } wait ? (long)Math.Max(0, wait.TotalMilliseconds) : null;
		if (IsBusy(ex))
		{
			return new(Bridge.ServerErrors.Busy, ex.Code, status is 429 or 503 ? status : 429, retry);
		}

		return status switch
		{
			401 or 403 => new(Bridge.ServerErrors.AuthFailed, ex.Code, status),
			404 => new(Bridge.ServerErrors.NotFound, ex.Code, 404),
			409 => new(Bridge.ServerErrors.Conflict, ex.Code, 409),
			426 => new(Bridge.ServerErrors.UpdateRequired, ex.Code, 426),
			410 when ex.Code is null or "client_upgrade_required" => new(Bridge.ServerErrors.UpdateRequired, ex.Code, 410),
			>= 400 and < 500 => new(Bridge.ServerErrors.Refused, ex.Code, status),
			_ when ex.Failure == SiloFailure.Refused => new(Bridge.ServerErrors.AuthFailed, ex.Code, 401),
			_ => new(Bridge.ServerErrors.ServerUnreachable, ex.Code ?? ex.Failure.ToString()),
		};
	}

	private static BridgeCallFailure Failure(string code, string? message) => new(new BridgeServerError(code, message));

	private static Guid IdOf(JsonObject args, string name) =>
		args[name] is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id)
			? id
			: throw Failure(Bridge.ServerErrors.BadArgs, name + " is not an id");

	/// <summary>A Jellyfin SDK model as the JSON the server would have sent (PascalCase), as <see cref="HomeCache"/> writes it.</summary>
	private static JsonNode? Kiota(Microsoft.Kiota.Abstractions.Serialization.IParsable? value)
	{
		if (value is null)
		{
			return null;
		}

		using var writer = new JsonSerializationWriter();
		writer.WriteObjectValue(null, value);
		using var content = writer.GetSerializedContent();
		return JsonNode.Parse(content);
	}
}

/// <summary>1.11 (silo, S6): a server call answered with the contract's <paramref name="Error"/> (<see cref="BridgeServerDispatcher"/>).</summary>
public sealed class BridgeCallFailure(BridgeServerError error) : Exception(error.Code)
{
	public BridgeServerError Error { get; } = error;
}
