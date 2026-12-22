using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.9.1 (silo, audit-desktop.md section 4, item 2): <c>GET /Shows/{id}/Episodes</c> without a Limit answers at most 1,000
/// rows on Silo (jellycompat-api.md 267-277), the rest by TotalRecordCount and StartIndex. A long series is queued whole; a series
/// the server answers in one page is still one request. From the contract, not yet a live Silo.
/// </summary>
[Collection(SessionInfoCollection.Name)] // (signs in through SiloFake.SignIn, which sets SessionInfo's statics: one at a time with the other tests that do, or its token turns up in theirs)
public sealed class Silo191EpisodesTests : IDisposable
{
	private static readonly Guid SeriesId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000191");
	private readonly FakeJellyfin _server = new();

	public void Dispose() => _server.Dispose();

	private void SeriesOf(int held, int cap) =>
		_server.Respond($"/Shows/{SeriesId}/Episodes", request =>
		{
			var start = int.Parse(request.Query["startIndex"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
			var asked = request.Query["limit"] is { } l ? int.Parse(l, System.Globalization.CultureInfo.InvariantCulture) : cap;
			var rows = Enumerable.Range(start, Math.Max(0, Math.Min(Math.Min(asked, cap), held - start)))
				.Select(i => $$$"""{"Id":"{{{SiloFake.Id(i):N}}}","Type":"Episode","UserData":{"Played":true,"PlaybackPositionTicks":{{{i}}}}}""");
			return (200, $$"""{"Items":[{{string.Join(",", rows)}}],"TotalRecordCount":{{held}},"StartIndex":{{start}}}""", null);
		});

	private IEnumerable<FakeRequest> EpisodeRequests => _server.ApiRequests.Where(x => x.Path.EndsWith("/Episodes", StringComparison.OrdinalIgnoreCase));

	[Fact]
	public async Task ASeriesOf2300Episodes_OnAServerThatCapsAt1000_IsReadWhole_InThreeRequests()
	{
		var client = await SiloFake.SignIn(_server);
		SeriesOf(2300, 1000);

		var result = await client.GetSeriesEpisodes(SeriesId);

		Assert.Equal(2300, result!.Items!.Count);
		Assert.Equal(Enumerable.Range(0, 2300).Select(SiloFake.Id), result.Items.Select(x => x.Id!.Value));
		Assert.Equal([null, "1000", "2000"], EpisodeRequests.Select(x => x.Query["startIndex"]));
	}

	[Fact]
	public async Task ASeriesOf400Episodes_IsOneRequest_AsBefore()
	{
		var client = await SiloFake.SignIn(_server);
		SeriesOf(400, 1000);

		var result = await client.GetSeriesEpisodes(SeriesId);

		Assert.Equal(400, result!.Items!.Count);
		var request = Assert.Single(EpisodeRequests);
		Assert.Null(request.Query["startIndex"]);
		Assert.Null(request.Query["limit"]);
	}

	[Fact]
	public async Task APageThatFailsPartWay_KeepsWhatWasRead_AndAnEmptyPageEndsTheRead()
	{
		var client = await SiloFake.SignIn(_server);
		_server.Respond($"/Shows/{SeriesId}/Episodes", request => request.Query["startIndex"] switch
		{
			null => (200, $$"""{"Items":[{"Id":"{{SiloFake.Id(0):N}}","Type":"Episode"},{"Id":"{{SiloFake.Id(1):N}}","Type":"Episode"}],"TotalRecordCount":9999}""", null),
			_ => (500, "", null),
		});

		var result = await client.GetSeriesEpisodes(SeriesId);

		Assert.Equal(2, result!.Items!.Count);
		_server.Respond($"/Shows/{SeriesId}/Episodes", request => request.Query["startIndex"] == null
			? (200, $$"""{"Items":[{"Id":"{{SiloFake.Id(0):N}}","Type":"Episode"}],"TotalRecordCount":50}""", null)
			: (200, """{"Items":[],"TotalRecordCount":50}""", null));
		var before = EpisodeRequests.Count();
		Assert.Single((await client.GetSeriesEpisodes(SeriesId))!.Items!);
		Assert.Equal(2, EpisodeRequests.Count() - before);
	}

	[Fact]
	public async Task TheQueue_OfASeriesPast1000Episodes_PlaysAnEpisodeAt1800WithItsNext()
	{
		var client = await SiloFake.SignIn(_server);
		SeriesOf(2300, 1000);
		var episode = new BaseItemDto { Id = SiloFake.Id(1800), Type = BaseItemDto_Type.Episode, SeriesId = SeriesId };

		var request = await MpvQueue.BuildAsync(client, episode, null);

		Assert.Equal(2300, request!.ItemIds.Count);
		Assert.Equal(1800, request.StartIndex);
		Assert.Equal(SiloFake.Id(1801).ToString("N"), request.ItemIds[request.StartIndex + 1]);
	}

	// the review of 1.9.1 (Minor 9): a server that ignores StartIndex answers the first page again: stop, and no episode twice
	[Fact]
	public async Task AServerThatIgnoresStartIndex_EndsTheRead_WithNoEpisodeTwice()
	{
		var client = await SiloFake.SignIn(_server);
		_server.Respond($"/Shows/{SeriesId}/Episodes", _ =>
			(200, $$"""{"Items":[{{string.Join(",", Enumerable.Range(0, 3).Select(i => $$$"""{"Id":"{{{SiloFake.Id(i):N}}}","Type":"Episode"}"""))}}],"TotalRecordCount":50}""", null));

		var result = await client.GetSeriesEpisodes(SeriesId);

		Assert.Equal(3, result!.Items!.Count);
		Assert.Equal(3, result.Items.Select(x => x.Id).Distinct().Count());
		Assert.Equal(2, EpisodeRequests.Count()); // the first, and the one that came back the same
	}
}
