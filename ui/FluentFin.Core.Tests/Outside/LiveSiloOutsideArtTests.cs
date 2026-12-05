using System.Collections.Concurrent;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests.Outside;

/// <summary>A fact that runs only when asked for (<c>NIXIE_LIVE_OUTSIDE_ART=1</c>): two public posters from TMDb's and TVDB's own hosts.</summary>
public sealed class LiveOutsideArtFactAttribute : FactAttribute
{
	public const string Variable = "NIXIE_LIVE_OUTSIDE_ART";

	public LiveOutsideArtFactAttribute()
	{
		if (Environment.GetEnvironmentVariable(Variable) != "1")
		{
			Skip = $"the opt-in live check of Silo's unsigned pictures on TMDb's and TVDB's own hosts ({Variable}=1)";
		}
	}
}

/// <summary>
/// Nixie 1.12.1: the opt-in live check next to the fake's outside picture host (<c>native_art_host</c> outside). A real Silo that doesn't
/// proxy its pictures hands out TMDb's and TVDB's own addresses, unsigned; the keeper fetches them as they are, with the app's own client
/// (<see cref="SiloArtKeeper.NewHttp"/>: no User-Agent, no cookie, no token), and reads no item again for them. Two GETs, read-only, of
/// two well-known public posters (The Matrix on TMDb, at its smallest size; the QA library's show 73587 on TVDB); no key, no account.
/// </summary>
// the release build leaves this category out (tools\release\build-release.ps1): an opt-in check of real hosts it can't run
[Trait("Category", "LiveTrending")]
public sealed class LiveSiloOutsideArtTests
{
	private const string TmdbPoster = "https://image.tmdb.org/t/p/w92/f89U3ADr1oiB1s9GkdPOEpXUk5H.jpg";
	private const string TvdbPoster = "https://artworks.thetvdb.com/banners/posters/73587-1.jpg";

	private sealed class Store : ISiloArtwork
	{
		public ConcurrentDictionary<Guid, string> Posters { get; } = new();

		public string? Find(Guid owner, string kind, string? tag, int width) => kind == "Primary" ? Posters.GetValueOrDefault(owner) : null;
	}

	[LiveOutsideArtFact]
	public async Task Live_TmdbsAndTvdbsPublicPosters_AreFetchedAsTheyAre_ByTheAppsOwnClient_WithNoReadOfTheirItems()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-outside-art-" + Guid.NewGuid().ToString("N"));
		var store = new Store();
		var rereads = 0;
		var log = new CoreListLogger<SiloArtKeeper>();
		try
		{
			using var keeper = new SiloArtKeeper(folder, null, SiloArtKeeper.NewHttp(), ownsHttp: true, () => store,
				(_, _) =>
				{
					Interlocked.Increment(ref rereads);
					return Task.CompletedTask;
				},
				() => null, () => ("http://silo.example.test:8290", Guid.NewGuid()), () => DateTimeOffset.UtcNow, log);
			foreach (var poster in new[] { TmdbPoster, TvdbPoster })
			{
				var owner = Guid.NewGuid();
				store.Posters[owner] = poster;
				var handed = keeper.Find(store, "http://silo.example.test:8290", owner, "Primary", null, 92)!;
				Assert.Equal(poster, handed);
				var bytes = await keeper.GetBytesAsync(new Uri(handed));
				Assert.True(bytes is { Length: > 1000 } && bytes[0] == 0xFF && bytes[1] == 0xD8,
					$"{new Uri(poster).Host}: no JPEG ({string.Join(" | ", log.Entries.Select(e => e.Message))})");
			}

			Assert.Equal(0, rereads);
			Assert.DoesNotContain(log.Entries, e => e.Level >= LogLevel.Information);
		}
		finally
		{
			try
			{
				Directory.Delete(folder, recursive: true);
			}
			catch (Exception ex) when (ex is DirectoryNotFoundException or IOException)
			{
			}
		}
	}
}
