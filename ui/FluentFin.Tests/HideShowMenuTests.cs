using FluentFin.Converters;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using FluentFin.Themes.DriveIn.Controls;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12 (silo, B8; the review's Minor 4: what the menu does, not its source text): a card's menu (JellyfinFlyoutConverter) asks the
/// Home its card is on whether it can hide its show, offers "Hide show from Continue watching and Next up" with its help text only then, and
/// choosing it hides the show through that Home, once. DriveIn's sign keeps the entry with the keyboard when the board gets shorter. The
/// tooltip and Narrator's help text on the menu item itself are the basics gate's (silo112-hide, in the four themes). Uses SessionInfo (static):
/// runs alone.
/// </summary>
[Collection(Mpv.AloneCollection.Name)]
public sealed class HideShowMenuTests : IDisposable
{
	private readonly UserDto? _signedIn = SessionInfo.CurrentUser;

	public HideShowMenuTests() => SessionInfo.CurrentUser = new UserDto { Id = Guid.NewGuid(), Name = "viewer", Policy = new UserPolicy { IsAdministrator = false } };

	public void Dispose() => SessionInfo.CurrentUser = _signedIn!;

	// a Home, as far as the menu goes: on screen or not, able to hide the card's show or not, and what it was asked to hide
	private sealed class Home(bool shown, bool can) : IHomeHideRow
	{
		public bool IsShown { get; set; } = shown;

		public bool Can { get; set; } = can;

		public List<BaseItemDto> Hidden { get; } = [];

		public bool CanHideShow(BaseItemDto? dto) => Can;

		public Task HideShow(BaseItemDto dto)
		{
			Hidden.Add(dto);
			return Task.CompletedTask;
		}
	}

	private static BaseItemDto Episode() =>
		new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeriesId = Guid.NewGuid(), SeriesName = "Severance", Name = "Half Loop", UserData = new() };

	private static ItemMenuEntry? HideEntry(BaseItemDto dto, bool includePlay = true) =>
		JellyfinFlyoutConverter.Groups(dto, includePlay).SelectMany(x => x).FirstOrDefault(x => x.Command == ItemMenuCommand.HideShow);

	[Fact]
	public void ACardOnAHomeThatCanHideItsShow_HasTheEntry_InWordsThatSayWhatItDoes()
	{
		var dto = Episode();
		var home = new Home(shown: true, can: true);
		HomeHides.Register(dto, home);

		var entry = HideEntry(dto);

		Assert.NotNull(entry);
		Assert.Equal("Hide show from Continue watching and Next up", entry.Text);
		Assert.Equal("Until you watch an episode of it again. If a watch service is connected with dropped-show sync on, the server may tell it you dropped the show.", entry.Detail);
		GC.KeepAlive(home);
	}

	[Fact]
	public void NoEntry_OffAHomeThatCanHideIt_OrOnAnItemPagesMenu()
	{
		var elsewhere = Episode(); // its card isn't on Home's rows
		Assert.Null(HideEntry(elsewhere));

		var dto = Episode();
		var home = new Home(shown: true, can: false); // a Jellyfin server's Home: no hide
		HomeHides.Register(dto, home);
		Assert.Null(HideEntry(dto));

		home.Can = true;
		home.IsShown = false; // Home left (a menu opened before)
		Assert.Null(HideEntry(dto));

		home.IsShown = true;
		Assert.Null(HideEntry(dto, includePlay: false)); // an item page's More options: not a card on Home
		Assert.NotNull(HideEntry(dto));
		GC.KeepAlive(home);
	}

	[Fact]
	public async Task ChoosingIt_HidesTheShowThroughItsHome_Once_AndNothingOnceHomeIsLeft()
	{
		var dto = Episode();
		var home = new Home(shown: true, can: true);
		HomeHides.Register(dto, home);

		await JellyfinFlyoutConverter.Run(ItemMenuCommand.HideShow, dto);

		Assert.Same(dto, Assert.Single(home.Hidden));

		home.IsShown = false;
		await JellyfinFlyoutConverter.Run(ItemMenuCommand.HideShow, dto);
		Assert.Single(home.Hidden);
	}

	// DriveIn's sign, one entry fewer: the last goes, unless the keyboard is on an entry past the new end: then the entry at the new last place
	// goes and the one with the keyboard takes it (it was made again, and the keyboard, given back to a button no longer there, went to the
	// screen's Resume)
	[Theory]
	[InlineData(4, 3, -1, 3)] // the keyboard isn't on the sign: the last goes
	[InlineData(4, 3, 0, 3)]  // on the first: the last goes (the first, filled again, is the entry that took its place)
	[InlineData(4, 3, 3, 2)]  // on the last, past the new end: the one before it goes
	[InlineData(3, 2, 2, 1)]
	[InlineData(2, 1, 1, 0)]
	[InlineData(1, 0, 0, 0)]  // the board empties: the entry goes
	public void TheSign_KeepsTheEntryWithTheKeyboard_WhenItGetsShorter(int shown, int wanted, int keyboardAt, int gone) =>
		Assert.Equal(gone, ComingUpSign.GoneIndex(shown, wanted, keyboardAt));
}
