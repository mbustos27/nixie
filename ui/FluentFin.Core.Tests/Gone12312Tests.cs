using System.Net;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.12 (the 1.23.11 review's Minor 3, the rest of it): a film's, a show's, a library's and a playlist's page say the server
/// "doesn't have it any more" only by the answer to their own request, as a season's, an episode's and a collection's do since 1.23.11.
/// A show asks for its seasons beside itself: their 404 made it say so while the show itself was refused, or the server was busy; and a
/// proxy's 404 page, for a server that is down, read as gone on all four.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class Gone12312Tests
{
	private const string Json = "application/json";
	private const string Page = "text/html";

	static Gone12312Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private static bool SaysGone(LoadState state) => state.Message.Contains("doesn't have it any more", StringComparison.Ordinal);

	private static GlobalCommands Commands(IJellyfinClient client) =>
		new(Mock.Of<INavigationServiceCore>(), client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>());

	// the server's answer noted in the load's trace as AnswerWatch notes it (null: no answer); the client then gives null
	private static Task<T?> Answer<T>(int? status, string type) where T : class
	{
		if (status is { } code)
		{
			AnswerTrace.Current?.Answered((HttpStatusCode)code, type);
		}
		else
		{
			AnswerTrace.Current?.NoAnswer();
		}

		return Task.FromResult<T?>(null);
	}

	public static TheoryData<int?, string, bool> OwnAnswers => new()
	{
		{ 404, Json, true },
		{ 410, Json, true },
		{ 403, Json, false }, // refused
		{ 429, Json, false }, // told to wait
		{ 401, Json, false }, // the sign-in
		{ 404, Page, false }, // a proxy's page answering for a server that is down
		{ null, "", false }, // no answer
	};

	[Theory]
	[MemberData(nameof(OwnAnswers))]
	public async Task AShow_IsSaidGone_OnlyByItsOwnAnswer_WhateverItsSeasonsWereAnswered(int? own, string type, bool gone)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(() => Answer<BaseItemDto>(own, type));
		client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).Returns(() => Answer<BaseItemDtoQueryResult>(404, Json));
		client.Setup(x => x.GetSimilarItems(It.IsAny<BaseItemDto>())).Returns(() => Answer<BaseItemDtoQueryResult>(404, Json));
		var vm = new SeriesViewModel(client.Object);
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series, Name = "Copper and Glass" });

		Assert.Equal((LoadStatus.Failed, "Couldn't load this series", gone), (vm.State.Status, vm.State.Title, SaysGone(vm.State)));
		await vm.OnNavigatedFrom();
	}

	[Fact]
	public async Task AShowThatIsGone_IsSaidGone_ThoughItsSeasonsWereRefused()
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(() => Answer<BaseItemDto>(404, Json));
		client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).Returns(() => Answer<BaseItemDtoQueryResult>(500, Json));
		var vm = new SeriesViewModel(client.Object);
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series, Name = "Copper and Glass" });

		Assert.True(SaysGone(vm.State), vm.State.Message);
		await vm.OnNavigatedFrom();
	}

	[Theory]
	[MemberData(nameof(OwnAnswers))]
	public async Task AFilm_IsSaidGone_OnlyByItsOwnAnswer(int? own, string type, bool gone)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(() => Answer<BaseItemDto>(own, type));
		var vm = new MovieViewModel(client.Object, Commands(client.Object));
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie, Name = "Copper and Glass" });

		Assert.Equal((LoadStatus.Failed, "Couldn't load this movie", gone), (vm.State.Status, vm.State.Title, SaysGone(vm.State)));
	}

	[Theory]
	[MemberData(nameof(OwnAnswers))]
	public async Task ALibraryOpenedByItsId_IsSaidGone_OnlyByItsOwnAnswer(int? own, string type, bool gone)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(() => Answer<BaseItemDto>(own, type));
		var vm = new LibraryViewModel(client.Object);
		await vm.OnNavigatedTo(Guid.NewGuid());

		Assert.Equal((LoadStatus.Failed, "Couldn't load this library", gone), (vm.State.Status, vm.State.Title, SaysGone(vm.State)));
		await vm.OnNavigatedFrom();
	}

	[Theory]
	[MemberData(nameof(OwnAnswers))]
	public async Task ALibrarysOrAPlaylistsTitles_AreSaidGone_OnlyByTheirOwnAnswer(int? own, string type, bool gone)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns(() => Answer<BaseItemDtoQueryResult>(own, type));
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<LibraryOrder>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns(() => Answer<BaseItemDtoQueryResult>(own, type));
		client.Setup(x => x.GetPlaylistItems(It.IsAny<Guid>())).Returns(() => Answer<BaseItemDtoQueryResult>(own, type));

		var library = new LibraryViewModel(client.Object);
		await library.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies, Name = "Movies" });
		var playlist = new LibraryViewModel(client.Object);
		await playlist.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Playlist, Name = "Copper and Glass" });

		Assert.Equal((LoadStatus.Failed, "Couldn't load this library", gone), (library.State.Status, library.State.Title, SaysGone(library.State)));
		Assert.Equal((LoadStatus.Failed, "Couldn't load this playlist", gone), (playlist.State.Status, playlist.State.Title, SaysGone(playlist.State)));
		await library.OnNavigatedFrom();
		await playlist.OnNavigatedFrom();
	}

	[Fact]
	public void AProxysNotFoundPage_IsNotTheServerSayingItHasntIt_WithNoRequestMarkedEither()
	{
		var trace = AnswerTrace.Begin();
		trace.Answered(HttpStatusCode.NotFound, Page);
		Assert.Equal((false, false, true), (trace.NotOnServer, trace.OwnGone, trace.Refused)); // (Refused: a toggle's words, as before)
	}
}
