using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (friend inbox): a link Windows starts Nixie with. Any web page can write one, so it names a friend or nothing, and never a switch.</summary>
public sealed class StartArgumentsTests
{
	private static readonly string Link = FriendLink.ToNixieLink(InboxIdentity.Create("Sam").Me);

	[Fact]
	public void A_friend_link_is_the_link_and_no_argument()
	{
		var start = StartArguments.Read(["--link", Link]);
		Assert.Equal(Link, start.Link);
		Assert.Empty(start.Arguments);
	}

	[Fact]
	public void What_a_quote_in_the_link_would_add_is_never_an_argument()
	{
		// nixie://x" --data-dir "\\evil\share: the quote ends the link, and Windows splits the rest
		var start = StartArguments.Read(["--link", "nixie://x", "--data-dir", @"\\evil\share", "--install-local", "x.msi"]);
		Assert.Equal((0, null), (start.Arguments.Length, start.Link));
		Assert.Empty(StartArguments.Read(["--link", Link, "--data-dir", "x"]).Arguments);
	}

	[Fact]
	public void Without_a_link_the_arguments_are_as_they_were()
	{
		string[] all = ["--data-dir", "x", "0f8fad5b-d9cb-469f-a165-70867728950e"];
		Assert.Equal(all, StartArguments.Read(all).Arguments);
		Assert.Equal(["--data-dir", "x"], StartArguments.Read(["--data-dir", "x", "--LINK", Link]).Arguments); // a dev build's own folder
		Assert.Null(StartArguments.Read(["--link"]).Link);
	}

	[Theory]
	[InlineData("nixie://settings")]
	[InlineData("nixie://friend?code=NXI1-oops")]
	[InlineData("https://nixie-app.pages.dev/f#x")]
	[InlineData("")]
	public void Anything_else_a_page_asks_for_is_nothing(string link) => Assert.Null(StartArguments.LinkOf(link));

	/// <summary>The Nixie that runs gets a second start's command line as one text.</summary>
	[Fact]
	public void The_link_in_a_command_line_ends_at_its_quote()
	{
		Assert.Equal(Link, StartArguments.LinkIn($"\"C:\\Program Files\\Nixie\\app\\Nixie.exe\" --link \"{Link}\""));
		Assert.Equal(Link, StartArguments.LinkIn($"Nixie.exe --link {Link} --data-dir x"));
		Assert.Null(StartArguments.LinkIn("Nixie.exe --link \"nixie://x\" --data-dir y"));
		Assert.Null(StartArguments.LinkIn(null));
		Assert.True(StartArguments.Read(["--link", "nixie://x"]).OpenedByLink);
		Assert.False(StartArguments.Read(["--data-dir", "x"]).OpenedByLink);
	}

	/// <summary>Every reader of the command line goes through <see cref="StartArguments"/>: one that didn't would read a page's words as switches.</summary>
	[Fact]
	public void Nobody_else_reads_the_command_line()
	{
		var root = HomeAndLibraryXamlTests.RepoRoot;
		var others = new[] { "FluentFin", "FluentFin.Core", "FluentFin.Plugins" }
			.SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "*.cs", SearchOption.AllDirectories))
			.Where(f => !f.Split(Path.DirectorySeparatorChar).Any(d => d is "bin" or "obj") && Path.GetFileName(f) != "StartArguments.cs")
			.Where(f => File.ReadAllText(f).Contains("GetCommandLineArgs", StringComparison.Ordinal)).Select(Path.GetFileName);
		Assert.Empty(others);
	}
}
