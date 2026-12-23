using System.Text.RegularExpressions;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.2: no log call in the app names a play by its own id (<c>PlaySessionId</c>): each passes it through
/// <c>BridgeRedaction.PlayForLog</c>, which gives its short name. The id is of use to whoever holds it while the play lasts, and
/// a log is sent to people. (An id inside a logged line or address is shortened by the file's formatter: PlayIdInLogsTests in
/// FluentFin.Core.Tests.) A scan of the app's and Core's sources, so a new log line cannot bring the id back unseen.
/// </summary>
public sealed partial class PlayIdLogSitesTests
{
	// a log call up to the end of its statement (");" at the end of a line: a message may hold a semicolon)
	[GeneratedRegex(@"\bLog(?:Trace|Debug|Information|Warning|Error|Critical)\s*\((?<call>.*?)\)\s*;[ \t]*(?:\r?\n|$|//)", RegexOptions.Singleline)]
	private static partial Regex LogCall();

	// an argument that reads a play's id: x.PlaySessionId, playSessionId, the event's "reported" session
	[GeneratedRegex(@"(?<![{""\w])(?:[\w.?]+\.)?[Pp]laySessionId\b")]
	private static partial Regex IdRead();

	private static IEnumerable<string> Sources() =>
		new[] { "FluentFin", "FluentFin.Core" }
			.SelectMany(project => Directory.EnumerateFiles(Path.Combine(FlyleafEngineTests.RepoRoot, project), "*.cs", SearchOption.AllDirectories))
			.Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
				&& !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

	/// <summary>The id reads in a log call that are not inside PlayForLog(...).</summary>
	internal static List<string> Bare(string code)
	{
		var found = new List<string>();
		foreach (Match call in LogCall().Matches(code))
		{
			var text = call.Groups["call"].Value;
			var shortened = Regex.Replace(text, @"PlayForLog\((?:[^()]|\([^()]*\))*\)", "PlayForLog()");
			found.AddRange(IdRead().Matches(shortened).Select(m => m.Value));
		}

		return found;
	}

	[Fact]
	public void NoLogCall_NamesAPlayByItsId()
	{
		var bare = Sources()
			.SelectMany(file => Bare(File.ReadAllText(file)).Select(read => $"{Path.GetFileName(file)}: {read}"))
			.ToList();
		Assert.True(bare.Count == 0, "a log call reads a play's id without PlayForLog: " + string.Join("; ", bare));
	}

	// a string a helper builds, which a log call then writes ($"PlaySessionId: {media?.PlaybackSessionId}"): the id read in a hole of
	// an interpolated string, under either of its names
	[GeneratedRegex("""\$@?"(?:[^"\\]|\\.)*"(?!")""")]
	private static partial Regex Interpolated();

	[GeneratedRegex(@"\{(?<hole>[^{}]*\b[Pp]lay(?:back)?SessionId\b[^{}]*)\}")]
	private static partial Regex IdHole();

	/// <summary>The holes of interpolated strings that read a play's id outside PlayForLog(...).</summary>
	internal static List<string> BareInStrings(string code) =>
		[.. Interpolated().Matches(code)
			.SelectMany(text => IdHole().Matches(text.Value))
			.Select(hole => hole.Groups["hole"].Value)
			.Where(hole => !Regex.IsMatch(hole, @"PlayForLog\((?:[^()]|\([^()]*\))*[Pp]lay(?:back)?SessionId"))];

	/// <summary>
	/// No string the app builds holds a play's id as it is: DescribePlayback's "PlaySessionId: x" went into three error lines, and
	/// the record of a play cut short printed it. (An address for the server is built from parts, never by such a string.)
	/// </summary>
	[Fact]
	public void NoStringTheAppBuilds_HoldsAPlaysId()
	{
		var bare = Sources()
			.SelectMany(file => BareInStrings(File.ReadAllText(file)).Select(read => $"{Path.GetFileName(file)}: {read}"))
			.ToList();
		Assert.True(bare.Count == 0, "a string is built with a play's id and no PlayForLog: " + string.Join("; ", bare));
	}

	[Theory]
	[InlineData("return ($\"Item: {item?.Dto.Name}, \" +\n\t$\"PlaySessionId: {media?.PlaybackSessionId}, \" +\n\t$\"x\");", 1)]
	[InlineData("$\"{ItemId} (play session {PlaySessionId}, media source {MediaSourceId})\"", 1)]
	[InlineData("$\"PlaySessionId: {FluentFin.Core.Mpv.BridgeRedaction.PlayForLog(media?.PlaybackSessionId)}, \"", 0)]
	[InlineData("$\"{ItemId} (play session {BridgeRedaction.PlayForLog(PlaySessionId)}, media source {MediaSourceId})\"", 0)]
	[InlineData("if (e.DataAs<BridgeReported>() is not { PlaySessionId: { Length: > 0 } playSessionId } reported)", 0)]
	[InlineData("logger.LogDebug(\"Play session {PlaySessionId} opened\", BridgeRedaction.PlayForLog(playSessionId));", 0)]
	public void TheScanOfStrings_FindsABareId(string code, int expected) => Assert.Equal(expected, BareInStrings(code).Count);

	[Fact]
	public void TheLinesThatNamedAPlay_UseItsShortName()
	{
		var host = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin.Core", "Mpv", "MpvBackendHost.cs"));
		Assert.Equal(4, Regex.Matches(host, @"BridgeRedaction\.PlayForLog\(").Count); // opened, done, not finished in time, ended by Windows
		var journal = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin.Core", "Journal", "JournalAutoLogger.cs"));
		Assert.Equal(4, Regex.Matches(journal, @"BridgeRedaction\.PlayForLog\(play\.PlaySessionId\)").Count);
		var player = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "ViewModels", "VideoPlayerViewModel.cs"));
		Assert.Contains("PlaySessionId: {FluentFin.Core.Mpv.BridgeRedaction.PlayForLog(media?.PlaybackSessionId)}", player); // DescribePlayback
	}

	/// <summary>The scan sees what it is for, and leaves a template's placeholder and a shortened read alone.</summary>
	[Theory]
	[InlineData("logger.LogDebug(\"Play session {PlaySessionId} opened for {ItemId}\", playSessionId, itemId);", 1)]
	[InlineData("_logger.LogInformation(\"play session {PlaySession}\", play.PlaySessionId, play.ItemId);", 1)]
	[InlineData("logger.LogWarning(\"x {PlaySessionId}\",\n\tsession?.OpenPlay?.PlaySessionId ?? \"(none open)\", 3);", 1)]
	[InlineData("logger.LogInformation(\"{A}\", $\"its play session {open.PlaySessionId} had none\");", 1)]
	[InlineData("logger.LogDebug(\"Play session {PlaySessionId} opened\", BridgeRedaction.PlayForLog(playSessionId));", 0)]
	[InlineData("logger.LogDebug(\"x {P}\", Mpv.BridgeRedaction.PlayForLog(play.PlaySessionId), play.ItemId);", 0)]
	[InlineData("logger.LogDebug(\"x {P}\", session?.OpenPlay is { } owed ? BridgeRedaction.PlayForLog(owed.PlaySessionId) : \"(none open)\");", 0)]
	[InlineData("var id = state.PlaySessionId; logger.LogDebug(\"nothing of it\");", 0)]
	public void TheScan_FindsABareId(string code, int expected) => Assert.Equal(expected, Bare(code).Count);
}
