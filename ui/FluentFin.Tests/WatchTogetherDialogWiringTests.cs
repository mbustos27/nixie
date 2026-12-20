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
		Assert.Matches(@"_viewModel\?\.Dispose\(\)", Source);
	}
}
