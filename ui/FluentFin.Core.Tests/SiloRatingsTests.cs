using System.Text.Json;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B4): the profile's ratings on Silo's own API, as the QA server answered them (2026-12-04): <c>PUT
/// /api/v2/ratings/{id}</c> with <c>{"rating": n}</c> (1-10) and <c>DELETE</c> for a clear, both 204; <c>GET /api/v2/ratings</c> in pages of
/// at most 200 (<c>page.has_more</c>, <c>page.next_cursor</c>), each entry <c>{item_id, rating, rated_at}</c>. Through Home's session (its
/// budget and profile); nothing without one, and nothing for a score out of range or a title with no Silo id.
/// </summary>
public sealed class SiloRatingsTests
{
	private readonly FakeHomeSession _silo = new();
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public SiloRatingsTests() => _client = new SiloClient(_log) { HomeSessionForTests = _silo };

	private static Guid Film(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);

	private static string Entry(string contentId, int rating, string at = "2026-12-04T18:20:01.123Z") =>
		$$"""{"item_id": "{{contentId}}", "rating": {{rating}}, "rated_at": "{{at}}"}""";

	[Fact]
	public async Task ASetIsAPut_AClearADelete_ToTheTitlesSiloId()
	{
		_silo.Answer = (_, _, _) => new(204);

		Assert.True(await _client.SaveRatingAsync(Film("movie-tmdb-603"), 7));
		Assert.True(await _client.SaveRatingAsync(Film("series-tmdb-1399"), 10));
		Assert.True(await _client.SaveRatingAsync(Film("movie-tmdb-603"), 0));

		Assert.Equal(
			[("PUT", "/api/v2/ratings/movie-tmdb-603", """{"rating":7}"""), ("PUT", "/api/v2/ratings/series-tmdb-1399", """{"rating":10}"""), ("DELETE", "/api/v2/ratings/movie-tmdb-603", null)],
			_silo.Sent);
	}

	[Theory]
	[InlineData(11)]
	[InlineData(-1)]
	public async Task AScoreOutOfRange_AsksNothing(int rating)
	{
		Assert.False(await _client.SaveRatingAsync(Film("movie-tmdb-603"), rating));
		Assert.False(await _client.SetRatingAsync(Film("movie-tmdb-603"), 0)); // the Journal's mirror never clears through here
		Assert.Empty(_silo.Sent);
	}

	[Fact]
	public async Task ATitleWithNoSiloId_OrNoSession_AsksNothing()
	{
		Assert.False(await _client.SaveRatingAsync(Guid.NewGuid(), 8));
		Assert.Empty(_silo.Sent);

		var signedOut = new SiloClient(_log);
		Assert.False(signedOut.KeepsRatings);
		Assert.False(await signedOut.SaveRatingAsync(Film("movie-tmdb-603"), 8));
		Assert.Null(await signedOut.ReadRatingsAsync());
		Assert.Null(ServerRatingsOf.Of(signedOut)); // a Jellyfin-side sign-in: the Journal keeps its ratings itself
		Assert.Same(_client, ServerRatingsOf.Of(_client));
	}

	// the 1.12 bug hunt's q1: setRating and deleteRating are non_retryable in Silo's contract: a pause Silo asks for isn't followed by the
	// same write again (the Journal owes it and sends it at the next sync)
	[Theory]
	[InlineData(7)]
	[InlineData(0)]
	public async Task ASetOrAClear_IsSentOnce_EvenWhenSiloAsksForAShortPause(int rating)
	{
		_silo.Answer = (_, _, _) => new(429, "{}", TimeSpan.FromSeconds(2));

		Assert.False(await _client.SaveRatingAsync(Film("movie-tmdb-603"), rating));

		Assert.Single(_silo.Sent);
	}

	[Theory]
	[InlineData(404)] // a season's or an episode's (the QA server's answer)
	[InlineData(422)] // a score Silo refuses
	[InlineData(500)]
	public async Task AWriteSiloRefuses_IsFalse(int status)
	{
		_silo.Answer = (_, _, _) => new(status, """{"type": "https://siloserver.org/docs/api/v2/problems/not_found", "status": 404}""");

		Assert.False(await _client.SaveRatingAsync(Film("movie-tmdb-603"), 6));
	}

