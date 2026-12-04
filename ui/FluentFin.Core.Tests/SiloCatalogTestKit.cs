using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S2): the catalog tests' kit. <see cref="Fixture"/> reads the real answers recorded from the local Silo QA server
/// (native, 127.0.0.1:8290, GETs only, 2026-12-01; tokens, signatures and cursors replaced: <c>?sig=redacted</c>, <c>cursor-N</c>; the
/// problems' host neutral). <see cref="FakeSiloCatalog"/> is a test-only stand-in for Silo's reads: fixtures by path, and a list that pages
/// as the QA server does (S8's fake server serves the app; this one serves the unit tests, with no HTTP).
/// </summary>
internal static class SiloFixtures
{
	public static string Folder => Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin.Core.Tests", "Fixtures", "SiloNative");

	public static string Text(string name) => File.ReadAllText(Path.Combine(Folder, name + ".json"));

	public static JsonDocument Fixture(string name) => JsonDocument.Parse(Text(name));

	public static JsonElement Root(string name) => Fixture(name).RootElement.Clone();

	/// <summary>A fresh catalog context with its own id map (in <paramref name="folder"/>) and pictures.</summary>
	public static SiloCatalogContext Context(string folder) => new(new SiloIds(folder, "qa-server"), new SiloArtwork());
}

/// <summary>
/// A test-only Silo for the catalog's reads (<see cref="SiloClient.BeginCatalog"/>'s read): every path asked is kept (<see cref="Asked"/>).
/// <list type="bullet">
/// <item><see cref="Route"/>: a path (its start, before <c>?</c>) answers a fixture or a function.</item>
/// <item><see cref="List"/>: <c>/api/v2/catalog</c> pages its titles as the QA server does: one sort term, cursors signed over the whole
/// query but <c>cursor</c>, <c>seek</c> and <c>skip_total</c> (another limit is <c>invalid_cursor</c>), <c>seek</c> with or without the
/// window cursor, past the end no items and total 0, <c>skip_total</c> total 0, and <c>window_cursor=</c> an unknown parameter (422).</item>
/// </list>
/// </summary>
internal sealed class FakeSiloCatalog
{
	private readonly ConcurrentDictionary<string, Func<string, NameValueCollection, JsonDocument>> _routes = new(StringComparer.Ordinal);
	private readonly ConcurrentQueue<string> _asked = new();

	/// <summary>The paths asked, in order.</summary>
	public IReadOnlyList<string> Asked => [.. _asked];

	/// <summary>The titles <c>/api/v2/catalog</c> lists (null: the route table answers it), every one ever added (a removed one stays here).</summary>
	public List<JsonObject>? List { get; set; }

	/// <summary>
	/// The review's Major 1: the list's insertion fence, as the OpenAPI's <c>window_cursor</c> carries one. Each change makes a new generation;
	/// a cursor and the window carry the generation they were made at, and a page read with one sees the list as it was then (a title added
	/// later is not in it, one removed later still is). A page read with no cursor sees the list as it is now.
	/// </summary>
	public int Generation { get; private set; }

	private readonly Dictionary<JsonObject, int> _added = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<JsonObject, int> _removed = new(ReferenceEqualityComparer.Instance);

	/// <summary>A title added now, in its place by title.</summary>
	public void Insert(JsonObject title)
	{
		Generation++;
		_added[title] = Generation;
		List!.Add(title);
		List.Sort((a, b) => string.CompareOrdinal((string?)a["title"], (string?)b["title"]));
	}

	/// <summary>A title removed now.</summary>
	public void Remove(string title)
	{
		Generation++;
		_removed[List!.First(x => (string?)x["title"] == title)] = Generation;
	}

	// the list as it was at a generation
	private List<JsonObject> At(List<JsonObject> list, int generation) =>
		[.. list.Where(x => _added.GetValueOrDefault(x) <= generation && !(_removed.TryGetValue(x, out var gone) && gone <= generation))];

	/// <summary>The next this many requests that carry a cursor answer 400 <c>invalid_cursor</c> (as after the server's restart).</summary>
	public int InvalidCursors { get; set; }

	/// <summary>The next this many requests answer 429 with this <c>Retry-After</c>.</summary>
	public int Busy { get; set; }

	public TimeSpan BusyFor { get; set; } = TimeSpan.FromSeconds(2);

	public FakeSiloCatalog Route(string path, string fixture) => Route(path, (_, _) => SiloFixtures.Fixture(fixture));

	public FakeSiloCatalog Route(string path, Func<string, NameValueCollection, JsonDocument> answer)
	{
		_routes[path] = answer;
		return this;
	}

