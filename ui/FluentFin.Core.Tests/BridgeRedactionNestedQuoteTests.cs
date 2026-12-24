using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.4: a quoted Authorization value with the scheme's quoted <c>Token</c> inside it in the same quotes. The pair's pattern ends
/// the value at the quote after <c>Token=</c>, and the token stood after it: the scheme's own pattern now runs first. The same rows as the
/// backend's (test_bridge_protocol.RedactionTest). The ordinary header and mpv's <c>http-header-fields</c> are masked as before.
/// </summary>
public sealed class BridgeRedactionNestedQuoteTests
{
	private const string Secret = "9c3b2a1d0e9f8a7b4f1c0ffee9d84b5a";

	[Theory]
	[InlineData("Authorization=\"MediaBrowser Token=\"" + Secret + "\"\"")]
	[InlineData("{\\\"Authorization\\\": \\\"MediaBrowser Token=\\\"" + Secret + "\\\"\\\"}")]
	[InlineData("{\"Authorization\": \"MediaBrowser Token=\"" + Secret + "\"\"}")]
	[InlineData("Authorization=\"MediaBrowser Client=\"c\", Token=\"" + Secret)] // and cut short
	[InlineData("X-Emby-Authorization='MediaBrowser Token='" + Secret + "''")]
	public void AQuotedTokenInsideAValueInTheSameQuotes_IsMasked(string line)
	{
		var logged = BridgeRedaction.Redact(line);

		Assert.DoesNotContain(Secret, logged, StringComparison.Ordinal);
		Assert.Contains(BridgeRedaction.Mask, logged, StringComparison.Ordinal);
		Assert.Contains("Authorization", logged, StringComparison.Ordinal); // the key is still there to read
		Assert.Equal(logged, BridgeRedaction.Redact(logged)); // a line can pass twice
	}

	[Theory]
	[InlineData("Authorization: MediaBrowser Client=\"Nixie\", Token=\"" + Secret + "\"", "Authorization: MediaBrowser Client=\"Nixie\", Token=\"***\"")]
	[InlineData("send MediaBrowser Client=\"c\", Token=\"" + Secret + "\", V=\"1\"", "send MediaBrowser Client=\"c\", Token=\"***\", V=\"1\"")]
	[InlineData("{\"Authorization\": \"MediaBrowser Device=\\\"d\\\", Token=\\\"" + Secret + "\\\"\"}", "{\"Authorization\": \"***\"}")]
	[InlineData("mpv: Token=\\\"" + Secret + "\\\" kept", "mpv: Token=\\\"***\\\" kept")]
	[InlineData("Setting option 'http-header-fields' = 'Authorization: MediaBrowser Client=\"Nixie\", Token=\"" + Secret + "\"' (flags = 4)",
		"Setting option 'http-header-fields' = [Authorization: ***]")]
	[InlineData("Set property: http-header-fields=[\"Authorization: MediaBrowser Token=\\\"" + Secret + "\\\"\"] -> 1", "Set property: http-header-fields=[Authorization: ***]")]
	public void AHeaderAndMpvsHeaderFields_AreMaskedAsBefore(string line, string expected) => Assert.Equal(expected, BridgeRedaction.Redact(line));
}
