using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.26.1: on Jellyfin, Play on the page of a show being watched again went on with the first unwatched episode, seasons after the
/// rewatch. A show is its episodes in play order, a season after each <c>/</c>: <c>u</c> not watched, <c>W</c> watched, <c>P</c> under
/// way, <c>R</c> watched and under way again, <c>@n</c> the day it was last played, <c>*n</c> after it how often it was started (not known
/// without it); <c>0:</c> the specials.
/// </summary>
public sealed class JellyfinRewatchTests
{
	private static readonly Guid SeriesId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000009");

	private static BaseItemDto Show => new() { Id = SeriesId, Type = BaseItemDto_Type.Series, Name = "Iron Lighthouses" };

	private static List<BaseItemDto> Episodes(string shape, Func<bool>? included = null)
	{
		List<BaseItemDto> all = [];
		var season = 1;
		foreach (var part in shape.Split('/', StringSplitOptions.TrimEntries))
		{
			var specials = part.StartsWith("0:", StringComparison.Ordinal);
			var number = 1;
			foreach (var token in (specials ? part[2..] : part).Split(' ', StringSplitOptions.RemoveEmptyEntries))
			{
				var starts = token.Split('*');
				var day = starts[0].Split('@');
				all.Add(new BaseItemDto
				{
					Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeriesId = SeriesId, ParentIndexNumber = specials ? 0 : season, IndexNumber = number, Name = $"Episode {number++}",
					RunTimeTicks = TimeSpan.FromMinutes(40).Ticks,
					UserData = new UserItemDataDto
					{
						Played = day[0] is "W" or "R",
						PlayCount = starts.Length > 1 ? int.Parse(starts[1], System.Globalization.CultureInfo.InvariantCulture) : null,
						PlaybackPositionTicks = day[0] is "P" or "R" ? TimeSpan.FromMinutes(12).Ticks : 0,
						LastPlayedDate = day.Length > 1 ? new DateTimeOffset(2026, 1, 1, 20, 0, 0, TimeSpan.Zero).AddDays(double.Parse(day[1], System.Globalization.CultureInfo.InvariantCulture)) : null,
					},
				});
			}

			season += specials ? 0 : 1;
		}

		ItemPlay.FollowsRewatches(all, included ?? (() => true));
		return all;
	}

	[Theory]
	// partly watched, and watched again from the first season
	[InlineData("W@200 W@201 W@3 / W@4 W@5 / u u", "Play S1 E3")]
	[InlineData("W@200 W@201 W@202 / W@4 W@5 / u u", "Play S2 E1")]                 // over a season's edge
	[InlineData("W@200 W@201 W@202 / W@203 W@5 / u u", "Play S2 E2")]
	[InlineData("W@200 W@201 W@202 / W@203 W@204 / u u", "Play S3 E1")]             // caught up: on with the unwatched one
	// watched to the end, and again
	[InlineData("W@200 W@201 W@3 / W@4 W@5", "Play S1 E3")]
	[InlineData("0:W@202 / W@200 W@201 W@3 / W@4 W@5 / u", "Play S1 E3")]           // a special in between ends nothing
	// what the rule there was already had right
	[InlineData("W@200 W@201 R@202 W@3 / W@5 / u", "Resume S1 E3")]                 // the next one is under way
	[InlineData("W@200 W@201 R@6 W@3 / W@5 / u", "Resume S1 E3")]
	[InlineData("W@200 W@201 W@2 / W@5 P@202 / u", "Resume S2 E2")]                 // another left half way since
	[InlineData("W@200 W@201 u W@2 / W@5 / u", "Play S1 E3")]                       // Jellyfin 10.11 unmarks the one started
	// no rewatch
	[InlineData("W@1 W@2 W@3 / W@4 W@5 / u u", "Play S3 E1")]                       // the first time through
	[InlineData("W@200 W@2 W@3 / W@4 W@5 / u u", "Play S3 E1")]                     // one old episode, by chance
	[InlineData("W@200 W@200.0001 W@200.0002 / W@4 W@5 / u u", "Play S3 E1")]       // a season marked by hand
	[InlineData("W@100 W@201 W@3 / W@4 W@5 / u u", "Play S3 E1")]                   // months apart
	[InlineData("W W W / W W / u u", "Play S3 E1")]                                 // no dates
	[InlineData("W@1 W@2 / W@3 W@4", "Play from the start")]
	// 1.26.1, the review: the second season first, then the first one for the first time: each was started once
	[InlineData("W@200*1 W@201*1 W@202*1 / W@4*1 W@5*1 / u u", "Play S3 E1")]
	[InlineData("W@200*2 W@201*2 W@3*1 / W@4*1 W@5*1 / u u", "Play S1 E3")]         // started twice: watched again
	[InlineData("W@200*2 W@201*2 W@201.1*1 W@3*1 / W@4*1 / u u", "Play S1 E4")]     // and the last one marked by hand, which counts no start
	[InlineData("W@200*1 W@200.1*2 W@3*1 / W@4*1 / u u", "Play S1 E3")]             // or the one before it
	public async Task PlayOnAShowWatchedAgain_GoesOnWhereThatIs(string shape, string label)
	{
		var episodes = Episodes(shape);
		var target = ItemPlay.For(Show, episodes);
		Assert.Equal(label, target.Label);

		// and the player gets that one
		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		client.Setup(x => x.GetSeriesEpisodes(SeriesId)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes });
		var queue = await MpvQueue.BuildAsync(client.Object, Show, null);
		Assert.Equal(target.EpisodeId ?? episodes[0].Id, episodes[queue!.StartIndex].Id);
	}

	[Fact]
	public void WithRewatchesLeftOut_ItGoesOnWithTheUnwatchedOne_AtOnce()
	{
		var included = true;
		var episodes = Episodes("W@200 W@201 W@3 / W@4 W@5 / u u", () => included);
		Assert.Equal("Play S1 E3", ItemPlay.For(Show, episodes).Label);
		included = false;
		Assert.Equal("Play S3 E1", ItemPlay.For(Show, episodes).Label);
	}

	[Fact]
	public void AMarkMadeOnThePage_MovesPlayWithTheRewatch()
	{
		var episodes = Episodes("W@200 W@201 W@3 W@4 / W@5 / u");
		Assert.True(SeriesEpisodes.Patch(episodes, SeriesId, episodes[2].Id!.Value, new UserItemDataDto { Played = true, LastPlayedDate = episodes[1].UserData!.LastPlayedDate!.Value.AddHours(1) }));
		Assert.Equal("Play S1 E4", ItemPlay.For(Show, episodes).Label);
	}
}
