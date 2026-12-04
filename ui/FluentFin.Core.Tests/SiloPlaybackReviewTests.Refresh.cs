using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.11 (silo, S5): the review's Minor 8, the 90 s refresh, the bounded window, records (<see cref="SiloPlaybackReviewTests"/>).</summary>
public sealed partial class SiloPlaybackReviewTests
{
	// ---- Minor 8: the 90 s refresh, the bounded window, records ----

	[Fact]
	public async Task StreamHeaders_AreMadeFresh_90sBeforeTheyRunOut_OnceAnExpiry()
	{
		var rig = Make(f => f.HeaderRefresh = "session");
		var refreshed = new List<SiloStreamRefreshed>();
		rig.Plays.StreamRefreshed += (_, e) => refreshed.Add(e);
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 5, false);
		Assert.Empty(rig.Fake.To("GET", "/stream-headers")); // not due yet

		rig.Clock.Now = session.Plan.ExpiresAt!.Value - TimeSpan.FromSeconds(80);
		await rig.Plays.ProgressAsync(session.SessionId, 10, false);
		await WaitFor(() => refreshed.Count == 1);
		Assert.Equal("fresh-key", refreshed[0].Credentials!.Headers["X-Stream-Key"]);
		Assert.Same(refreshed[0].Credentials, session.Credentials);
		await rig.Plays.ProgressAsync(session.SessionId, 15, false);
		await Task.Delay(100);
		Assert.Single(rig.Fake.To("GET", "/stream-headers")); // once for that expiry
		Assert.DoesNotContain("fresh-key", refreshed[0].ToString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task ASignedReferenceAboutToRunOut_SaysANewPlanIsNeeded()
	{
		var rig = Make();
		var refreshed = new List<SiloStreamRefreshed>();
		rig.Plays.StreamRefreshed += (_, e) => refreshed.Add(e);
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		rig.Clock.Now = session.Plan.ExpiresAt!.Value - TimeSpan.FromSeconds(60);
		await rig.Plays.ProgressAsync(session.SessionId, 10, false);
		await WaitFor(() => refreshed.Count == 1);
		Assert.Null(refreshed[0].Credentials);
		Assert.Empty(rig.Fake.To("GET", "/stream-headers"));
	}

	[Fact]
	public void ABoundedSeekWindow_KeepsSeeksInsideIt_AtThePlayer()
	{
		var plan = new SiloPlaybackPlan
		{
			Delivery = SiloDeliveries.RemuxProgressive,
			Timeline = new SiloTimeline { CanSeekAnywhere = false, SeekWindowStartSeconds = 2, SeekWindowEndSeconds = 100 },
		};
		var session = NewSession(plan);
		Assert.False(session.NeedsReanchor(50));
		Assert.False(session.NeedsReanchor(2));
		Assert.False(session.NeedsReanchor(100));
		Assert.True(session.NeedsReanchor(1.5));
		Assert.True(session.NeedsReanchor(100.5));
		Assert.False(NewSession(plan with { Timeline = new SiloTimeline { CanSeekAnywhere = true } }).NeedsReanchor(5000));
	}

	private static SiloPlaySession NewSession(SiloPlaybackPlan plan) =>
		new(SiloPlaybackFake.Item, SiloPlaybackFake.Content, "attempt-1", SiloPlaybackFake.Installation, SiloPlayer.Mpv,
			SiloPlayCapabilities.FromProfileJson(null, SiloPlayer.Mpv, "1"), null, false, "s-1", plan,
			SiloTrackMap.Of(JsonSerializer.SerializeToElement(SiloPlaybackFake.Watch()["versions"]![0])), JsonSerializer.SerializeToElement(SiloPlaybackFake.Watch()), "auto");

	[Fact]
	public async Task APlaysRecord_NeverSaysAUrl()
	{
		var rig = Make();
		var info = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { SubtitleIndex = 7 });
		var text = info.ToString();
		Assert.DoesNotContain("st=", text, StringComparison.Ordinal);
		Assert.DoesNotContain("STSECRET", text, StringComparison.Ordinal);
		Assert.DoesNotContain("://", text, StringComparison.Ordinal);
	}
}
