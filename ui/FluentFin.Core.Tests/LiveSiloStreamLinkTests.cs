using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11.1 (docs\BRIDGE.md §7, "A stream link that runs out"), live on the local Silo QA server only (Silo's own API at
/// 127.0.0.1:8290, loopback; never another Silo server), opt-in (<c>NIXIE_LIVE_SILO=1</c>). Its account file
/// (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read here and never printed.
/// For a direct play and an HLS one: the plan's link expiry; the restart a link that runs out makes (the same "owed" mark the due
/// path sets, then a <c>seek_reanchor</c> replan, so SiloPlays itself decides between the same session and a new one); whether the
/// new plan's link runs out later; whether the new link opens with its signed reference alone. Prints times, routes and counts only:
/// never a URL, its <c>st</c>, or a token.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
public sealed class LiveSiloStreamLinkTests(ITestOutputHelper output)
{
	private const string Native = "http://127.0.0.1:8290";
	private const string Film = "movie-tmdb-603";
	private const string Episode = "episode-tvdb-73587-1-1";

	[LiveSiloFact]
	public async Task ARestartForALinkThatRunsOut_GetsALaterLink_OrANewSessionFromTheSameSpot_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
		var api = new SiloApi(http, Native);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var summary = new List<string>();
		SiloPlays? plays = null;
		var log = new CoreListLogger<SiloPlays>();
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary);
			plays = new SiloPlays(new SiloPlayback(new SiloApiTransport(api, pair.AccessToken, profile.Id), log), "1.11.1-live", log);
			var hlsOnly = new JsonObject
			{
				["DirectPlayProfiles"] = new JsonArray(),
				["TranscodingProfiles"] = new JsonArray(new JsonObject { ["Type"] = "Video", ["Protocol"] = "hls", ["Container"] = "ts", ["VideoCodec"] = "h264", ["AudioCodec"] = "aac" }),
			};

			foreach (var (name, content, ask) in new[]
			{
				("direct", Film, new SiloPlayOptions { StartSeconds = 0 }),
				("hls", Episode, new SiloPlayOptions { StartSeconds = 20, DeviceProfile = hlsOnly }),
			})
			{
				var item = SiloIds.Compat(SiloIdKind.Item, content);
				var startedAt = DateTimeOffset.UtcNow;
				var first = await plays.PlayInfoAsync(item, ask);
				Assert.Null(first.Refusal);
				var session = first.Session!;
				var firstId = session.SessionId;
				var oldExpiry = session.Plan.ExpiresAt;
				Assert.NotNull(oldExpiry);
				var oldUrl = Url(first);
				summary.Add($"{name}: {session.Plan.Delivery}, the link lives {(oldExpiry!.Value - startedAt).TotalHours:0.000} h (expires_at less the start's time)");
				Assert.Equal(SiloProgressOutcome.Taken, await plays.ProgressAsync(firstId, (ask.StartSeconds ?? 0) + 5, paused: false));

				await Task.Delay(TimeSpan.FromSeconds(3)); // a later link would expire measurably later
				session.OweRestream(session.CredentialsExpire); // what the due path marks before the player's restart
				var again = await plays.PlayInfoAsync(item, ask with
				{
					ReplanSessionId = firstId,
					Operation = SiloReplanOperations.SeekReanchor,
					StartSeconds = (ask.StartSeconds ?? 0) + 8,
				});
				Assert.Null(again.Refusal);
				var next = again.Session!;
				var newExpiry = next.Plan.ExpiresAt!.Value;
				var sameSession = next.SessionId == firstId;
				var newUrl = Url(again);
				summary.Add($"{name}: after the restart, {(sameSession ? "the same session (replan)" : "a new session (the fallback: Silo kept the old limit)")}; " +
					$"the new link expires {(newExpiry - oldExpiry.Value).TotalSeconds:0.0} s later than the old; the link {(newUrl == oldUrl ? "is the same" : "is new")}");
				Assert.True(newExpiry > oldExpiry.Value, "the restart's plan must carry a link that runs out later");
				Assert.True(oldUrl != newUrl, "the restart's plan carries a new link"); // compared, never printed
				if (!sameSession)
				{
					Assert.Null(plays.Session(firstId)); // the old one stopped at the spot
				}

				// the new link opens with its signed reference alone (no bearer, no profile), as mpv opens it
				using (var request = new HttpRequestMessage(HttpMethod.Get, newUrl))
				{
					if (name == "direct")
					{
						request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 1023);
					}

					using var answer = await http.SendAsync(request);
					summary.Add($"{name}: the new link answers {(int)answer.StatusCode} with its signed reference alone");
					Assert.True(answer.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent, $"{(int)answer.StatusCode}");
				}

				Assert.Equal(SiloProgressOutcome.Taken, await plays.ProgressAsync(next.SessionId, (ask.StartSeconds ?? 0) + 10, paused: false));
				var stop = await plays.StopAsync(next.SessionId, (ask.StartSeconds ?? 0) + 11);
				summary.Add($"{name}: progress on the new plan taken; stop {stop?.Outcome ?? "none"}");
			}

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

		static string Url(SiloPlayInfo info) => (string)info.Response!["MediaSources"]![0]!["TranscodingUrl"]!;
	}
}
