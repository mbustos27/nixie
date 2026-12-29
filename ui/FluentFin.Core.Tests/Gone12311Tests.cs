using System.Net;
using FluentFin.Core.Contracts.Services;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.11 (1.23.10's known issue: "A season, episode or collection that is gone is said to have been refused"): a page whose
/// server answered that it hasn't the season, the episode or the collection (404, 410) says it is gone, with the way on ("Go back to
/// pick another"), as a library or a playlist does since 1.23.10. Any other answer keeps its own words.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class Gone12311Tests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-12311-gone-" + Guid.NewGuid().ToString("N"));

	static Gone12311Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public void Dispose() => TestFolder.Delete(_folder);

	private static string Server => LoadMessages.ServerName() is var name && name == "the server" ? "The server" : name;

	private static string Gone => $"{Server} doesn't have it any more. Go back to pick another.";

	private static string Refused => $"{Server} refused the request. Select Try again; if it keeps happening, its owner may need to know.";

	private static GlobalCommands Commands(IJellyfinClient client) =>
		new(Mock.Of<INavigationServiceCore>(), client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>());

	// ---- Silo first: the real client over a test-only Silo that has neither the season nor the episode --------------------------------

	private SiloClient Silo()
	{
		var fake = new FakeSiloCatalog();
		fake.Route("/api/v2/user/libraries", "user-libraries").Route("/api/v2/catalog/search/capabilities", "search-capabilities");
		var client = new SiloClient();
		client.BeginCatalog(fake.Read, SiloBudget.Fresh(), new SiloIds(_folder, "qa-server"), usePictures: false);
		return client;
	}

	[Fact]
	public async Task ASeasonSiloNoLongerHas_SaysItIsGone_NotRefused()
	{
		var client = Silo();
		try
		{
			var season = new BaseItemDto
			{
				Id = SiloIds.Compat(SiloIdKind.Season, "season-tvdb-73587-1"),
				SeriesId = SiloIds.Compat(SiloIdKind.Item, "series-tvdb-73587"),
				Type = BaseItemDto_Type.Season,
				Name = "Season 1",
			};
			var vm = new SeasonViewModel(client);
			await vm.OnNavigatedTo(season);

			Assert.Equal((LoadStatus.Failed, "Couldn't load this season", Gone), (vm.State.Status, vm.State.Title, vm.State.Message));
			await vm.OnNavigatedFrom();
		}
		finally
		{
			client.EndCatalog();
		}
	}

	[Fact]
	public async Task AnEpisodeSiloNoLongerHas_SaysItIsGone_NotRefused()
	{
		var client = Silo();
		try
		{
			var episode = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Item, "episode-tvdb-73587-1-1"), Type = BaseItemDto_Type.Episode, Name = "Episode 1" };
			var vm = new EpisodeViewModel(client, Commands(client));
			await vm.OnNavigatedTo(episode);

			Assert.Equal((LoadStatus.Failed, "Couldn't load this episode", Gone), (vm.State.Status, vm.State.Title, vm.State.Message));
		}
		finally
		{
			client.EndCatalog();
		}
	}

	// ---- every server: what the page says follows what the server answered ------------------------------------------------------------

	public static TheoryData<int?, bool> Answers => new()
	{
		{ 404, true },
		{ 410, true },
		{ 403, false },
		{ null, false }, // no answer: this PC's connection, as ever
	};

	// a client whose reads answer nothing, with the server's answer noted in the load's trace as AnswerWatch notes it
	private static Mock<IJellyfinClient> Answering(int? status)
	{
		void Note()
		{
			if (status is { } code)
			{
				AnswerTrace.Current?.Answered((HttpStatusCode)code, "application/json");
			}
			else
			{
				AnswerTrace.Current?.NoAnswer();
			}
		}

		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(() =>
		{
			Note();
			return Task.FromResult<BaseItemDto?>(null);
		});
		client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).Returns(() =>
		{
			Note();
			return Task.FromResult<BaseItemDtoQueryResult?>(null);
		});
		return client;
	}

	private static void AssertWords(LoadState state, string what, int? status, bool gone)
	{
		Assert.Equal((LoadStatus.Failed, $"Couldn't load {what}"), (state.Status, state.Title));
		Assert.Equal(gone, state.Message == Gone);
		Assert.Equal(status == 403, state.Message == Refused);
		Assert.Equal(status is null, state.Message.Contains("connection", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain("your server", state.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Theory]
	[MemberData(nameof(Answers))]
	public async Task ASeasonPage_SaysGoneOnlyWhenTheServerHasItNoMore(int? status, bool gone)
	{
		var client = Answering(status);
		var vm = new SeasonViewModel(client.Object);
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), SeriesId = Guid.NewGuid(), Type = BaseItemDto_Type.Season, Name = "Season 1" });

		AssertWords(vm.State, "this season", status, gone);
		await vm.OnNavigatedFrom();
	}

	[Theory]
	[MemberData(nameof(Answers))]
	public async Task AnEpisodePage_SaysGoneOnlyWhenTheServerHasItNoMore(int? status, bool gone)
	{
		var client = Answering(status);
		var vm = new EpisodeViewModel(client.Object, Commands(client.Object));
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, Name = "Episode 1" });

		AssertWords(vm.State, "this episode", status, gone);
	}

	[Theory]
	[MemberData(nameof(Answers))]
	public async Task ACollectionOpenedByItsId_SaysGoneOnlyWhenTheServerHasItNoMore(int? status, bool gone)
	{
		var client = Answering(status);
		var vm = new CollectionViewModel(client.Object, Commands(client.Object));
		await vm.OnNavigatedTo(Guid.NewGuid()); // (a link, a pin: nothing known of it but its id)

		AssertWords(vm.State, "this collection", status, gone);
		await vm.OnNavigatedFrom();
	}

	[Theory]
	[InlineData(BaseItemDto_Type.BoxSet, "this collection")]
	[InlineData(BaseItemDto_Type.Playlist, "this playlist")]
	public async Task ACollectionOrPlaylistOpenedFromItsCard_WhoseTitlesTheServerHasNoMore_SaysGone(BaseItemDto_Type type, string what)
	{
		// the card is still on a kept page; the server has dropped the set since: its own read and its titles' both answer 404
		var client = Answering(404);
		var vm = new CollectionViewModel(client.Object, Commands(client.Object));
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Name = "Copper and Glass", Type = type });

		AssertWords(vm.State, what, 404, gone: true);
		await vm.OnNavigatedFrom();
	}

	// ---- the release review's Minor 3: "gone" only by the answer to the page's own request ----------------------------------------------

	// the page's own item answers one way, what it asks for beside it (the season's episodes, the series' seasons) another
	private static Mock<IJellyfinClient> Mixed(int? own, string ownType, int beside)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(() =>
		{
			if (own is { } code)
			{
				AnswerTrace.Current?.Answered((HttpStatusCode)code, ownType);
			}
			else
			{
				AnswerTrace.Current?.NoAnswer();
			}

			return Task.FromResult<BaseItemDto?>(null);
		});
		client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).Returns(() =>
		{
			AnswerTrace.Current?.Answered((HttpStatusCode)beside, "application/json");
			return Task.FromResult<BaseItemDtoQueryResult?>(null);
		});
		return client;
	}

	public static TheoryData<int?, string, int, bool> MixedAnswers => new()
	{
		{ 403, "application/json", 404, false }, // refused; the list beside it says "not found"
		{ 429, "application/json", 404, false }, // told to wait
		{ 401, "application/json", 404, false }, // the sign-in
		{ null, "", 404, false }, // no answer
		{ 404, "text/html", 404, false }, // a proxy's page answering for a server that is down
		{ 404, "application/json", 403, true }, // gone, whatever the list beside it was answered
		{ 410, "application/json", 200, true },
	};

	[Theory]
	[MemberData(nameof(MixedAnswers))]
	public async Task ASeasonOrEpisode_IsSaidGone_OnlyByTheAnswerToItsOwnRequest(int? own, string ownType, int beside, bool gone)
	{
		var client = Mixed(own, ownType, beside);
		var season = new SeasonViewModel(client.Object);
		await season.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), SeriesId = Guid.NewGuid(), Type = BaseItemDto_Type.Season, Name = "Season 1" });
		var episode = new EpisodeViewModel(client.Object, Commands(client.Object));
		await episode.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), SeasonId = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, Name = "Episode 1" });

		Assert.Equal((LoadStatus.Failed, LoadStatus.Failed), (season.State.Status, episode.State.Status));
		Assert.Equal((gone, gone), (season.State.Message == Gone, episode.State.Message == Gone));
		if (own == 403)
		{
			Assert.Equal((Refused, Refused), (season.State.Message, episode.State.Message));
		}

		await season.OnNavigatedFrom();
	}

	[Fact]
	public async Task ACollectionWhoseOwnReadIsRefused_IsNotSaidGone_ThoughItsListAnswersNotFound()
	{
		var client = Mixed(403, "application/json", 404);
		var vm = new CollectionViewModel(client.Object, Commands(client.Object));
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Name = "Copper and Glass", Type = BaseItemDto_Type.BoxSet });

		Assert.Equal(LoadStatus.Failed, vm.State.Status);
		Assert.NotEqual(Gone, vm.State.Message);
		await vm.OnNavigatedFrom();
	}

	[Fact]
	public async Task AnEpisodeGoneWhileItsPageWasKept_KeepsTheCopyShown_OnBack_WithNoRefusal()
	{
		var id = Guid.NewGuid();
		var episode = new BaseItemDto { Id = id, Type = BaseItemDto_Type.Episode, Name = "Episode 1", RunTimeTicks = TimeSpan.FromMinutes(50).Ticks };
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(id)).ReturnsAsync(episode);
		var vm = new EpisodeViewModel(client.Object, Commands(client.Object));
		await vm.OnNavigatedTo(episode);
		Assert.Equal(LoadStatus.Loaded, vm.State.Status);

		client.Setup(x => x.GetItem(id)).Returns(() =>
		{
			AnswerTrace.Current?.Answered(HttpStatusCode.NotFound, "application/json");
			return Task.FromResult<BaseItemDto?>(null);
		});
		await ((IKeptOnBack)vm).Returned(episode, stale: true);

		// (a guard, the same before 1.23.11: a refresh behind a kept page that fails leaves the copy shown, with no words over it)
		Assert.Equal(LoadStatus.Loaded, vm.State.Status);
		Assert.DoesNotContain("refused", vm.State.Message ?? "", StringComparison.OrdinalIgnoreCase);
	}
}
