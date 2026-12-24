using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.4: an empty parameter at the end of a quoted address (<c>"GET /x?api_key=" 200 in 35 ms</c>). The quote after <c>=</c>
/// closes the address; it opens no value. It was taken for a value's opening quote, and the status and the time after it were masked
/// (after <c>PlaySessionId=</c>, hashed into the name of a play that never was). A value that is there is masked as before.
/// </summary>
public sealed class BridgeRedactionEmptyParameterTests
{
	private const string Secret = "9c3b2a1d0e9f8a7b4f1c0ffee9d84b5a";
	private const string Play = "4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b";

	[Theory]
	[InlineData("\"GET /x?api_key=\" 200 in 35 ms")]
	[InlineData("'GET /x?token=' 200 in 35 ms")]
	[InlineData("\"GET /x?st=\" 200 in 35 ms\nnext \"line\"")]
	[InlineData("\"GET /x?PlaySessionId=\" 200 in 35 ms")]
	[InlineData("\\\"GET /x?sig=\\\" 200 in 35 ms")]
	[InlineData("\\\"GET /x?play_session_id=\\\" 200 in 35 ms")]
	[InlineData("opened \"http://h/v?X-Emby-Token=\"")]
	public void AnEmptyParameterEndingAQuotedAddress_HidesNothing(string line) => Assert.Equal(line, BridgeRedaction.Redact(line));

	[Theory]
	[InlineData("\"GET /x?api_key=" + Secret + "\" 200 in 35 ms", "\"GET /x?api_key=***\" 200 in 35 ms")]
	[InlineData("api_key=\"" + Secret + "\" 200 in 35 ms", "api_key=\"***\" 200 in 35 ms")]
	[InlineData("token=\"" + Secret, "token=\"***")]
	[InlineData("sig=\"other " + Secret + "\" 200", "sig=\"***\" 200")]
	[InlineData("st=\\\"" + Secret + "\\\" 200 in 35 ms", "st=\\\"***\\\" 200 in 35 ms")]
	public void AValueEndingAQuotedAddress_IsStillMasked(string line, string expected) => Assert.Equal(expected, BridgeRedaction.Redact(line));

	[Theory]
	[InlineData("\"GET /x?PlaySessionId={0}\" 200 in 35 ms")]
	[InlineData("PlaySessionId=\"{0}\" took 35 ms")]
	[InlineData("play_session_id=\\\"{0}\\\" took 35 ms")]
	public void APlaysIdEndingAQuotedAddress_IsStillItsShortName(string shape) =>
		Assert.Equal(string.Format(shape, BridgeRedaction.PlayForLog(Play)), BridgeRedaction.Redact(string.Format(shape, Play)));
}
