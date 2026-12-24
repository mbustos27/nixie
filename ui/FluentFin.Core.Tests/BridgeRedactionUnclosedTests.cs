using System.Diagnostics;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.4: a quoted value whose quote is never closed on its line (a line cut short, a text that ends inside the value), and one
/// that ends in a backslash, matched none of the quoted-value patterns, and the value stayed in the log. The same input families as the
/// backend's masking tests (test_bridge_protocol.RedactionTest): every key spelling with every ending. A closed quote is masked as before.
/// </summary>
public sealed class BridgeRedactionUnclosedTests
{
	private const string Secret = "9c3b2a1d0e9f8a7b4f1c0ffee9d84b5a";
	private const string Play = "4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b";
	private const string NextLine = "12:00:01 [info] the next line 'stays' as it \"is\"";

	// the key and its opening quote, the value follows
	private static readonly string[] Keys =
	[
		"\"accessToken\": \"", "'X-Emby-Token': '", "\"api_key\": \"", "\"Authorization\": \"", "\"token\": \"", "'st': '", "\"sig\": \"", "\"signature\": \"",
		"\"refresh_token\": \"", "'x-profile-token': '", "\"profile_token\": \"", "'X-MediaBrowser-Token': '",
	];

	private static readonly string[] PlayKeys = ["\"playSessionId\": \"", "'PlaySessionId': '", "\"play_session_id\": \""];

	// what follows the unclosed value, and whether a later line follows that must stay as it is
	private static readonly (string Name, string Ending, bool Next)[] Endings =
	[
		("the text ends", "", false),
		("a backslash ends the text", "\\", false),
		("the line ends, a quote follows later", "\n", true),
		("the line ends, nothing follows", "\n", false),
		("a backslash ends the line", "\\\n", true),
		("a Windows line end", "\r\n", true),
		("a backslash before a Windows line end", "\\\r\n", true),
		("an escaped quote and no closing one", "\\Qx\n", true), // Q: the key's own quote
	];

	public static TheoryData<string, string> KeyAndEnding(bool play)
	{
		var all = new TheoryData<string, string>();
		foreach (var key in play ? PlayKeys : Keys)
		{
			foreach (var ending in Endings)
			{
				all.Add(key, ending.Name);
			}
		}

		return all;
	}

	private static (string Text, string? After) Line(string key, string ending, string value)
	{
		var (_, tail, next) = Endings.Single(x => x.Name == ending);
		tail = tail.Replace("Q", key[^1..], StringComparison.Ordinal);
		return ("12:00:00 [debug] {" + key + value + tail + (next ? NextLine : ""), next ? NextLine : null);
	}

	[Theory]
	[MemberData(nameof(KeyAndEnding), false)]
	public void AnUnclosedQuote_NeverKeepsAToken_NorTakesTheNextLine(string key, string ending)
	{
		var (text, after) = Line(key, ending, Secret);

		var logged = BridgeRedaction.Redact(text);

		Assert.DoesNotContain(Secret, logged, StringComparison.Ordinal);
		Assert.Contains(BridgeRedaction.Mask, logged, StringComparison.Ordinal);
		Assert.StartsWith("12:00:00 [debug] {" + key + BridgeRedaction.Mask, logged, StringComparison.Ordinal); // the key is still there to read
		if (after is not null)
		{
			Assert.EndsWith(after, logged, StringComparison.Ordinal);
			Assert.Equal(1, logged.Count(c => c == '\n'));
		}

		Assert.Equal(logged, BridgeRedaction.Redact(logged)); // a line can pass twice
	}

	[Theory]
	[MemberData(nameof(KeyAndEnding), true)]
	public void AnUnclosedQuote_NeverKeepsAPlaysId_AndStillNamesThePlay(string key, string ending)
	{
		var (text, after) = Line(key, ending, Play);

		var logged = BridgeRedaction.Redact(text);

		Assert.DoesNotContain(Play, logged, StringComparison.Ordinal);
		Assert.Matches("p-[0-9a-f]{8}", logged);
		if (!ending.Contains("escaped", StringComparison.Ordinal))
		{
			Assert.Contains(BridgeRedaction.PlayForLog(Play), logged, StringComparison.Ordinal); // the same name as on the play's other lines
		}

		if (after is not null)
		{
			Assert.EndsWith(after, logged, StringComparison.Ordinal);
		}

		Assert.Equal(logged, BridgeRedaction.Redact(logged));
	}