	[Fact]
	public async Task TheList_IsReadPageByPage_EachTitleByItsContentId_AShowsAsAShow()
	{
		_silo.Answer = (_, path, _) => path switch
		{
			"/api/v2/ratings?limit=200" => new(200, $$$"""{"items": [{{{Entry("movie-tmdb-603", 9)}}}, {{{Entry("series-tmdb-1399", 4, "2026-12-01T08:00:00.000Z")}}}], "page": {"has_more": true, "next_cursor": "eyJvIjoyfQ=="}}"""),
			"/api/v2/ratings?limit=200&cursor=eyJvIjoyfQ%3D%3D" => new(200, $$$"""{"items": [{{{Entry("movie-tmdb-27205", 2)}}}, {"item_id": "movie-tmdb-1", "rating": 11}, {"rating": 5}], "page": {"has_more": false}}"""),
			_ => new(404),
		};

		var read = await _client.ReadRatingsAsync();

		Assert.NotNull(read);
		Assert.True(read.Whole);
		Assert.Equal(
			[
				new ServerRating(Film("movie-tmdb-603"), RatedItemKind.Movie, 9, DateTimeOffset.Parse("2026-12-04T18:20:01.123Z", System.Globalization.CultureInfo.InvariantCulture)),
				new ServerRating(Film("series-tmdb-1399"), RatedItemKind.Series, 4, DateTimeOffset.Parse("2026-12-01T08:00:00.000Z", System.Globalization.CultureInfo.InvariantCulture)),
				new ServerRating(Film("movie-tmdb-27205"), RatedItemKind.Movie, 2, DateTimeOffset.Parse("2026-12-04T18:20:01.123Z", System.Globalization.CultureInfo.InvariantCulture)),
			],
			read.Items); // an entry outside the contract (a score of 11, no id) is left out
		Assert.Equal(2, _silo.Sent.Count);
	}

	[Fact]
	public async Task AListLongerThanIsReadAtOnce_IsReadInPart_AndSaysSo()
	{
		var page = 0;
		_silo.Answer = (_, _, _) => new(200, $$$"""{"items": [{{{Entry($"movie-tmdb-{++page}", 8)}}}], "page": {"has_more": true, "next_cursor": "c{{{page}}}"}}""");

		var read = await _client.ReadRatingsAsync();

		Assert.False(read!.Whole);
		Assert.Equal(SiloClient.RatingsPagesMost, _silo.Sent.Count);
		Assert.Equal(SiloClient.RatingsPagesMost, read.Items.Count);
	}

	[Fact]
	public async Task APageThatCantBeRead_IsNoList()
	{
		var asked = 0;
		_silo.Answer = (_, _, _) => ++asked == 1
			? new(200, $$$"""{"items": [{{{Entry("movie-tmdb-603", 9)}}}], "page": {"has_more": true, "next_cursor": "c"}}""")
			: new(500, "{}");

		Assert.Null(await _client.ReadRatingsAsync()); // not a list that lost its second page (the Journal would take those as cleared)
	}

	[Fact]
	public void AnEntry_IsTheContractsOnly()
	{
		static ServerRating? Of(string json)
		{
			using var doc = JsonDocument.Parse(json);
			return SiloClient.Rating(doc.RootElement);
		}

		Assert.Equal(1, Of("""{"item_id": "movie-tmdb-1", "rating": 1}""")!.Rating);
		Assert.Equal(DateTimeOffset.MinValue, Of("""{"item_id": "movie-tmdb-1", "rating": 1}""")!.RatedAt);
		Assert.Null(Of("""{"item_id": "movie-tmdb-1", "rating": 0}"""));
		Assert.Null(Of("""{"item_id": "movie-tmdb-1", "rating": 7.5}"""));
		Assert.Null(Of("""{"item_id": "movie-tmdb-1", "rating": "7"}"""));
		Assert.Null(Of("""{"item_id": "", "rating": 7}"""));
		Assert.Null(Of("""[]"""));
	}
}
