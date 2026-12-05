using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 (b) and m2): a hidden show long after its notice is gone. Silo has no read of a profile's
/// dismissals, so this PC keeps each hide Silo took (<see cref="HiddenShows"/>: the show, the server, the profile's user, when, and what the
/// dismissal named); the show's page offers "Show in Continue watching and Next up again", which sends the hide's own DELETE and forgets the
/// note. And a hide Silo refused gives its card back to the keyboard (<see cref="HomeViewModel.CardReturned"/>), as an Undo does.
/// </summary>
public sealed partial class SiloHomeHideTests
{
	private HiddenShows Hidden() => new(Path.Combine(_folder, "HiddenShows"), _client, _cache, _clock);

	private static BaseItemDto ShowOf(BaseItemDto episode) => new() { Id = episode.SeriesId, Type = BaseItemDto_Type.Series, Name = episode.SeriesName };

	private static List<ItemMenuEntry> PageMenu(BaseItemDto dto, bool hidden) =>
		[.. ItemMenu.For(dto, Viewer, includePlay: false, canEditSegments: false, includeToggles: false, hiddenShow: hidden).SelectMany(x => x)];

	private async Task<(HomeViewModel Home, BaseItemDto Episode)> HiddenSeverance()
	{
		var home = await Home();
		var episode = Of(home.NextUpItems, "Severance");
		await home.HideShow(episode);
		return (home, episode);
	}

	// the window's notice's words (a success says so through the same event as a refusal: ItemUserData.Say)
	private static async Task<(T Result, List<string> Said)> Saying<T>(Func<Task<T>> act)
	{
		var said = new List<string>();
		void Said(object? sender, string words) => said.Add(words);
		ItemUserData.Refused += Said;
		try
		{
			return (await act(), said);
		}
		finally
		{
			ItemUserData.Refused -= Said;
		}
	}

