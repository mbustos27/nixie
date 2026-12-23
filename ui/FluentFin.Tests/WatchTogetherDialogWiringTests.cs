using System.Text.RegularExpressions;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.20 (found by the harness while the direct invite was built): the dialog service gives a screen its model AFTER the screen is made, and the
/// screen had set its marshal onto the screen's thread (<c>Post</c>) only on the model it made itself. The model that was shown had none, so a change
/// raised by a friend joining or by the timer was drawn on a socket's thread: WinUI refused (0x8001010E, "unhandled error") and the party ended with "the link failed". The
/// screen now sets it on whichever model it is given. (The model also posts to its own thread: Core.Tests' PunchScreenThreadTests.)
/// </summary>
public sealed class WatchTogetherDialogWiringTests
{
	private static string Source => File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Dialogs", "Views", "WatchTogetherDialog.xaml.cs")).Replace("\r\n", "\n");

	[Fact]
	public void TheScreen_SetsItsMarshalOnTheModelItIsGiven_NotOnlyTheOneItMade()
	{
		// the ViewModel property's setter assigns Post
		var setter = Regex.Match(Source, @"public WatchTogetherViewModel\? ViewModel\s*\{.*?set\s*\{(?<body>.*?)\n\t\t\}\n\t\}", RegexOptions.Singleline);
		Assert.True(setter.Success, "the ViewModel property has a setter body");
		Assert.Contains(".Post =", setter.Groups["body"].Value);
	}

	[Fact]
	public void TheModelTheScreenMadeItself_IsLetGoWhenAnotherIsGiven()
	{
		// 1.23: the screen makes none any more; one replaced, and the last one when the screen closes, is let go of entirely (LetGo disposes it)
		Assert.Matches(@"if \(!ReferenceEquals\(_viewModel, value\)\)\s*\{\s*LetGo\(_viewModel\);", Source);
		Assert.Matches(@"private static void LetGo\(WatchTogetherViewModel\? model\)[^}]*model\.Dispose\(\);", Source);
	}

	/// <summary>Review m1 (1.20): closing Nixie mid-party must leave the party, so a punched link sends its goodbye and the friend's player is told at once, not after 45 s.</summary>
	[Fact]
	public void ClosingTheApp_LeavesTheParty_BeforeTheRouterPortIsClosed()
	{
		var app = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "App.xaml.cs")).Replace("\r\n", "\n");
		var m = Regex.Match(app, @"ProcessExit \+= \(_, _\) =>\s*\{(?<body>[^}]*opening\.Close\(\);[^}]*)\};", RegexOptions.Singleline);
		Assert.True(m.Success, "the handler that closes the router port");
		var body = m.Groups["body"].Value;
		Assert.True(body.IndexOf("party.Leave(null)", StringComparison.Ordinal) is >= 0 and var leave && leave < body.IndexOf("opening.Close()", StringComparison.Ordinal));
	}
}
