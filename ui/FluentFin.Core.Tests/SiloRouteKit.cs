using System.Text.Json;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.22 (silo routes): what the new routes' tests share: Silo's problem document, the refusals every call tells apart, a clock.</summary>
internal static class SiloRouteKit
{
	/// <summary>Silo's problem document (Problem: <c>type</c>, <c>title</c>, <c>status</c>, <c>detail</c>, <c>instance</c>).</summary>
	public static string Problem(string code, int status) =>
		$$"""{"type": "https://siloserver.org/docs/api/v2/problems/{{code}}", "title": "x", "status": {{status}}, "detail": "d", "instance": "urn:silo:request:000000000000000000000003"}""";

	public static FakeHomeSession.Reply Refusal(int status, int? retryAfterSeconds = null) =>
		new(status, Problem(status == 404 ? "not_found" : "refused", status), retryAfterSeconds is { } s ? TimeSpan.FromSeconds(s) : null);

	/// <summary>
	/// Every documented refusal of a route that names nothing, and what the caller is told: status, the <c>Retry-After</c> in seconds (a long
	/// one, so nothing is asked again), the outcome.
	/// </summary>
	public static TheoryData<int, int?, SiloRouteOutcome> Refusals => new()
	{
		{ 400, null, SiloRouteOutcome.Invalid },
		{ 401, null, SiloRouteOutcome.SignedOut },
		{ 403, null, SiloRouteOutcome.NotAllowed },
		{ 404, null, SiloRouteOutcome.NotOnServer },
		{ 406, null, SiloRouteOutcome.Invalid },
		{ 422, null, SiloRouteOutcome.Invalid },
		{ 429, 120, SiloRouteOutcome.Busy },
		{ 500, null, SiloRouteOutcome.ServerFault },
		{ 501, null, SiloRouteOutcome.NotOnServer },
		{ 503, 90, SiloRouteOutcome.Busy },
	};

	/// <summary>The outcome, and for a pause its <c>Retry-After</c>; never a value.</summary>
	public static void AssertRefused<T>(SiloRouteResult<T> result, int status, int? retryAfterSeconds, SiloRouteOutcome outcome)
	{
		Assert.Equal(outcome, result.Outcome);
		Assert.False(result.Ok);
		Assert.Equal(status, result.Status);
		Assert.Equal(retryAfterSeconds is { } s ? TimeSpan.FromSeconds(s) : null, result.RetryAfter);
		Assert.Equal(outcome is SiloRouteOutcome.NotOnServer or SiloRouteOutcome.NotAllowed, result.Hide);
	}

	/// <summary>No line of the log holds any of <paramref name="secrets"/> (a title, a name, an id, a token, an address).</summary>
	public static void AssertNothingOf(CoreListLogger<SiloClient> log, params string[] secrets)
	{
		foreach (var (_, message, _) in log.Entries)
		{
			foreach (var secret in secrets)
			{
				Assert.DoesNotContain(secret, message, StringComparison.OrdinalIgnoreCase);
			}
		}
	}

	internal sealed class Clock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 20, 0, 0, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow() => Now;
	}
}

/// <summary>
/// Nixie 1.22 (silo routes): Silo's OpenAPI as the contract tests read it, when the file is on this PC (<c>briefs\silo\openapi-*.json</c>
/// in a folder above the tests, or the file <c>NIXIE_SILO_OPENAPI</c> names). It is not in the repository (Silo's document, kept for
/// reference only): where it is absent, <see cref="Find"/> answers null and each contract test passes with nothing checked.
/// </summary>
internal static class SiloSpec
{
	private static readonly Lazy<JsonDocument?> s_doc = new(Load);

	private static JsonDocument? Load()
	{
		try
		{
			var file = Environment.GetEnvironmentVariable("NIXIE_SILO_OPENAPI");
			if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
			{
				file = null;
				for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null && file is null; folder = folder.Parent)
				{
					var silo = Path.Combine(folder.FullName, "briefs", "silo");
					file = Directory.Exists(silo) ? Directory.EnumerateFiles(silo, "openapi-*.json").OrderDescending(StringComparer.Ordinal).FirstOrDefault() : null;
				}
			}

			return file is null ? null : JsonDocument.Parse(File.ReadAllBytes(file));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	/// <summary>The operation; null when the document isn't on this PC. An operation the document lacks fails the test.</summary>
	public static SiloSpecOperation? Find(string method, string path)
	{
		if (s_doc.Value is not { } doc)
		{
			return null;
		}

		Assert.True(doc.RootElement.GetProperty("paths").TryGetProperty(path, out var item), $"the contract has no path {path}");
		Assert.True(item.TryGetProperty(method.ToLowerInvariant(), out var operation), $"the contract has no {method} {path}");
		return new SiloSpecOperation(doc.RootElement, item, operation);
	}
}

internal sealed class SiloSpecOperation(JsonElement root, JsonElement item, JsonElement operation)
{
	public JsonElement Resolve(JsonElement node)
	{
		while (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("$ref", out var reference))
		{
			var parts = reference.GetString()!.Split('/'); // #/components/<kind>/<name>
			node = root.GetProperty("components").GetProperty(parts[^2]).GetProperty(parts[^1]);
		}

		return node;
	}

