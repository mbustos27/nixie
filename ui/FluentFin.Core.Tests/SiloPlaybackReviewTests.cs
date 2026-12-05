using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S5): the review of S5's playback (2 Majors, 6 Minors). Each check fails without its fix: the built-in players' heartbeat
/// and stop, the sidecar subtitles' address, a stop beside a replan or a heartbeat, a stop's own bound, the restart's own capabilities and
/// cap, a guessed failure, the 90 s refresh, the bounded seek window, and records that never say a URL.
/// </summary>
public sealed partial class SiloPlaybackReviewTests
{
	private sealed class Clock
	{
		public DateTimeOffset Now = DateTimeOffset.Parse("2026-12-02T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
	}

	private sealed record Rig(SiloPlays Plays, SiloPlayback Playback, SiloPlaybackFake Fake, CoreListLogger<SiloPlays> Log, Clock Clock);

	private static Rig Make(Action<SiloPlaybackFake>? set = null)
	{
		var fake = new SiloPlaybackFake();
		set?.Invoke(fake);
		var log = new CoreListLogger<SiloPlays>();
		var clock = new Clock();
		var playback = new SiloPlayback(new SiloApiTransport(new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base), "TOKEN-R", SiloPlaybackFake.Profile), log)
		{
			Delay = (wait, _) =>
			{
				clock.Now += wait;
				return Task.CompletedTask;
			},
			Now = () => clock.Now,
		};
		return new Rig(new SiloPlays(playback, "1.11.0", log) { Now = () => clock.Now }, playback, fake, log, clock);
	}

	private static BaseItemDto Episode(double? resumeSeconds = null) => new()
	{
		Id = SiloPlaybackFake.Item,
		Type = BaseItemDto_Type.Episode,
		MediaType = BaseItemDto_MediaType.Video,
		UserData = resumeSeconds is { } s ? new UserItemDataDto { PlaybackPositionTicks = (long)(s * TimeSpan.TicksPerSecond) } : null,
	};

	private static async Task WaitFor(Func<bool> condition)
	{
		// 1.12: a deadline, not a count of naps (a busy machine stretches each nap); generous, and over as soon as it holds
		var waited = System.Diagnostics.Stopwatch.StartNew();
		while (!condition() && waited.Elapsed < TimeSpan.FromSeconds(30))
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}

	// ---- Major 1: the built-in players' heartbeat and stop ----

	[Fact]
	public async Task ABuiltInPlayer_ResumingAt40Minutes_ReportsNothingBeforeItsOwnFirstReport()
	{
		var rig = Make();
		var client = new SiloClient();
		client.UsePlayback(rig.Plays);
		var beats = 0;
		rig.Plays.Delay = async (wait, ct) =>
		{
			if (Interlocked.Increment(ref beats) > 3)
			{
				await Task.Delay(Timeout.Infinite, ct);
			}

			rig.Clock.Now += wait;
		};

		var dto = Episode(resumeSeconds: 2400);
		var media = await client.GetMediaUrl(dto);
		Assert.Equal(2400.0, rig.Fake.To("POST", "/playback/start").Single().Body!["start_position"]!.GetValue<double>()); // anchored at the resume point
		await client.Playing(dto); // the player called it whether or not the file opened
		await Task.Delay(300);
		Assert.Empty(rig.Fake.To("POST", "/progress")); // no heartbeat from a position the player never gave (it saved 0:45 before)

		await client.Progress(new PlaybackProgressInfo { SessionId = media!.PlaybackSessionId, PositionTicks = 2400L * TimeSpan.TicksPerSecond });
		await WaitFor(() => rig.Fake.To("POST", "/progress").Count() >= 3);
		Assert.All(rig.Fake.To("POST", "/progress"), p => Assert.True(p.Body!["position"]!.GetValue<double>() >= 2400));
		await client.Stop();
	}

	[Fact]
	public async Task AFileThatNeverOpens_IsStopped_WithNoSample()
	{
		var rig = Make();
		var client = new SiloClient();
		client.UsePlayback(rig.Plays);
		var dto = Episode(resumeSeconds: 2400);
		var media = await client.GetMediaUrl(dto);
		await client.Playing(dto); // VideoPlayerViewModel calls it after a failed open too, then Stop() on the error
		await client.Stop();
		var stop = Assert.Single(rig.Fake.To("DELETE", "/playback/"));
		Assert.Contains(media!.PlaybackSessionId, stop.Path, StringComparison.Ordinal);
		Assert.Null(stop.Body!["position"]); // no sample: Silo's saved 40:00 stays as it is
		Assert.Null(stop.Body["sequence"]);
		Assert.Empty(rig.Fake.To("POST", "/progress"));
	}

	[Fact]
	public async Task ARemux_ForABuiltInPlayer_SeeksAndReportsInTheStreamsOwnTime()
	{
		// the fake's remux stream starts at the item's 2 s (timeline_offset_seconds 2): a resume at 600 s seeks the player to 598 s
		var rig = Make(f => f.Delivery = SiloDeliveries.RemuxHls);
		var client = new SiloClient();
		client.UsePlayback(rig.Plays);
		var media = await client.GetMediaUrl(Episode(resumeSeconds: 600));
		Assert.Equal(TimeSpan.FromSeconds(598), SiloPlayerTime.PlayerPosition(media!.PlaybackSessionId, TimeSpan.FromSeconds(600)));
		await client.Progress(new PlaybackProgressInfo { SessionId = media.PlaybackSessionId, PositionTicks = 10L * TimeSpan.TicksPerSecond });
		Assert.Equal(12.0, rig.Fake.To("POST", "/progress").Single().Body!["position"]!.GetValue<double>()); // the player's 10 s is the item's 12 s
		await client.Stop();
		Assert.Equal(0, SiloPlayerTime.OffsetOf(media.PlaybackSessionId)); // forgotten with its stop
		Assert.Equal(TimeSpan.FromSeconds(600), SiloPlayerTime.PlayerPosition("a-jellyfin-session", TimeSpan.FromSeconds(600))); // nothing else changes
	}

	[Fact]
	public void APlayerPosition_IsExactToTheTick()
	{
		// a Jellyfin server's resume point is sought as it is, whatever its ticks (VideoPlayerViewModelOwnPlayerTests seeks 3,000 ticks);
		// a Silo plan's offset comes off it in ticks, never through seconds
		Assert.Equal(TimeSpan.FromTicks(3000), SiloPlayerTime.PlayerPosition("a-jellyfin-session", TimeSpan.FromTicks(3000)));
		Assert.Equal(TimeSpan.FromTicks(36_000_000_001), SiloPlayerTime.PlayerPosition(null, TimeSpan.FromTicks(36_000_000_001)));
		Assert.Null(SiloPlayerTime.PlayerPosition("a-jellyfin-session", null));

		var sid = "s5-exact-" + Guid.NewGuid().ToString("N");
		SiloPlayerTime.Note(sid, 2);
		try
		{
			Assert.Equal(TimeSpan.FromTicks(6_000_000_123 - 20_000_000), SiloPlayerTime.PlayerPosition(sid, TimeSpan.FromTicks(6_000_000_123)));
			Assert.Equal(TimeSpan.Zero, SiloPlayerTime.PlayerPosition(sid, TimeSpan.FromSeconds(1))); // before the stream's 0: its start
		}
		finally
		{
			SiloPlayerTime.Forget(sid);
		}
	}

}
