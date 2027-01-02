using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.25.3: a small Silo for a show being watched again, with the dates and the history as the QA server keeps them (measured with real
/// plays, 2027-01-01; Nixie TV's <c>HomeSilo</c> has the same):
/// <list type="bullet">
/// <item>A watched episode played to its end again is dated then, and so is one left half way, which stays in the completed list. What was
/// left half way before it in the season is cleared, and dated a second before it.</item>
/// <item>A resume point's removal dates the episode now and leaves the history alone.</item>
/// <item>One mark dates all it marks alike; an episode already watched keeps its date.</item>
/// <item>The history has one row per show, its last watch.</item>
/// </list>
/// A show's next episode is the one under way, else the first unwatched one after the last watched. Episodes read through
/// <see cref="Read"/> (<see cref="SiloClient.BeginCatalog"/>'s), so the app's own mapper and budget are used.
/// </summary>
internal sealed class RewatchSilo(SiloBudget budget)
{
	internal sealed class Episode(int show, int season, int number)
	{
		public string Id { get; } = Ep(show, season, number);
		public int Show { get; } = show;
		public int Season { get; } = season;
		public int Number { get; } = number;
		public bool Played { get; set; }
		public double Position { get; set; }
		public double Length { get; set; } = 1500;
		public DateTimeOffset At { get; set; }
	}

	public static readonly DateTimeOffset Now = new(2027, 1, 1, 20, 0, 0, TimeSpan.Zero);

	private readonly Dictionary<int, (string Id, DateTimeOffset At, bool Completed, string Source)> _history = [];
	private readonly Lock _lock = new();

	public List<Episode> Episodes { get; } = [];

	/// <summary>The paths asked, without their query.</summary>
	public List<string> Asked { get; } = [];

	/// <summary>Silo's Next Up mode "separate": a row of its own.</summary>
	public bool Separate { get; set; }

	/// <summary>Shows hidden from Home, on any device: in neither row, and nothing else says so.</summary>
	public HashSet<int> Hidden { get; } = [];

	/// <summary>1.26: shows with no outside id: their episodes' ids ("local7-1-2") don't name the show.</summary>
	public HashSet<int> NoOutsideId { get; } = [];

	/// <summary>A path (its start) that answers this instead; called with the request's token.</summary>
	public Dictionary<string, Func<CancellationToken, Task>> Before { get; } = new(StringComparer.Ordinal);

	public static string Ep(int show, int season, int number) => $"episode-tvdb-{show}-{season}-{number}";

	public static DateTimeOffset DaysAgo(double days) => Now.AddDays(-days);

	public Episode Add(int show, int season, int number)
	{
		var episode = new Episode(show, season, number);
		Episodes.Add(episode);
		return episode;
	}

	public Episode this[string id] => Episodes.Single(x => x.Id == id);

	public void Finish(string id, DateTimeOffset at, string? with = null)
	{
		var episode = this[id];
		foreach (var left in Episodes.Where(x => x.Show == episode.Show && x.Season == episode.Season && x.Number < episode.Number && x.Position > 0))
		{
			left.Position = 0;
			left.At = at.AddSeconds(-1);
		}

		foreach (var one in with is null ? [episode] : new[] { episode, this[with] })
		{
			(one.Played, one.Position, one.Length, one.At) = (true, 0, 1500, at);
		}

		_history[episode.Show] = (id, at, true, "playback");
	}

	public void Leave(string id, DateTimeOffset at)
	{
		(this[id].Position, this[id].At) = (300, at);
		_history[this[id].Show] = (id, at, false, "playback");
	}

	/// <summary>A short play's place, kept by the player and removed from Continue watching since: on the finished list still, with no length.</summary>
	public void KeptThenRemoved(string id, DateTimeOffset at) => (this[id].Position, this[id].Length, this[id].At) = (0, 0, at);

	/// <summary>Remove from Continue watching.</summary>
	public void Remove(string id, DateTimeOffset at) => (this[id].Position, this[id].At) = (0, at);

	public void MarkSeason(int show, int season, DateTimeOffset at)
	{
		foreach (var episode in Episodes.Where(x => x.Show == show && x.Season == season && !x.Played))
		{
			(episode.Played, episode.At) = (true, at);
			_history[show] = (episode.Id, at, true, "manual");
		}
	}

	public void NoHistory() => _history.Clear();

	public int Count(string path) => Asked.Count(x => x.StartsWith(path, StringComparison.Ordinal));

	private IEnumerable<Episode> Of(int show) => Episodes.Where(x => x.Show == show).OrderBy(x => x.Season).ThenBy(x => x.Number);

	private Episode? NextOf(int show)
	{
		var all = Of(show).Where(x => x.Season > 0).ToList();
		if (_unmarked.Contains(show) && all.All(x => x.Position == 0) && all.Where(x => x.Played).MaxBy(x => x.At) is { } last)
		{
			return all.Skip(all.IndexOf(last) + 1).FirstOrDefault(x => !x.Played); // the QA server, after one season's reset
		}

		return all.Where(x => x.Position > 0).MaxBy(x => x.At) ?? all.Skip(all.FindLastIndex(x => x.Played) + 1).FirstOrDefault(x => !x.Played);
	}

	public async Task<JsonDocument> Read(string path, CancellationToken cancellationToken)
	{
		var route = NoOutsideId.Aggregate(path.Split('?')[0], (x, show) => x.Replace($"local{show}-", $"episode-tvdb-{show}-", StringComparison.Ordinal));
		lock (_lock)
		{
			Asked.Add(route);
		}

		budget.Count();
		await Task.Yield();
		if (Before.FirstOrDefault(x => route.StartsWith(x.Key, StringComparison.Ordinal)).Value is { } before)
		{
			await before(cancellationToken);
		}

		lock (_lock)
		{
			return JsonDocument.Parse(NoOutsideId.Aggregate(Answer(route).ToJsonString(), (x, show) => x.Replace($"episode-tvdb-{show}-", $"local{show}-", StringComparison.Ordinal)));
		}
	}

	// ---- 1.26: what Start over sends

	/// <summary>Silo's clock for the writes; each moves it on by a second.</summary>
	public DateTimeOffset Clock { get; set; } = Now;

	/// <summary>The writes taken, as "DELETE watched/season-tvdb-5-4".</summary>
	public List<string> Written { get; } = [];

	/// <summary>A write's start ("DELETE watched/") that does this first.</summary>
	public Dictionary<string, Func<Task>> BeforeWrite { get; } = new(StringComparer.Ordinal);

	// shows something was unmarked of: their page plays the first unwatched one, Home's row what follows the last watched (the QA server)
	private readonly HashSet<int> _unmarked = [];

	public async Task<JsonDocument> Write(HttpMethod method, string path, object? body)
	{
		await Task.Yield();
		var what = $"{method.Method} {path["/api/v2/".Length..]}";
		if (BeforeWrite.FirstOrDefault(x => what.StartsWith(x.Key, StringComparison.Ordinal)).Value is { } before)
		{
			await before();
		}

		lock (_lock)
		{
			Written.Add(what);
			Clock = Clock.AddSeconds(1);
			var id = path.Split('/')[4];
			if (path == "/api/v2/sync/progress")
			{
				var items = JsonSerializer.SerializeToNode(body)!["items"]!.AsArray();
				foreach (var item in items)
				{
					(this[(string)item!["media_item_id"]!].Position, this[(string)item["media_item_id"]!].At) = ((long)item["position_ms"]! / 1000.0, Clock);
				}

				return JsonDocument.Parse(new JsonObject { ["items"] = new JsonArray([.. items.Select(_ => new JsonObject { ["status"] = "success" })]) }.ToJsonString());
			}

			if (method == HttpMethod.Post)
			{
				foreach (var episode in Episodes.Where(x => x.Id == id || ((id == $"series-tvdb-{x.Show}" || id == $"season-tvdb-{x.Show}-{x.Season}") && !x.Played)).ToList())
				{
					(episode.Played, episode.Position, episode.At) = (true, 0, Clock);
					_history[episode.Show] = (episode.Id, Clock, true, "manual");
				}
			}
			else if (path.EndsWith("/position", StringComparison.Ordinal))
			{
				Remove(id, Clock);
			}
			else
			{
				foreach (var episode in Episodes.Where(x => x.Id == id || id == $"series-tvdb-{x.Show}" || id == $"season-tvdb-{x.Show}-{x.Season}"))
				{
					(episode.Played, episode.Position) = (false, 0);
					_unmarked.Add(episode.Show);
				}
			}

			return JsonDocument.Parse("{}");
		}
	}

	private Episode? PageNextOf(int show) => _unmarked.Contains(show) ? Of(show).Where(x => x.Season > 0).OrderByDescending(x => x.Position > 0).FirstOrDefault(x => !x.Played || x.Position > 0) : NextOf(show);

	/// <summary>The path answers 429 with this pause, until taken off.</summary>
	public void Busy(string path, TimeSpan pause) => Before[path] = _ =>
	{
		budget.HoldFor(pause);
		throw new SiloException(SiloFailure.Busy, 429, pause, code: "rate_limited");
	};

	private JsonObject Answer(string route)
	{
		const string items = "/api/v2/catalog/items/";
		const string seasons = "/api/v2/catalog/series/series-tvdb-";
		if (route == "/api/v2/home/sections")
		{
			var sections = new JsonArray(Row("10", "continue_watching", SiloClient.ContinueWatchingKey));
			if (Separate)
			{
				sections.Add(Row("20", "next_up", "home.section.nextUp"));
			}

			return new JsonObject { ["sections"] = sections };
		}

		if (route.StartsWith("/api/v2/home/sections/", StringComparison.Ordinal))
		{
			var underWay = Episodes.Where(x => x.Position > 0).Select(x => Card(x, "in_progress"));
			var next = Episodes.Select(x => x.Show).Distinct().Where(x => !Hidden.Contains(x) && Of(x).Any(e => e.Played) && Of(x).All(e => e.Position == 0)).Select(NextOf).OfType<Episode>()
				.Select(x => Card(x, "next_up"));
			return List(route.Contains("/20/", StringComparison.Ordinal) ? next : Separate ? underWay : underWay.Concat(next));
		}

		if (route == "/api/v2/progress")
		{
			return List(Episodes.Where(x => x.Played).OrderByDescending(x => x.At).Take(200).Select(x => new JsonObject { ["media_item_id"] = x.Id, ["position_seconds"] = x.Position, ["duration_seconds"] = x.Length, ["updated_at"] = Time(x.At) }));
		}

		if (route == "/api/v2/history")
		{
			return List(_history.OrderByDescending(x => x.Value.At).Take(50).Select(x => new JsonObject
			{
				["content_id"] = $"series-tvdb-{x.Key}", ["type"] = "series", ["title"] = $"Show {x.Key}",
				["watch"] = new JsonObject { ["media_item_id"] = x.Value.Id, ["watched_at"] = Time(x.Value.At), ["completed"] = x.Value.Completed, ["source"] = x.Value.Source },
			}));
		}

		if (route.StartsWith(seasons, StringComparison.Ordinal))
		{
			var show = int.Parse(route[seasons.Length..].Split('/')[0], CultureInfo.InvariantCulture);
			return List(Of(show).Select(x => x.Season).Distinct().Select(x => new JsonObject { ["content_id"] = $"season-tvdb-{show}-{x}", ["season_number"] = x, ["title"] = $"Season {x}" }));
		}

		if (route.StartsWith(items + "season-tvdb-", StringComparison.Ordinal) && route.EndsWith("/episodes", StringComparison.Ordinal))
		{
			var season = route[items.Length..].Split('/')[0].Split('-');
			return List(Episodes.Where(x => $"{x.Show}" == season[2] && $"{x.Season}" == season[3]).Select(x => new JsonObject
			{
				["content_id"] = x.Id, ["season_number"] = x.Season, ["episode_number"] = x.Number, ["title"] = x.Id, ["runtime"] = 25,
				["user_data"] = new JsonObject { ["position_seconds"] = x.Position, ["is_in_progress"] = x.Position > 0, ["played"] = x.Played },
			}));
		}

		if (route.StartsWith(items + "series-tvdb-", StringComparison.Ordinal))
		{
			var show = int.Parse(route[(items + "series-tvdb-").Length..], CultureInfo.InvariantCulture);
			var played = Of(show).Where(x => x.Season > 0).All(x => x.Played);
			return new JsonObject
			{
				["content_id"] = $"series-tvdb-{show}", ["type"] = "series", ["title"] = $"Show {show}", ["play_content_id"] = PageNextOf(show)?.Id,
				["user_state"] = new JsonObject { ["played"] = played },
				["user_data"] = new JsonObject { ["played"] = played, ["in_progress_count"] = Of(show).Count(x => x.Position > 0) },
			};
		}

		return route.StartsWith(items, StringComparison.Ordinal) && Episodes.FirstOrDefault(x => x.Id == route[items.Length..]) is { } episode
			? Card(episode, null)
			: throw new SiloException(SiloFailure.Other, 404, code: "not_found");
	}

	private static JsonObject Row(string id, string type, string key) => new() { ["id"] = id, ["section_type"] = type, ["title_key"] = key, ["title"] = type, ["items"] = new JsonArray() };

	private static JsonObject List(IEnumerable<JsonObject> items) => new() { ["items"] = new JsonArray([.. items]), ["page"] = new JsonObject { ["has_more"] = false } };

	private static string Time(DateTimeOffset at) => at.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

	private static JsonObject Card(Episode x, string? source)
	{
		var card = new JsonObject
		{
			["content_id"] = x.Id, ["play_content_id"] = x.Id, ["type"] = "episode", ["title"] = x.Id, ["series_id"] = $"series-tvdb-{x.Show}", ["series_title"] = $"Show {x.Show}",
			["season_number"] = x.Season, ["episode_number"] = x.Number, ["user_state"] = new JsonObject { ["played"] = x.Played },
		};
		if (source is not null)
		{
			card["item_source"] = source;
		}

		if (x.Position > 0)
		{
			card["position_seconds"] = x.Position;
			card["duration_seconds"] = 1500;
		}

		return card;
	}
}