	private IEnumerable<JsonElement> Parameters()
	{
		foreach (var owner in new[] { item, operation })
		{
			if (owner.TryGetProperty("parameters", out var list))
			{
				foreach (var parameter in list.EnumerateArray())
				{
					yield return Resolve(parameter);
				}
			}
		}
	}

	/// <summary>The names of the parameters in <paramref name="where"/> (query, path, header).</summary>
	public string[] Names(string where, bool requiredOnly = false) =>
		[.. Parameters().Where(x => x.GetProperty("in").GetString() == where && (!requiredOnly || x.TryGetProperty("required", out var r) && r.ValueKind == JsonValueKind.True))
			.Select(x => x.GetProperty("name").GetString()!)];

	/// <summary>The values a query parameter takes (its schema's <c>enum</c>).</summary>
	public string[] EnumOfQuery(string name) =>
		Enum(Resolve(Parameters().Single(x => x.GetProperty("in").GetString() == "query" && x.GetProperty("name").GetString() == name).GetProperty("schema")));

	public string[] Statuses => [.. operation.GetProperty("responses").EnumerateObject().Select(x => x.Name)];

	public string? RetrySafety => operation.TryGetProperty("x-silo-retry-safety", out var safety) ? safety.GetString() : null;

	public string? Class => operation.TryGetProperty("x-silo-class", out var who) ? who.GetString() : null;

	/// <summary>The JSON request body's schema.</summary>
	public JsonElement Body => Resolve(Resolve(operation.GetProperty("requestBody")).GetProperty("content").GetProperty("application/json").GetProperty("schema"));

	public bool HasBody => operation.TryGetProperty("requestBody", out _);

	/// <summary>The JSON answer's schema for <paramref name="status"/>.</summary>
	public JsonElement Answer(string status = "200") =>
		Resolve(Resolve(operation.GetProperty("responses").GetProperty(status)).GetProperty("content").GetProperty("application/json").GetProperty("schema"));

	public static string[] Required(JsonElement schema) =>
		schema.TryGetProperty("required", out var required) ? [.. required.EnumerateArray().Select(x => x.GetString()!)] : [];

	public static string[] Properties(JsonElement schema) =>
		schema.TryGetProperty("properties", out var properties) ? [.. properties.EnumerateObject().Select(x => x.Name)] : [];

	/// <summary>A member's schema; an array's is its items'.</summary>
	public JsonElement Member(JsonElement schema, string name)
	{
		var member = Resolve(schema.GetProperty("properties").GetProperty(name));
		return member.TryGetProperty("items", out var items) ? Resolve(items) : member;
	}

	public static string[] Enum(JsonElement schema) =>
		schema.TryGetProperty("enum", out var values) ? [.. values.EnumerateArray().Select(x => x.GetString()!)] : [];

	/// <summary>The members a record reads or writes, by their JSON names.</summary>
	public static string[] MembersOf<T>() =>
		[.. typeof(T).GetProperties().Select(x => x.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute), false).OfType<System.Text.Json.Serialization.JsonPropertyNameAttribute>().FirstOrDefault()?.Name).OfType<string>()];

	/// <summary>
	/// The record matches the schema: every member it names is one of the schema's, and (<paramref name="sent"/>: a request body) it names
	/// every member the schema requires.
	/// </summary>
	public static void AssertMatches<T>(JsonElement schema, bool sent = false)
	{
		var mine = MembersOf<T>();
		Assert.NotEmpty(mine);
		Assert.Empty(mine.Except(Properties(schema), StringComparer.Ordinal));
		if (sent)
		{
			Assert.Empty(Required(schema).Except(mine, StringComparer.Ordinal));
		}
	}
}
