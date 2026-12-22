using System.Collections.Specialized;
using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>1.21.1: Silo as its cards' pictures see it: which are known, how many reads the hour has left, which titles have none to give.</summary>
internal sealed class PicturesOfSilo
{
	public HashSet<Guid> Known { get; } = [];

	public HashSet<Guid> HasNone { get; } = [];

	public List<Guid> Asked { get; } = [];

	public int Left { get; set; } = int.MaxValue;

	/// <summary>Held: a read waits for it.</summary>
	public TaskCompletionSource? Gate { get; set; }

	private readonly HashSet<Guid> _answeredNone = [];
	private readonly Lock _lock = new(); // several rows' readers ask at once: an add to a list with none was lost now and then

	public PicturesOfSilo(Mock<IJellyfinClient> client)
	{
		var pictures = client.As<ISiloCardPictures>();
		pictures.Setup(x => x.LacksPicture(It.IsAny<BaseItemDto>())).Returns((BaseItemDto x) => Unknown(x));
		pictures.Setup(x => x.NoAddress(It.IsAny<BaseItemDto>())).Returns((BaseItemDto x) => Unknown(x));
		pictures.Setup(x => x.ReadPicturesAsync(It.IsAny<IReadOnlyList<BaseItemDto>>(), It.IsAny<CancellationToken>()))
			.Returns(async (IReadOnlyList<BaseItemDto> cards, CancellationToken cancel) =>
			{
				if (Gate is { } gate)
				{
					await gate.Task.WaitAsync(cancel);
				}

				lock (_lock)
				{
					List<Guid> read = [];
					foreach (var id in cards.Select(x => x.Id!.Value).Take(Left))
					{
						Left--;
						Asked.Add(id);
						if (HasNone.Contains(id))
						{
							_answeredNone.Add(id);
							continue;
						}

						Known.Add(id);
						read.Add(id);
					}

					return read;
				}
			});
	}

	private bool Unknown(BaseItemDto card)
	{
		lock (_lock)
		{
			return !Known.Contains(card.Id!.Value) && !_answeredNone.Contains(card.Id.Value);
		}
	}
}

