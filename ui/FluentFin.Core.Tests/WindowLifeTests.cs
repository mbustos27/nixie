using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.26.1: closing: nothing that shows an item is told of it once the window is gone, whatever it comes from.</summary>
public sealed class WindowLifeTests
{
	[Fact]
	public async Task OnceTheWindowIsGone_AMark_ItsUndo_AndAPagesRefresh_TellNoCard()
	{
		var item = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie, UserData = new() { Played = false } };
		var client = new Mock<Contracts.Services.IJellyfinClient>();
		var answer = new TaskCompletionSource<UserItemDataDto?>();
		client.Setup(x => x.SetPlayed(item, true)).Returns(answer.Task);
		var told = 0;
		void OnChanged(object? sender, ItemUserDataChangedEventArgs e) => told += e.ItemId == item.Id ? 1 : 0;
		using var window = WindowLife.ForTest();
		ItemUserData.Changed += OnChanged;
		try
		{
			ItemUserData.Publish(item.Id.Value, new());
			Assert.Equal(1, told); // the window is there
			var mark = ItemUserData.SetPlayedAsync(client.Object, item, true);
			window.Gone();
			answer.SetResult(new() { Played = true });
			Assert.True(await mark); // the server took it all the same
			ItemUserData.PublishAgain(item.Id.Value, new());
			ItemUserData.PublishStartOver(item.Id.Value, new(), Services.StartOverStep.Undone, mixed: true);
			KeptCards.RefreshItem(item, new() { Id = item.Id, UserData = new() { Played = false } });
		}
		finally
		{
			ItemUserData.Changed -= OnChanged;
		}

		Assert.Equal(1, told);
	}

	[Fact]
	public async Task OnceTheWindowIsGone_APagesLoadEndsUnseen()
	{
		using var window = WindowLife.ForTest();
		var state = new LoadState();
		var answer = new TaskCompletionSource<LoadOutcome>();
		var load = state.RunAsync(() => answer.Task);
		var changes = 0;
		state.PropertyChanged += (_, _) => changes++;
		window.Gone();
		answer.SetResult(LoadOutcome.Loaded);
		await load;
		Assert.Equal((0, LoadStatus.Loading), (changes, state.Status));
		Assert.False(await state.RefreshBehindAsync(newest => Task.FromResult(newest() ? LoadOutcome.Loaded : LoadOutcome.Failed("", ""))));
	}

	public static TheoryData<BaseItemDto_Type> Pages => [BaseItemDto_Type.Movie, BaseItemDto_Type.Episode, BaseItemDto_Type.Season, BaseItemDto_Type.Series];

	[Theory]
	[MemberData(nameof(Pages))]
	public async Task OnceTheWindowIsGone_AnItemPagesFirstLoad_TellsThePageNothing(BaseItemDto_Type type)
	{
		using var window = WindowLife.ForTest();
		var item = new BaseItemDto { Id = Guid.NewGuid(), Type = type, Name = "One", SeriesId = Guid.NewGuid(), SeasonId = Guid.NewGuid() };
		var client = new Mock<Contracts.Services.IJellyfinClient>();
		var open = new TaskCompletionSource();
		async Task<T> Late<T>(T answer)
		{
			await open.Task;
			return answer;
		}

		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(() => Late<BaseItemDto?>(item));
		client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>())).Returns(() => Late<BaseItemDtoQueryResult?>(new() { Items = [item] }));
		client.Setup(x => x.GetSeriesEpisodes(It.IsAny<Guid>())).Returns(() => Late<BaseItemDtoQueryResult?>(new() { Items = [item] }));
		client.Setup(x => x.GetSimilarItems(It.IsAny<BaseItemDto>())).Returns(() => Late<BaseItemDtoQueryResult?>(new() { Items = [item] }));
		PageObject page = type switch
		{
			BaseItemDto_Type.Movie => new MovieViewModel(client.Object, null!),
			BaseItemDto_Type.Episode => new EpisodeViewModel(client.Object, null!),
			BaseItemDto_Type.Season => new SeasonViewModel(client.Object),
			_ => new SeriesViewModel(client.Object),
		};
		var load = ((FluentFin.Contracts.ViewModels.INavigationAware)page).OnNavigatedTo(new BaseItemDto { Id = item.Id, Type = type, SeriesId = item.SeriesId });
		List<string?> told = [];
		page.PropertyChanged += (_, e) => told.Add(e.PropertyName);
		window.Gone();
		open.SetResult();
		await load.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Empty(told);
		client.Verify(x => x.GetItem(item.Id.Value), Times.AtLeastOnce);
	}

	[Fact]
	public async Task AWindowGoneInOneTest_IsThereInTheOthers()
	{
		var gone = new TaskCompletionSource();
		var beside = Task.Run(async () =>
		{
			await gone.Task;
			return WindowLife.IsGone;
		});
		await Task.Run(async () =>
		{
			using var window = WindowLife.ForTest();
			window.Gone();
			Assert.True(WindowLife.IsGone);
			Assert.True(await Task.Run(() => WindowLife.IsGone));
			gone.SetResult();
			await beside;
		});
		Assert.False(await beside);
		Assert.False(WindowLife.IsGone);
	}
}
