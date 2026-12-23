using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.1: the one rule for what a show's Play starts (<see cref="ItemPlay.StartIndex"/>), every shape on both servers: as
/// Jellyfin answers (each episode's state dated) and as Silo does (rows mapped from its own answer, which carry no date). For each:
/// the label, the episode and the position the player gets, together. A shape is its episodes in play order: <c>u</c> not watched,
/// <c>W</c> watched, <c>P</c> under way, <c>R</c> watched and under way again (a rewatch), <c>@n</c> the day it was last played
/// (Jellyfin only); <c>/</c> starts the next season, <c>0:</c> the specials.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class ItemPlayRuleTests : IDisposable
{
	private const long Minute = 600_000_000;
	private static readonly Guid SeriesId = SiloIds.Compat(SiloIdKind.Item, "series-tvdb-73587");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-itemplay-" + Guid.NewGuid().ToString("N"));
	private readonly SiloCatalogContext _cx;

	public ItemPlayRuleTests() => _cx = SiloFixtures.Context(_folder);

	public void Dispose() => TestFolder.Delete(_folder);

	private static BaseItemDto Series => new() { Id = SeriesId, Type = BaseItemDto_Type.Series, Name = "The Twilight Zone" };

	private static BaseItemDto Season(int n) => new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season, IndexNumber = n, SeriesId = SeriesId };

	private static IEnumerable<(int Season, int Number, char State, int? Day)> Read(string shape)
	{
		var season = 1;
		foreach (var part in shape.Split('/'))
		{
			var text = part.Trim();
			var at = season;
			if (text.StartsWith("0:", StringComparison.Ordinal))
			{
				at = 0;
				text = text[2..];
			}
			else
			{
				season++;
			}

			var number = 1;
			foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			{
				var day = token.Split('@');
				yield return (at, number++, day[0][0], day.Length > 1 ? int.Parse(day[1], System.Globalization.CultureInfo.InvariantCulture) : null);
			}
		}
	}

	/// <summary>As Jellyfin answers: the state of each episode with the day it was last played.</summary>
	private static List<BaseItemDto> OnJellyfin(string shape) => [.. Read(shape).Select(x => new BaseItemDto
	{
		Id = Guid.NewGuid(),
		Type = BaseItemDto_Type.Episode,
		SeriesId = SeriesId,
		ParentIndexNumber = x.Season,
		IndexNumber = x.Number,
		Name = $"Episode {x.Number}",
		RunTimeTicks = 40 * Minute,
		UserData = new UserItemDataDto
		{
			Played = x.State is 'W' or 'R',
			PlaybackPositionTicks = x.State is 'P' or 'R' ? 12 * Minute : 0,
			LastPlayedDate = x.Day is { } day ? new DateTimeOffset(2026, 1, day, 20, 0, 0, TimeSpan.Zero) : null,
		},
	})];

	/// <summary>As Silo answers: rows of its own season-episodes answer (the QA server's), mapped as the client maps them.</summary>
	private List<BaseItemDto> OnSilo(string shape)
	{
		var model = JsonNode.Parse(SiloFixtures.Text("season-episodes"))!["items"]![0]!;
		return [.. Read(shape).Select(x =>
		{
			var row = model.DeepClone().AsObject();
			row["content_id"] = $"episode-tvdb-73587-{x.Season}-{x.Number}";
			row["season_number"] = x.Season;
			row["episode_number"] = x.Number;
			var data = row["user_data"]!.AsObject();
			data["played"] = x.State is 'W' or 'R';
			data["is_in_progress"] = x.State is 'P' or 'R';
			if (x.State is 'P' or 'R')
			{
				data["position_seconds"] = 30;
			}
			else
			{
				data.Remove("position_seconds");
			}

			using var doc = JsonDocument.Parse(row.ToJsonString());
			return SiloCatalogMap.Episode(doc.RootElement, _cx, "series-tvdb-73587", "The Twilight Zone", $"season-tvdb-73587-{x.Season}")!;
		})];
	}

	[Theory]
	// shape, then on Jellyfin and on Silo: the episode's place in the list and the button's words
	[InlineData("u u u", 0, "Play S1 E1", 0, "Play S1 E1")]
	[InlineData("u u P@3 u", 2, "Resume S1 E3", 2, "Resume S1 E3")]                       // the ones before it never marked (the hunt's case)
	[InlineData("W@1 W@2 u u", 2, "Play S1 E3", 2, "Play S1 E3")]
	[InlineData("u W@2 u u", 2, "Play S1 E3", 2, "Play S1 E3")]                           // one skipped earlier does not pull Play back
	[InlineData("u W@1 W@2", 0, "Play S1 E1", 0, "Play S1 E1")]                           // only an earlier one is left
	[InlineData("0:u / u u", 1, "Play S1 E1", 1, "Play S1 E1")]                           // specials never start a show
	[InlineData("0:P@2 / u u", 0, "Resume S0 E1", 0, "Resume S0 E1")]                     // but one under way is resumed
	[InlineData("0:W@2 / u u", 1, "Play S1 E1", 1, "Play S1 E1")]
	[InlineData("0:u / W@1 W@2", 1, "Play from the start", 1, "Play from the start")]
	[InlineData("0:W@1 u", 1, "Play S0 E2", 1, "Play S0 E2")]                             // a show of specials only
	[InlineData("W@1 W@2", 0, "Play from the start", 0, "Play from the start")]
	// two under way: the one played last; Silo's rows cannot say which, so the later one (Silo's own answer decides, below)
	[InlineData("u P@2 u u P@6 u", 4, "Resume S1 E5", 4, "Resume S1 E5")]
	[InlineData("u P@6 u u P@2 u", 1, "Resume S1 E2", 4, "Resume S1 E5")]
	// one left behind: later ones watched since
	[InlineData("W@1 P@2 W@6 W@7 u", 4, "Play S1 E5", 4, "Play S1 E5")]
	[InlineData("W@1 P@2 W@3 W@4 W@5 W@6 W@7 W@8 u", 8, "Play S1 E9", 8, "Play S1 E9")]   // the review's M2: E2 abandoned, E3 to E8 watched
	[InlineData("W@1 P@2 W@3 W@4", 1, "Resume S1 E2", 1, "Resume S1 E2")]                 // ... and it is all that is left
	[InlineData("W@1 P@8 W@3 u", 1, "Resume S1 E2", 3, "Play S1 E4")]                     // the later one was watched before it: only dates say so
	// the review's M1: one opened seasons ahead, then the show watched on where it was (the watched one is earlier in the list)
	[InlineData("W@1 W@2 W@3 W@7 u / u / u / u / P@5", 4, "Play S1 E5", 8, "Resume S5 E1")]
	[InlineData("W@7 W@2 W@3 P@5 u", 3, "Resume S1 E4", 3, "Resume S1 E4")]               // an earlier one watched again leads back to the one under way
	// the review's M3: watched and under way again (Jellyfin 12.4 and Silo keep it watched)
	[InlineData("W@1 W@2 R@9 W@4", 2, "Resume S1 E3", 2, "Resume S1 E3")]
	[InlineData("R@9 W@2", 0, "Resume S1 E1", 0, "Resume S1 E1")]
	[InlineData("W@1 R@2 W@3 u", 3, "Play S1 E4", 3, "Play S1 E4")]                       // a rewatch left behind
	public async Task WhatAShowsPlayStarts_OnBothServers(string shape, int jellyfin, string jellyfinLabel, int silo, string siloLabel)
	{
		foreach (var (server, episodes, index, label) in new[] { ("Jellyfin", OnJellyfin(shape), jellyfin, jellyfinLabel), ("Silo", OnSilo(shape), silo, siloLabel) })
		{
			if (server == "Silo")
			{
				// what makes Silo another case: its rows say nothing of when
				Assert.All(episodes, x => Assert.Null(x.UserData!.LastPlayedDate));
				Assert.Equal(Read(shape).Select(x => (x.Season, x.Number)), episodes.Select(x => (x.ParentIndexNumber!.Value, x.IndexNumber!.Value)));
			}

			Assert.True(index == ItemPlay.StartIndex(episodes), $"{server}, '{shape}': starts at {ItemPlay.StartIndex(episodes)}, not {index}");
			var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
			client.Setup(x => x.GetSeriesEpisodes(SeriesId)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes });
			var resumes = label.StartsWith("Resume", StringComparison.Ordinal);
			var position = episodes[index].UserData!.PlaybackPositionTicks ?? 0;
			foreach (var item in new[] { Series, Season(1) })
			{
				// the button, the mark and the time left beside Play
				var target = ItemPlay.For(item, episodes);
				Assert.True(label == target.Label, $"{server}, '{shape}': says '{target.Label}', not '{label}'");
				Assert.Equal(label == "Play from the start" ? null : episodes[index].Id, target.EpisodeId);
				Assert.Same(label == "Play from the start" ? null : episodes[index], target.Episode);
				// and what the player gets: that episode, at its point only when the button says Resume
				var queue = await MpvQueue.BuildAsync(client.Object, item, null);
				Assert.Equal(index, queue!.StartIndex);
				Assert.Equal(resumes ? position : 0, queue.StartPositionTicks);
				Assert.Equal(resumes, position > 0);
			}

			var playlist = new PlaylistViewModel();
			foreach (var episode in episodes)
			{
				playlist.Items.Add(new PlaylistItem { Title = episode.Name ?? "", Dto = episode });
			}

			playlist.AutoSelect();
			Assert.Same(episodes[index], playlist.SelectedItem!.Dto);
		}
	}

	// ---- the server's own answer (Silo's play_content_id) -----------------------------------------------------------------------

	[Fact]
	public void TheEpisodeTheServerNamed_IsTheAnswer_UnlessItIsFinished_AndUntilTheStateChangesHere()
	{
		// two under way and no dates: the rows alone say the later one (E5); Silo knows E2 was played last
		var episodes = OnSilo("u P u u P u");
		Assert.Equal(4, ItemPlay.StartIndex(episodes));

		ItemPlay.ServerSays(episodes[1]);
		Assert.Equal(1, ItemPlay.StartIndex(episodes));
		Assert.Equal("Resume S1 E2", ItemPlay.For(Series, episodes).Label);

		// another read's copies are another answer
		Assert.Equal(4, ItemPlay.StartIndex(OnSilo("u P u u P u")));

		// a mark made here: what the server said before it no longer stands
		var data = new UserItemDataDto { Played = true };
		Assert.True(SeriesEpisodes.Patch(episodes, SeriesId, episodes[1].Id!.Value, data));
		Assert.Equal(4, ItemPlay.StartIndex(episodes));

		// a finished episode is never the answer, whoever names it
		var watched = OnSilo("W W u");
		ItemPlay.ServerSays(watched[0]);
		Assert.Equal(2, ItemPlay.StartIndex(watched));
	}

	[Fact]
	public void MarkingASeasonWatched_DatesItsEpisodesAsTheServerDoes_SoTheLabelAndAFreshReadAgree()
	{
		// E4 under way on day 5; then the season is marked watched on day 9 (Jellyfin dates each episode so)
		var episodes = OnJellyfin("W@1 W@2 W@3 P@5 u / u u");
		foreach (var episode in episodes.Take(5))
		{
			episode.SeasonId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
		}

		var marked = new DateTimeOffset(2026, 1, 9, 20, 0, 0, TimeSpan.Zero);
		Assert.True(SeriesEpisodes.Patch(episodes, SeriesId, episodes[0].SeasonId!.Value, new UserItemDataDto { Played = true, LastPlayedDate = marked }));

		Assert.All(episodes.Take(5), x => Assert.Equal(marked, x.UserData!.LastPlayedDate));
		Assert.Equal("Play S2 E1", ItemPlay.For(Series, episodes).Label);
		Assert.Equal(ItemPlay.StartIndex(OnJellyfin("W@9 W@9 W@9 W@9 W@9 / u u")), ItemPlay.StartIndex(episodes));
	}

	// ---- the episode a person picked (Watch together, SyncPlay, Play on another device) ------------------------------------------

	[Fact]
	public async Task AnEpisodePlayedForAGroup_StartsAtThatEpisode_NotWhereTheSeriesWould()
	{
		var episodes = OnJellyfin("u u P@3 u");
		var season = Season(1);
		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		client.Setup(x => x.GetItem(SeriesId)).ReturnsAsync(Series);
		client.Setup(x => x.GetItems(It.Is<BaseItemDto>(d => d.Id == SeriesId), false)).ReturnsAsync(new BaseItemDtoQueryResult { Items = [season] });
		client.Setup(x => x.GetItems(It.Is<BaseItemDto>(d => d.Id == season.Id), false)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes });

		// Play pressed on episode 1, with episode 3 half watched: the group got episode 3 onward
		var picked = await PlaylistViewModel.FromEpisode(client.Object, episodes[0]);
		Assert.Equal(episodes.Select(x => x.Id), picked.IdsFrom(episodes[0]));
		var last = await PlaylistViewModel.FromEpisode(client.Object, episodes[3]);
		Assert.Equal([episodes[3].Id], last.IdsFrom(episodes[3]));

		// the series itself starts where its Play does
		var series = await PlaylistViewModel.FromSeries(client.Object, Series);
		Assert.Equal(episodes.Skip(2).Select(x => x.Id), series.IdsFrom(Series));
		Assert.Empty(new PlaylistViewModel().IdsFrom(episodes[0]));

		// both copies of the list's maker use it
		foreach (var file in new[] { Path.Combine("FluentFin.Core", "GlobalCommands.cs"), Path.Combine("FluentFin", "Dialogs", "ViewModels", "SessionPickerViewModel.cs") })
		{
			var code = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, file));
			var maker = code[code.IndexOf("Task<List<Guid?>> GetItemIds(BaseItemDto dto)", StringComparison.Ordinal)..];
			Assert.Contains("return playlist.IdsFrom(dto);", maker);
			Assert.DoesNotContain("playlist.AutoSelect();", maker);
		}
	}
}
