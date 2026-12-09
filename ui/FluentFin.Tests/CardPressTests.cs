namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.2 (F1): a Continue watching entry plays on a press, whichever way it is pressed. A real pointer's click (WinUI's Tapped)
/// can't be made off-screen (the harness's pointer clicks a button through its automation peer, and a card is no button), so the
/// basics gate (clicks-resume) presses through Invoke, Enter and A, and this checks that a click goes the same way: each control's tap,
/// keys and Invoke reach the one method that decides between playing and the page (<see cref="Core.CardPresses"/>).
/// </summary>
public sealed class CardPressTests
{
	private static string Code(params string[] path) =>
		File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. path])).Replace("\r\n", "\n", StringComparison.Ordinal);

	/// <summary>A member's text, from its signature to the closing brace at a class member's indentation.</summary>
	private static string Member(string code, string signature)
	{
		var at = code.IndexOf(signature, StringComparison.Ordinal);
		Assert.True(at >= 0, $"no '{signature}'");
		var end = code.IndexOf("\n\t}\n", at, StringComparison.Ordinal);
		return code[at..(end < 0 ? code.Length : end)];
	}

	[Fact]
	public void TheSharedCard_ATapEnterAAndInvoke_AllGoThroughOpen_WhichPlaysAContinueWatchingCard()
	{
		var card = Code("Controls", "BaseItemDtoCard.xaml.cs");

		var tapped = Member(card, "private void Card_Tapped(");
		Assert.Contains("Open();", tapped, StringComparison.Ordinal);
		Assert.DoesNotContain("DisplayDto", tapped, StringComparison.Ordinal); // before 1.12.2 a tap opened the page itself

		Assert.Contains("Open();", Member(card, "private void Card_KeyDown("), StringComparison.Ordinal);
		Assert.Contains("public void Invoke() => Card?.Open();", card, StringComparison.Ordinal);

		var open = Member(card, "internal void Open()");
		Assert.Contains("if (CardPresses.Of(dto) == CardPress.Play)", open, StringComparison.Ordinal);
		Assert.Contains("_ = App.Commands.PlayDto(dto);", open, StringComparison.Ordinal);
		Assert.Contains("App.Commands.DisplayDto(dto);", open, StringComparison.Ordinal);
	}

	[Fact]
	public void CinematicsStill_ATapEnterAAndInvoke_AllGoThroughInvoke_WhichPlaysAContinueWatchingStill()
	{
		var still = Code("Themes", "Cinematic", "Controls", "CinematicStill.xaml.cs");

		Assert.Contains("Invoke();", Member(still, "private void Still_Tapped("), StringComparison.Ordinal);
		Assert.Contains("Invoke();", Member(still, "private void Still_KeyDown("), StringComparison.Ordinal);
		Assert.Contains("public void Invoke() => Element.Invoke();", still, StringComparison.Ordinal);

		Assert.Contains("if (PressPlays)", Member(still, "internal void Invoke()"), StringComparison.Ordinal);
		Assert.Contains("internal bool PressPlays => Kind == StillKind.Episode || CardPresses.Of(Model?.Dto) == CardPress.Play;", still, StringComparison.Ordinal);
		// Enter's look (the still's "Enter plays" hint) follows the press
		Assert.Contains("enterPlays: PressPlays", still, StringComparison.Ordinal);
	}

	[Fact]
	public void EditorialsUpNextLines_AClickAndEnterRunTheLinesCommand_WhichPlaysAContinueWatchingLine()
	{
		var xaml = Code("Themes", "Editorial", "Views", "EditorialHomePage.xaml");
		var code = Code("Themes", "Editorial", "Views", "EditorialHomePage.xaml.cs");

		foreach (var template in new[] { "x:Key=\"WideUpNextTemplate\"", "x:Key=\"NarrowUpNextTemplate\"" })
		{
			var at = xaml.IndexOf(template, StringComparison.Ordinal);
			Assert.True(at >= 0, template);
			var line = xaml[at..xaml.IndexOf("</DataTemplate>", at, StringComparison.Ordinal)];
			Assert.Contains("Command=\"{x:Bind local:EditorialHomePage.PressCommand(Item)}\"", line, StringComparison.Ordinal);
			Assert.Contains("ToolTipService.ToolTip=\"{x:Bind local:EditorialHomePage.PressName(Item)}\"", line, StringComparison.Ordinal);
			// Narrator hears what the press does (the basics gate's clicks-resume-silo, Editorial: the line had no help text)
			Assert.Contains("AutomationProperties.HelpText=\"{x:Bind local:EditorialHomePage.PressHelp(Item)}\"", line, StringComparison.Ordinal);
			Assert.DoesNotContain("DisplayDtoCommand", line, StringComparison.Ordinal);
		}

		Assert.Contains("CardPresses.Of(item.Dto) == CardPress.Play ? App.Commands.PlayDtoCommand : App.Commands.DisplayDtoCommand;", code, StringComparison.Ordinal);
		Assert.Contains("CardPresses.Of(item.Dto) == CardPress.Play ? ItemLabels.PlayAction(item.Dto) : \"\";", code, StringComparison.Ordinal);
	}
}
