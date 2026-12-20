using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social): the Friends page's logic, on a store in a temp folder
public sealed class FriendsViewModelTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-friends-" + Guid.NewGuid().ToString("N"));
	private readonly SocialIdentity _sam = SocialIdentity.Create("Sam");
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

	public void Dispose()
	{
		_sam.Dispose();
		if (Directory.Exists(_dir))
		{
			Directory.Delete(_dir, true);
		}
	}

	private FriendsViewModel Vm()
	{
		var vm = new FriendsViewModel(new SocialStore(Path.Combine(_dir, "s.json"), b => b, b => b));
		vm.Load();
		return vm;
	}

	private string Pack(string note = "Try this") =>
		SuggestionPack.Create([new PackTitle(PackTitle.Show, "Severance", 2022, Tmdb: "95396")], note, Now).Encode(_sam);

	[Fact]
	public void StartsEmpty_WithPlainWords_AndYourOwnCode()
	{
		var vm = Vm();
		Assert.StartsWith("NXF1-", vm.MyCode);
		Assert.False(vm.HasFriends);
		Assert.False(vm.HasSuggestions);
		Assert.Equal("Add a friend first, then paste what they send you.", vm.SuggestionsEmpty);
	}

	[Fact]
	public void Paste_AddsAFriend_ThenReadsTheirSuggestion_AndSaysWhatHappened()
	{
		var vm = Vm();
		vm.PasteCommand.Execute(_sam.Me.ToCode());
		Assert.Equal("Added Sam.", vm.Notice);
		Assert.Equal(["Sam"], vm.Friends.Select(f => f.Name));
		Assert.Equal("Nothing from friends yet. Paste what they send you.", vm.SuggestionsEmpty);

		vm.PasteCommand.Execute("  " + Pack() + "\n");
		Assert.Equal("Got 1 title from Sam.", vm.Notice);
		var row = Assert.Single(vm.Suggestions);
		Assert.Equal(("From Sam", "Try this", "Severance (2022)", true), (row.Heading, row.Note, row.TitlesText, row.IsNew));
		Assert.Equal("From Sam: Try this. Severance (2022)", row.ToString());
		Assert.Equal("Dismiss the suggestion from Sam", row.DismissName);
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("hello there")]
	[InlineData("NXF1-oops")]
	[InlineData("NXP1.abc.def")]
	public void Paste_OfNonsense_ChangesNothing_AndSaysSo(string text)
	{
		var vm = Vm();
		vm.PasteCommand.Execute(text);
		Assert.False(string.IsNullOrEmpty(vm.Notice));
		Assert.Empty(vm.Friends);
		Assert.Empty(vm.Suggestions);
	}

	[Fact]
	public void Paste_OfYourOwnCode_OrAStrangersSuggestion_IsRefusedWithAWayForward()
	{
		var vm = Vm();
		vm.PasteCommand.Execute(vm.MyCode);
		Assert.Equal("That's your own code. Send it to a friend instead.", vm.Notice);
		Assert.Empty(vm.Friends);
		vm.PasteCommand.Execute(Pack());
		Assert.Contains("Add their friend code first", vm.Notice);
		Assert.Empty(vm.Suggestions);
	}

	[Fact]
	public void Dismiss_HasAnUndo_ThatGoesAfterAnotherAction_AndLeaving()
	{
		var vm = Vm();
		vm.PasteCommand.Execute(_sam.Me.ToCode());
		vm.PasteCommand.Execute(Pack());
		var id = vm.Suggestions[0].PackId;
		vm.DismissCommand.Execute(id);
		Assert.Empty(vm.Suggestions);
		Assert.True(vm.HasUndo);
		vm.UndoDismissCommand.Execute(null);
		Assert.Single(vm.Suggestions);
		Assert.False(vm.HasUndo);

		vm.DismissCommand.Execute(id);
		vm.Leave();
		Assert.False(vm.HasUndo);
		vm.UndoDismissCommand.Execute(null); // nothing to undo: nothing comes back
		Assert.Empty(vm.Suggestions);
	}

	[Fact]
	public void Leaving_MarksSeen_AndRemovingAFriend_RemovesTheirSuggestions_AndSurvivesARestart()
	{
		var vm = Vm();
		vm.PasteCommand.Execute(_sam.Me.ToCode());
		vm.PasteCommand.Execute(Pack());
		vm.Leave();
		var again = Vm();
		Assert.False(again.Suggestions[0].IsNew);
		Assert.Single(again.Friends);
		again.RemoveFriendCommand.Execute(again.Friends[0].Id);
		Assert.Empty(again.Friends);
		Assert.Empty(again.Suggestions);
		Assert.Equal("Remove Sam", new FriendRow("x", "Sam").RemoveName);
	}

	[Fact]
	public void Rename_ChangesTheCode_KeepsTheId_AndRefusesEmpty()
	{
		var vm = Vm();
		var before = vm.MyCode;
		vm.SaveNameCommand.Execute("   ");
		Assert.Equal("Type a name your friends know you by.", vm.Notice);
		Assert.Equal(before, vm.MyCode);
		vm.SaveNameCommand.Execute("Jo");
		Assert.NotEqual(before, vm.MyCode);
		Assert.Equal("Jo", Friend.TryParse(vm.MyCode)!.Name);
		Assert.Equal(Friend.TryParse(before)!.Id, Friend.TryParse(vm.MyCode)!.Id);
	}
}
