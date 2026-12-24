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

	// a decision (1.23.4): a quote right after a bare key= always opens a value, also with a space after it. A value may begin with a
	// space, and masking never trades a possible leak for a tidier line (an empty parameter ending a quoted address loses the rest of its line)
	[Theory]
	[InlineData("token=\" " + Secret + "\"", "token=\"***\"")]
	[InlineData("Token=\" " + Secret + "\" 200", "Token=\"***\" 200")]
	[InlineData("api_key=\" other " + Secret + "\" 200", "api_key=\"***\" 200")]
	[InlineData("sig=' other " + Secret, "sig='***")]
	public void AQuotedValueThatBeginsWithASpace_IsMasked(string line, string expected) => Assert.Equal(expected, BridgeRedaction.Redact(line));

	// the scheme's pattern stops at & and ; so it never takes the next key with it (the quoted secret after that key stayed)
	[Theory]
	[InlineData("token=abc&api_key=\"" + Secret + "\"", "token=***&api_key=\"***\"")]
	[InlineData("token=abc;api_key=\"" + Secret + "\"", "token=***\"***\"")] // the query pattern takes ";api_key=" as value: the name goes, nothing of the secret stays
	[InlineData("token=" + Secret, "token=***")]
	[InlineData("GET /x?token=" + Secret + "&n=1 took 35 ms", "GET /x?token=***&n=1 took 35 ms")]
	public void ATokenBeforeAnotherKey_LeavesThatKeyToItsOwnPattern(string line, string expected) => Assert.Equal(expected, BridgeRedaction.Redact(line));

	[Fact]
	public void APlaysIdThatBeginsWithASpace_IsNotInTheLog() =>
		Assert.DoesNotContain("4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b", BridgeRedaction.Redact("PlaySessionId=\" 4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b\""), StringComparison.Ordinal);
}
