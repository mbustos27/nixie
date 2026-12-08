using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// devlogs (2026-12-06, the review's Major): a detailed run asks the in-process mpv for <c>v</c>, where it echoes the stream
/// headers it was given (<c>http-header-fields</c>: a Silo plan's, a server's Authorization) and opens signed links. The owner's
/// installed copy runs at that level every day: no header value and no signature reaches the log, whatever they are called.
/// </summary>
public sealed class MpvLogRedactionTests
{
	private const string Secret = "SECRETVALUE1234567890abcdef";

	// mpv's own lines (MpvInProcessCore: BridgeRedaction.RedactMpv)
	[Theory]
	[InlineData($"Set property: http-header-fields=[\"X-Stream-Key: {Secret}\"] -> 1")]
	[InlineData($"Set property: http-header-fields=[\"X-Silo-Stream-Token: {Secret}\",\"X-Other: {Secret}\"] -> 1")]
	[InlineData($"Setting option 'http-header-fields' = 'X-Stream-Key: {Secret}' (flags = 4)")]
	[InlineData($"Setting option 'http-header-fields' = 'Authorization: MediaBrowser Client=\"Nixie\", Token=\"{Secret}\"' (flags = 4)")]
	[InlineData($"Opening 'https://cdn.example/seg/1.ts?exp=1765000000&sig={Secret}' for reading")]
	[InlineData($"Opening 'https://cdn.example/seg/1.ts?signature={Secret}' for reading")]
	[InlineData($"Playing: https://silo.example/api/v2/stream/s-1/master.m3u8?exp=1765000000&sig={Secret}")]
	[InlineData($"Run command: loadfile, flags=64, args=[url=\"https://silo.example/api/v2/stream/s-1?exp=1765000000&sig={Secret}\", flags=\"replace\"]")]
	[InlineData($"stream-open: https://cdn.example/v.mp4?X-Amz-Signature={Secret}&X-Amz-Expires=300")]
	[InlineData($"Redirected to https://cdn2.example/v.mp4?policy={Secret}")]
	public void AnMpvLine_HasNoHeaderValue_AndNoSignature(string line)
	{
		var redacted = BridgeRedaction.RedactMpv(line);
		Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
		Assert.Contains(BridgeRedaction.Mask, redacted, StringComparison.Ordinal);
	}

	[Fact]
	public void HeaderFields_KeepTheirNames_OnlyTheirNames()
	{
		Assert.Equal("Set property: http-header-fields=[X-Stream-Key: ***, X-Other: ***]", // the rest of the line goes too
			BridgeRedaction.Redact($"Set property: http-header-fields=[\"X-Stream-Key: {Secret}\",\"X-Other: b\"] -> 1"));
	}

	[Fact]
	public void AnMpvLinesURL_KeepsItsPath_NotItsQuery()
	{
		Assert.Equal("Opening 'https://cdn.example/seg/1.ts?***' for reading",
			BridgeRedaction.RedactMpv($"Opening 'https://cdn.example/seg/1.ts?exp=1&sig={Secret}' for reading"));
	}

	// every line (the app's log, the backend's copied stderr: BridgeRedaction.Redact): the backend's own names
	[Theory]
	[InlineData($"GET https://silo.example/api/v2/stream/s-1?exp=1765000000&sig={Secret}")]
	[InlineData($"GET /seg/1.ts?signature={Secret}")]
	[InlineData($"refresh_token={Secret}")]
	[InlineData($$"""{"sig":"{{Secret}}"}""")]
	[InlineData($"mpv [cplayer] v: Set property: http-header-fields=[\"X-Stream-Key: {Secret}\"] -> 1")]
	public void AnyLine_HasNoSignature_NorAHeaderFieldsValue(string line)
	{
		var redacted = BridgeRedaction.Redact(line);
		Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
		Assert.Contains(BridgeRedaction.Mask, redacted, StringComparison.Ordinal);
	}

	[Theory]
	// what isn't a credential stays: a word ending in "sig", an mpv line with no URL, a header list's mention with no value
	[InlineData("GET /Items?design=1&host=jf&first=2")]
	[InlineData("mpv [cplayer] v: Set property: volume=80 -> 1")]
	[InlineData("could not clear http-header-fields")]
	public void WhatIsNoCredential_StaysAsItIs(string line) => Assert.Equal(line, BridgeRedaction.RedactMpv(line));
}
