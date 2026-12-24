using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.2: a play's own id (<c>PlaySessionId</c>) is not in the app's log. It named plays there ("Play session ... opened"),
/// came with every <c>state</c> event a detailed log holds, and sat in a video's address; a log is sent to people, and a Silo
/// server takes the id alone for that play's video while the play lasts. A log line has its short name instead
/// (<see cref="BridgeRedaction.PlayForLog"/>): the same on every line about a play, different for another play.
/// </summary>
public sealed class PlayIdInLogsTests
{
	private const string Id = "4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b";
	private const string Other = "0e9f8a7b4f1c0ffee9d84b5a9c3b2a1d";

	[Fact]
	public void A_plays_short_name_is_stable_tells_plays_apart_and_holds_nothing_of_the_id()
	{
		var name = BridgeRedaction.PlayForLog(Id);
		Assert.Matches("^p-[0-9a-f]{8}$", name);
		Assert.Equal(name, BridgeRedaction.PlayForLog(Id));
		Assert.NotEqual(name, BridgeRedaction.PlayForLog(Other));
		Assert.DoesNotContain(Id[..8], name, StringComparison.Ordinal);
		Assert.DoesNotContain(Id[^8..], name, StringComparison.Ordinal);
		Assert.Equal(name, BridgeRedaction.PlayForLog(name)); // a line that passes twice keeps the name
		Assert.Equal("(none)", BridgeRedaction.PlayForLog(null));
		Assert.Equal("(none)", BridgeRedaction.PlayForLog(""));
		Assert.Matches("^p-[0-9a-f]{8}$", BridgeRedaction.PlayForLog("s-1")); // a short id (Silo's) too
	}

	[Theory]
	[InlineData($$"""event state {"state":"playing","itemId":"e1","playSessionId":"{{Id}}","positionTicks":10}""")]
	[InlineData($$"""{'PlaySessionId': '{{Id}}', 'ItemId': 'e1'}""")]
	[InlineData($$"""{"play_session_id": "{{Id}}"}""")]
	[InlineData($"GET http://127.0.0.1:8096/Videos/e1/stream.mkv?static=true&PlaySessionId={Id}&MediaSourceId=m1 failed")]
	[InlineData($"http://127.0.0.1:8096/videos/e1/master.m3u8?playSessionId={Id}")]
	[InlineData($"https://example.test/v?x=1&play_session_id={Id}")]
	public void A_line_on_its_way_to_the_log_names_the_play_by_its_short_name(string line)
	{
		var logged = BridgeRedaction.Redact(line);
		Assert.DoesNotContain(Id, logged, StringComparison.Ordinal);
		Assert.Contains(BridgeRedaction.PlayForLog(Id), logged, StringComparison.Ordinal);
		Assert.Equal(logged, BridgeRedaction.Redact(logged)); // twice (the backend's line, then the file's formatter): the same name
	}

	// Silo carries a play's id in the path
	[Theory]
	[InlineData("Stream URL: http://127.0.0.1:8296/api/v2/stream/{0}", "Stream URL: http://127.0.0.1:8296/api/v2/stream/{1}")]
	[InlineData("http://127.0.0.1:8296/api/v2/stream/{0}?st=abc", "http://127.0.0.1:8296/api/v2/stream/{1}?st=***")]
	[InlineData("[http] POST /api/v2/playback/{0}/progress 200 in 4 ms, 2 bytes", "[http] POST /api/v2/playback/{1}/progress 200 in 4 ms, 2 bytes")]
	[InlineData("[http] POST /api/v2/playback/{0}/replan 200", "[http] POST /api/v2/playback/{1}/replan 200")]
	[InlineData("[http] DELETE /api/v2/playback/{0} 204 in 3 ms", "[http] DELETE /api/v2/playback/{1} 204 in 3 ms")]
	[InlineData("Opening http://127.0.0.1:8296/api/v2/playback/transcode/{0}/master.m3u8", "Opening http://127.0.0.1:8296/api/v2/playback/transcode/{1}/master.m3u8")]
	[InlineData("'https://example.test/api/v2/playback/transcode/{0}/seg-4.ts'", "'https://example.test/api/v2/playback/transcode/{1}/seg-4.ts'")]
	public void A_silo_address_names_the_play_by_its_short_name(string line, string expected)
	{
		foreach (var id in new[] { Id, "s-1", "7c9e6679-7425-40de-944b-e07fc1f90ae7" })
		{
			var logged = BridgeRedaction.Redact(string.Format(System.Globalization.CultureInfo.InvariantCulture, line, id));
			Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, expected, id, BridgeRedaction.PlayForLog(id)), logged);
			Assert.Equal(logged, BridgeRedaction.Redact(logged)); // twice: the same name
		}
	}

	// the API's own words after /playback/ are no ids
	[Theory]
	[InlineData("[http] POST /api/v2/playback/start 200 in 9 ms")]
	[InlineData("[http] GET /api/v2/playback/capabilities 200")]
	[InlineData("[http] POST /api/v2/playback/bandwidth-probe/results 204")]
	[InlineData("GET /Videos/e1/stream.mkv and /Audio/a1/stream")]
	public void An_address_with_no_play_in_it_stays_as_it_is(string line) => Assert.Equal(line, BridgeRedaction.Redact(line));

	/// <summary>The record of a play that was cut short prints with the play's short name (it is logged whole).</summary>
	[Fact]
	public void An_interrupted_play_prints_its_short_name()
	{
		var text = new MpvInterruptedPlayback("e1", "m1", Id, 10, "the backend stopped", "http://127.0.0.1:8096", "u1").ToString();
		Assert.DoesNotContain(Id, text, StringComparison.Ordinal);
		Assert.Contains($"play session {BridgeRedaction.PlayForLog(Id)}", text, StringComparison.Ordinal);
	}

	/// <summary>
	/// A quoted value that never ends, full of backslashes, is given up on at once. The value's pattern let a backslash be taken two
	/// ways, and such a line (a path in a player message) took a time that doubled with every backslash.
	/// </summary>
	[Fact]
	public void A_line_of_backslashes_with_no_closing_quote_costs_nothing()
	{
		var tail = new string('\\', 40);
		var clock = System.Diagnostics.Stopwatch.StartNew();
		foreach (var key in new[] { "playSessionId", "accessToken" })
		{
			var line = "{\"" + key + "\": \"" + tail;
			Assert.DoesNotContain(tail, BridgeRedaction.Redact(line), StringComparison.Ordinal); // 1.23.4: and the unclosed value goes, as a closed one does
		}

		var headers = "http-header-fields: {\"a\": \"" + tail + "}";
		_ = BridgeRedaction.Redact(headers);
		Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(2));
	}

	[Fact]
	public void The_rest_of_such_a_line_stays_readable()
	{
		var logged = BridgeRedaction.Redact($$"""{"state":"playing","itemId":"e1","playSessionId":"{{Id}}","positionTicks":10}""");
		Assert.Equal($$"""{"state":"playing","itemId":"e1","playSessionId":"{{BridgeRedaction.PlayForLog(Id)}}","positionTicks":10}""", logged);
		var address = BridgeRedaction.Redact($"/Videos/e1/stream.mkv?static=true&PlaySessionId={Id}&MediaSourceId=m1");
		Assert.Equal($"/Videos/e1/stream.mkv?static=true&PlaySessionId={BridgeRedaction.PlayForLog(Id)}&MediaSourceId=m1", address);
	}
}
