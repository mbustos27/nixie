using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S5): playback on Silo's own API, protocol v3 (<see cref="SiloPlayback"/>, <see cref="SiloPlays"/>,
/// <see cref="SiloPlayPlans"/>, <see cref="SiloTrackMap"/>), against a fake of Silo's playback routes (<see cref="SiloPlaybackFake"/>).
/// Each check says what the viewer or Silo would see go wrong without it.
/// </summary>
public sealed class SiloPlaybackTests
{
	private const string Token = "ACCESS-TOKEN-SECRET-77";

	private sealed class Clock
	{
		public DateTimeOffset Now = DateTimeOffset.Parse("2026-12-02T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
	}

	private sealed record Rig(SiloPlays Plays, SiloPlayback Playback, SiloPlaybackFake Fake, CoreListLogger<SiloPlays> Log, Clock Clock);

	private static Rig Make(Action<SiloPlaybackFake>? set = null)
	{
		var fake = new SiloPlaybackFake();
		set?.Invoke(fake);
		var api = new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base);
		var log = new CoreListLogger<SiloPlays>();
		var clock = new Clock();
		var playback = new SiloPlayback(new SiloApiTransport(api, Token, SiloPlaybackFake.Profile), log)
		{
			Delay = (wait, _) =>
			{
				clock.Now += wait;
				return Task.CompletedTask;
			},
			Now = () => clock.Now,
		};
		var plays = new SiloPlays(playback, "1.11.0", log) { Now = () => clock.Now };
		return new Rig(plays, playback, fake, log, clock);
	}

	private static JsonObject Source(SiloPlayInfo info) => (JsonObject)info.Response!["MediaSources"]![0]!;

	private static JsonObject Silo(SiloPlayInfo info) => (JsonObject)Source(info)["NixieSilo"]!;

	private static JsonObject StreamAt(SiloPlayInfo info, int index) =>
		((JsonArray)Source(info)["MediaStreams"]!).OfType<JsonObject>().Single(s => s["Index"]!.GetValue<int>() == index);

	// ---- tracks ----

	[Fact]
	public void TheTrackMap_NumbersAsSilosLayer_AndAddressesAsSilo()
	{
		// the QA server's episode: V0, A1-A3, embedded subtitles at 4-6, a sidecar at 7 (the layer numbered it so, read 2026-12-01)
		var map = SiloTrackMap.Of(JsonSerializer.SerializeToElement(SiloPlaybackFake.Watch()["versions"]![0]));
		Assert.Equal("13", map.FileId);
		Assert.Equal(1, map.AudioIndex(0));
		Assert.Equal(3, map.AudioIndex(2));
		Assert.Equal(2, map.AudioOrdinal(3)); // Jellyfin's index 3 is Silo's third audio track
		Assert.Null(map.AudioOrdinal(4));     // a subtitle's index is no audio track
		// Silo's combined order: the sidecar first, then the embedded tracks in stream order (v3 §8)
		Assert.Equal(0, map.SubtitleOrdinal(7));
		Assert.Equal(1, map.SubtitleOrdinal(4));
		Assert.Equal(3, map.SubtitleOrdinal(6));
		Assert.Equal(7, map.SubtitleIndex(0));
		Assert.Equal(5, map.SubtitleIndex(2));
		Assert.Equal(8, map.SubtitleIndex(4)); // one downloaded after the scan: numbered after the last
		Assert.Equal("file:13:subtitle:1", map.TrackId("subtitle", 1));
	}

	// ---- start ----

