using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, m4): an Undo pressed after a profile switch ran as the new profile (the window's watchlist notice had no
/// sign-in guard; Home's removal and hide have one). Each offer carries the server and user it was made as (<see cref="UndoOffer.SignedInAs"/>),
/// and its Undo runs only as them (<see cref="UndoOffer.UndoAs"/>); the window also closes its notice at a sign-in. Sets
/// <see cref="Watchlists.App"/> and listens to <see cref="ItemUserData.UndoOffered"/> (statics): run alone.
/// </summary>
[Collection(WatchlistsSerial.Name)]
public sealed class UndoOfferSignInTests : IDisposable
{
	private readonly Mock<IJellyfinClient> _client = new();
	private Guid _user = Guid.NewGuid();
	private readonly Watchlist _list = new();

	public UndoOfferSignInTests()
	{
		_client.SetupGet(x => x.BaseUrl).Returns("http://127.0.0.1:8290");
		_client.SetupGet(x => x.UserId).Returns(() => _user);
		Watchlists.App = _client.Object;
	}

	public void Dispose() => Watchlists.App = null;

	// a watchlist, as far as these tests go: every write taken, and counted
	private sealed class Watchlist : IWatchlist
	{
		public List<(Guid Item, bool On)> Writes { get; } = [];

		public bool? OnWatchlist(Guid? itemId) => null;

		public long? AddedOrder(Guid itemId) => null;

		public Task<IReadOnlyList<BaseItemDto>?> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BaseItemDto>?>([]);

		public Task<WatchlistPart?> ReadNewestAsync(int count, CancellationToken cancellationToken = default) =>
			Task.FromResult<WatchlistPart?>(new WatchlistPart([], Whole: true));

		public Task<IReadOnlyList<WatchlistTitle>?> ReadTitlesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<WatchlistTitle>?>([]);

		public Task<WatchlistTitleRules?> TitleRulesAsync(bool fresh = false, CancellationToken cancellationToken = default) =>
			Task.FromResult<WatchlistTitleRules?>(new WatchlistTitleRules(true, false));

		public Task<bool> SetAsync(BaseItemDto item, bool onWatchlist, CancellationToken cancellationToken = default)
		{
			Writes.Add((item.Id!.Value, onWatchlist));
			return Task.FromResult(true);
		}

		public Task<WatchlistTitleAnswer?> SetTitleAsync(ListedKind kind, long tmdbId, bool onWatchlist, CancellationToken cancellationToken = default) =>
			Task.FromResult<WatchlistTitleAnswer?>(new WatchlistTitleAnswer(kind, tmdbId, null));
	}

	private static BaseItemDto Heat() => new() { Id = Guid.NewGuid(), Name = "Heat", Type = BaseItemDto_Type.Movie, ProductionYear = 1995 };

	private async Task<UndoOffer> Removed(BaseItemDto film)
	{
		UndoOffer? offered = null;
		void Offered(object? sender, UndoOffer offer) => offered = offer;
		ItemUserData.UndoOffered += Offered;
		try
		{
			Assert.True(await WatchlistActions.SetAsync(_list, film, onWatchlist: false));
		}
		finally
		{
			ItemUserData.UndoOffered -= Offered;
		}

		return offered ?? throw new Xunit.Sdk.XunitException("no Undo offered");
	}

	[Fact]
	public async Task AWatchlistUndo_AfterAProfileSwitch_SendsNothing()
	{
		var film = Heat();
		var offer = await Removed(film);
		Assert.Single(_list.Writes);

		_user = Guid.NewGuid(); // the profile switched while the notice showed

		Assert.Null(await offer.UndoAs(_client.Object)); // refused: nothing undone as the new profile
		Assert.Equal([(film.Id!.Value, false)], _list.Writes); // nothing sent
	}

	[Fact]
	public async Task AWatchlistUndo_AsTheSameProfile_PutsItBack()
	{
		var film = Heat();
		var offer = await Removed(film);

		Assert.True(await offer.UndoAs(_client.Object));
		Assert.Equal([(film.Id!.Value, false), (film.Id!.Value, true)], _list.Writes);
	}

	[Fact]
	public async Task AnUndo_OnAnotherServer_SendsNothing_AndAnOfferTiedToNoSignIn_RunsAsBefore()
	{
		var offer = await Removed(Heat());
		var elsewhere = new Mock<IJellyfinClient>();
		elsewhere.SetupGet(x => x.BaseUrl).Returns("http://10.0.0.5:8096");
		elsewhere.SetupGet(x => x.UserId).Returns(_user);
		Assert.Null(await offer.UndoAs(elsewhere.Object));
		Assert.Single(_list.Writes);

		var ran = 0;
		var untied = new UndoOffer("Marked 3 episodes of Season 1 of Lost as watched.", () => { ran++; return Task.FromResult(true); });
		Assert.True(await untied.UndoAs(elsewhere.Object));
		Assert.Equal(1, ran);
	}
}
