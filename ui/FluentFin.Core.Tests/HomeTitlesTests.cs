using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

public class HomeTitlesTests
{
	private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

	private static List<Guid> Ids(params int[] n) => [.. n.Select(Id)];

	[Fact]
	public void A_row_takes_titles_with_a_poster_first_and_a_bare_one_only_to_reach_the_least()
	{
		var bare = new HashSet<Guid>(Ids(1, 2, 3, 4, 5, 6, 7, 8, 9));
		bool Poster(Guid id) => !bare.Contains(id);

		// 9 bare titles, then 6 with posters: the posters lead, in their order, and no bare title follows
		Assert.Equal(Ids(10, 11, 12, 13, 14, 15), HomeTitles.Row(Ids(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15), 15, false, Poster));

		// a franchise or an award keeps its order, bare titles and all
		Assert.Equal(Ids(1, 10, 2), HomeTitles.Row(Ids(1, 10, 2), 15, true, Poster));

		// at most as many as the row holds
		Assert.Equal(Ids(10, 11), HomeTitles.Row(Ids(10, 11, 12), 2, false, Poster));
	}

	[Fact]
	public void WithArtFirst_IsStable_AndKeepsOnlyAsManyBareAsTheLeastNeeds()
	{
		Assert.Equal(Ids(4, 5, 3), HomeTitles.WithArtFirst(Ids(5, 3, 4, 7), x => x == Id(4), least: 3));
		Assert.Equal(Ids(8, 2, 6), HomeTitles.WithArtFirst(Ids(8, 1, 2, 6), x => x != Id(1), least: 3));
		Assert.Equal(Ids(5, 3, 7), HomeTitles.WithArtFirst(Ids(5, 3, 7, 9), _ => false, least: 3));
		Assert.Equal(Ids(7), HomeTitles.WithArtFirst(Ids(7), _ => false));
	}

	[Fact]
	public void An_episode_is_its_shows_title()
	{
		var show = Id(1);
		var episode = new BaseItemDto { Id = Id(2), Type = BaseItemDto_Type.Episode, SeriesId = show };
		var card = new BaseItemDto { Id = show, Type = BaseItemDto_Type.Series };
		Assert.Equal(show, HomeTitles.TitleKey(episode));
		Assert.Equal(HomeTitles.TitleKey(card), HomeTitles.TitleKey(episode));
		Assert.Equal(Id(5), HomeTitles.TitleKey(new BaseItemDto { Id = Id(5), Type = BaseItemDto_Type.Movie, SeriesId = show }));
	}
}
