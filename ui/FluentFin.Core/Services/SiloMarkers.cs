using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Mpv;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.10 (silo, B3): one of Silo's markers as Nixie's skip model has it: the segment type, its span, and who set it.</summary>
/// <param name="Type">Jellyfin's segment type: Silo's intro is <c>Intro</c>, its credits <c>Outro</c>, its recap <c>Recap</c>, its preview <c>Preview</c>.</param>
/// <param name="By"><c>manual</c> (set by hand on Silo) or <c>found</c> (Silo's detection or a marker provider).</param>
public sealed record SiloMarker(string Type, long StartTicks, long EndTicks, string By);

/// <summary>
/// Nixie 1.10 (silo, B3): one file's markers as read (none: an empty list), with the runtime they were read for, and the kinds Silo
/// holds an entry set by hand for (<paramref name="Manual"/>: <c>intro</c>, <c>credits</c>...; with times or without, a clear).
/// </summary>
public sealed record SiloFileMarkers(string FileId, IReadOnlyList<SiloMarker> Markers, long? RunTimeTicks = null, IReadOnlyList<string>? Manual = null)
{
	/// <summary>
	/// Whether Silo has its say on this kind (<c>intro</c>, <c>credits</c>, <c>recap</c>, <c>preview</c>): times for it, or an entry
	/// set by hand, also a clear (the review's Major 3: someone on Silo decided that part; Nixie never writes over it or offers to).
	/// </summary>
	public bool Has(string kind) => SiloMarkers.TypeOf(kind) is { } type && Markers.Any(x => x.Type == type) || (Manual ?? []).Contains(kind);

	/// <summary>A <c>FileMarkers</c> answer, read: its markers (<see cref="SiloMarkers.Map"/>) and its kinds set by hand.</summary>
	public static SiloFileMarkers Read(string fileId, JsonElement root, long? runTimeTicks) =>
		new(fileId, SiloMarkers.Map(root, runTimeTicks), runTimeTicks, SiloMarkers.ManualKinds(root));
}

/// <summary>
/// Nixie 1.10 (silo, B3): the offer to save a skip back to Silo for the season playing, as the viewer will be asked it: Silo's
/// <paramref name="Kind"/> (<c>intro</c> or <c>credits</c>), placed as a skip rule is (<paramref name="Anchor"/> <c>start</c>: seconds
/// from the start; <c>end</c>: seconds before the end), for the episodes of season <paramref name="SeasonId"/> only.
/// </summary>
public sealed record SiloSkipOffer(string Key, Guid SeriesId, string? SeriesName, string Kind, string Anchor, double StartS, double EndS, string Detail,
	Guid SeasonId, int? Season = null)
{
	/// <summary>The card's question, in the owner's plain words, for the season: "Save this skip to Silo for season 2?".</summary>
	public string Question => Season is { } n ? $"Save this skip to Silo for season {n}?" : "Save this skip to Silo for this season?";

	/// <summary>The card's third line: the save changes Silo for everyone who uses this server (never "your server").</summary>
	public const string ForEveryone = "It applies for everyone on this server.";
}

/// <summary>Nixie 1.10 (silo, B3): one file of a season's episodes, for the save: Silo's file id, its episode and its length.</summary>
public sealed record SiloEpisodeFile(string FileId, long? RunTimeTicks, Guid EpisodeId = default);

/// <summary>Nixie 1.10 (silo, B3): why a save to Silo stopped before the last episode.</summary>
public enum SiloSaveStop
{
	None,

	/// <summary>Silo said this profile may not edit markers (403).</summary>
	Refused,

	/// <summary>Silo asked for a pause longer than a save waits (429, 503), or the account's requests this hour are spent.</summary>
	Busy,

	/// <summary>No answer, the native session ended, the episodes couldn't be listed, or the player was left.</summary>
	Failed,
}

