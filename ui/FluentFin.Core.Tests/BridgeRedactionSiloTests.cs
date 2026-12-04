using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0; the review's Major): the log redactor covers Silo's credentials too (docs/BRIDGE.md §1): a stream's signed
/// reference <c>st=</c>, <c>token=</c>, <c>X-Profile-Token</c>, a refresh or profile token by key, and every value of a <c>headers</c>
/// object (a plan's stream headers, <c>NixieSilo.headers</c>). The forms 1.10 covered: FluentFin.Tests' BridgeRedactionTests.
/// </summary>
public sealed class BridgeRedactionSiloTests
{
	private const string Secret = "9c3b2a1d0e9f8a7b4f1c0ffee9d84b5a";

	[Theory]
	[InlineData($"mpv: Opening http://127.0.0.1:8290/api/v2/stream/s-1?st={Secret}")]
	[InlineData($"GET /api/v2/playback/transcode/s-1/master.m3u8?gen=2&st={Secret}&x=1")]
	[InlineData($"GET /api/v2/stream/s-1?token={Secret}")]
	[InlineData($"X-Profile-Token: {Secret}")]
	[InlineData($$"""{"X-Profile-Token":"{{Secret}}"}""")]
	[InlineData($$"""{"profile_token":"{{Secret}}","refresh_token":"x"}""")]
	[InlineData($$"""{"st":"{{Secret}}"}""")]
	[InlineData("server_result {\"MediaSources\":[{\"NixieSilo\":{\"delivery\":\"original_http\",\"headers\":{\"X-Stream-Hint\":\"" + Secret + "\"}}}]}")]
	[InlineData($$$"""plan headers: {'headers': {'X-Stream-Hint': '{{{Secret}}}', 'X-Other': 'b'}}""")]
	public void SilosCredentials_AreMasked(string line)
	{
		var redacted = BridgeRedaction.Redact(line);
		Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
		Assert.Contains(BridgeRedaction.Mask, redacted, StringComparison.Ordinal);
	}

	[Fact]
	public void AHeadersObject_KeepsItsNames()
	{
		Assert.Equal("""{"headers":{"X-Stream-Hint":"***","X-Other":"***"}}""", BridgeRedaction.Redact("""{"headers":{"X-Stream-Hint":"a","X-Other":"b"}}"""));
	}

	[Theory]
	// what looks like it but isn't: a word ending in "st", a query with no credential, a server call's line
	[InlineData("GET /Items?list=1&host=jf&first=2&test=3")]
	[InlineData("""{"event":"server_call","data":{"callId":3,"op":"get_item","args":{"itemId":"02c00103db0400000000000000000000"},"timeoutMs":20000}}""")]
	[InlineData("2026-12-01 23:00:00 [INFO] bridge: server_call get_play_info (callId 12) answered in 840 ms: ok")]
	public void WhatIsNoCredential_StaysAsItIs(string line) => Assert.Equal(line, BridgeRedaction.Redact(line));
}
