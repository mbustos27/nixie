using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests.WhatsNew;

/// <summary>Nixie 1.17 (shuffle): what is in a shuffled queue, and that one show's episodes are kept apart.</summary>
public sealed class ShuffleOrderTests
{
	private static BaseItemDto Film(bool played = false) => new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie, UserData = new() { Played = played } };

	private static List<BaseItemDto> Show(int episodes, bool played = false)
	{
		var series = Guid.NewGuid();
		return [.. Enumerable.Range(1, episodes).Select(x => new BaseItemDto { Id = Guid.NewGuid(), SeriesId = series, IndexNumber = x, Type = BaseItemDto_Type.Episode, UserData = new() { Played = played } })];
	}

	private static Func<int, int> Dice(int seed) => new Random(seed).Next;

	private static Guid? ShowOf(BaseItemDto x) => x.SeriesId ?? x.Id;

	private static int Neighbors(IReadOnlyList<BaseItemDto> order) => order.Zip(order.Skip(1)).Count(x => ShowOf(x.First) == ShowOf(x.Second));

	[Fact]
	public void Nothing_in_is_nothing_out() => Assert.Empty(ShuffleOrder.Of([], Dice(1)));

	[Fact]
	public void Every_title_is_there_once()
	{
		List<BaseItemDto> items = [.. Show(10), Film(), Film()];
		var order = ShuffleOrder.Of([.. items, .. items], Dice(1));
		Assert.Equal(items.Select(x => x.Id).Order(), order.Select(x => x.Id).Order());
	}

	[Fact]
	public void Watched_titles_are_left_out_until_all_are_watched()
	{
		var open = Film();
		Assert.Equal([open], ShuffleOrder.Of([Film(true), open, Film(true)], Dice(1)));
		Assert.Equal(3, ShuffleOrder.Of(Show(3, played: true), Dice(1)).Count);
	}

	[Fact]
	public void A_title_with_no_user_data_counts_as_not_watched() =>
		Assert.Single(ShuffleOrder.Of([new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie }, Film(true)], Dice(1)));

	[Theory]
	[InlineData(BaseItemDto_Type.Series)]
	[InlineData(BaseItemDto_Type.Season)]
	[InlineData(BaseItemDto_Type.BoxSet)]
	[InlineData(BaseItemDto_Type.Folder)]
	public void What_a_queue_cannot_hold_is_left_out(BaseItemDto_Type type) =>
		Assert.Empty(ShuffleOrder.Of([new BaseItemDto { Id = Guid.NewGuid(), Type = type }, new BaseItemDto { Type = BaseItemDto_Type.Movie }], Dice(1)));

	[Fact]
	public void One_show_alone_still_plays_whole_and_out_of_order()
	{
		var show = Show(24);
		var order = ShuffleOrder.Of(show, Dice(1));
		Assert.Equal(24, order.Count);
		Assert.NotEqual(show, order);
	}

	// the biggest show is exactly the most that can still be kept apart in the first two
	[Theory]
	[InlineData(6, 5, 0)]
	[InlineData(10, 3, 6)]
	[InlineData(4, 4, 4)]
	[InlineData(13, 24, 2)]
	public void Two_episodes_of_a_show_never_follow_each_other_when_they_need_not(int first, int second, int films)
	{
		for (var seed = 0; seed < 300; seed++)
		{
			List<BaseItemDto> items = [.. Show(first), .. Show(second), .. Enumerable.Range(0, films).Select(_ => Film())];
			var biggest = Math.Max(first, second);
			var unavoidable = Math.Max(0, biggest - (items.Count - biggest) - 1);
			Assert.Equal(unavoidable, Neighbors(ShuffleOrder.Of(items, Dice(seed))));
		}
	}

	[Fact]
	public void Many_shows_of_all_sizes_are_kept_apart()
	{
		for (var seed = 0; seed < 300; seed++)
		{
			var dice = new Random(seed);
			var sizes = Enumerable.Range(0, dice.Next(2, 9)).Select(_ => dice.Next(1, 12)).ToList();
			var total = sizes.Sum();
			var order = ShuffleOrder.Of(sizes.SelectMany(x => Show(x)), dice.Next);
			Assert.Equal(total, order.Count);
			Assert.Equal(Math.Max(0, (2 * sizes.Max()) - total - 1), Neighbors(order));
		}
	}

	[Fact]
	public void The_title_playing_is_left_out_and_its_show_does_not_come_next()
	{
		for (var seed = 0; seed < 100; seed++)
		{
			var show = Show(5);
			var order = ShuffleOrder.Of([.. show, .. Show(5)], Dice(seed), playing: show[0]);
			Assert.Equal(9, order.Count);
			Assert.DoesNotContain(show[0], order);
			Assert.NotEqual(show[0].SeriesId, order[0].SeriesId);
		}
	}

	[Theory]
	[InlineData(5, 5)]
	[InlineData(0, 0)]
	[InlineData(100, 20)]
	public void The_queue_is_no_longer_than_asked(int most, int expected) => Assert.Equal(expected, ShuffleOrder.Of(Show(20), Dice(1), most).Count);

	[Fact]
	public void The_first_place_is_fair()
	{
		var films = Enumerable.Range(0, 5).Select(_ => Film()).ToList();
		var dice = Dice(7);
		var firsts = Enumerable.Range(0, 5000).Select(_ => ShuffleOrder.Of(films, dice)[0].Id).CountBy(x => x).ToList();
		Assert.Equal(5, firsts.Count);
		Assert.All(firsts, x => Assert.InRange(x.Value, 850, 1150)); // 1,000 each, give or take five standard deviations
	}

	[Fact]
	public async Task Dice_that_throw_out_of_range_and_10000_titles_are_fine()
	{
		Assert.Equal(3, ShuffleOrder.Of(Show(3), _ => 99).Count);
		Assert.Equal(3, ShuffleOrder.Of(Show(3), _ => -1).Count);
		List<BaseItemDto> items = [.. Show(4000), .. Enumerable.Range(0, 6000).Select(_ => Film())];
		var order = await Task.Run(() => ShuffleOrder.Of(items, Dice(1))).WaitAsync(TimeSpan.FromSeconds(20));
		Assert.Equal((10_000, 0), (order.Count, Neighbors(order)));
	}
}
