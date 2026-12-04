using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S10): <see cref="SiloClient"/>'s playback follows the native session: one <see cref="SiloPlays"/> per session
/// (<see cref="SiloClient.BeginPlayback"/>), its open plays stopped before the session's token goes (<see cref="SiloClient.StopPlaysAsync"/>,
/// bounded) and when it ends (<see cref="SiloClient.EndPlaybackAsync"/>), and the current plays' ends told on (<see cref="SiloClient.PlaybackStopped"/>).
/// Without them a play is left open on Silo after Sign out or a close, and Silo ends it 45 s later at an older spot.
/// </summary>
public sealed class SiloClientPlaybackSessionTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-s10-plays-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (DirectoryNotFoundException)
		{
		}
	}

	private static ISiloTransport Transport(HttpMessageHandler handler) =>
		new SiloApiTransport(new SiloApi(new HttpClient(handler), SiloPlaybackFake.Base), "token", SiloPlaybackFake.Profile);

	private static async Task<SiloPlaySession> StartAsync(SiloPlays plays, Guid? item = null) =>
		(await plays.PlayInfoAsync(item ?? SiloPlaybackFake.Item, new SiloPlayOptions { Player = SiloPlayer.Flyleaf })).Session!;

	[Fact]
	public async Task BeginPlayback_IsTheClientsPlays_AndTheBuiltInPlayersPlayThroughIt()
	{
		var fake = new SiloPlaybackFake();
		var client = new SiloClient();
		Assert.Null(client.Plays);
		var plays = client.BeginPlayback(Transport(fake));
		Assert.Same(plays, client.Plays);

		var media = await client.GetMediaUrl(new Jellyfin.Sdk.Generated.Models.BaseItemDto
		{
			Id = SiloPlaybackFake.Item,
			Type = Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Episode,
			MediaType = Jellyfin.Sdk.Generated.Models.BaseItemDto_MediaType.Video,
		});
		Assert.NotNull(media);
		Assert.Single(fake.To("POST", "/playback/start"));
		Assert.Single(plays.Open);
	}

	[Fact]
	public async Task TheContentIds_AreTheCatalogsMap_ForAnIdOnlyTheMapKnows()
	{
		var fake = new SiloPlaybackFake();
		var client = new SiloClient();
		var ids = new SiloIds(_folder, "server-1");
		var mapped = ids.Remember(SiloIdKind.Item, SiloPlaybackFake.Content);
		var named = ids.Remember(SiloIdKind.Item, "movie-local-7f3a"); // a name-based Guid: only the map knows it
		client.BeginCatalog((_, _) => Task.FromException<JsonDocument>(new SiloException(SiloFailure.Unreachable, 0)), SiloBudget.Fresh(), ids, usePictures: false);
		var plays = client.BeginPlayback(Transport(fake));
		Assert.Equal(SiloPlaybackFake.Content, plays.ContentIdOf(mapped));
		Assert.Equal("movie-local-7f3a", plays.ContentIdOf(named));
		Assert.Null(plays.ContentIdOf(Guid.NewGuid()));
		client.EndCatalog();
		Assert.Null(plays.ContentIdOf(named));                            // the session's map went with it
		Assert.Equal(SiloPlaybackFake.Content, plays.ContentIdOf(mapped)); // a packed id reads alone
	}

	[Fact]
	public async Task StopPlays_StopsEveryOpenPlay_AtItsLastSpot()
	{
		var fake = new SiloPlaybackFake();
		var client = new SiloClient();
		var plays = client.BeginPlayback(Transport(fake));
		var a = await StartAsync(plays);
		var b = await StartAsync(plays);
		await plays.ProgressAsync(a.SessionId, 40, paused: false);

		await client.StopPlaysAsync();

		Assert.Empty(plays.Open);
		var deletes = fake.To("DELETE", "/playback/").ToList();
		Assert.Equal(2, deletes.Count);
		Assert.Equal(40.0, deletes.Single(x => x.Path.Contains(a.SessionId, StringComparison.Ordinal)).Body!["position"]!.GetValue<double>());
		Assert.Contains(deletes, x => x.Path.Contains(b.SessionId, StringComparison.Ordinal));
		Assert.Same(plays, client.Plays); // stopped, not let go: the sign-in's end lets go
	}

	[Fact]
	public async Task StopPlays_WithNoNativePlays_IsNothing()
	{
		await new SiloClient().StopPlaysAsync(); // a Jellyfin sign-in: no plays, no request, no throw
		var fake = new SiloPlaybackFake();
		var client = new SiloClient();
		client.BeginPlayback(Transport(fake));
		await client.StopPlaysAsync();
		Assert.Empty(fake.Requests);
	}

	private sealed class HangingStops(HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			request.Method == HttpMethod.Delete ? new TaskCompletionSource<HttpResponseMessage>().Task : base.SendAsync(request, cancellationToken);
	}

	[Fact]
	public async Task StopPlays_OnASiloThatHangs_WaitsItsBoundAtMost()
	{
		var client = new SiloClient();
		var plays = client.BeginPlayback(Transport(new HangingStops(new SiloPlaybackFake())));
		await StartAsync(plays);
		var watch = System.Diagnostics.Stopwatch.StartNew();
		await client.StopPlaysAsync(TimeSpan.FromMilliseconds(300)).WaitAsync(TimeSpan.FromSeconds(10));
		Assert.InRange(watch.Elapsed.TotalSeconds, 0.2, 5); // a sign-out or a close goes on; Silo ends what it never took
	}

	[Fact]
	public async Task EndPlayback_StopsTheOpenPlays_ThenLetsThemGo()
	{
		var fake = new SiloPlaybackFake();
		var client = new SiloClient();
		var told = new List<SiloPlaybackStopped>();
		client.PlaybackStopped += (_, e) => told.Add(e);
		var plays = client.BeginPlayback(Transport(fake));
		var session = await StartAsync(plays);

		await client.EndPlaybackAsync();

		Assert.Null(client.Plays);
		Assert.Single(fake.To("DELETE", "/playback/" + session.SessionId));
		Assert.Empty(told); // let go first: the sign-in's live rows are over (Sign out's own stop, StopPlaysAsync, is told)
	}

	[Fact]
	public async Task PlaybackStopped_IsTheCurrentSessionsPlays_Only()
	{
		var first = new SiloPlaybackFake();
		var second = new SiloPlaybackFake();
		var client = new SiloClient();
		var told = new List<SiloPlaybackStopped>();
		client.PlaybackStopped += (_, e) =>
		{
			lock (told)
			{
				told.Add(e);
			}
		};

		var old = client.BeginPlayback(Transport(first));
		var left = await StartAsync(old);
		await old.StopAsync(left.SessionId, 3);
		var open = await StartAsync(old);
		var now = client.BeginPlayback(Transport(second)); // another native sign-in: the last one's plays let go, and stopped
		Assert.NotSame(old, now);
		await WaitFor(() => first.To("DELETE", "/playback/" + open.SessionId).Any() && old.Open.Count == 0);

		var session = await StartAsync(now);
		await now.StopAsync(session.SessionId, 5);
		lock (told)
		{
			// the old session's stop while it was the client's, then the new one's; never the old plays' after they were let go
			Assert.Equal([left.SessionId, session.SessionId], told.Select(x => x.SessionId));
		}
	}

	[Fact]
	public void TheBuiltInPlayer_IsTheSettingsOne()
	{
		Assert.Equal(SiloPlayer.WindowsMediaPlayer, SiloClient.BuiltInPlayerOf(MediaPlayerType.WindowsMediaPlayer));
		Assert.Equal(SiloPlayer.Flyleaf, SiloClient.BuiltInPlayerOf(MediaPlayerType.Flyleaf));
		Assert.Equal(SiloPlayer.Flyleaf, SiloClient.BuiltInPlayerOf(MediaPlayerType.Vlc));
	}

	private static async Task WaitFor(Func<bool> condition)
	{
		for (var i = 0; i < 200 && !condition(); i++)
		{
			await Task.Delay(25);
		}

		Assert.True(condition());
	}
}