	[Fact]
	public async Task AHideSiloTook_IsKeptOnThisPC_AndTheShowsPageOffersToShowItAgain_AfterARestart()
	{
		HiddenShows.App = Hidden();
		try
		{
			var (_, episode) = await HiddenSeverance();

			var note = HiddenShows.App.Of(_client.BaseUrl, _client.UserId, episode.SeriesId!.Value);
			Assert.NotNull(note);
			Assert.Equal((episode.Id!.Value, HomeSurface.NextUp, "Severance", _client.UserId), (note.Episode, note.Surface, note.Show, note.User));
			Assert.Equal(_clock.GetUtcNow(), note.At);

			// Nixie started again: the note is read from this PC
			var again = Hidden();
			var show = ShowOf(episode);
			Assert.True(again.Offers(show));
			var entry = Assert.Single(PageMenu(show, again.Offers(show)), x => x.Command == ItemMenuCommand.ShowHiddenShow);
			Assert.Equal("Show in Continue watching and Next up again", entry.Text);

			// not another show, not the episode, and no entry when it isn't hidden
			Assert.False(again.Offers(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series }));
			Assert.False(again.Offers(episode));
			Assert.DoesNotContain(PageMenu(show, hidden: false), x => x.Command == ItemMenuCommand.ShowHiddenShow);
			Assert.DoesNotContain(PageMenu(episode, hidden: true), x => x.Command == ItemMenuCommand.ShowHiddenShow);
		}
		finally
		{
			HiddenShows.App = null;
		}
	}

	[Fact]
	public async Task ShowAgain_SendsTheHidesOwnDelete_ForgetsTheNote_AndTheShowIsBackOnHome()
	{
		HiddenShows.App = Hidden();
		try
		{
			var (_, episode) = await HiddenSeverance();
			var again = Hidden(); // after a restart: the notice and its Undo are long gone
			var show = ShowOf(episode);

			var (shown, said) = await Saying(() => again.ShowAgainAsync(show));

			Assert.True(shown);
			Assert.Equal([$"PUT /api/v2/home/dismissals/next_up/{Severance}", $"DELETE /api/v2/home/dismissals/next_up/{Severance}"], Writes);
			Assert.Equal(["Severance is no longer hidden from Continue watching and Next up."], said);
			Assert.False(again.Offers(show));
			Assert.False(Hidden().Offers(show)); // forgotten on this PC too

			_clock.Advance(TimeSpan.FromHours(1));
			var home = await Home();
			Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems));
		}
		finally
		{
			HiddenShows.App = null;
		}
	}

	[Fact]
	public async Task TheNotesUndo_ForgetsIt_AndAHideSiloRefused_IsNeverKept()
	{
		HiddenShows.App = Hidden();
		try
		{
			var (home, episode) = await HiddenSeverance();
			Assert.True(HiddenShows.App.Offers(ShowOf(episode)));
			await home.UndoRemoval();
			Assert.False(HiddenShows.App.Offers(ShowOf(episode)));

			_refusePut = new(409, """{"type":"https://siloserver.org/docs/api/v2/problems/conflict","status":409}""");
			var breaking = Of(home.NextUpItems, "Breaking Bad");
			await home.HideShow(breaking);
			Assert.False(HiddenShows.App.Offers(ShowOf(breaking)));
		}
		finally
		{
			HiddenShows.App = null;
		}
	}

	[Fact]
	public async Task ShowAgainSiloRefuses_KeepsTheNote_AndSaysWhy_InThisServersWords()
	{
		HiddenShows.App = Hidden();
		try
		{
			var (_, episode) = await HiddenSeverance();
			_refuseDelete = new(403, """{"type":"https://siloserver.org/docs/api/v2/problems/forbidden","status":403}""");

			var (shown, said) = await Saying(() => HiddenShows.App.ShowAgainAsync(ShowOf(episode)));

			Assert.False(shown);
			Assert.True(HiddenShows.App.Offers(ShowOf(episode))); // still offered: nothing changed on Silo
			var words = Assert.Single(said);
			Assert.StartsWith("Couldn't show Severance in Continue watching and Next up again: ", words);
			Assert.DoesNotContain("Jellyfin", words, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
		}
		finally
		{
			HiddenShows.App = null;
		}
	}

	[Fact]
	public async Task AnotherProfile_IsNeverOffered_AJellyfinServerNever_AndASignOutForgetsTheNotes()
	{
		HiddenShows.App = Hidden();
		var user = _client.UserId;
		try
		{
			var (_, episode) = await HiddenSeverance();
			var show = ShowOf(episode);

			typeof(SiloClient).GetProperty(nameof(SiloClient.UserId))!.SetValue(_client, Guid.NewGuid()); // another profile
			Assert.False(HiddenShows.App.Offers(show));
			typeof(SiloClient).GetProperty(nameof(SiloClient.UserId))!.SetValue(_client, user);
			Assert.True(HiddenShows.App.Offers(show));

			// a Jellyfin sign-in (no dismissals): never, whatever is noted for it
			var jellyfin = new Mock<IJellyfinClient>();
			jellyfin.SetupGet(x => x.BaseUrl).Returns(_client.BaseUrl);
			jellyfin.SetupGet(x => x.UserId).Returns(user);
			Assert.False(new HiddenShows(Path.Combine(_folder, "HiddenShows"), jellyfin.Object, null).Offers(show));

			await _cache.Forget(_client.BaseUrl, user); // this profile signs out: its notes go with its saved Home
			Assert.False(HiddenShows.App.Offers(show));
			Assert.False(Hidden().Offers(show));
		}
		finally
		{
			typeof(SiloClient).GetProperty(nameof(SiloClient.UserId))!.SetValue(_client, user);
			HiddenShows.App = null;
		}
	}

	[Fact]
	public async Task AHideOrRemovalSiloRefused_GivesItsCardBack_ForThePageToFocus_AnUndoLeavesThatToThePage()
	{
		// m2: a slow refused hide left the keyboard on the card that took its place
		var home = await Home();
		var returned = new List<BaseItemViewModel>();
		home.CardReturned += (_, card) => returned.Add(card);

		var severance = home.NextUpItems.Single(x => x.Dto.SeriesName == "Severance");
		await home.HideShow(severance.Dto); // Silo took it
		Assert.Empty(returned);
		await home.UndoRemoval(); // the page's own Undo puts the keyboard on it
		Assert.Empty(returned);

		_refusePut = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");
		await home.HideShow(severance.Dto);
		Assert.Equal([severance], returned);

		_refuseRemoval = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");
		var heat = home.ContinueItems.Single(x => x.Dto.Name == "Heat");
		await home.RemoveFromContinueWatching(heat.Dto);
		Assert.Equal([severance, heat], returned);
		Assert.Contains(heat, home.ContinueItems);
	}
}