public sealed class Fixes1211Tests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-1211-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly PicturesOfSilo _silo;

	static Fixes1211Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public Fixes1211Tests()
	{
		_client.SetupGet(x => x.BaseUrl).Returns("https://silo.example");
		_client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((IReadOnlyList<Guid> ids, CancellationToken _) => [.. ids.Select(x => Card(x.ToByteArray()[0] + 256 * x.ToByteArray()[1]))]);
		_silo = new PicturesOfSilo(_client);
	}

	public void Dispose() => TestFolder.Delete(_dir);

	private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

	private static BaseItemDto Card(int n) => new()
	{
		Id = Id(n), Name = $"T{n:000}", Type = BaseItemDto_Type.Movie, PremiereDate = DateTimeOffset.Now.Date.AddDays(n % 14),
		ImageTags = new() { AdditionalData = new Dictionary<string, object> { ["Primary"] = "p" } }, UserData = new UserItemDataDto { Played = false },
	};

	private GlobalCommands Commands() => new(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>());

	private static NixieCollection Collection(int titles) =>
		new(new SmartCollection("spotlight:x", SmartCollectionKind.Spotlight, "Spotlight", "why", false, [.. Enumerable.Range(1, titles).Select(Id)]) { InListOrder = true });

	private async Task<CollectionViewModel> Opened(NixieCollection collection)
	{
		var vm = new CollectionViewModel(_client.Object, Commands());
		await vm.OnNavigatedTo(collection);
		await vm.Pictures.Read;
		return vm;
	}

	private static async Task<CollectionViewModel> LeftAndBack(CollectionViewModel vm)
	{
		await vm.OnNavigatedFrom();
		await vm.Returned(null!, stale: false);
		await vm.Pictures.Read;
		return vm;
	}

	// finding 3: the page's own read brings 12 pictures; the rest stayed blank for good

	[Fact]
	public async Task ACollectionsPage_FillsEveryPoster_TopFirst_OnTheSameCards()
	{
		_silo.Known.UnionWith(Enumerable.Range(1, 12).Select(Id)); // what the page's own ask brought
		_silo.Gate = new();
		var vm = new CollectionViewModel(_client.Object, Commands());
		await vm.OnNavigatedTo(Collection(40)); // shown while the rest is read
		var cards = vm.Entries;
		var drawn = new List<string>();
		foreach (var entry in cards)
		{
			var before = entry.Item;
			entry.PropertyChanged += (_, e) => drawn.Add(e.PropertyName == nameof(CollectionEntry.Item) && !ReferenceEquals(before, entry.Item) && entry.Item.Dto == before.Dto ? entry.Item.Dto.Name! : "?");
		}

		_silo.Gate.SetResult();
		await vm.Pictures.Read;

		Assert.Equal(Enumerable.Range(13, 28).Select(Id), _silo.Asked);
		Assert.Equal(Enumerable.Range(13, 28).Select(n => $"T{n:000}"), drawn);
		Assert.Same(cards, vm.Entries); // the grid's cards stay: the focus and the scroll with them
	}

	[Fact]
	public async Task ACollectionOf220_Asks100AVisit_AndTheRestAtTheNextOnes()
	{
		var vm = await Opened(Collection(220));
		Assert.Equal(Enumerable.Range(1, 100).Select(Id), _silo.Asked);

		await LeftAndBack(vm);
		Assert.Equal(200, _silo.Asked.Count);

		await LeftAndBack(vm);
		await LeftAndBack(vm);
		Assert.Equal(Enumerable.Range(1, 220).Select(Id), _silo.Asked); // each once
	}

	[Fact]
	public async Task ACollectionsPageLeft_AsksNothingMore()
	{
		_silo.Gate = new();
		var vm = new CollectionViewModel(_client.Object, Commands());
		await vm.OnNavigatedTo(Collection(40));

		await vm.OnNavigatedFrom();
		await vm.Pictures.Read;
		_silo.Gate.SetResult();

		Assert.Empty(_silo.Asked);
	}

	[Fact]
	public async Task ACollectionPutInAnotherOrder_AsksInThatOrder_AndTheCardsThatShowAgain()
	{
		_silo.Left = 0;
		var vm = await Opened(Collection(30));
		_silo.Left = 12;

		vm.ToggleDirection();
		await vm.Pictures.Read;

		Assert.Equal(Enumerable.Range(19, 12).Reverse().Select(Id), _silo.Asked);
	}

	[Fact]
	public async Task MoreLikeThis_FillsEveryPoster_OnTheSameCards()
	{
		var rest = Enumerable.Range(1, 30).Select(n => BaseItemViewModel.FromDto(Card(n))).ToList();
		var vm = new ItemGridViewModel(_client.Object);
		var drawn = new List<string?>();
		vm.Items.CollectionChanged += (_, e) => Assert.NotEqual(NotifyCollectionChangedAction.Replace, e.Action);
		foreach (var card in rest)
		{
			card.PropertyChanged += (_, e) => drawn.Add(e.PropertyName);
		}

		await vm.OnNavigatedTo(new ItemGridRequest("More like this", []) { Rest = _ => Task.FromResult<IReadOnlyList<BaseItemViewModel>?>(rest) });
		await vm.RestRead;
		await vm.Pictures.Read;

		Assert.Equal(rest.Select(x => x.Dto.Id!.Value), _silo.Asked);
		Assert.Equal(Enumerable.Repeat<string?>(nameof(BaseItemViewModel.Dto), 30), drawn);
	}

	// finding 2: a read the hour or a busy Silo cut short was taken as done

	[Fact]
	public async Task TheHoursReadsUsed_ThePageAsksAgainAtItsNextVisit_AndNeverForATitleWithNoPicture()
	{
		_silo.Left = 5;
		_silo.HasNone.Add(Id(3));
		var vm = await Opened(Collection(20));
		Assert.Equal(5, _silo.Asked.Count);

		_silo.Left = int.MaxValue;
		await LeftAndBack(vm);
		await LeftAndBack(vm);

		Assert.Equal(Enumerable.Range(1, 20).Select(Id), _silo.Asked);
	}

	[Fact]
	public async Task APictureThatCameElsewhere_IsDrawnOnTheBlankCard_WithNoRead()
	{
		_silo.Left = 0;
		var vm = await Opened(Collection(3));
		var before = vm.Entries[1].Item;

		_silo.Known.Add(Id(2)); // its own page was opened meanwhile
		await LeftAndBack(vm);

		Assert.NotSame(before, vm.Entries[1].Item);
		Assert.Empty(_silo.Asked);
	}

	// the review: Back with a refresh behind it read the same titles twice (the page's blank ones, and the refresh's own read of them)
	[Fact]
	public async Task BackWithARefresh_ReadsEachTitleOnce_AndNothingOnceLeftAgain()
	{
		_silo.Left = 0;
		var vm = await Opened(Collection(20));
		_silo.Left = int.MaxValue;
		await vm.OnNavigatedFrom();
		var answer = new TaskCompletionSource();
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
			.Returns(async (IReadOnlyList<Guid> ids, CancellationToken _) =>
			{
				var own = ids.Where(x => !_silo.Known.Contains(x)).Take(12).ToList(); // what the client reads with the page's cards
				await answer.Task;
				lock (_silo)
				{
					_silo.Asked.AddRange(own);
					_silo.Known.UnionWith(own);
				}

				return [.. ids.Select(x => Card(x.ToByteArray()[0]))];
			});

		var back = vm.Returned(null!, stale: true);
		await Task.Delay(100);
		Assert.Empty(_silo.Asked);
		await vm.OnNavigatedFrom(); // left again before the refresh is done: nothing starts behind a page not shown
		var again = vm.Returned(null!, stale: true);
		await vm.OnNavigatedFrom();
		answer.SetResult();
		await Task.WhenAll(back, again);
		await vm.Pictures.Read;
		Assert.Equal(12, _silo.Asked.Distinct().Count());

		_silo.Asked.Clear();
		await vm.Returned(null!, stale: true);
		await vm.Pictures.Read;
		Assert.Equal(Enumerable.Range(13, 8).Select(Id), _silo.Asked); // each once
	}

	[Fact]
	public async Task HomeBackWithARefresh_AsksForItsPosters_OnlyOnceTheRefreshIsDone()
	{
		_client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
		_client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		var clock = new ManualClock();
		var home = new HomeViewModel(_client.Object, _socket, Commands(), new HomeCache(_dir, _socket, new CoreListLogger<HomeCache>(), clock), Mock.Of<ILocalSettingsService>(), clock);
		await home.OnNavigatedTo(null!);
		await home.OnNavigatedFrom();
		home.ExtraItems = [BaseItemViewModel.FromDto(Card(6))];
		var answer = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		_client.Setup(x => x.GetNextUp()).Returns(answer.Task);
		clock.Advance(TimeSpan.FromHours(1)); // the saved page isn't fresh

		var back = home.Returned(null!, stale: true);
		await Task.Delay(100);
		Assert.False(back.IsCompleted);
		Assert.Empty(_silo.Asked);

		answer.SetResult(new BaseItemDtoQueryResult { Items = [] });
		await back;
		await home.ExtraPictures.Read;
		Assert.Equal([Id(6)], _silo.Asked);
		await home.OnNavigatedFrom();
	}

	[Fact]
	public async Task TheCalendar_AsksAgainAtItsNextVisit()
	{
		_client.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example"); // (its films come from the server here; the pictures are Silo's)
		_client.Setup(x => x.GetReleases(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new ReleasesRead([.. Enumerable.Range(1, 6).Select(Card)], Whole: true));
		_silo.Left = 2;
		var vm = new CalendarViewModel(_client.Object, Commands());
		await vm.OnNavigatedTo(null!);
		await vm.Pictures.Read;
		Assert.Equal(2, _silo.Asked.Count);

		_silo.Left = int.MaxValue;
		await vm.OnNavigatedFrom();
		await vm.Returned(null!, stale: false);
		await vm.Pictures.Read;

		Assert.Equal(Enumerable.Range(1, 6).Select(Id).Order(), _silo.Asked.Order());
	}

	[Fact]
	public async Task HomesRows_AskAgainWhenHomeIsShownAgain()
	{
		_client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
		_client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_silo.Left = 0;
		var home = new HomeViewModel(_client.Object, _socket, Commands(), new HomeCache(_dir, _socket, new CoreListLogger<HomeCache>(), new ManualClock()), Mock.Of<ILocalSettingsService>(), new ManualClock());
		await home.OnNavigatedTo(null!);
		var row = new NixieHomeRowViewModel(Collection(4).Collection);
		row.Take(row.Collection, [.. Enumerable.Range(1, 4).Select(Card)]);
		home.NixieRows.Add(row);
		home.NixiePictures.Start();
		home.SuggestedItems = [BaseItemViewModel.FromDto(Card(5))];
		home.SuggestedPictures.Start();
		home.ExtraItems = [BaseItemViewModel.FromDto(Card(6))];
		home.ExtraPictures.Start();
		await home.OnNavigatedFrom();

		_silo.Left = int.MaxValue;
		await home.Returned(null!, stale: false);
		await Task.WhenAll(home.NixiePictures.Read, home.SuggestedPictures.Read, home.ExtraPictures.Read);

		Assert.Equal(Enumerable.Range(1, 6).Select(Id), _silo.Asked.Order());
		await home.OnNavigatedFrom();
	}
}