	/// <summary><paramref name="count"/> films titled "Title 00000"… in title order, each with a signed poster.</summary>
	public static List<JsonObject> Films(int count) =>
		[.. Enumerable.Range(0, count).Select(i => new JsonObject
		{
			["content_id"] = $"movie-tmdb-{i + 1}",
			["type"] = "movie",
			["title"] = $"Title {i:D5}",
			["genres"] = new JsonArray("Drama"),
			["keywords"] = new JsonArray(),
			["status"] = "matched",
			["year"] = 1950 + i % 70,
			["poster_url"] = $"/api/v2/artwork/tmdb/movies/{i + 1}/poster/w500.{i:x8}.webp?sig=s{i}",
			["user_state"] = new JsonObject { ["played"] = false, ["is_favorite"] = false, ["in_watchlist"] = false, ["not_interested"] = false },
		})];

	public Task<JsonDocument> Read(string path, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		_asked.Enqueue(path);
		if (Busy > 0)
		{
			Busy--;
			throw new SiloException(SiloFailure.Busy, 429, BusyFor, code: "rate_limited");
		}

		var question = path.IndexOf('?', StringComparison.Ordinal);
		var route = question < 0 ? path : path[..question];
		var query = HttpUtility.ParseQueryString(question < 0 ? "" : path[(question + 1)..]);
		if (route == "/api/v2/catalog" && List is { } list && query["q"] is null && query["source"] is null)
		{
			return Task.FromResult(Page(list, query));
		}

		// a route is a path, or a path's start ending in '*'; the longest first
		foreach (var (key, answer) in _routes.OrderByDescending(x => x.Key.Length))
		{
			if (key.EndsWith('*') ? route.StartsWith(key[..^1], StringComparison.Ordinal) : route == key)
			{
				return Task.FromResult(answer(path, query));
			}
		}

		throw new SiloException(SiloFailure.Other, 404, code: "not_found");
	}

	private JsonDocument Page(List<JsonObject> list, NameValueCollection query)
	{
		if (query["window_cursor"] is not null)
		{
			throw new SiloException(SiloFailure.Other, 422, code: "validation_failed");
		}

		var signed = Signature(query);
		var limit = int.Parse(query["limit"] ?? "50", System.Globalization.CultureInfo.InvariantCulture);
		var offset = 0;
		var fence = Generation; // no cursor: the list as it is now
		if (query["cursor"] is { } cursor)
		{
			if (InvalidCursors > 0)
			{
				InvalidCursors--;
				throw new SiloException(SiloFailure.Other, 400, code: "invalid_cursor");
			}

			if (Decode(cursor) is not { } read || read.Signature != signed)
			{
				throw new SiloException(SiloFailure.Other, 400, code: "invalid_cursor");
			}

			offset = read.Offset;
			fence = read.Fence;
		}

		list = At(list, fence);

		if (query["seek"] is { } seek)
		{
			offset = int.Parse(seek, System.Globalization.CultureInfo.InvariantCulture);
		}

		var skip = query["skip_total"] == "true";
		var window = Encode(signed, 0, fence);
		if (offset >= list.Count && offset > 0)
		{
			return JsonDocument.Parse(new JsonObject { ["window_cursor"] = window, ["items"] = new JsonArray(), ["page"] = new JsonObject { ["has_more"] = false }, ["total"] = 0, ["total_exact"] = false }.ToJsonString());
		}

		var page = list.Skip(offset).Take(limit).Select(x => (JsonNode)x.DeepClone()).ToArray();
		var more = offset + limit < list.Count;
		var body = new JsonObject
		{
			["window_cursor"] = window,
			["items"] = new JsonArray(page),
			["page"] = more ? new JsonObject { ["has_more"] = true, ["next_cursor"] = Encode(signed, offset + limit, fence) } : new JsonObject { ["has_more"] = false },
			["total"] = skip ? 0 : list.Count,
			["total_exact"] = !skip,
		};
		return JsonDocument.Parse(body.ToJsonString());
	}

	private static string Signature(NameValueCollection query) =>
		string.Join('&', query.AllKeys.Where(k => k is not null and not "cursor" and not "seek" and not "skip_total").Order(StringComparer.Ordinal).Select(k => k + "=" + query[k]));

	private static string Encode(string signature, int offset, int fence) => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{offset}|{fence}|{signature}"));

	private static (int Offset, int Fence, string Signature)? Decode(string cursor)
	{
		try
		{
			var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|', 3);
			return parts.Length == 3 && int.TryParse(parts[0], out var offset) && int.TryParse(parts[1], out var fence) ? (offset, fence, parts[2]) : null;
		}
		catch (FormatException)
		{
			return null;
		}
	}
}
