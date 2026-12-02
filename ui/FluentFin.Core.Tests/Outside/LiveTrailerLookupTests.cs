using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Outside;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Tests.Outside;

/// <summary>A fact that runs only when the live trailer check asks for it (<c>NIXIE_LIVE_TRAILERS=1</c>).</summary>
public sealed class LiveTrailersFactAttribute : FactAttribute
{
	public const string Variable = "NIXIE_LIVE_TRAILERS";

	public LiveTrailersFactAttribute()
	{
		if (Environment.GetEnvironmentVariable(Variable) != "1")
		{
			Skip = $"the opt-in live check of the trailer lookup against real TMDb ({Variable}=1)";
		}
	}
}

/// <summary>
/// 1.10 trailer (B11): the opt-in live check of the trailer lookup against real TMDb, through the app's own requests (the
/// real <see cref="TmdbTrailerLookup"/> on the outside layer, <see cref="OutsideRouting.Real"/>), read-only, once per title:
/// the local QA servers' films and shows (the Jellyfin QA and Silo QA libraries, by their TMDb ids), a German press, and an id
/// TMDb doesn't have. It may reach api.themoviedb.org only. Nixie's token comes from this Windows user's variables
/// (NIXIE_LIVE_TMDB_TOKEN, else NIXIE_TMDB_TOKEN), never from an argument, never printed. A summary (the pick, its type,
/// language, official flag, and whether it is the video the QA servers list first; never the token) goes to
/// NIXIE_LIVE_TRAILERS_OUT.
/// </summary>
// the release build leaves this category out (tools\release\build-release.ps1): an opt-in check it can't run
[Trait("Category", "LiveTrending")]
public sealed class LiveTrailerLookupTests
{
	/// <summary>The QA servers' titles (docs\QA-SERVERS.md; F:\Dev\silo-qa) and the YouTube trailer both list first (2026-12-01).</summary>
	private static readonly (TmdbMedia Media, long Id, string Name, string ServersFirst)[] Titles =
	[
		(TmdbMedia.Movie, 603, "The Matrix", "FVI84Dfx2-I"),
		(TmdbMedia.Movie, 604, "The Matrix Reloaded", "zmYE3tg26Qc"),
		(TmdbMedia.Movie, 10378, "Big Buck Bunny", "yUQM7H4Swgw"),
		(TmdbMedia.Movie, 45745, "Sintel", "HOfdboHvshg"),
		(TmdbMedia.Movie, 133701, "Tears of Steel", "WwHux5QZfC8"),
		(TmdbMedia.Movie, 10331, "Night of the Living Dead", "V5XwrRFP7Zw"),
		(TmdbMedia.Movie, 194, "Amelie", "555A7T_kmIc"),
		(TmdbMedia.Tv, 6357, "The Twilight Zone", "G11AhAIf18A"),
		(TmdbMedia.Tv, 120089, "Spy x Family", "JP6vBnazpWI"),
	];

	private static string? Out => Environment.GetEnvironmentVariable("NIXIE_LIVE_TRAILERS_OUT");

	private static string? Secret(params string[] names) =>
		names.Select(n => Environment.GetEnvironmentVariable(n) ?? Environment.GetEnvironmentVariable(n, EnvironmentVariableTarget.User))
			.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