/// <summary>
/// Nixie 1.10 (silo, B3): what a save to Silo did, in episodes (an episode's versions are one): saved, already marked by Silo, not taken,
/// of how many, whether <see cref="SiloMarkers.SaveMost"/> cut it short, and why it stopped.
/// </summary>
public sealed record SiloSaveResult(string Kind, int Saved, int Had, int Unfit, int Total, SiloSaveStop Stop, bool Capped = false)
{
	/// <summary>The toast's words: what happened, and that the skip is still kept on this PC when Silo didn't take it all.</summary>
	public string Words
	{
		get
		{
			var part = Kind == SiloMarkers.Credits ? "the credits" : "an intro";
			var kept = "It's still skipped on this PC.";
			var episodes = (int n) => $"{n} {(n == 1 ? "episode" : "episodes")}";
			return Stop switch
			{
				SiloSaveStop.Refused when Saved > 0 => $"Saved to Silo for {episodes(Saved)}, then Silo didn't let this profile save more. {kept}",
				SiloSaveStop.Refused => $"Silo didn't let this profile save skips. {kept}",
				not SiloSaveStop.None when Saved > 0 => $"Saved to Silo for {Saved} of {episodes(Total)}, then Silo stopped answering. {kept}",
				not SiloSaveStop.None => $"Couldn't save to Silo just now. {kept}",
				_ when Saved > 0 && Capped => $"Saved to Silo for the first {episodes(Saved)} of this season (at most {SiloMarkers.SaveMost} at a time)",
				_ when Saved > 0 => $"Saved to Silo for {episodes(Saved)}",
				_ when Had > 0 && Unfit == 0 => $"Silo already has {part} for every episode",
				_ => $"Silo didn't take this skip for these episodes. {kept}",
			};
		}
	}
}

/// <summary>
/// Nixie 1.10 (silo, B3): Silo's own intro, credits, recap and preview markers, read and written through the kept native session
/// (<see cref="SiloSessions"/>) under the account's one request budget (<see cref="SiloBudget"/>).
/// <list type="bullet">
/// <item><b>Read by file:</b> <c>GET /api/v2/markers/files/{file id}</c>, the file id from the Jellyfin layer's
/// <c>MediaSources[].Path</c> (<c>/silo/{file id}.{container}</c>, jellycompat-api.md); the native item route wants Silo's own item
/// ids, which the layer doesn't give (404 for the layer's ids, seen on the QA server). Once per file, kept <see cref="KeepFor"/>, a
/// read in flight shared; bounded by <see cref="ReadWithin"/> and never asked while the account's budget is spent or held longer
/// than that: a late read just isn't used for that moment (<see cref="Mpv.SiloMarkerFeed"/>).</item>
/// <item><b>Mapped</b> to the skip model (<see cref="Map"/>): intro to Intro, credits to Outro, recap to Recap, preview to Preview;
/// a cleared or absent one (no times) is none.</item>
/// <item><b>Who may write</b> (<see cref="MayWriteAsync"/>): the contract's <c>marker_edit</c> permission (the account's, from
/// <c>GET /api/v2/account/me</c>), or an admin acting as administrator, which is on the household's primary profile. Seen on the QA
/// server: a user and an admin's second profile get 403, the admin's primary profile 200.</item>
/// <item><b>Written only after the viewer says yes</b> (<see cref="SaveAsync"/>): <c>PUT /api/v2/markers/files/{id}</c> for each
/// episode file that has no marker of that kind (read first: Silo's own markers are never written over), one at a time.</item>
/// </list>
/// Never logs a token, an address or a path; ids and counts only.
/// </summary>
public sealed class SiloMarkers
{
	public const string Intro = "intro", Credits = "credits", Recap = "recap", Preview = "preview";

	/// <summary>Silo's kinds and Jellyfin's segment types, in Silo's order.</summary>
	internal static readonly (string Kind, string Type)[] Kinds = [(Intro, "Intro"), (Credits, "Outro"), (Recap, "Recap"), (Preview, "Preview")];

	/// <summary>A file's markers are read again after this long (a replay within it asks nothing).</summary>
	public static readonly TimeSpan KeepFor = TimeSpan.FromHours(6);

