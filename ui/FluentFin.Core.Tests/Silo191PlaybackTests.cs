using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.9.1 (silo, audit-desktop.md section 4, items 6 and 8): Flyleaf's own player (<see cref="JellyfinClient.GetMediaUrl"/>)
/// looked for the media source whose id is the item's: Silo gives each version an id of its own (jellycompat-api.md 477-493), so
/// nothing played; PlaybackInfo's refusal for a stream limit threw; and StartTimeTicks was the stopwatch's tick count.
/// From the contract, not yet a live Silo.
/// </summary>
[Collection(SessionInfoCollection.Name)] // (signs in through SiloFake.SignIn, which sets SessionInfo's statics: one at a time with the other tests that do, or its token turns up in theirs)
public sealed class Silo191PlaybackTests : IDisposable
{
	private readonly FakeJellyfin _server = new();
	private static readonly Guid MovieId = Guid.Parse("dddddddd-0000-0000-0000-000000000191");
	private static readonly BaseItemDto Movie = new() { Id = MovieId, Type = BaseItemDto_Type.Movie, MediaType = BaseItemDto_MediaType.Video, Name = "A Film" };
	private const string SourceId = "5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a";

	public void Dispose() => _server.Dispose();

	private async Task<JellyfinClient> Ready()
	{
		var client = await SiloFake.SignIn(_server);
		_server.Respond("/System/Endpoint", 200, """{"IsLocal":true,"IsInNetwork":true}""");
		return client;
	}

	private static string Info(string sourceId) => $$"""
		{"PlaySessionId":"ps1","MediaSources":[{"Id":"{{sourceId}}","Container":"mkv","ETag":"tag1","SupportsDirectPlay":true,"SupportsDirectStream":true,"SupportsTranscoding":true}]}
		""";

	[Fact]
	public async Task AVersionWithAnIdOfItsOwn_IsPlayedFromTheStaticStream_WithNoStartTimeTicks()
	{
		var client = await Ready();
		_server.Respond($"/Items/{MovieId}/PlaybackInfo", 200, Info(SourceId));

		var media = await client.GetMediaUrl(Movie);

		Assert.NotNull(media);
		Assert.Equal(PlaybackProgressInfo_PlayMethod.DirectPlay, media!.PlayMethod);
		Assert.Equal(SourceId, media.MediaSourceInfo.Id);
		Assert.Contains("/stream", media.Uri.AbsolutePath, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("StartTimeTicks", media.Uri.Query, StringComparison.OrdinalIgnoreCase);
		var sent = Assert.Single(_server.ApiRequests, x => x.Path.EndsWith("/PlaybackInfo", StringComparison.OrdinalIgnoreCase)).Body;
		Assert.DoesNotContain("StartTimeTicks", sent, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task AVersionWithTheItemsOwnId_IsStillTheOneChosen_WhenSeveralAreOffered()
	{
		var client = await Ready();
		_server.Respond($"/Items/{MovieId}/PlaybackInfo", 200, $$"""
			{"PlaySessionId":"ps1","MediaSources":[{"Id":"{{SourceId}}","SupportsDirectPlay":true},{"Id":"{{MovieId:N}}","Container":"mp4","SupportsDirectPlay":true}]}
			""");

		var media = await client.GetMediaUrl(Movie);

		Assert.Equal(MovieId.ToString("N"), media!.MediaSourceInfo.Id);
	}

	[Theory]
	[InlineData(400, "PlaybackUnavailable")]
	[InlineData(403, "PlaybackUnavailable")]
	[InlineData(400, "NoCompatibleStream")]
	public async Task APlaybackInfoRefusedWithItsReasonNamed_IsNothingToPlay_NotAThrow(int status, string reason)
	{
		var client = await Ready();
		_server.Respond($"/Items/{MovieId}/PlaybackInfo", status, $$"""{"Error":"{{reason}}","Message":"over the stream limit"}""");

		Assert.Null(await client.GetMediaUrl(Movie));
	}

	// the review of 1.9.1 (Major): every 4xx returned null, so a 401 read as "nothing to play" instead of an ended session
	[Theory]
	[InlineData(401, "")]
	[InlineData(401, """{"Error":"PlaybackUnavailable"}""")] // a 401 is the session's, whatever its body says
	[InlineData(400, """{"Error":"BadRequest"}""")]
	[InlineData(403, "")]
	[InlineData(404, "")]
	public async Task AnyOther4xx_ThrowsAsItAlwaysDid(int status, string body)
	{
		var client = await Ready();
		_server.Respond($"/Items/{MovieId}/PlaybackInfo", status, body);

		var ex = await Record.ExceptionAsync(() => client.GetMediaUrl(Movie));

		Assert.IsAssignableFrom<Microsoft.Kiota.Abstractions.ApiException>(ex);
		Assert.Equal(status, ((Microsoft.Kiota.Abstractions.ApiException)ex).ResponseStatusCode);
	}

	[Fact]
	public async Task APlaybackInfoWithNoSources_IsNothingToPlay()
	{
		var client = await Ready();
		_server.Respond($"/Items/{MovieId}/PlaybackInfo", 200, """{"PlaySessionId":"ps1","MediaSources":[],"ErrorCode":"NoCompatibleStream"}""");

		Assert.Null(await client.GetMediaUrl(Movie));
	}
}