	[LiveTrailersFact]
	public async Task Live_TMDb_GivesEachQaTitleATrailer_AndNothingForAnIdItDoesntHave()
	{
		var token = Secret("NIXIE_LIVE_TMDB_TOKEN", "NIXIE_TMDB_TOKEN");
		Assert.True(token is not null, "no TMDb token in this Windows user's variables");

		var recorder = new OutsideRequestRecorder(OutsideHub.CreateHandler())
		{
			AllowHost = uri => uri.Host == "api.themoviedb.org" && uri.Scheme == Uri.UriSchemeHttps,
		};
		using var http = new HttpClient(recorder) { Timeout = Timeout.InfiniteTimeSpan };
		TmdbTrailerLookup Lookup(TmdbLanguage language) =>
			new(TmdbTrailerLookup.CreateSource(http, OutsideRouting.Real, "1.10.0-live"), new MemoryStore(), null, token, () => language);

		var english = Lookup(TmdbLanguage.English);
		var rows = new JsonArray();
		var summary = new JsonObject { ["titles"] = rows };
		var results = new List<(string Name, TrailerLookupResult Result, string ServersFirst)>();
		try
		{
			foreach (var (media, id, name, first) in Titles)
			{
				var clock = System.Diagnostics.Stopwatch.StartNew();
				var result = await english.FindAsync(new TmdbTitle(media, id));
				results.Add((name, result, first));
				rows.Add(new JsonObject
				{
					["title"] = $"{name} ({media.ToString().ToLowerInvariant()} {id})",
					["outcome"] = result.Outcome.ToString(),
					["picked"] = result.Video?.VideoId,
					["name"] = result.Video?.Name,
					["type"] = result.Video?.Type,
					["language"] = result.Video?.Language,
					["official"] = result.Video?.Official,
					["serversFirst"] = first,
					["sameAsServers"] = result.Video?.VideoId == first,
					["ms"] = clock.ElapsedMilliseconds,
					["problem"] = result.Problem,
				});
			}

			var german = await Lookup(new TmdbLanguage("de", "DE")).FindAsync(new TmdbTitle(TmdbMedia.Movie, 603));
			summary["german"] = new JsonObject { ["outcome"] = german.Outcome.ToString(), ["picked"] = german.Video?.VideoId, ["language"] = german.Video?.Language, ["type"] = german.Video?.Type };
			// Spirited Away (129) in Portuguese (Brazil): a Portuguese one (2026-12-01), else English (the original Japanese only if neither has one)
			var brazil = await Lookup(new TmdbLanguage("pt", "BR")).FindAsync(new TmdbTitle(TmdbMedia.Movie, 129));
			summary["brazil"] = new JsonObject { ["outcome"] = brazil.Outcome.ToString(), ["picked"] = brazil.Video?.VideoId, ["language"] = brazil.Video?.Language };
			var unknown = await english.FindAsync(new TmdbTitle(TmdbMedia.Movie, 999_999_999));
			summary["unknown"] = unknown.Outcome.ToString();
			summary["requests"] = new JsonArray([.. recorder.Requests.Select(r => (JsonNode)$"{r.Method} {r.Url.Host}{r.Url.PathAndQuery}")]);

			Assert.All(results, r => Assert.True(r.Result.Outcome == TrailerLookupOutcome.Found && Trailers.IsVideoId(r.Result.Video!.VideoId), $"{r.Name}: {r.Result.Describe()}"));
			Assert.Equal(("de", "Trailer"), (german.Video?.Language, german.Video?.Type));
			Assert.Equal(TrailerLookupOutcome.Found, brazil.Outcome);
			Assert.Equal(TrailerLookupOutcome.NotOnTmdb, unknown.Outcome);
		}
		finally
		{
			var text = summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
			Assert.False(text.Contains(token!, StringComparison.Ordinal), "the token is in the summary");
			if (Out is { } folder)
			{
				Directory.CreateDirectory(folder);
				await File.WriteAllTextAsync(Path.Combine(folder, "live-trailers-summary.json"), text);
			}
		}

		// TMDb only, one request per title (none twice), and the token never in an address
		Assert.All(recorder.Requests, r => Assert.Equal("api.themoviedb.org", r.Url.Host));
		Assert.Equal(Titles.Length + 3, recorder.Requests.Count); // one each (each has a trailer in English, or German, or Portuguese/English)
		Assert.False(recorder.Requests.Any(r => r.Url.OriginalString.Contains(token!, StringComparison.Ordinal)), "the token is in an address");
	}
}
