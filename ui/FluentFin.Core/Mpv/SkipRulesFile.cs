using System.Text.Json;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.23 (the settings pass's second review): the shows that have skip rules, read from the backend's own file without
/// starting the backend. Find a setting looks for a show's name at the first word typed, and asking the backend
/// (<see cref="SkipRulesList.LoadAsync"/>) started it there and left it running until sign-out or exit, which undid 1.16's
/// "an idle Home carries no backend". The backend stays the file's only writer; this only reads (docs/BRIDGE.md §4
/// <c>skip_rules</c> names the exception), and the list itself, with each rule and its Forget, is still the backend's answer
/// once the person opens it. Nothing here throws, logs a name, or says a word on screen: a file that is missing, held by
/// another program, too large, not JSON or of a shape this doesn't know is no rows.
/// </summary>
public static class SkipRulesFile
{
	/// <summary>The backend's folder under the app's data folder (its <c>--config-dir</c>), and the file in it.</summary>
	public const string Folder = "mpv-backend";

	public const string Name = "skip-rules.json";

	/// <summary>A larger file isn't read (a real one is a few kilobytes: a show's entry is some hundred bytes).</summary>
	public const long MaxBytes = 4 * 1024 * 1024;

	public static string PathIn(string applicationData) => Path.Combine(applicationData, Folder, Name);

	/// <summary>
	/// The file, opened as a reader that is as little in the backend's way as Windows lets one be, and only for as long as
	/// reading its few kilobytes takes (<see cref="Read"/>). Shared for writing: the backend saves by putting a new file in this
	/// one's place (os.replace), which Windows refuses while any other handle is open, whatever it shares (measured:
	/// SkipRulesFileTests); the backend then writes the file in place instead (durable.replace_file, made for a virus scanner
	/// or an indexer holding it), and that needs the share. Shared for deleting: its renaming an unreadable file aside goes through.
	/// </summary>
	internal static FileStream Open(string path) =>
		new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

	// the file's bytes, with the handle shut again before anything is made of them; null for an empty or oversized file
	private static byte[]? Read(string path)
	{
		using var stream = Open(path);
		if (stream.Length is 0 or > MaxBytes)
		{
			return null;
		}

		var bytes = new byte[stream.Length];
		var read = 0;
		while (read < bytes.Length && stream.Read(bytes, read, bytes.Length - read) is > 0 and var n)
		{
			read += n;
		}

		return read == bytes.Length ? bytes : null; // cut short: it is being written now
	}

	/// <summary>
	/// One row per show of this account that the backend would list (it has a rule, a learned intro, a season that moves, or was
	/// answered "Never for this show"), sorted by name as the backend sorts them. The file's keys are
	/// <c>"&lt;server&gt;:&lt;user&gt;:&lt;series&gt;"</c>, the ids without dashes and in lower case: another server's or user's shows are not read.
	/// </summary>
	/// <returns>
	/// The rows; none when there is no file yet, no sign-in, or nothing of this sign-in in it; null when the file can't be read
	/// for what it holds (held by another program, empty, too large, not JSON, another shape), so nothing is known.
	/// </returns>
	public static IReadOnlyList<SkipRuleRow>? ShowsOf(string? path, string? serverId, string? userId)
	{
		if (string.IsNullOrEmpty(path))
		{
			return null;
		}

		if (Key(serverId) is not { } server || Key(userId) is not { } user)
		{
			return [];
		}

		try
		{
			if (!File.Exists(path))
			{
				return []; // nothing was ever kept
			}

			if (Read(path) is not { } bytes)
			{
				return null;
			}

			using var document = JsonDocument.Parse(bytes);
			if (document.RootElement.ValueKind != JsonValueKind.Object
				|| !document.RootElement.TryGetProperty("shows", out var shows) || shows.ValueKind != JsonValueKind.Object)
			{
				return null;
			}

			var prefix = $"{server}:{user}:";
			var found = new List<(string Name, string SeriesId, SkipRuleRow Row)>();
			foreach (var entry in shows.EnumerateObject())
			{
				if (!entry.Name.StartsWith(prefix, StringComparison.Ordinal) || entry.Name.Length == prefix.Length || entry.Value.ValueKind != JsonValueKind.Object)
				{
					continue;
				}

				var seriesId = entry.Name[prefix.Length..];
				var show = entry.Value;
				var rules = Rules(show);
				var intros = Intros(show);
				var refused = show.TryGetProperty("refused", out var no) && no.ValueKind == JsonValueKind.True;
				if (rules == 0 && intros == 0 && !refused)
				{
					continue; // only seeks being compared: the backend lists no such show
				}

				var name = show.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String ? named.GetString() : null;
				found.Add((name ?? "", seriesId, SkipRulesList.ShowRow(seriesId, name, rules, intros, refused)));
			}

			return [.. found.OrderBy(x => x.Name.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(x => x.SeriesId, StringComparer.Ordinal).Select(x => x.Row)];
		}
		catch (Exception) // held by another program, not JSON, a shape this doesn't know: nothing known, and no word of it
		{
			return null;
		}
	}

	/// <summary>An id as the backend keys it: no dashes, lower case; null for none.</summary>
	internal static string? Key(string? id) => id?.Trim().Replace("-", "", StringComparison.Ordinal).ToLowerInvariant() is { Length: > 0 } key ? key : null;

	// the rules that have an id and a place (the backend drops any other as it reads the file)
	private static int Rules(JsonElement show) =>
		show.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array
			? rules.EnumerateArray().Count(r => r.ValueKind == JsonValueKind.Object
				&& r.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
				&& r.TryGetProperty("anchor", out var anchor) && anchor.ValueKind == JsonValueKind.String && anchor.GetString() is SkipRuleWords.Start or SkipRuleWords.End)
			: 0;

	// the seasons with a learned intro, and those marked "moves" whose intro is gone (the backend lists both)
	private static int Intros(JsonElement show)
	{
		var seasons = new HashSet<string>(StringComparer.Ordinal);
		if (show.TryGetProperty("intros", out var intros) && intros.ValueKind == JsonValueKind.Object)
		{
			foreach (var intro in intros.EnumerateObject())
			{
				if (intro.Value.ValueKind == JsonValueKind.Object
					&& intro.Value.TryGetProperty("start", out var start) && start.ValueKind == JsonValueKind.Number
					&& intro.Value.TryGetProperty("end", out var end) && end.ValueKind == JsonValueKind.Number
					&& end.GetDouble() > start.GetDouble())
				{
					seasons.Add(intro.Name);
				}
			}
		}

		if (show.TryGetProperty("seasons", out var marks) && marks.ValueKind == JsonValueKind.Object)
		{
			foreach (var season in marks.EnumerateObject())
			{
				if (season.Value.ValueKind == JsonValueKind.Object && season.Value.TryGetProperty("moves", out var moves) && moves.ValueKind == JsonValueKind.True)
				{
					seasons.Add(season.Name);
				}
			}
		}

		return seasons.Count;
	}
}