	[Fact]
	public async Task AStart_CarriesAFreshAttempt_TheProfile_TheOrdinals_TheCap_AndTheInstallation()
	{
		var rig = Make();
		var body = new JsonObject
		{
			["DeviceProfile"] = new JsonObject { ["MaxStreamingBitrate"] = 6_000_000 },
			["AudioStreamIndex"] = 2,
			["SubtitleStreamIndex"] = 7,
			["StartTimeTicks"] = 600_000_000L,
		};
		var first = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(body));
		var second = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(body));
		Assert.NotNull(first.Session);
		Assert.NotNull(second.Session);

		var starts = rig.Fake.To("POST", "/playback/start").Select(x => x.Body!).ToList();
		Assert.Equal(2, starts.Count);
		Assert.NotEqual((string)starts[0]["playback_attempt_id"]!, (string)starts[1]["playback_attempt_id"]!); // a fresh attempt per play
		var start = starts[0];
		Assert.Matches("^[A-Za-z0-9][A-Za-z0-9._:-]{7,127}$", (string)start["playback_attempt_id"]!);
		Assert.Equal(3, (int)start["protocol_version"]!);
		Assert.Equal(SiloPlaybackFake.Profile, (string)start["profile_id"]!);
		Assert.Equal(SiloPlaybackFake.Installation, (string)start["installation_id"]!);
		Assert.Equal("13", (string)start["file_id"]!);
		Assert.Equal(60.0, start["start_position"]!.GetValue<double>());
		Assert.Equal(1, (int)start["audio_track_index"]!);              // Jellyfin's A2 is Silo's audio ordinal 1
		Assert.Equal("file:13:audio:1", (string)start["audio_track_id"]!);
		Assert.Equal(0, (int)start["subtitle_track_index"]!);           // the sidecar at 7 is combined ordinal 0
		Assert.Equal(6000, (long)start["bandwidth_cap_kbps"]!);
		Assert.Null(start["allow_alternate_versions"]);                  // no version picked: Silo may choose
		Assert.Equal("auto", (string)start["quality_preference"]!);
		Assert.Equal("declared", (string)start["client_capabilities"]!["video_evidence"]!);
		Assert.Equal(3, (int)start["client_playback_context"]!["protocol_version"]!);
		Assert.Equal("hls", (string)start["client_playback_context"]!["deliveries"]!["hls"]!["containers"]![0]!); // Silo refuses HLS otherwise
		Assert.Equal(1, rig.Fake.CapabilityReads); // read once, kept with its installation id
	}

	[Fact]
	public async Task APickedVersion_IsKept_AllowAlternateVersionsFalse()
	{
		var rig = Make();
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { MediaSourceId = SiloIds.Compat(SiloIdKind.MediaSource, "14") });
		var start = rig.Fake.To("POST", "/playback/start").Single().Body!;
		Assert.Equal("14", (string)start["file_id"]!);
		Assert.False((bool)start["allow_alternate_versions"]!);
		Assert.True(info.Session!.FixedFile);
		Assert.Equal(SiloIds.Compat(SiloIdKind.MediaSource, "14").ToString("N"), (string)Source(info)["Id"]!);
	}

	[Fact]
	public async Task ThePlan_IsThePlaybackInfoThePlayersRead_DirectPlay()
	{
		var rig = Make();
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { AudioIndex = 3 });
		Assert.Equal(info.Session!.SessionId, (string)info.Response!["PlaySessionId"]!);
		var source = Source(info);
		var url = (string)source["TranscodingUrl"]!;
		Assert.StartsWith(SiloPlaybackFake.Base + "/api/v2/stream/" + info.Session.SessionId + "?st=STSECRET", url, StringComparison.Ordinal); // absolute, st as given
		Assert.Equal(url, (string)source["Path"]!);
		Assert.True((bool)source["SupportsDirectPlay"]!);
		Assert.True((bool)source["SupportsTranscoding"]!);
		Assert.Equal(13_200_000_000L, (long)source["RunTimeTicks"]!);
		Assert.Equal(3, (int)source["DefaultAudioStreamIndex"]!); // the plan's audio ordinal 2, as Jellyfin's index

		var silo = Silo(info);
		Assert.Equal(SiloDeliveries.OriginalHttp, (string)silo["delivery"]!);
		Assert.Equal(0.0, silo["timelineOffsetSeconds"]!.GetValue<double>());
		Assert.True((bool)silo["canSeekAnywhere"]!);
		Assert.Equal("validated_original_playback", (string)silo["decisionReason"]!);
		Assert.Empty((JsonArray)silo["transformations"]!);
		Assert.Equal(3, ((JsonArray)silo["qualities"]!).Count);

		// tracks: the video, the three audio tracks, and every subtitle at its own index with how it arrives in the original file
		Assert.Equal("Video", (string)StreamAt(info, 0)["Type"]!);
		Assert.Equal("Commentary", (string)StreamAt(info, 3)["DisplayTitle"]!);
		Assert.Equal("Embed", (string)StreamAt(info, 4)["DeliveryMethod"]!);    // mpv reads it from the file
		Assert.Equal("External", (string)StreamAt(info, 7)["DeliveryMethod"]!); // the sidecar, by Silo's URL
		Assert.StartsWith(SiloPlaybackFake.Base + "/api/v2/stream/", (string)StreamAt(info, 7)["DeliveryUrl"]!, StringComparison.Ordinal);
		Assert.True((bool)StreamAt(info, 7)["IsExternal"]!);
		Assert.Equal("Embed", (string)StreamAt(info, 6)["DeliveryMethod"]!); // a bitmap track in the original file is the file's
	}

	[Fact]
	public async Task SubtitlesAreListedInTheirOrder_AndABitmapIsNoText()
	{
		var rig = Make();
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		var subtitles = ((JsonArray)Source(info)["MediaStreams"]!).OfType<JsonObject>().Where(s => (string)s["Type"]! == "Subtitle").Select(s => (int)s["Index"]!).ToArray();
		Assert.Equal([4, 5, 6, 7], subtitles); // as the layer lists them, not Silo's combined order (the sidecar first)
		Assert.True((bool)StreamAt(info, 4)["IsTextSubtitleStream"]!);
		Assert.False((bool)StreamAt(info, 6)["IsTextSubtitleStream"]!); // a PGS track is a picture
	}

	[Fact]
	public async Task APlanWhoseMediaNeedsTheSessionsHeaders_IsRefused_AndItsSessionStopped()
	{
		// docs\BRIDGE.md §7 "Signed stream URLs only": neither mpv nor the built-in players carry the session's token
		var rig = Make(f => f.NoStreamReference = true);
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		Assert.Null(info.Response);
		Assert.Equal("header_authenticated", info.Refusal!.Reason);
		Assert.DoesNotContain("Jellyfin", info.Refusal.Words, StringComparison.Ordinal);
		Assert.Single(rig.Fake.To("DELETE", "/playback/")); // the session Silo opened is not left to expire
		Assert.Empty(rig.Plays.Open);
	}

	[Fact]
	public async Task TheStartsParts_AreWhatAStartSends()
	{
		// the fields a start and its replans are built from, from this one translation (S6's dispatcher plays through SiloPlays)
		var rig = Make();
		var options = new SiloPlayOptions { AudioIndex = 2, SubtitleIndex = 7, MediaSourceId = SiloIds.Compat(SiloIdKind.MediaSource, "13"), MaxBitrate = 6_000_000 };
		var parts = await rig.Plays.PartsAsync(SiloPlaybackFake.Item, options);
		Assert.Equal("13", parts.FileId);
		Assert.Equal(SiloPlaybackFake.Profile, parts.ProfileId);
		Assert.Equal("auto", parts.QualityPreference);
		Assert.Equal("compatible", parts.SubtitleFidelityPreference);
		Assert.Equal(new SiloTrackIdentity { Id = "file:13:audio:1", Index = 1 }, parts.Audio);
		Assert.Equal(new SiloTrackIdentity { Id = "file:13:subtitle:0", Index = 0 }, parts.Subtitle);
		Assert.Equal(6000, parts.BandwidthCapKbps);
		Assert.False(parts.AllowAlternateVersions);
		Assert.Contains("playback_plan_v3", parts.ClientFeatures);

		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, options);
		var start = rig.Fake.To("POST", "/playback/start").Single().Body!;
		Assert.Equal(parts.ClientCapabilities.ToJsonString(), start["client_capabilities"]!.ToJsonString());
		Assert.Equal(parts.ClientPlaybackContext.ToJsonString(), start["client_playback_context"]!.ToJsonString());
	}

	[Fact]
	public async Task EveryNixieSiloField_IsInTheBridgesContract()
	{
		// docs\BRIDGE.md §7 is the contract the backend reads NixieSilo by: every key sent is one it names
		string? text = null;
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null && text is null; dir = dir.Parent)
		{
			var path = Path.Combine(dir.FullName, "docs", "BRIDGE.md");
			text = File.Exists(path) ? File.ReadAllText(path) : null;
		}

		Assert.NotNull(text);
		var from = text!.IndexOf("**`get_play_info`'s answer**", StringComparison.Ordinal);
		var to = text.IndexOf("**Not sent on the Silo path:**", from, StringComparison.Ordinal);
		Assert.True(from >= 0 && to > from);
		var documented = System.Text.RegularExpressions.Regex.Matches(text[from..to], "[`\"]([A-Za-z]+)[`\"?]").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

		foreach (var delivery in new[] { SiloDeliveries.OriginalHttp, SiloDeliveries.RemuxProgressive, SiloDeliveries.TranscodeHls })
		{
			var rig = Make(f => f.Delivery = delivery);
			var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { SubtitleIndex = 7 });
			Assert.All(Silo(info).Select(x => x.Key), key => Assert.Contains(key, documented));
		}
	}

	[Fact]
	public async Task ARemux_CarriesItsTimelineOffset_AndItsSeekWindow_AndSidecarsOnly()
	{
		var rig = Make(f => f.Delivery = SiloDeliveries.RemuxProgressive);
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { StartSeconds = 3.5 });
		var silo = Silo(info);
		Assert.Equal(2.0, silo["timelineOffsetSeconds"]!.GetValue<double>());
		Assert.Equal(1.5, silo["playerStartSeconds"]!.GetValue<double>());
		Assert.False((bool)silo["canSeekAnywhere"]!);
		Assert.Equal(2.0, silo["seekWindowStartSeconds"]!.GetValue<double>());
		Assert.Null(silo["seekWindowEndSeconds"]);
		Assert.Equal("container_normalization", (string)silo["decisionReason"]!);
		Assert.False((bool)Source(info)["SupportsDirectPlay"]!);
		Assert.Equal("External", (string)StreamAt(info, 4)["DeliveryMethod"]!); // a remux carries no embedded subtitle: Silo's sidecar
		Assert.Equal("Encode", (string)StreamAt(info, 6)["DeliveryMethod"]!);   // a bitmap with no sidecar is burned in
		// an open window: every seek goes back to Silo (v3 §5)
		Assert.True(info.Session!.NeedsReanchor(600));
		Assert.True(info.Session.NeedsReanchor(1));
	}

	[Fact]
	public async Task ATranscode_NamesWhatSiloDoes_AndTheSelectedSubtitle()
	{
		var rig = Make(f => f.Delivery = SiloDeliveries.TranscodeHls);
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { SubtitleIndex = 7 });
		var silo = Silo(info);
		Assert.Equal(SiloDeliveries.TranscodeHls, (string)silo["delivery"]!);
		Assert.Equal(["video_to_h264", "audio_to_aac"], ((JsonArray)silo["transformations"]!).Select(x => (string)x!).ToArray());
		Assert.Equal("render", (string)silo["subtitleMode"]!);
		Assert.Equal(7, (int)silo["subtitleIndex"]!);
		Assert.Equal(7, (int)Source(info)["DefaultSubtitleStreamIndex"]!);
		Assert.StartsWith(SiloPlaybackFake.Base + "/api/v2/stream/", (string)silo["subtitleArtifact"]!["url"]!, StringComparison.Ordinal);
		Assert.Contains("/master.m3u8?st=", (string)Source(info)["TranscodingUrl"]!, StringComparison.Ordinal);
		Assert.Equal("hls", (string)Source(info)["TranscodingSubProtocol"]!);
	}

	[Fact]
	public async Task NoSubtitles_ReplansABurnedInOneAway()
	{
		// a start can't say "no subtitles" (v3: an index is 0 or more); one Silo burned in anyway is replanned off
		var rig = Make();
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { SubtitleIndex = PlaybackSelection.NoSubtitles });
		Assert.Equal(-1, (int)Source(info)["DefaultSubtitleStreamIndex"]!);
		Assert.Empty(rig.Fake.To("POST", "/replan")); // nothing burned in: nothing to replan

		var burned = Make();
		await burned.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { SubtitleIndex = 6 }); // the bitmap track: burned in
		var session = burned.Plays.Open.Single();
		var off = await burned.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId, SubtitleIndex = PlaybackSelection.NoSubtitles });
		var replan = burned.Fake.To("POST", "/replan").Single().Body!;
		Assert.Equal(SiloReplanOperations.TrackChange, (string)replan["operation"]!);
		Assert.Null(replan["selected_tracks"]!["subtitle"]); // omitted on a track change: subtitles off
		Assert.Equal("off", (string)Silo(off)["subtitleMode"]!);
	}

	// ---- refusals ----

	[Theory]
	[InlineData("stream_limit_reached", "Stop playing on another device")]
	[InlineData("adaptation_unavailable", "can't play on this PC")]
	[InlineData("source_unreadable", "server's owner")]
	[InlineData("some_reason_from_a_newer_silo", "can't play on this PC")]
	public async Task ATerminalRefusal_IsPlainWords(string reason, string expected)
	{
		var rig = Make(f => f.Terminal = reason);
		SiloRefusal? raised = null;
		rig.Plays.Refused += (_, r) => raised = r;
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		Assert.Null(info.Response);
		Assert.Null(info.Session);
		Assert.Same(info.Refusal, raised);
		Assert.Contains(expected, info.Refusal!.Words, StringComparison.Ordinal);
		// Nixie's words, never Silo's (which may name an admin), never "Jellyfin", never "your server"
		Assert.DoesNotContain("Silo's own words", info.Refusal.Words, StringComparison.Ordinal);
		Assert.DoesNotContain("Jellyfin", info.Refusal.Words, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("your server", info.Refusal.Words, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("admin", info.Refusal.Words, StringComparison.OrdinalIgnoreCase);
		Assert.Empty(rig.Plays.Open);
	}

	[Fact]
	public async Task AnEndedAttempt_IsStartedAgain_UnderANewAttempt()
	{
		var rig = Make(f =>
		{
			f.Terminal = "session_expired";
			f.TerminalRetryable = true;
		});
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		Assert.NotNull(info.Session);
		var attempts = rig.Fake.To("POST", "/playback/start").Select(x => (string)x.Body!["playback_attempt_id"]!).ToList();
		Assert.Equal(2, attempts.Count);
		Assert.NotEqual(attempts[0], attempts[1]);
	}

	[Fact]
	public async Task AStartWithNoAnswer_IsAskedAgain_TheSameBody_AndARefusalIsNot()
	{
		var rig = Make(f =>
		{
			f.StartFailures.Enqueue(HttpStatusCode.ServiceUnavailable);
			f.StartFailures.Enqueue(HttpStatusCode.BadGateway);
		});
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		Assert.NotNull(info.Session);
		var bodies = rig.Fake.To("POST", "/playback/start").Select(x => x.Body!.ToJsonString()).ToList();
		Assert.Equal(3, bodies.Count);
		Assert.Single(bodies.Distinct()); // idempotent on the attempt and its body: the same request each time

		var refused = Make(f => f.StartFailures.Enqueue(HttpStatusCode.UnprocessableEntity));
		var ex = await Assert.ThrowsAsync<SiloException>(() => refused.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions()));
		Assert.Equal(422, ex.Status);
		Assert.Single(refused.Fake.To("POST", "/playback/start"));
	}

	[Fact]
	public async Task ANewInstallation_ReadsTheCapabilitiesAgain_AndStartsAnew()
	{
		var rig = Make();
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		rig.Fake.InstallationNow = "b0000000-0000-4000-8000-000000000002"; // Silo set up again
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		Assert.NotNull(info.Session);
		Assert.Equal("b0000000-0000-4000-8000-000000000002", info.Session!.InstallationId);
		Assert.Equal(2, rig.Fake.CapabilityReads);
	}

	// ---- replan ----

	[Fact]
	public async Task ASeekOutsideTheWindow_IsAReplan_OfTheCurrentPlan_KeepingItsIdOnEveryRetry()
	{
		var rig = Make(f => f.Delivery = SiloDeliveries.RemuxHls);
		var first = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { StartSeconds = 10 });
		var session = first.Session!;
		var planBefore = session.Plan;
		rig.Fake.ReplanFailures.Enqueue(HttpStatusCode.ServiceUnavailable);
		var moved = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["StartTimeTicks"] = 9_000_000_000L },
			new JsonObject { ["playSessionId"] = session.SessionId, ["operation"] = SiloReplanOperations.SeekReanchor }));

		var replans = rig.Fake.To("POST", "/replan").Select(x => x.Body!).ToList();
		Assert.Equal(2, replans.Count);
		Assert.Equal(replans[0].ToJsonString(), replans[1].ToJsonString()); // the retry is the same replan (its replan_request_id too)
		var replan = replans[0];
		Assert.Equal(SiloReplanOperations.SeekReanchor, (string)replan["operation"]!);
		Assert.Equal(900.0, replan["position_seconds"]!.GetValue<double>());
		Assert.Equal(planBefore.PlanId, (string)replan["failed_plan_id"]!);
		Assert.Equal(planBefore.PlanAttemptKey, (string)replan["plan_attempt_key"]!);
		Assert.Equal(session.AttemptId, (string)replan["playback_attempt_id"]!);
		Assert.Equal(1, (int)replan["attempt_count"]!);
		Assert.Null(replan["failure"]); // a seek is no failure
		Assert.Same(session, moved.Session);
		Assert.NotEqual(planBefore.PlanId, session.Plan.PlanId);
		Assert.Equal(session.SessionId, (string)moved.Response!["PlaySessionId"]!);
	}

	[Fact]
	public async Task AQualityPicked_IsARungOfThePlan_NotABitrate()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		var lower = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["MaxStreamingBitrate"] = 1_600_000 },
			new JsonObject { ["playSessionId"] = session.SessionId }));
		var replan = rig.Fake.To("POST", "/replan").Single().Body!;
		Assert.Equal(SiloReplanOperations.QualityChange, (string)replan["operation"]!); // told from what changed
		Assert.Equal("480p", (string)replan["quality_preference"]!);                   // the highest rung within 1600 kbps
		Assert.Equal("480p", (string)Silo(lower)["activeQuality"]!);
		Assert.Equal("480p", session.Quality);

		// back to the most: auto (the file as it is)
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["MaxStreamingBitrate"] = 2_000_000_000L },
			new JsonObject { ["playSessionId"] = session.SessionId }));
		Assert.Equal("auto", (string)rig.Fake.To("POST", "/replan").Last().Body!["quality_preference"]!);
	}

	[Fact]
	public async Task ASeek_WithTheSameProfile_KeepsTheQuality()
	{
		// the backend sends its device profile, with its bitrate, on every ask: a seek with the same cap is no quality change
		var rig = Make();
		var profile = new JsonObject { ["MaxStreamingBitrate"] = 1_600_000 };
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["DeviceProfile"] = profile.DeepClone() }))).Session!;
		Assert.Equal(1600, (long)rig.Fake.To("POST", "/playback/start").Single().Body!["bandwidth_cap_kbps"]!);
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["DeviceProfile"] = profile.DeepClone(), ["StartTimeTicks"] = 3_000_000_000L },
			new JsonObject { ["playSessionId"] = session.SessionId }));
		var seek = rig.Fake.To("POST", "/replan").Single().Body!;
		Assert.Equal(SiloReplanOperations.SeekReanchor, (string)seek["operation"]!);
		Assert.Equal("auto", (string)seek["quality_preference"]!); // not quietly a rung
		Assert.Equal(1600, (long)seek["bandwidth_cap_kbps"]!);
		Assert.Equal("auto", session.Quality);
	}

	[Fact]
	public void TheRung_ForABitrate()
	{
		var plan = new SiloPlaybackPlan
		{
			AvailableQualities = [new SiloQuality { Label = "1080p-low", BitrateKbps = 3000 }, new SiloQuality { Label = "720p-medium", BitrateKbps = 2000 }, new SiloQuality { Label = "360p", BitrateKbps = 300 }],
			Source = new JsonObject { ["bitrate_kbps"] = 8000 },
		};
		Assert.Equal("1080p-low", SiloPlays.QualityFor(4_000_000, plan, "auto"));
		Assert.Equal("360p", SiloPlays.QualityFor(100_000, plan, "auto"));     // below every rung: the lowest
		Assert.Equal("auto", SiloPlays.QualityFor(9_000_000, plan, "360p"));   // carries the file as it is
		Assert.Equal("360p", SiloPlays.QualityFor(null, plan, "360p"));        // not asked: kept
	}

	[Fact]
	public async Task ATrackChange_NamesTheTrackBySilosId()
	{
		var rig = Make(f => f.Delivery = SiloDeliveries.TranscodeHls);
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		var changed = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["AudioStreamIndex"] = 2, ["SubtitleStreamIndex"] = 5 },
			new JsonObject { ["playSessionId"] = session.SessionId, ["operation"] = SiloReplanOperations.TrackChange }));
		var tracks = rig.Fake.To("POST", "/replan").Single().Body!["selected_tracks"]!;
		Assert.Equal("file:13:audio:1", (string)tracks["audio"]!["id"]!);
		Assert.Equal(1, (int)tracks["audio"]!["index"]!);
		Assert.Equal("file:13:subtitle:2", (string)tracks["subtitle"]!["id"]!); // Jellyfin's 5 is the second embedded: combined 2
		Assert.Equal(2, (int)Source(changed)["DefaultAudioStreamIndex"]!);
		Assert.Equal(5, (int)Source(changed)["DefaultSubtitleStreamIndex"]!);
	}

	[Fact]
	public async Task AFailure_Replan_CountsAndRemembersTheKeysTried()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		var key1 = session.Plan.PlanAttemptKey;
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId, Operation = SiloReplanOperations.FailureRecovery, FailureClass = "decoder_error" });
		var key2 = session.Plan.PlanAttemptKey;
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId, Operation = SiloReplanOperations.FailureRecovery });
		var replans = rig.Fake.To("POST", "/replan").Select(x => x.Body!).ToList();
		Assert.Equal("decoder_error", (string)replans[0]["failure"]!["classification"]!);
		Assert.Equal(1, (int)replans[0]["attempt_count"]!);
		Assert.Equal([key1], replans[0]["attempted_plan_keys"]!.AsArray().Select(x => (string)x!).ToArray());
		Assert.Equal(2, (int)replans[1]["attempt_count"]!);
		Assert.Equal([key1, key2], replans[1]["attempted_plan_keys"]!.AsArray().Select(x => (string)x!).ToArray());
		Assert.Equal("playback_failed", (string)replans[1]["failure"]!["classification"]!);
	}

	[Fact]
	public async Task AReplanOfASessionSiloEnded_IsANewStart_FromWhereTheViewerWas()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { AudioIndex = 2 })).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 412.5, paused: false);
		rig.Fake.EndEverySession404 = true; // 45 s with no report, or a restart
		var again = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId, Operation = SiloReplanOperations.FailureRecovery });
		Assert.NotNull(again.Session);
		Assert.NotEqual(session.SessionId, again.Session!.SessionId);
		Assert.Equal(SiloPlayEnd.Expired, session.Ended);
		var restart = rig.Fake.To("POST", "/playback/start").Last().Body!;
		Assert.Equal(412.5, restart["start_position"]!.GetValue<double>()); // play resumes from the saved spot
		Assert.Equal(1, (int)restart["audio_track_index"]!);              // with the same audio
		Assert.Null(rig.Plays.Session(session.SessionId));
	}

	// ---- progress ----

	[Fact]
	public async Task Progress_RisesBySequence_AndAConflict_IsResentUnderTheNext()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		Assert.Equal(SiloProgressOutcome.Taken, await rig.Plays.ProgressAsync(session.SessionId, 10, paused: false));
		Assert.Equal(SiloProgressOutcome.Taken, await rig.Plays.ProgressAsync(session.SessionId, 15, paused: false));
		rig.Fake.ProgressAnswers.Enqueue((409, "progress_conflict"));
		Assert.Equal(SiloProgressOutcome.Taken, await rig.Plays.ProgressAsync(session.SessionId, 20, paused: true));

		var sent = rig.Fake.To("POST", "/progress").Select(x => x.Body!).ToList();
		Assert.Equal([1L, 2L, 3L, 4L], sent.Select(x => (long)x["sequence"]!).ToArray()); // 3 conflicted: resent as 4
		Assert.Equal(20.0, sent[3]["position"]!.GetValue<double>());
		Assert.True((bool)sent[3]["is_paused"]!); // paused samples still go: Silo ends a silent session after 45 s
		Assert.All(sent, x => Assert.Equal(SiloPlaybackFake.Installation, (string)x["installation_id"]!));
		Assert.Equal(4, session.Accepted!.Sequence);
	}

	[Fact]
	public async Task Progress_ToASessionSiloEnded_SaysHow()
	{
		var rig = Make();
		var expired = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		rig.Fake.ProgressAnswers.Enqueue((404, "not_found"));
		Assert.Equal(SiloProgressOutcome.Ended, await rig.Plays.ProgressAsync(expired.SessionId, 30, paused: false));
		Assert.Equal(SiloPlayEnd.Expired, expired.Ended);
		Assert.Equal(30, expired.LastPosition);

		var paused = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		rig.Fake.ProgressAnswers.Enqueue((410, "playback_session_paused_timeout"));
		Assert.Equal(SiloProgressOutcome.Ended, await rig.Plays.ProgressAsync(paused.SessionId, 30, paused: true));
		Assert.Equal(SiloPlayEnd.PausedTimeout, paused.Ended);
		// Play again after a long pause: a new start from the saved spot, not a replan of the dead session
		var resumed = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = paused.SessionId });
		Assert.NotEqual(paused.SessionId, resumed.Session!.SessionId);
		Assert.Equal(30.0, rig.Fake.To("POST", "/playback/start").Last().Body!["start_position"]!.GetValue<double>());

		var admin = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		rig.Fake.ProgressAnswers.Enqueue((410, "playback_session_ended"));
		await rig.Plays.ProgressAsync(admin.SessionId, 30, paused: false);
		Assert.Equal(SiloPlayEnd.AdminEnded, admin.Ended);
		var left = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = admin.SessionId });
		Assert.Null(left.Session); // an administrator's end is left: never started again by itself
		Assert.NotNull(left.Refusal);

		Assert.Equal(SiloProgressOutcome.Unknown, await rig.Plays.ProgressAsync("no-such-session", 1, false));
	}

	[Fact]
	public async Task AReplanOfASessionEndedForALongPause_StartsAgainFromThere_AndAnAdministratorsEndIsLeft()
	{
		// 1.11 (S6): the replan itself is the first to hear it (no progress report found it first)
		var rig = Make(f => f.Delivery = SiloDeliveries.RemuxHls);
		var paused = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		rig.Fake.ReplanAnswers.Enqueue((410, "playback_session_paused_timeout"));
		var again = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["StartTimeTicks"] = 600_000_000L },
			new JsonObject { ["playSessionId"] = paused.SessionId, ["operation"] = SiloReplanOperations.TrackChange }));
		Assert.NotNull(again.Session);
		Assert.NotEqual(paused.SessionId, again.Session.SessionId);
		Assert.Equal(SiloPlayEnd.PausedTimeout, paused.Ended);
		Assert.Equal(60.0, rig.Fake.To("POST", "/playback/start").Last().Body!["start_position"]!.GetValue<double>());
		Assert.Null(rig.Plays.Session(paused.SessionId));

		var admin = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		var starts = rig.Fake.To("POST", "/playback/start").Count();
		rig.Fake.ReplanAnswers.Enqueue((410, "playback_session_ended"));
		var left = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["StartTimeTicks"] = 600_000_000L },
			new JsonObject { ["playSessionId"] = admin.SessionId, ["operation"] = SiloReplanOperations.TrackChange }));
		Assert.Null(left.Session); // never started again by itself
		Assert.Equal("playback_session_ended", left.Refusal!.Reason);
		Assert.Equal(SiloPlayEnd.AdminEnded, admin.Ended);
		Assert.Equal(starts, rig.Fake.To("POST", "/playback/start").Count());
	}

	[Fact]
	public async Task TheBuiltInPlayersHeartbeat_ReportsEveryFiveSeconds_MovingAPlayingPositionOn()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { Player = SiloPlayer.Flyleaf })).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 100, paused: false);
		var beats = new SemaphoreSlim(0);
		var waits = new List<TimeSpan>();
		rig.Plays.Delay = async (wait, ct) =>
		{
			waits.Add(wait);
			if (waits.Count > 2)
			{
				await Task.Delay(Timeout.Infinite, ct); // held after two beats
			}

			rig.Clock.Now += wait;
			beats.Release();
		};
		rig.Plays.KeepAlive(session);
		Assert.True(await beats.WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.True(await beats.WaitAsync(TimeSpan.FromSeconds(10)));
		await WaitFor(() => rig.Fake.To("POST", "/progress").Count() >= 3);
		Assert.All(waits, w => Assert.Equal(SiloPlays.Heartbeat, w));
		var positions = rig.Fake.To("POST", "/progress").Select(x => x.Body!["position"]!.GetValue<double>()).ToList();
		Assert.Equal(100.0, positions[0]);
		Assert.Equal(105.0, positions[1], 3);
		await rig.Plays.StopAsync(session.SessionId, 110);
		Assert.True(session.Alive.IsCancellationRequested); // the stop ends the heartbeat
	}

	// ---- stop ----

	[Fact]
	public async Task AStop_IsOneDelete_WithOneStopId_AndAFinalSample()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 50, paused: false);
		rig.Fake.StopFailures.Enqueue(0);                                  // the connection drops
		rig.Fake.StopFailures.Enqueue(HttpStatusCode.ServiceUnavailable);  // then Silo is busy
		var first = rig.Plays.StopAsync(session.SessionId, 61);
		var second = rig.Plays.StopAsync(session.SessionId, 62);           // the crash rule, at the same time
		var receipt = await first;
		Assert.Same(receipt, await second);
		Assert.Equal("stopped", receipt!.Outcome);
		Assert.Equal(session.StopId, receipt.StopId);
		Assert.Equal(61, receipt.Accepted!.PositionSeconds);

		var deletes = rig.Fake.To("DELETE", "/playback/").Select(x => x.Body!).ToList();
		Assert.Equal(3, deletes.Count);                                                      // two retries, one stop
		Assert.Single(deletes.Select(x => (string)x["stop_id"]!).Distinct());                 // the same stop_id on every retry
		Assert.True(Guid.TryParseExact((string)deletes[0]["stop_id"]!, "D", out _));        // a canonical UUID
		Assert.True((long)deletes[0]["sequence"]! > 1);                                     // the final sample comes after the last progress
		Assert.Equal(SiloPlayEnd.Stopped, session.Ended);
		Assert.Null(rig.Plays.Session(session.SessionId));
		Assert.Same(receipt, await rig.Plays.StopAsync(session.SessionId, 70));           // stopped already: its receipt, nothing more sent
		Assert.Equal(3, rig.Fake.To("DELETE", "/playback/").Count());
		Assert.Null(await rig.Plays.StopAsync("never-started", 1));
	}

	[Fact]
	public async Task AStopThatCantGetThrough_GivesUpAfterThirtySeconds()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		for (var i = 0; i < 50; i++)
		{
			rig.Fake.StopFailures.Enqueue(HttpStatusCode.BadGateway);
		}

		var start = rig.Clock.Now;
		await Assert.ThrowsAsync<SiloException>(() => rig.Plays.StopAsync(session.SessionId, 10));
		Assert.InRange(rig.Clock.Now - start, TimeSpan.FromSeconds(20), SiloPlayback.StopBudget);
		Assert.InRange(rig.Fake.To("DELETE", "/playback/").Count(), 4, 10);
		Assert.Single(rig.Fake.To("DELETE", "/playback/").Select(x => (string)x.Body!["stop_id"]!).Distinct());
	}

	[Fact]
	public async Task TheBridgesBodies_AreCarriedOut()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject()))).Session!;
		Assert.Equal(SiloProgressOutcome.Taken, await rig.Plays.ProgressAsync(new JsonObject { ["PlaySessionId"] = session.SessionId, ["PositionTicks"] = 125_000_000L, ["IsPaused"] = true }));
		var sample = rig.Fake.To("POST", "/progress").Single().Body!;
		Assert.Equal(12.5, sample["position"]!.GetValue<double>());
		Assert.True((bool)sample["is_paused"]!);
		var receipt = await rig.Plays.StopAsync(new JsonObject { ["PlaySessionId"] = session.SessionId, ["PositionTicks"] = 130_000_000L });
		Assert.Equal(13.0, receipt!.Accepted!.PositionSeconds);
		Assert.Equal(SiloProgressOutcome.Unknown, await rig.Plays.ProgressAsync(new JsonObject()));
	}

	[Fact]
	public async Task StopAll_StopsEveryOpenSession_AtItsLastSpot()
	{
		var rig = Make();
		var a = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		var b = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await rig.Plays.ProgressAsync(a.SessionId, 40, false);
		await rig.Plays.StopAllAsync();
		Assert.Empty(rig.Plays.Open);
		var deletes = rig.Fake.To("DELETE", "/playback/").ToList();
		Assert.Equal(2, deletes.Count);
		Assert.Equal(40.0, deletes.Single(x => x.Path.Contains(a.SessionId, StringComparison.Ordinal)).Body!["position"]!.GetValue<double>());
		Assert.Contains(deletes, x => x.Path.Contains(b.SessionId, StringComparison.Ordinal));
	}

	// ---- stream credentials ----

	[Fact]
	public async Task StreamCredentials_StayAsTheyAre_WithNoRefresh_AndAreReadOnSilosAddressOnly()
	{
		var rig = Make();
		var plan = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!.Plan;
		var before = rig.Fake.Requests.Count;
		var same = await rig.Playback.RefreshStreamAsync(plan.Stream);
		Assert.Equal(before, rig.Fake.Requests.Count); // header_refresh "none": st lives with the session (24 h), no request
		Assert.StartsWith(SiloPlaybackFake.Base + "/api/v2/stream/", same.Url, StringComparison.Ordinal);

		var fresh = await rig.Playback.RefreshStreamAsync(plan.Stream with { HeaderRefresh = "session", HeaderRefreshUrl = "/api/v2/playback/stream-headers" });
		Assert.Equal("fresh-key", fresh.Headers["X-Stream-Key"]);
		Assert.NotNull(fresh.ExpiresAt);

		// a refresh URL on another origin is never sent the session's token
		var ex = await Assert.ThrowsAsync<SiloException>(() => rig.Playback.RefreshStreamAsync(plan.Stream with { HeaderRefresh = "session", HeaderRefreshUrl = "https://elsewhere.test/h" }));
		Assert.Equal("foreign_refresh_url", ex.Code);
		Assert.DoesNotContain(rig.Fake.Requests, r => r.Path.Contains("elsewhere", StringComparison.Ordinal));

		var session = rig.Plays.Open.Single();
		Assert.False(session.CredentialsDue(rig.Clock.Now));
		Assert.True(session.CredentialsDue(plan.ExpiresAt!.Value - TimeSpan.FromSeconds(89)));
	}

	[Theory]
	[InlineData("/api/v2/stream/s1?st=a", "http://h:8290/api/v2/stream/s1?st=a")]
	[InlineData("/stream/s1?st=a", "http://h:8290/api/v2/stream/s1?st=a")] // Silo's fixtures: relative to the API root
	[InlineData("https://node.test/stream/v3/s1", "https://node.test/stream/v3/s1")]
	[InlineData("/api/v2/stream/s1?st=a%2Bb", "http://h:8290/api/v2/stream/s1?st=a%2Bb")] // never re-encoded
	public void APlansUrl_IsResolvedOnSilosAddress_ByteForByte(string url, string expected) => Assert.Equal(expected, SiloUrls.Resolve("http://h:8290/", url));

	// ---- never a token or a signed reference ----

	[Fact]
	public async Task NoLogLine_OrRecordText_CarriesTheStreamReference_OrTheToken()
	{
		var rig = Make(f => f.Delivery = SiloDeliveries.TranscodeHls);
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { SubtitleIndex = 7 })).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 5, false);
		rig.Fake.ProgressAnswers.Enqueue((409, "progress_conflict"));
		await rig.Plays.ProgressAsync(session.SessionId, 10, false);
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId, StartSeconds = 300 });
		var credentials = await rig.Playback.RefreshStreamAsync(session.Plan.Stream);
		await rig.Plays.StopAsync(session.SessionId, 12);

		var texts = rig.Log.Entries.Select(e => e.Message).Concat([session.ToString(), session.Plan.Stream.ToString(), credentials.ToString(), rig.Playback.Transport.ToString()!]).ToList();
		Assert.NotEmpty(rig.Log.Entries);
		Assert.All(texts, t =>
		{
			Assert.DoesNotContain("STSECRET", t, StringComparison.Ordinal);
			Assert.DoesNotContain("st=", t, StringComparison.Ordinal);
			Assert.DoesNotContain(Token, t, StringComparison.Ordinal);
		});
		Assert.DoesNotContain(Token, string.Join("\n", rig.Fake.Requests.Select(r => r.Path)), StringComparison.Ordinal); // never in a URL either
	}

	[Theory]
	[InlineData("http://h/api/v2/stream/s?st=SECRET&seek=3", "http://h/api/v2/stream/s?st=***&seek=3")]
	[InlineData("Unable to open http://h/x/master.m3u8?a=1&st=SECRET", "Unable to open http://h/x/master.m3u8?a=1&st=***")]
	[InlineData("http://h/x?first=1&ApiKey=k&st=SECRET", "http://h/x?first=1&ApiKey=***&st=***")]
	[InlineData("http://h/x?test=keep&last=keep", "http://h/x?test=keep&last=keep")] // only the parameter named st
	public void ThePlayersErrorLines_MaskTheStreamReference(string text, string expected) => Assert.Equal(expected, text.MaskApiKey());

	[Fact]
	public async Task TheKeptSession_CarriesPlayback_AndItsRoutesLeaveTheBudgetAlone()
	{
		// Silo's quota leaves /playback out: progress every 5 s must not use up the index's hourly reads (SiloBudget.HourlyMost)
		var fake = new SiloPlaybackFake();
		var budget = SiloBudget.Fresh("s5");
		var sessions = new SiloSessions(null, null, null) { BudgetFor = _ => budget, CreateApi = (url, b) => new SiloApi(new HttpClient(fake), url, b) };
		var user = Guid.NewGuid();
		await sessions.KeepAsync(SiloPlaybackFake.Base, user,
			SiloKept.From(SiloPlaybackFake.Base, new SiloSession(Token, "refresh", 3600), SiloPlaybackFake.Profile, null, null, DateTimeOffset.UtcNow), null, remember: false);
		var key = HomeCache.FileKey(SiloPlaybackFake.Base, user);
		var transport = new SiloSessionTransport(sessions, () => key);
		Assert.Equal(SiloPlaybackFake.Base, transport.BaseAddress);
		Assert.Equal(SiloPlaybackFake.Profile, transport.ProfileId);

		var plays = new SiloPlays(new SiloPlayback(transport), "1.11.0");
		var session = (await plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await WaitFor(() => plays.TrickplayField(SiloPlaybackFake.Item) is not null);
		for (var i = 1; i <= 5; i++)
		{
			await plays.ProgressAsync(session.SessionId, i * 5, paused: false);
		}

		await plays.StopAsync(session.SessionId, 30);
		Assert.Equal(5, fake.To("POST", "/progress").Count());
		Assert.Equal(2, budget.ThisHour); // the item's files and its previews; none of capabilities, start, progress or stop

		var none = new SiloSessionTransport(sessions, () => null);
		var ex = await Assert.ThrowsAsync<SiloException>(() => none.SendAsync(HttpMethod.Get, "/api/v2/playback/capabilities", null));
		Assert.Equal("no_session", ex.Code);
	}

	// ---- previews, markers ----

	[Fact]
	public async Task ThePreviews_AreReadWhenThePlayStarts_AsJellyfinsTrickplayField()
	{
		var rig = Make();
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		await WaitFor(() => rig.Plays.TrickplayField(SiloPlaybackFake.Item) is not null);
		var field = rig.Plays.TrickplayField(SiloPlaybackFake.Item)!;
		var tiles = Mpv.TrickplayTiles.Parse(field.ToJsonString());
		Assert.Equal(new Mpv.TrickplayTiles(320, 180, 3, 2, 9, 10000), tiles);
		Assert.Equal(SiloPlaybackFake.Base + "/api/v2/artwork/trickplay/13/1/0.1.jpg?exp=1893456000&sig=SIGSECRET0", rig.Plays.TrickplaySheet(SiloPlaybackFake.Item, 0)!.OriginalString);
		Assert.Contains("/1.1.jpg", rig.Plays.TrickplaySheet(SiloPlaybackFake.Item, 1)!.OriginalString, StringComparison.Ordinal);
		Assert.Null(rig.Plays.TrickplaySheet(SiloPlaybackFake.Item, 5));

		var none = Make(f => f.Trickplay = false);
		Assert.False(await none.Plays.PrepareTrickplayAsync(SiloPlaybackFake.Item, "13"));
	}

	[Fact]
	public async Task TheFilesMarkers_AreTheBuiltInPlayersSkipSegments()
	{
		var rig = Make();
		var segments = await rig.Plays.SegmentsAsync(SiloPlaybackFake.Item, [MediaSegmentType.Intro]);
		var intro = Assert.Single(segments!.Items!);
		Assert.Equal(MediaSegmentDto_Type.Intro, intro.Type);
		Assert.Equal(100_000_000L, intro.StartTicks);
		Assert.Equal(705_000_000L, intro.EndTicks);
		Assert.Equal(SiloPlaybackFake.Item, intro.ItemId);
		Assert.Equal(2, (await rig.Plays.SegmentsAsync(SiloPlaybackFake.Item, null))!.Items!.Count);
	}

	// ---- the client's members (the built-in players, the crash rule) ----

	[Fact]
	public async Task TheClient_PlaysReportsAndStops_ThroughTheOneSessionList()
	{
		var rig = Make();
		var client = new SiloClient();
		client.UsePlayback(rig.Plays, builtInPlayer: () => SiloPlayer.WindowsMediaPlayer);
		var dto = new BaseItemDto { Id = SiloPlaybackFake.Item, Type = BaseItemDto_Type.Episode, MediaType = BaseItemDto_MediaType.Video };
		var media = await client.GetMediaUrl(dto, new PlaybackSelection(3, 4));
		Assert.NotNull(media);
		Assert.Equal(PlaybackProgressInfo_PlayMethod.DirectPlay, media!.PlayMethod);
		Assert.StartsWith(SiloPlaybackFake.Base + "/api/v2/stream/", media.Uri.OriginalString, StringComparison.Ordinal);
		Assert.Equal(media.Uri.OriginalString, media.MediaSourceInfo.TranscodingUrl);
		Assert.Contains(media.MediaSourceInfo.MediaStreams!, s => s.Index == 7 && s.DeliveryMethod == MediaStream_DeliveryMethod.External);
		var start = rig.Fake.To("POST", "/playback/start").Single().Body!;
		Assert.Equal(0.0, start["start_position"]!.GetValue<double>()); // the built-in player seeks to the resume point itself
		Assert.Equal(2, (int)start["audio_track_index"]!);
		Assert.Equal("windowsmediaplayer", (string)start["client_playback_context"]!["device"]!["platform_details"]!["player"]!);

		await client.Progress(new PlaybackProgressInfo { SessionId = media.PlaybackSessionId, PositionTicks = 300_000_000 }); // the player puts its play session there
		Assert.Equal(30.0, rig.Fake.To("POST", "/progress").Single().Body!["position"]!.GetValue<double>());
		await client.Stop();
		Assert.Equal(30.0, rig.Fake.To("DELETE", "/playback/").Single().Body!["position"]!.GetValue<double>());

		// the crash rule's stop (the mpv backend's session) reaches the same list
		var bridge = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await client.Stop();                                                                 // not the built-in player's: untouched
		Assert.Single(rig.Fake.To("DELETE", "/playback/"));
		await client.Stop(new PlaybackStopInfo { PlaySessionId = bridge.SessionId, PositionTicks = 90_000_000 });
		Assert.Equal(bridge.StopId, (string)rig.Fake.To("DELETE", "/playback/").Last().Body!["stop_id"]!);

		Assert.Null(await client.GetMediaUrl(new BaseItemDto { Id = SiloPlaybackFake.Item, Type = BaseItemDto_Type.Series, MediaType = BaseItemDto_MediaType.Video }));
		Assert.Equal("about:blank", client.GetTrickplayImage(new BaseItemDto { Id = Guid.NewGuid() }, 0, 320).OriginalString);
	}

	[Fact]
	public async Task TheNextItem_StopsThePlayedOne_NotTheOneJustStarted()
	{
		// the built-in player asks for the next item's URL first, then stops (VideoPlayerViewModel): Stop() is the item it last reported
		var rig = Make();
		var client = new SiloClient();
		client.UsePlayback(rig.Plays);
		var dto = new BaseItemDto { Id = SiloPlaybackFake.Item, Type = BaseItemDto_Type.Episode, MediaType = BaseItemDto_MediaType.Video };
		var played = await client.GetMediaUrl(dto);
		await client.Progress(new PlaybackProgressInfo { SessionId = played!.PlaybackSessionId, PositionTicks = 1_200_000_000 });
		var next = await client.GetMediaUrl(dto);
		await client.Stop();
		var stop = Assert.Single(rig.Fake.To("DELETE", "/playback/"));
		Assert.Contains(played.PlaybackSessionId, stop.Path, StringComparison.Ordinal);
		Assert.Equal(120.0, stop.Body!["position"]!.GetValue<double>());
		Assert.NotNull(rig.Plays.Session(next!.PlaybackSessionId)); // the next one plays on
		await client.Stop();                                        // nothing reported since: nothing to stop
		Assert.Single(rig.Fake.To("DELETE", "/playback/"));
	}

	[Fact]
	public async Task TheHeartbeat_EndsWhenThePlayerStopsReporting_AndRunsOncePerSession()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { Player = SiloPlayer.Flyleaf })).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 100, paused: true);
		var waits = 0;
		rig.Plays.Delay = (wait, _) =>
		{
			Interlocked.Increment(ref waits);
			rig.Clock.Now += TimeSpan.FromSeconds(20); // the player gone: no report of its own for 20, 40, 60 s
			return Task.CompletedTask;
		};
		rig.Plays.KeepAlive(session);
		rig.Plays.KeepAlive(session); // a second Playing: still one heartbeat
		await WaitFor(() => rig.Log.Entries.Any(e => e.Message.Contains("stopped reporting", StringComparison.Ordinal)));
		await Task.Delay(100);
		var beats = rig.Fake.To("POST", "/progress").Count() - 1;
		Assert.Equal(2, beats);                        // at 20 and 40 s; at 60 s it ends
		Assert.Equal(3, Volatile.Read(ref waits));     // one loop
		Assert.All(rig.Fake.To("POST", "/progress"), p => Assert.Equal(100.0, p.Body!["position"]!.GetValue<double>())); // paused: it stays
		Assert.Equal(SiloPlayEnd.None, session.Ended); // Silo ends it, not Nixie
	}

	[Fact]
	public async Task TheClient_WithNoSessionYet_PlaysNothing_AndNeverThrows()
	{
		var client = new SiloClient();
		Assert.Null(await client.GetMediaUrl(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie, MediaType = BaseItemDto_MediaType.Video }));
		await client.Progress(new PlaybackProgressInfo { PlaySessionId = "x" });
		await client.Stop(new PlaybackStopInfo { PlaySessionId = "x" });
		await client.Stop();
		Assert.Null(await client.GetMediaSegments(new BaseItemDto { Id = Guid.NewGuid() }));
	}

	[Fact]
	public async Task ARefusedPlay_IsNothingToPlay_ForTheBuiltInPlayers()
	{
		var rig = Make(f => f.Terminal = "transcoding_disabled");
		var client = new SiloClient();
		client.UsePlayback(rig.Plays);
		Assert.Null(await client.GetMediaUrl(new BaseItemDto { Id = SiloPlaybackFake.Item, Type = BaseItemDto_Type.Episode, MediaType = BaseItemDto_MediaType.Video }));
		Assert.Equal("transcoding_disabled", rig.Plays.LastRefusal!.Reason);
	}

	private static async Task WaitFor(Func<bool> condition)
	{
		for (var i = 0; i < 200 && !condition(); i++)
		{
			await Task.Delay(25);
		}

		Assert.True(condition());
	}

	// ---- 1.21: the text of a subtitle, for the player's Subtitle tools ----

	private sealed class TextServer(HttpStatusCode status) : HttpMessageHandler
	{
		public readonly List<HttpRequestMessage> Requests = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests.Add(request);
			return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("WEBVTT") });
		}
	}

	[Fact]
	public async Task ASubtitlesText_ComesFromThePlansOwnLink_WithNoToken_AndNeverReachesTheLog()
	{
		var fake = new SiloPlaybackFake();
		var texts = new TextServer(HttpStatusCode.OK);
		var log = new CoreListLogger<SiloClient>();
		var client = new SiloClient(log) { SubtitleHttp = new HttpClient(texts) };
		var plays = client.BeginPlayback(new SiloApiTransport(new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base), Token, SiloPlaybackFake.Profile));
		var info = await plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		var session = info.Response!["PlaySessionId"]!.GetValue<string>();
		SubtitleTextAsk Ask(int index, string? play) => new(SiloPlaybackFake.Item, null, play, index);

		Assert.Equal("WEBVTT", await client.GetSubtitleText(Ask(4, session))); // embedded: Silo's combined 1
		Assert.Equal("WEBVTT", await client.GetSubtitleText(Ask(7, session))); // the external one: combined 0
		Assert.Null(await client.GetSubtitleText(Ask(6, session)));            // pictures
		Assert.Null(await client.GetSubtitleText(Ask(4, "another")));
		Assert.Equal(["1.vtt", "0.vtt"], texts.Requests.Select(r => r.RequestUri!.Segments[^1]));
		Assert.All(texts.Requests, r =>
		{
			Assert.StartsWith(SiloPlaybackFake.Base + "/", r.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
			Assert.Empty(r.Headers);
		});

		var refused = new SiloClient(log) { SubtitleHttp = new HttpClient(new TextServer(HttpStatusCode.Found)) };
		plays = refused.BeginPlayback(new SiloApiTransport(new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base), Token, SiloPlaybackFake.Profile));
		info = await plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions());
		Assert.Null(await refused.GetSubtitleText(Ask(4, info.Response!["PlaySessionId"]!.GetValue<string>())));
		Assert.DoesNotContain(log.Entries, l => l.Message.Contains("STSECRET", StringComparison.Ordinal) || l.Message.Contains(Token, StringComparison.Ordinal));
	}
}
