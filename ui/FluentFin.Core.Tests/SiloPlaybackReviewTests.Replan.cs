using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.11 (silo, S5): the review's Minors 6 and 7, the restart (<see cref="SiloPlaybackReviewTests"/>).</summary>
public sealed partial class SiloPlaybackReviewTests
{
	// ---- Minor 6: a restart's own capabilities and cap ----

	[Fact]
	public async Task ARestart_SendsItsOwnDeviceProfile_ButASeekKeepsTheStarts()
	{
		var rig = Make();
		var direct = new JsonObject { ["MaxStreamingBitrate"] = 8_000_000, ["DirectPlayProfiles"] = new JsonArray(new JsonObject { ["Type"] = "Video" }) };
		var transcodeOnly = new JsonObject { ["MaxStreamingBitrate"] = 8_000_000, ["DirectPlayProfiles"] = new JsonArray() }; // "always transcode"
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["DeviceProfile"] = direct }))).Session!;

		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["DeviceProfile"] = transcodeOnly.DeepClone() },
			new JsonObject { ["playSessionId"] = session.SessionId, ["operation"] = SiloReplanOperations.SeekReanchor }));
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(new JsonObject { ["DeviceProfile"] = transcodeOnly.DeepClone() },
			new JsonObject { ["playSessionId"] = session.SessionId, ["operation"] = SiloReplanOperations.FailureRecovery }));

		var replans = rig.Fake.To("POST", "/replan").Select(x => x.Body!).ToList();
		bool OriginalOn(JsonObject body) => (bool)body["client_playback_context"]!["deliveries"]!["original_http"]!["enabled"]!;
		Assert.True(OriginalOn(replans[0]));  // a seek: Silo takes no new evidence (v3 §6)
		Assert.False(OriginalOn(replans[1])); // the backend's "always transcode": no direct plan at the same bitrate
		Assert.Equal(8000, (long)replans[1]["bandwidth_cap_kbps"]!);
	}

	[Fact]
	public async Task ASeek_WithABodyBitrateAboveTheProfiles_KeepsTheQuality()
	{
		// the cap is the lower of the two, at the start and on a restart: the same ask is no quality change
		var rig = Make();
		JsonObject Body(long? ticks = null)
		{
			var body = new JsonObject { ["MaxStreamingBitrate"] = 3_000_000, ["DeviceProfile"] = new JsonObject { ["MaxStreamingBitrate"] = 1_600_000 } };
			if (ticks is { } t)
			{
				body["StartTimeTicks"] = t;
			}

			return body;
		}

		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(Body()))).Session!;
		Assert.Equal(1600, (long)rig.Fake.To("POST", "/playback/start").Single().Body!["bandwidth_cap_kbps"]!);
		await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, SiloPlays.AskOf(Body(3_000_000_000L), new JsonObject { ["playSessionId"] = session.SessionId }));
		var seek = rig.Fake.To("POST", "/replan").Single().Body!;
		Assert.Equal(SiloReplanOperations.SeekReanchor, (string)seek["operation"]!);
		Assert.Equal("auto", (string)seek["quality_preference"]!);
		Assert.Equal(1600, (long)seek["bandwidth_cap_kbps"]!);
	}

	// ---- Minor 7: a guessed failure doesn't count ----

	[Fact]
	public async Task ARestartNamingNothing_IsAFailureThatDoesntCount()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		for (var i = 0; i < 10; i++)
		{
			var again = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId });
			Assert.NotNull(again.Response); // never "exhausted" by restarts that named no failure
		}

		var replans = rig.Fake.To("POST", "/replan").Select(x => x.Body!).ToList();
		Assert.Equal(10, replans.Count);
		Assert.All(replans, r => Assert.Equal(SiloReplanOperations.FailureRecovery, (string)r["operation"]!));
		Assert.All(replans, r => Assert.Equal(1, (int)r["attempt_count"]!));
		Assert.Equal(0, session.Failures);
	}

}