	/// <summary>A read that takes longer is given up: playback never waits for it, and the next play asks again.</summary>
	public static readonly TimeSpan ReadWithin = TimeSpan.FromSeconds(10);

	/// <summary>The most files whose markers are kept at once.</summary>
	internal const int KeptMost = 4096;

	/// <summary>Whether the profile may write is asked again after this long (or a session change).</summary>
	public static readonly TimeSpan MayWriteFor = TimeSpan.FromMinutes(30);

	/// <summary>The most episodes one save writes (a longer season stops there, in its order, and the toast says so).</summary>
	public const int SaveMost = 300;

	/// <summary>Silo's check on credits (422 otherwise, seen on the QA server): 0:15 to 7:30.</summary>
	public const double CreditsShortest = 15, CreditsLongest = 450;

	private readonly ILogger _logger;
	private readonly ConcurrentDictionary<(string Key, string File), (DateTimeOffset At, SiloFileMarkers Markers)> _cache = new();
	private readonly ConcurrentDictionary<(string Key, string File), Lazy<Task<SiloFileMarkers?>>> _reading = new();
	private readonly ConcurrentDictionary<string, (DateTimeOffset At, bool May)> _mayWrite = new(StringComparer.Ordinal);

	public SiloMarkers(SiloSessions sessions, ILogger<SiloMarkers>? logger = null)
		: this((ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
	{
		Get = sessions.GetAsync;
		Put = sessions.PutAsync;
		Has = sessions.Has;
		ProfileOf = sessions.ProfileIdOf;
		BudgetOf = sessions.Budget;
		sessions.Changed += (_, _) => Forget();
	}

	/// <summary>Tests: every seam their own.</summary>
	internal SiloMarkers(ILogger logger) => _logger = logger;

	// ---- seams (tests) ----
	internal Func<string, string, CancellationToken, Task<JsonDocument>> Get { get; set; } = (_, _, _) => throw new SiloException(SiloFailure.Refused, code: "no_session");

	internal Func<string, string, object, CancellationToken, Task<JsonDocument>> Put { get; set; } = (_, _, _, _) => throw new SiloException(SiloFailure.Refused, code: "no_session");

	internal Func<string, bool> Has { get; set; } = _ => false;

	internal Func<string, string?> ProfileOf { get; set; } = _ => null;

	internal Func<string, SiloBudget> BudgetOf { get; set; } = SiloBudget.For;

	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	/// <summary>How long a read may take (tests shorten it).</summary>
	internal TimeSpan ReadLimit { get; set; } = ReadWithin;

	/// <summary>Whether <paramref name="key"/>'s server and user have a kept native Silo session (the server is Silo).</summary>
	public bool IsSilo(string key) => Has(key);

	/// <summary>A new or ended session (another profile may write differently): who may write is asked again.</summary>
	public void Forget() => _mayWrite.Clear();

	/// <summary>Jellyfin's segment type of Silo's kind; null for another.</summary>
	public static string? TypeOf(string kind) => Kinds.FirstOrDefault(x => x.Kind == kind).Type;

	/// <summary>
	/// Silo's file id in the stand-in path its Jellyfin layer gives every version (<c>/silo/{file id}.{container}</c>); null for any
	/// other path (a real Jellyfin, or none).
	/// </summary>
	public static string? FileIdOf(string? path)
	{
		if (path is null || !path.StartsWith("/silo/", StringComparison.Ordinal))
		{
			return null;
		}

		var name = path["/silo/".Length..];
		var dot = name.LastIndexOf('.');
		var id = dot > 0 ? name[..dot] : name;
		return id.Length is > 0 and <= 128 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? id : null;
	}

	/// <summary>
	/// The markers of a <c>FileMarkers</c> answer (<c>intro</c>, <c>credits</c>, <c>recap</c>, <c>preview</c>, and
	/// <c>marker_segments</c>, the effective occurrences in time order) as the skip model's: one per kind, in time order. A kind with
	/// no times (cleared, or none) is left out; credits or a preview with a start and no end run to <paramref name="runTimeTicks"/>.
	/// </summary>
	public static IReadOnlyList<SiloMarker> Map(JsonElement root, long? runTimeTicks)
	{
		var list = new List<SiloMarker>();
		if (root.ValueKind != JsonValueKind.Object)
		{
			return list;
		}

		foreach (var (kind, type) in Kinds)
		{
			var segment = root.TryGetProperty(kind, out var s) && s.ValueKind == JsonValueKind.Object ? s : default;
			var by = segment.ValueKind == JsonValueKind.Object && Text(segment, "source") is "manual" ? "manual" : "found";
			var start = Seconds(segment, "start_seconds");
			var end = Seconds(segment, "end_seconds");
			if (start is null && end is null && Occurrence(root, kind) is { } seen)
			{
				(start, end) = seen;
			}

			if (end is null && start is not null && kind is Credits or Preview && runTimeTicks is > 0)
			{
				end = runTimeTicks.Value / (double)TimeSpan.TicksPerSecond;
			}

			if (start is null && end is not null && kind is Intro or Recap)
			{
				start = 0; // the contract: an intro or a recap starts at zero when left out
			}

			if (start is not { } from || end is not { } to || to <= from)
			{
				continue;
			}

			list.Add(new SiloMarker(type, Ticks(from), Ticks(to), by));
		}

		return [.. list.OrderBy(x => x.StartTicks)];
	}

	private static (double, double?)? Occurrence(JsonElement root, string kind)
	{
		if (!root.TryGetProperty("marker_segments", out var all) || all.ValueKind != JsonValueKind.Array)
		{
			return null;
		}

		foreach (var one in all.EnumerateArray())
		{
			if (one.ValueKind == JsonValueKind.Object && Text(one, "kind") == kind && Seconds(one, "start_seconds") is { } start)
			{
				return (start, Seconds(one, "end_seconds"));
			}
		}

		return null;
	}

	/// <summary>
	/// The kinds a <c>FileMarkers</c> answer holds an entry set by hand for (its <c>source</c> is <c>manual</c>): with times, or a clear
	/// (Silo keeps a clear as a manual entry with no times, seen on the QA server; <c>DELETE</c> leaves it so). Someone on Silo decided
	/// that part: the review's Major 3.
	/// </summary>
	public static IReadOnlyList<string> ManualKinds(JsonElement root) =>
		root.ValueKind != JsonValueKind.Object ? [] :
		[.. Kinds.Select(x => x.Kind).Where(kind => root.TryGetProperty(kind, out var s) && Text(s, "source") == "manual")];

	private static long Ticks(double seconds) => (long)Math.Round(seconds * TimeSpan.TicksPerSecond);

	private static double? Seconds(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
			&& double.IsFinite(d) && d >= 0 && d < 24 * 3600 ? d : null;

	private static string? Text(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private static bool Flag(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

	/// <summary>The markers kept for this file, if they were read within <see cref="KeepFor"/>.</summary>
	public SiloFileMarkers? Cached(string key, string fileId) =>
		_cache.TryGetValue((key, fileId), out var kept) && Now() - kept.At < KeepFor ? kept.Markers : null;

	/// <summary>
	/// The file's markers: kept ones (<see cref="KeepFor"/>), or one read of Silo's own API, shared by everyone asking meanwhile. Null when
	/// they can't be had now: no native session, the account's requests this hour spent, a pause Silo asked for that outlasts
	/// <see cref="ReadWithin"/>, a read that takes longer, or one that failed (logged; asked again at the next play). Silo answering
	/// that it doesn't know the file (404) is no markers, kept. Never throws.
	/// </summary>
	public Task<SiloFileMarkers?> ReadAsync(string key, string fileId, long? runTimeTicks = null, CancellationToken cancellationToken = default)
	{
		if (Cached(key, fileId) is { } kept)
		{
			return Task.FromResult<SiloFileMarkers?>(kept);
		}

		var lazy = _reading.GetOrAdd((key, fileId), k => new Lazy<Task<SiloFileMarkers?>>(() => ReadOnceAsync(k.Key, k.File, runTimeTicks)));
		return cancellationToken.CanBeCanceled ? lazy.Value.WaitAsync(cancellationToken).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : null, TaskScheduler.Default) : lazy.Value;
	}

	private async Task<SiloFileMarkers?> ReadOnceAsync(string key, string fileId, long? runTimeTicks)
	{
		// never finished before it is in _reading: its own removal below must find it (else a quick "null" would be kept there)
		await Task.Yield();
		var watch = Stopwatch.StartNew();
		try
		{
			if (!Has(key))
			{
				return null;
			}

			var budget = BudgetOf(key);
			if (budget.Spent || budget.Left > ReadLimit)
			{
				_logger.LogInformation("[silo] markers of file {File} not read now: {Why}", fileId, budget.Spent ? "the account's requests this hour are spent" : "Silo asked for a pause");
				return null;
			}

			using var bound = new CancellationTokenSource(ReadLimit);
			SiloFileMarkers read;
			try
			{
				using var doc = await Get(key, "/api/v2/markers/files/" + Uri.EscapeDataString(fileId), bound.Token).ConfigureAwait(false);
				read = SiloFileMarkers.Read(fileId, doc.RootElement, runTimeTicks);
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Other && ex.Status == 404)
			{
				read = new SiloFileMarkers(fileId, [], runTimeTicks); // Silo knows no such file: no markers
			}

			if (_cache.Count >= KeptMost)
			{
				_cache.Clear(); // a run that played thousands of files: start again (each is one small read)
			}

			_cache[(key, fileId)] = (Now(), read);
			_logger.LogInformation("[silo] markers of file {File} read in {Ms} ms: {Kinds}", fileId, watch.ElapsedMilliseconds,
				read.Markers.Count == 0 ? "none" : string.Join(", ", read.Markers.Select(x => $"{x.Type} ({x.By})")));
			return read;
		}
		catch (OperationCanceledException)
		{
			_logger.LogInformation("[silo] markers of file {File} not used: the read took longer than {Seconds} s", fileId, ReadLimit.TotalSeconds);
			return null;
		}
		catch (Exception ex)
		{
			_logger.LogInformation("[silo] markers of file {File} couldn't be read ({Error}); asked again at the next play", fileId, ex is SiloException silo ? silo.Message : ex.GetType().Name);
			return null;
		}
		finally
		{
			_reading.TryRemove((key, fileId), out _);
		}
	}

	/// <summary>
	/// Whether this profile may write Silo's markers (the contract: <c>marker_edit</c>, held by the account after its access group's
	/// mask; an admin's role grants it only while it acts as administrator, on the primary profile). Asked once per
	/// <see cref="MayWriteFor"/> and session; false when it can't be told (never offer what may be refused). Never throws.
	/// </summary>
	public async Task<bool> MayWriteAsync(string key, CancellationToken cancellationToken = default)
	{
		if (!Has(key))
		{
			return false;
		}

		if (_mayWrite.TryGetValue(key, out var known) && Now() - known.At < MayWriteFor)
		{
			return known.May;
		}

		var may = false;
		try
		{
			using var me = await Get(key, "/api/v2/account/me", cancellationToken).ConfigureAwait(false);
			var root = me.RootElement;
			if (root.TryGetProperty("permissions", out var permissions) && permissions.ValueKind == JsonValueKind.Array
				&& permissions.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == "marker_edit"))
			{
				may = true;
			}
			else if (Text(root, "role") == "admin" && ProfileOf(key) is { } profile)
			{
				using var profiles = await Get(key, "/api/v2/profiles", cancellationToken).ConfigureAwait(false);
				may = profiles.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
					&& items.EnumerateArray().Any(x => Text(x, "id") == profile && Flag(x, "is_primary"));
			}

			_mayWrite[key] = (Now(), may);
			_logger.LogInformation("[silo] this profile {May} save skips to Silo", may ? "may" : "may not");
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			_logger.LogInformation("[silo] whether this profile may save skips to Silo couldn't be told ({Error}); not offered", ex is SiloException silo ? silo.Message : ex.GetType().Name);
		}

		return may;
	}

	/// <summary>
	/// The offer for a <c>skip_suggestion</c> (the same skip by hand in two episodes of a show), for the season playing
	/// (<paramref name="seasonId"/>), or null when there is none to make: not a Silo server, no season known, a part that is neither
	/// Silo's intro (near the start) nor its credits (near the end, 0:15 to 7:30), Silo already has its say on that kind for the file
	/// (times, or an entry set or cleared by hand; or its markers aren't known: never guess), the episode's length unknown for credits,
	/// or a profile that may not write. Never throws.
	/// </summary>
	public async Task<SiloSkipOffer?> OfferAsync(string key, BridgeSkipSuggestion suggestion, SiloFileMarkers? fileMarkers, Guid? seasonId, int? season = null,
		CancellationToken cancellationToken = default)
	{
		try
		{
			if (!Has(key) || fileMarkers is null || seasonId is not { } seasonGuid || seasonGuid == Guid.Empty || !Guid.TryParse(suggestion.SeriesId, out var series))
			{
				return null;
			}

			var kind = suggestion.Anchor switch
			{
				SkipRuleWords.Start => Intro,
				SkipRuleWords.End => Credits,
				_ => null,
			};
			var length = TimeSpan.FromTicks(suggestion.EndTicks - suggestion.StartTicks).TotalSeconds;
			if (kind is null || length <= 0 || kind == Credits && length is < CreditsShortest or > CreditsLongest || fileMarkers.Has(kind))
			{
				return null;
			}

			double startS, endS;
			if (kind == Intro)
			{
				(startS, endS) = (Seconds(suggestion.StartTicks), Seconds(suggestion.EndTicks));
			}
			else if (fileMarkers.RunTimeTicks is > 0 and var runtime)
			{
				(startS, endS) = (Seconds(runtime - suggestion.StartTicks), Math.Max(0, Seconds(runtime - suggestion.EndTicks)));
			}
			else
			{
				return null;
			}

			if (!await MayWriteAsync(key, cancellationToken).ConfigureAwait(false))
			{
				return null;
			}

			var span = SkipRuleText.Span(suggestion.StartTicks, suggestion.EndTicks);
			var detail = $"{span} as {(kind == Intro ? "the intro" : "the credits")} of each episode";
			return new SiloSkipOffer(key, series, suggestion.SeriesName, kind, suggestion.Anchor, startS, endS, detail, seasonGuid, season);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogInformation("[silo] no offer to save the skip to Silo ({Error})", ex.GetType().Name);
			return null;
		}
	}

	private static double Seconds(long ticks) => Math.Round(TimeSpan.FromTicks(ticks).TotalSeconds, 2);

	/// <summary>A pause Silo asks for that a save waits out once (longer: it stops, Busy).</summary>
	public static readonly TimeSpan SaveWaitsAtMost = TimeSpan.FromSeconds(10);

	/// <summary>
	/// The viewer said yes: <paramref name="offer"/>'s part is written to Silo as a manual marker for each episode of the season playing
	/// (<paramref name="episodes"/>: the layer's episodes of <see cref="SiloSkipOffer.SeasonId"/> with their versions, one Jellyfin-layer
	/// read, counted in the account's budget; at most <see cref="SaveMost"/> episodes) where Silo has no say on that kind, one file at a
	/// time: each file's markers are read first and Silo's own are never written over, an entry set or cleared by hand included. Credits
	/// are placed from each episode's own end. A 429 or 503 is waited out once when its pause is <see cref="SaveWaitsAtMost"/> or less,
	/// and the file read again before it is written; a longer one stops the save (Busy), as do the account's requests spent, a refusal
	/// (403: the profile may not, and isn't offered again this session), no answer, or <paramref name="cancellationToken"/> (the player
	/// left). A file whose part Silo won't take (422) is passed. Counted in episodes: an episode is saved when one of its versions was.
	/// Never throws.
	/// </summary>
	public async Task<SiloSaveResult> SaveAsync(SiloSkipOffer offer, Func<Guid, Guid, CancellationToken, Task<IReadOnlyList<SiloEpisodeFile>?>> episodes,
		CancellationToken cancellationToken = default)
	{
		var watch = Stopwatch.StartNew();
		var outcome = new Dictionary<Guid, int>(); // per episode: 3 saved, 2 had, 1 not taken (the best of its versions)
		void Note(SiloEpisodeFile file, int what) => outcome[file.EpisodeId] = Math.Max(outcome.GetValueOrDefault(file.EpisodeId), what);
		var stop = SiloSaveStop.None;
		var capped = false;
		var total = 0;
		var budget = BudgetOf(offer.Key);
		try
		{
			budget.Count(); // the layer's read of the season's episodes
			var all = await episodes(offer.SeriesId, offer.SeasonId, cancellationToken).ConfigureAwait(false);
			if (all is null)
			{
				return new SiloSaveResult(offer.Kind, 0, 0, 0, 0, SiloSaveStop.Failed);
			}

			var kept = all.Select(x => x.EpisodeId).Distinct().Take(SaveMost).ToHashSet();
			capped = all.Select(x => x.EpisodeId).Distinct().Count() > kept.Count;
			total = kept.Count;
			foreach (var file in all.Where(x => kept.Contains(x.EpisodeId)).DistinctBy(x => x.FileId))
			{
				cancellationToken.ThrowIfCancellationRequested();
				if (budget.Spent)
				{
					stop = SiloSaveStop.Busy;
					break;
				}

				if (Span(offer, file.RunTimeTicks) is not var (from, to))
				{
					Note(file, 1);
					continue;
				}

				var path = "/api/v2/markers/files/" + Uri.EscapeDataString(file.FileId);
				var body = new Dictionary<string, object> { [offer.Kind] = new Dictionary<string, double> { ["start_seconds"] = from, ["end_seconds"] = to } };
				var outcomeOfFile = await WriteOneAsync(offer, file, path, body, cancellationToken).ConfigureAwait(false);
				if (outcomeOfFile is { } done)
				{
					Note(file, done);
					continue;
				}

				stop = SiloSaveStop.Busy;
				break;
			}
		}
		catch (SiloException ex)
		{
			if (ex.Status == 403)
			{
				_mayWrite[offer.Key] = (Now(), false);
			}

			stop = ex.Failure == SiloFailure.Busy ? SiloSaveStop.Busy : ex.Status == 403 ? SiloSaveStop.Refused : SiloSaveStop.Failed;
		}
		catch (OperationCanceledException)
		{
			_logger.LogInformation("[silo] saving the skip to Silo stopped: the player was left");
			stop = SiloSaveStop.Failed;
		}
		catch (Exception ex)
		{
			_logger.LogInformation("[silo] saving the skip to Silo stopped ({Error})", ex.GetType().Name);
			stop = SiloSaveStop.Failed;
		}

		var result = new SiloSaveResult(offer.Kind, outcome.Count(x => x.Value == 3), outcome.Count(x => x.Value == 2), outcome.Count(x => x.Value == 1),
			total, stop, capped);
		_logger.LogInformation("[silo] a skip saved to Silo as the {Kind} of season {Season} of series {Series} in {Ms} ms: {Saved} episodes saved, {Had} had one, {Unfit} not taken, of {Total}{Capped}{Stop}",
			offer.Kind, offer.SeasonId.ToString("N"), offer.SeriesId.ToString("N"), watch.ElapsedMilliseconds, result.Saved, result.Had, result.Unfit, result.Total,
			capped ? $" (the first {SaveMost})" : "", stop == SiloSaveStop.None ? "" : $"; stopped: {stop}");
		return result;
	}

	/// <summary>
	/// One file: read, and written when Silo has no say on that kind. 3 written, 2 Silo had it, 1 not taken (422, gone); null when Silo
	/// asked for a pause longer than a save waits. A 403 and other failures throw <see cref="SiloException"/>.
	/// </summary>
	private async Task<int?> WriteOneAsync(SiloSkipOffer offer, SiloEpisodeFile file, string path, object body, CancellationToken cancellationToken)
	{
		for (var attempt = 0; ; attempt++)
		{
			try
			{
				using (var now = await Get(offer.Key, path, cancellationToken).ConfigureAwait(false))
				{
					if (SiloFileMarkers.Read(file.FileId, now.RootElement, file.RunTimeTicks).Has(offer.Kind))
					{
						return 2;
					}
				}

				using var written = await Put(offer.Key, path, body, cancellationToken).ConfigureAwait(false);
				_cache[(offer.Key, file.FileId)] = (Now(), SiloFileMarkers.Read(file.FileId, written.RootElement, file.RunTimeTicks));
				return 3;
			}
			catch (SiloException gone) when (gone.Status == 404)
			{
				return 1; // Silo doesn't know the file (any more)
			}
			catch (SiloException unfitting) when (unfitting.Status is 400 or 422)
			{
				return 1;
			}
			catch (SiloException busy) when (busy.Failure == SiloFailure.Busy)
			{
				// not carried out: waited out once when short (the budget holds the next request that long), then the file is read
				// again before anything is written; a long pause, or a second one, stops the save
				var pause = busy.RetryAfter ?? BudgetOf(offer.Key).Left;
				if (attempt > 0 || pause > SaveWaitsAtMost)
				{
					return null;
				}
			}
		}
	}

	/// <summary>
	/// The episode files of the season a save writes (the layer's episodes of <paramref name="seasonId"/>, with their versions): only
	/// that season's own episodes (a special the server places in it, or another season's, is left out), in the season's order; every
	/// version's Silo file once, with its episode and length (else the episode's). Versions with no Silo path are left out.
	/// </summary>
	public static IReadOnlyList<SiloEpisodeFile> Files(IEnumerable<Jellyfin.Sdk.Generated.Models.BaseItemDto> episodes, Guid seasonId) =>
		[.. episodes.Where(e => e is not null && e.SeasonId == seasonId && e.Id is not null)
			.SelectMany(e => (e.MediaSources ?? []).Select(s => (File: FileIdOf(s.Path), Ticks: s.RunTimeTicks ?? e.RunTimeTicks, Episode: e.Id!.Value)))
			.Where(x => x.File is not null).Select(x => new SiloEpisodeFile(x.File!, x.Ticks, x.Episode)).DistinctBy(x => x.FileId)];

	/// <summary>Nixie 1.10 (silo, B3; the review's Minor 9): a Jellyfin-layer read made for Silo's markers counts in the account's one budget.</summary>
	public void CountLayerRead(string key) => BudgetOf(key).Count();

	/// <summary>The offer's part in one episode file, in seconds from its start; null when it doesn't fit there.</summary>
	internal static (double From, double To)? Span(SiloSkipOffer offer, long? runTimeTicks)
	{
		double? runtime = runTimeTicks is > 0 and var r ? r / (double)TimeSpan.TicksPerSecond : null;
		double from, to;
		if (offer.Anchor == SkipRuleWords.End)
		{
			if (runtime is not { } length)
			{
				return null;
			}

			(from, to) = (length - offer.StartS, length - offer.EndS);
			if (from < 0)
			{
				return null; // an episode shorter than the part's place from the end: it isn't there
			}
		}
		else
		{
			(from, to) = (offer.StartS, offer.EndS);
			if (runtime is { } length)
			{
				to = Math.Min(to, length);
			}
		}

		from = Math.Round(Math.Max(0, from), 2);
		to = Math.Round(to, 2);
		var span = to - from;
		if (span <= 0 || offer.Kind == Credits && span is < CreditsShortest or > CreditsLongest)
		{
			return null;
		}

		return (from, to);
	}
}
