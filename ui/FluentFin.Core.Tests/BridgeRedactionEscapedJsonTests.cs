using System.Diagnostics;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.4 (the review of the hardening): JSON inside a JSON string (a body or an event logged as text) has a backslash before
/// every quote, and no quoted-value pattern matched it: the secret stayed in the log. The same cases as the backend's
/// (test_bridge_protocol.RedactionTest, the escaped-JSON rows). In the lines below, <c>~</c> stands for a backslash and a quote.
/// </summary>
public sealed class BridgeRedactionEscapedJsonTests
{
	private const string Secret = "9c3b2a1d0e9f8a7b4f1c0ffee9d84b5a";
	private const string Play = "4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b";

	private static string E(string line) => line.Replace("~", "\\\"", StringComparison.Ordinal).Replace("SECRET", Secret, StringComparison.Ordinal).Replace("PLAY", Play, StringComparison.Ordinal);

	[Theory]
	[InlineData("""body: "{~token~: ~SECRET~, ~name~: ~kept~}" """, """body: "{~token~: ~***~, ~name~: ~kept~}" """)]
	[InlineData("{~st~:~SECRET~,~n~:1}", "{~st~:~***~,~n~:1}")]
	[InlineData("{~sig~: ~SECRET~}", "{~sig~: ~***~}")]
	[InlineData("{~signature~: ~SECRET~}", "{~signature~: ~***~}")]
	[InlineData("{~accessToken~: ~SECRET~}", "{~accessToken~: ~***~}")]
	[InlineData("{~X-Emby-Token~: ~SECRET~}", "{~X-Emby-Token~: ~***~}")]
	[InlineData("{~refresh_token~: ~SECRET~}", "{~refresh_token~: ~***~}")]
	[InlineData("{~X-Profile-Token~: ~SECRET~}", "{~X-Profile-Token~: ~***~}")]
	// a bare key and a quoted value, escaped and plain
	[InlineData("token=~SECRET~&x=1", "token=~***~&x=1")]
	[InlineData("api_key=~SECRET~", "api_key=~***~")]
	[InlineData("st=\"SECRET\" next", "st=\"***\" next")]
	// escaped twice (a string in a string in a string)
	[InlineData("""{\\~token\\~: \\~SECRET\\~}""", """{\\~token\\~: \\~***\\~}""")]
	// a quote inside the value has more backslashes: not its end
	[InlineData("""{~token~: ~other\\~SECRET~, ~n~: 1}""", "{~token~: ~***~, ~n~: 1}")]
	// cut short: to the line's end, the next line kept
	[InlineData("{~token~: ~SECRET\nnext \"line\"", "{~token~: ~***\nnext \"line\"")]
	[InlineData("{~token~: ~SECRET\r\nnext", "{~token~: ~***\r\nnext")]
	[InlineData("""{~token~: ~SECRET\""", "{~token~: ~***")]
	// a headers object
	[InlineData("{~headers~: {~X-Stream-Hint~: ~SECRET~, ~X-Other~: ~b~}}", "{~headers~: {~X-Stream-Hint~: ~***~, ~X-Other~: ~***~}}")]
	public void ASecretInEscapedJson_IsMasked_AndNothingElseOfTheLine(string line, string expected)
	{
		var logged = BridgeRedaction.Redact(E(line));

		Assert.DoesNotContain(Secret, logged, StringComparison.Ordinal);
		Assert.Equal(E(expected), logged);
		Assert.Equal(logged, BridgeRedaction.Redact(logged)); // a line can pass twice
	}

	[Theory]
	[InlineData("{~playSessionId~: ~PLAY~, ~n~: 1}")]
	[InlineData("""{\'PlaySessionId\': \'PLAY\'}""")]
	[InlineData("{~play_session_id~:~PLAY~}")]
	[InlineData("playSessionId=~PLAY~")]
	[InlineData("PlaySessionId=\"PLAY\"")]
	public void APlaysIdInEscapedJson_IsItsShortName(string line)
	{
		var logged = BridgeRedaction.Redact(E(line));

		Assert.DoesNotContain(Play, logged, StringComparison.Ordinal);
		Assert.Equal(E(line).Replace(Play, BridgeRedaction.PlayForLog(Play), StringComparison.Ordinal), logged);
		Assert.Equal(logged, BridgeRedaction.Redact(logged));
	}

	[Theory]
	[InlineData("{~name~: ~kept~, ~itemId~: ~abc~}")]
	[InlineData("{~last~: ~x~, ~host~: ~y~, ~test~: ~z~}")]
	[InlineData("""path C:\\dir\\"file" and a "quoted" word""")]
	[InlineData("Playing item 1234 (token bucket full, st and sig)")]
	[InlineData("GET /Items?list=1&host=jf&first=2&test=3")]
	[InlineData("""{"event":"state","data":{"itemId":"02c00103db0400000000000000000000","paused":false}}""")]
	[InlineData("GET /Videos/e1/stream.mkv?static=true&MediaSourceId=m1")]
	public void WhatIsNoSecret_StaysAsItIs(string line) => Assert.Equal(E(line), BridgeRedaction.Redact(E(line)));

	[Fact]
	public void ALongHostileLine_CostsItsLength()
	{
		const int n = 20000;
		var bs = new string('\\', n);
		string[] lines =
		[
			string.Concat(Enumerable.Repeat("\"token\": " + new string('\\', 200) + " ", n / 200)), // backslashes with no quote after a key, many times over
			E("{~token~: ~") + bs, // an escaped value that never closes, of backslashes
			"\"token\": " + bs + "\"" + bs, // many backslashes before the opening quote, and as many inside
			"token=" + bs + "\"" + bs,
			string.Concat(Enumerable.Repeat("a" + new string('\\', 99), n / 100)) + "\"",
			string.Concat(Enumerable.Repeat(E("{~token~: ~x "), n / 20)), // escaped openers that never close, one after another
			string.Concat(Enumerable.Repeat("playSessionId=" + new string('\\', 100) + " ", n / 100)),
			string.Concat(Enumerable.Repeat(E("{~st~:~") + "\\\\\\\"", n / 10)),
			E("{~headers~: {") + string.Concat(Enumerable.Repeat(E("~a~: ~") + new string('\\', 50), n / 60)),
		];

		_ = BridgeRedaction.Redact(E("{~token~: ~x~}")); // (the patterns' first use is not what is timed)
		var clock = Stopwatch.StartNew();
		foreach (var line in lines)
		{
			_ = BridgeRedaction.Redact(line);
			_ = BridgeRedaction.Redact(line + "\n" + line);
		}

		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
	}
}
