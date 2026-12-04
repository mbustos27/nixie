using System.Net;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S5), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another Silo server),
/// opt-in (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json)
/// is read here and never printed. Driven from the test, not the app: a direct-play start whose stream answers with its signed reference
/// alone, progress, a stop and its receipt replayed; then an HLS start, a seek replan, a quality change to a transcode, progress, a stop
/// and its replay. Prints counts and Silo's route names only: never a URL's <c>st</c>, a token or a title.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
public sealed class LiveSiloPlaybackTests(ITestOutputHelper output)
{
	private const string Native = "http://127.0.0.1:8290";

	// the QA server's media (7 films, 2 series): a film to play as it is, and an episode with three audio tracks and four subtitles
	private const string Film = "movie-tmdb-603";
	private const string Episode = "episode-tvdb-73587-1-1";

	[LiveSiloFact]
	public async Task Playback_StartProgressReplanStop_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
		var api = new SiloApi(http, Native);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var summary = new List<string>();
		SiloPlays? plays = null;
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary);
			var log = new CoreListLogger<SiloPlays>();
			var playback = new SiloPlayback(new SiloApiTransport(api, pair.AccessToken, profile.Id), log);
			plays = new SiloPlays(playback, "1.11.0-live", log);

			var caps = await playback.CapabilitiesAsync();
			Assert.True(caps.Allowed);
			Assert.Contains(3, caps.ProtocolVersions);
			Assert.False(string.IsNullOrEmpty(caps.InstallationId));
			summary.Add($"capabilities: {caps.State}, deliveries {string.Join(",", caps.Deliveries)}");

			// ---- a direct-play start: the file as it is, its stream readable with the signed reference alone ----
			var direct = await plays.PlayInfoAsync(SiloIds.Compat(SiloIdKind.Item, Film), new SiloPlayOptions { StartSeconds = 0 });
			Assert.Null(direct.Refusal);
			var session = direct.Session!;
			Assert.Equal(SiloDeliveries.OriginalHttp, session.Plan.Delivery);
			var source = (JsonObject)direct.Response!["MediaSources"]![0]!;
			var url = (string)source["TranscodingUrl"]!;
			Assert.StartsWith(Native + "/api/v2/stream/" + session.SessionId, url, StringComparison.Ordinal);
			using (var request = new HttpRequestMessage(HttpMethod.Get, url))
			{
				request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 1023); // no bearer, no profile: st alone, as mpv opens it
				using var bytes = await http.SendAsync(request);
				Assert.Equal(HttpStatusCode.PartialContent, bytes.StatusCode);
				Assert.Equal(1024, (await bytes.Content.ReadAsByteArrayAsync()).Length);
			}

			Assert.True(((JsonArray)source["MediaStreams"]!).Count >= 2);
			summary.Add($"direct start: {session.Plan.Delivery} ({session.Plan.DecisionReason}), stream 206 with st alone");

			Assert.Equal(SiloProgressOutcome.Taken, await plays.ProgressAsync(session.SessionId, 5, paused: false));
			Assert.Equal(SiloProgressOutcome.Taken, await plays.ProgressAsync(session.SessionId, 10, paused: true));
			Assert.Equal(2, session.Accepted!.Sequence);
			summary.Add("progress: 2 samples applied, sequence 1 then 2 (paused too)");

			var stop = new SiloStopRequest { InstallationId = session.InstallationId, StopId = session.StopId, Sequence = 3, PositionSeconds = 12, IsPaused = false };
			var receipt = await plays.StopAsync(session.SessionId, 12);
			Assert.Equal("stopped", receipt!.Outcome);
			Assert.Equal(session.StopId, receipt.StopId);
			var replayed = await playback.StopAsync(session.SessionId, stop);
			Assert.Equal("replayed", replayed.Outcome);
			Assert.Equal(session.StopId, replayed.StopId);
			summary.Add($"stop: {receipt.Outcome}, then {replayed.Outcome} with the same stop_id{(receipt.HistoryId is null ? "" : ", a watch-history row")}");
			using (var gone = await http.GetAsync(url))
			{
				Assert.Equal(HttpStatusCode.Gone, gone.StatusCode); // the stopped session's stream is closed
			}

			// ---- HLS: only a server-packaged stream (the viewer's "always transcode"), a seek replan, a quality change ----
			var hlsOnly = new JsonObject
			{
				["DirectPlayProfiles"] = new JsonArray(),
				["TranscodingProfiles"] = new JsonArray(new JsonObject { ["Type"] = "Video", ["Protocol"] = "hls", ["Container"] = "ts", ["VideoCodec"] = "h264", ["AudioCodec"] = "aac" }),
				["SubtitleProfiles"] = new JsonArray(new JsonObject { ["Format"] = "srt", ["Method"] = "External" }),
			};
			var hls = await plays.PlayInfoAsync(SiloIds.Compat(SiloIdKind.Item, Episode), new SiloPlayOptions { DeviceProfile = hlsOnly, StartSeconds = 20, AudioIndex = 2, SubtitleIndex = 4 });
			Assert.Null(hls.Refusal);
			var second = hls.Session!;
			Assert.Contains(second.Plan.Delivery, new[] { SiloDeliveries.RemuxHls, SiloDeliveries.TranscodeHls });
			var start = second.Plan;
			summary.Add($"hls start: {start.Delivery} ({start.DecisionReason}), offset {start.Timeline.TimelineOffsetSeconds}s, seek anywhere {start.Timeline.CanSeekAnywhere}, " +
				$"audio ordinal {second.Selected.Audio?.Index}, subtitle {second.Selected.Subtitle?.Index}, {start.AvailableQualities.Count} rungs");
			Assert.Equal(1, second.Selected.Audio?.Index); // Jellyfin's A2 is Silo's audio ordinal 1

			var seek = await plays.PlayInfoAsync(SiloIds.Compat(SiloIdKind.Item, Episode), new SiloPlayOptions
			{
				ReplanSessionId = second.SessionId,
				Operation = SiloReplanOperations.SeekReanchor,
				StartSeconds = 45,
				DeviceProfile = hlsOnly,
			});
			Assert.Null(seek.Refusal);
			Assert.Same(second, seek.Session);
			// the plan's identity is deterministic (v3 §9): a re-anchored route may keep its plan_id; its timeline moves
			Assert.NotSame(start, second.Plan);
			Assert.InRange(second.Plan.Timeline.SourceStartSeconds, 40, 46);
			Assert.True(second.Plan.Timeline.TimelineOffsetSeconds > start.Timeline.TimelineOffsetSeconds);
			summary.Add($"seek replan: {second.Plan.Delivery}, source start {second.Plan.Timeline.SourceStartSeconds}s, offset {second.Plan.Timeline.TimelineOffsetSeconds}s, " +
				$"plan id {(second.Plan.PlanId == start.PlanId ? "kept" : "new")}");

			if (second.Plan.AvailableQualities.Where(q => q.BitrateKbps is not null).OrderBy(q => q.BitrateKbps).FirstOrDefault() is { } lowest)
			{
				var lower = await plays.PlayInfoAsync(SiloIds.Compat(SiloIdKind.Item, Episode), new SiloPlayOptions
				{
					ReplanSessionId = second.SessionId,
					MaxBitrate = (lowest.BitrateKbps!.Value + 10) * 1000,
				});
				Assert.Null(lower.Refusal);
				Assert.Equal(lowest.Label, second.Quality);
				Assert.Equal(SiloDeliveries.TranscodeHls, second.Plan.Delivery);
				Assert.Contains(second.Plan.Transformations, t => t.Name.StartsWith("video_to_", StringComparison.Ordinal));
				summary.Add($"quality change: {second.Plan.Delivery}, active {second.Plan.ActiveQuality}, {string.Join("+", second.Plan.Transformations.Select(t => t.Name))}");
			}
			else
			{
				summary.Add("quality change: no rung offered (skipped)");
			}

			var master = (string)lowerOrSeek(plays, second)["TranscodingUrl"]!;
			using (var playlist = await http.GetAsync(master))
			{
				Assert.Equal(HttpStatusCode.OK, playlist.StatusCode);
				Assert.StartsWith("#EXTM3U", (await playlist.Content.ReadAsStringAsync()).TrimStart(), StringComparison.Ordinal);
			}

			Assert.Equal(SiloProgressOutcome.Taken, await plays.ProgressAsync(second.SessionId, 50, paused: false));
			var hlsReceipt = await plays.StopAsync(second.SessionId, 52);
			Assert.Equal("stopped", hlsReceipt!.Outcome);
			var hlsReplay = await playback.StopAsync(second.SessionId, new SiloStopRequest { InstallationId = second.InstallationId, StopId = second.StopId });
			Assert.Equal("replayed", hlsReplay.Outcome);
			summary.Add($"hls: playlist 200, progress applied, stop {hlsReceipt.Outcome} then {hlsReplay.Outcome}");

			// nothing logged carries a signed reference or the token
			Assert.All(log.Entries, e =>
			{
				Assert.DoesNotContain("st=", e.Message, StringComparison.Ordinal);
				Assert.DoesNotContain(pair.AccessToken, e.Message, StringComparison.Ordinal);
			});
		}
		finally
		{
			if (plays is not null)
			{
				await plays.StopAllAsync();
			}

			await api.LogoutAsync(pair.AccessToken);
			foreach (var line in summary)
			{
				output.WriteLine(line);
			}

			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllLinesAsync(outFile, summary);
			}
		}

		// the stream URL of the session's current plan, as the backend gets it
		static JsonObject lowerOrSeek(SiloPlays plays, SiloPlaySession session) =>
			(JsonObject)SiloPlayPlans.ToPlaybackInfo(session.Plan, session.SessionId, session.Tracks, plays.Playback.Transport.BaseAddress)["MediaSources"]![0]!;
	}
}