	[Theory]
	[InlineData("{\"headers\": {\"X-Stream-Hint\": \"" + Secret)] // the value and the object cut short
	[InlineData("{\"headers\": {\"X-Stream-Hint\": \"" + Secret + "\\")]
	[InlineData("{\"headers\": {\"X-Other\": \"b\", \"X-Stream-Hint\": \"" + Secret + "\n" + NextLine)]
	[InlineData("{\"headers\": {\"X-Stream-Hint\": \"" + Secret + "\r\n" + NextLine)]
	[InlineData("{\"headers\": {\"X-Stream-Hint\": \"" + Secret + "\", \"X-Other\": \"b\"\n" + NextLine)] // the values closed, the object not
	[InlineData("{'headers': {'X-Stream-Hint': '" + Secret + "\n'X-Other': 'b'}}")] // a value cut short inside an object that closes later
	public void AHeadersObjectCutShort_NeverKeepsAValue(string text)
	{
		var logged = BridgeRedaction.Redact(text);

		Assert.DoesNotContain(Secret, logged, StringComparison.Ordinal);
		Assert.Contains("X-Stream-Hint", logged, StringComparison.Ordinal); // the names stay
		if (text.Contains(NextLine, StringComparison.Ordinal))
		{
			Assert.EndsWith(NextLine, logged, StringComparison.Ordinal);
		}

		Assert.Equal(logged, BridgeRedaction.Redact(logged));
	}

	[Theory]
	[InlineData("""{"accessToken": "other-secret", "name": "kept"}""", """{"accessToken": "***", "name": "kept"}""")]
	[InlineData("""{'st': 'other-secret', 'n': 1}""", """{'st': '***', 'n': 1}""")]
	[InlineData("""{"token": "other\"secret", "name": "kept"}""", """{"token": "***", "name": "kept"}""")]
	[InlineData("""{"token": "other-secret\\"}""", """{"token": "***"}""")]
	[InlineData("""{"token": ""}""", """{"token": "***"}""")]
	[InlineData("""{"headers":{"X-Stream-Hint":"a","X-Other":"b"},"n":1}""", """{"headers":{"X-Stream-Hint":"***","X-Other":"***"},"n":1}""")]
	[InlineData("{\"headers\": {\n  \"X-Stream-Hint\": \"a\",\n  \"X-Other\": \"b\"\n}}", "{\"headers\": {\n  \"X-Stream-Hint\": \"***\",\n  \"X-Other\": \"***\"\n}}")]
	public void AClosedQuote_IsMaskedAsBefore(string line, string expected) => Assert.Equal(expected, BridgeRedaction.Redact(line));

	[Fact]
	public void AClosedPlayId_IsItsShortName_AsBefore() =>
		Assert.Equal($$"""{"playSessionId": "{{BridgeRedaction.PlayForLog(Play)}}", "n": 1}""", BridgeRedaction.Redact($$"""{"playSessionId": "{{Play}}", "n": 1}"""));

	[Theory]
	// what the unclosed rule must not take: a key that is no credential, and a play's path or query (no quotes in those patterns)
	[InlineData("{\"name\": \"cut short")]
	[InlineData("{\"itemId\": \"02c00103db0400000000000000000000\nnext")]
	public void WhatIsNoCredential_StaysAsItIs_AlsoCutShort(string line) => Assert.Equal(line, BridgeRedaction.Redact(line));

	[Fact]
	public void APlaysIdInAPathOrAQuery_NeedsNoClosingQuote()
	{
		// the patterns with no quote in them were never open to this: checked here so they stay so
		foreach (var line in new[] { $"\"Playing: http://h/api/v2/stream/{Play}", $"'GET /Videos/e1/stream.mkv?PlaySessionId={Play}", $"\"POST /api/v2/playback/{Play}/progress\\" })
		{
			var logged = BridgeRedaction.Redact(line);
			Assert.DoesNotContain(Play, logged, StringComparison.Ordinal);
			Assert.Contains(BridgeRedaction.PlayForLog(Play), logged, StringComparison.Ordinal);
		}
	}

	[Fact]
	public void ALineOfBackslashesInAnUnclosedQuote_CostsNothing()
	{
		var tail = new string('\\', 4000);
		var clock = Stopwatch.StartNew();
		foreach (var key in new[] { "accessToken", "token", "playSessionId" })
		{
			Assert.DoesNotContain(tail, BridgeRedaction.Redact("{\"" + key + "\": \"" + tail), StringComparison.Ordinal);
		}

		Assert.DoesNotContain(tail, BridgeRedaction.Redact("{\"headers\": {\"X\": \"" + tail), StringComparison.Ordinal);
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
	}
}
