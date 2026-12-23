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

	[Fact]
	public void The_rest_of_such_a_line_stays_readable()
	{
		var logged = BridgeRedaction.Redact($$"""{"state":"playing","itemId":"e1","playSessionId":"{{Id}}","positionTicks":10}""");
		Assert.Equal($$"""{"state":"playing","itemId":"e1","playSessionId":"{{BridgeRedaction.PlayForLog(Id)}}","positionTicks":10}""", logged);
		var address = BridgeRedaction.Redact($"/Videos/e1/stream.mkv?static=true&PlaySessionId={Id}&MediaSourceId=m1");
		Assert.Equal($"/Videos/e1/stream.mkv?static=true&PlaySessionId={BridgeRedaction.PlayForLog(Id)}&MediaSourceId=m1", address);
	}
}
