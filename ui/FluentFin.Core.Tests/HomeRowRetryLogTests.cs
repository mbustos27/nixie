using System.Reactive.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the review of wip/1122-small, Minor 4): a "New in" row that failed, and its Try again, are logged by their place and
/// their library's kind, never the library's name (rule 10: "New in" and a library's name was written twice). Serial with the other
/// tests that set Made by Nixie's static log.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class HomeRowRetryLogTests : IDisposable
{
	static HomeRowRetryLogTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-home-retry-log-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		if (Directory.Exists(_folder))
		{
			TestFolder.Delete(_folder); // a save may still be writing behind a test that ended
		}
	}

	[Fact]
	public async Task AFailedRow_AndItsTryAgain_AreLoggedByPlaceAndKind_NeverByName()
	{
		var name = "Private library " + Guid.NewGuid().ToString("N")[..8];
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Films", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		var named = new BaseItemDto { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows };
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example");
		client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000003"));
		client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		client.Setup(x => x.GetUserViews()).ReturnsAsync([movies, named]);
		client.Setup(x => x.GetLatestItems(It.Is<BaseItemDto>(v => v.Id == movies.Id))).ReturnsAsync([new BaseItemDto { Id = Guid.NewGuid(), Name = "Film 1", Type = BaseItemDto_Type.Movie }]);
		client.Setup(x => x.GetLatestItems(It.Is<BaseItemDto>(v => v.Id == named.Id))).ReturnsAsync((List<BaseItemDto>?)null);

		var log = new CoreListLogger<HomeRowRetryLogTests>();
		SmartCollectionCatalog.Log = log;
		try
		{
			using var cache = new HomeCache(_folder, Observable.Never<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);
			var home = new HomeViewModel(client.Object, Observable.Never<IOutboundWebSocketMessage>(),
				new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()), cache);
			await home.OnNavigatedTo(null!);
			var row = Assert.Single(home.RecentItems, x => x.IsFailed);
			await row.TryAgainCommand.ExecuteAsync(null);

			var said = log.Entries.Select(x => x.Message).Where(x => x.StartsWith("Home: ", StringComparison.Ordinal)).ToList();
			Assert.Equal(
				[
					"Home: \"New in\" row 2 of 2 (Tvshows) couldn't be read: its line with Try again shows",  // the load
					"Home: \"New in\" row 2 of 2 (Tvshows) couldn't be read: its line with Try again shows",  // Try again, failed again
				],
				said.Where(x => x.Contains("couldn't be read: its line", StringComparison.Ordinal)));
			Assert.Single(said, x => x.StartsWith("Home: \"New in\" row 2 of 2 (Tvshows) asked again in ", StringComparison.Ordinal) && x.EndsWith(": still couldn't be read", StringComparison.Ordinal));
			Assert.DoesNotContain(log.Entries, x => x.Message.Contains(name, StringComparison.Ordinal) || x.Message.Contains("New in Private", StringComparison.Ordinal));
		}
		finally
		{
			SmartCollectionCatalog.Log = MadeByNixieLog.Instance;
		}
	}
}
