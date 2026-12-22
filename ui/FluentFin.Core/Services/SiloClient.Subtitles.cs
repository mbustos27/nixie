using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22 (silo routes): whether the server searches for subtitles (SubtitleProviderStatus, <c>GET /api/v2/subtitles/providers/status</c>).</summary>
public sealed record SiloSubtitleProviders
{
	[JsonPropertyName("allowed")] public bool Allowed { get; init; }

	[JsonPropertyName("enabled")] public bool Enabled { get; init; }

	/// <summary>The providers the server asks (their names).</summary>
	[JsonPropertyName("providers")] public IReadOnlyList<string> Providers { get; init; } = [];

	[JsonPropertyName("revision")] public string Revision { get; init; } = "";

	[JsonPropertyName("schema_version")] public long SchemaVersion { get; init; }

	/// <summary><c>available</c>, <c>disabled</c>, <c>not_configured</c> or <c>unsupported</c>.</summary>
	[JsonPropertyName("state")] public string State { get; init; } = "";
}

/// <summary>Nixie 1.22 (silo routes): one subtitle a search found (SubtitleSearchResult). A download sends its members back as they came.</summary>
public sealed record SiloSubtitleFound
{
	[JsonPropertyName("id")] public string Id { get; init; } = "";

	[JsonPropertyName("provider")] public string Provider { get; init; } = "";

	/// <summary>A BCP 47 tag (<c>en</c>, <c>pt-BR</c>).</summary>
	[JsonPropertyName("language")] public string Language { get; init; } = "";

	[JsonPropertyName("release_name")] public string ReleaseName { get; init; } = "";

	[JsonPropertyName("format")] public string Format { get; init; } = "";

	[JsonPropertyName("score")] public double Score { get; init; }

	[JsonPropertyName("downloads")] public long Downloads { get; init; }

	[JsonPropertyName("hearing_impaired")] public bool HearingImpaired { get; init; }

	[JsonPropertyName("upload_date")] public DateTimeOffset? UploadDate { get; init; }
}

/// <summary>Nixie 1.22 (silo routes): searchSubtitles' answer (SubtitleSearchResults): what was found, and the providers' warnings (Silo's own words).</summary>
public sealed record SiloSubtitleSearch
{
	[JsonPropertyName("results")] public IReadOnlyList<SiloSubtitleFound> Results { get; init; } = [];

	[JsonPropertyName("warnings")] public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>Nixie 1.22 (silo routes): a subtitle's timing fix (SubtitleTiming).</summary>
public sealed record SiloSubtitleTiming
{
	[JsonPropertyName("offset_ms")] public long OffsetMs { get; init; }

	[JsonPropertyName("scale")] public double Scale { get; init; } = 1;
}

/// <summary>Nixie 1.22 (silo routes): a subtitle's alignment to the audio (SubtitleSyncJob): where it stands.</summary>
public sealed record SiloSubtitleSync
{
	[JsonPropertyName("id")] public string Id { get; init; } = "";

	[JsonPropertyName("subtitle_id")] public string SubtitleId { get; init; } = "";

	/// <summary><c>pending</c>, <c>running</c>, <c>synced</c>, <c>already_synced</c>, <c>no_match</c> or <c>failed</c>.</summary>
	[JsonPropertyName("status")] public string Status { get; init; } = "";

	/// <summary><c>auto</c> or <c>manual</c>.</summary>
	[JsonPropertyName("trigger")] public string Trigger { get; init; } = "";

	/// <summary><c>queued</c>, <c>analyzing</c> or <c>matching</c>, while it runs.</summary>
	[JsonPropertyName("phase")] public string? Phase { get; init; }

	[JsonPropertyName("progress")] public double? Progress { get; init; }

	[JsonPropertyName("confidence")] public double? Confidence { get; init; }

	/// <summary><c>subtitle_changed</c>, <c>no_audio</c>, <c>unavailable</c> or <c>error</c>, for one that failed.</summary>
	[JsonPropertyName("failure")] public string? Failure { get; init; }

	[JsonPropertyName("result")] public SiloSubtitleTiming? Result { get; init; }

	[JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; init; }

	[JsonPropertyName("finished_at")] public DateTimeOffset? FinishedAt { get; init; }
}

/// <summary>Nixie 1.22 (silo routes): a subtitle the server keeps for a file (StoredSubtitle), as a download answers it.</summary>
public sealed record SiloStoredSubtitle
{
	[JsonPropertyName("id")] public string Id { get; init; } = "";

	[JsonPropertyName("media_file_id")] public string MediaFileId { get; init; } = "";

	[JsonPropertyName("provider")] public string Provider { get; init; } = "";

	/// <summary>A BCP 47 tag; empty when the stored value isn't a recognizable language.</summary>
	[JsonPropertyName("language")] public string Language { get; init; } = "";

	[JsonPropertyName("format")] public string Format { get; init; } = "";

	[JsonPropertyName("release_name")] public string ReleaseName { get; init; } = "";

	[JsonPropertyName("score")] public double Score { get; init; }

	[JsonPropertyName("hearing_impaired")] public bool HearingImpaired { get; init; }

	[JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; init; }

	[JsonPropertyName("timing")] public SiloSubtitleTiming Timing { get; init; } = new();

	[JsonPropertyName("sync")] public SiloSubtitleSync? Sync { get; init; }
}

/// <summary>searchSubtitles' body (SubtitleSearchBody).</summary>
internal sealed record SiloSubtitleSearchBody
{
	[JsonPropertyName("media_file_id")] public required string MediaFileId { get; init; }

	[JsonPropertyName("languages")] public required IReadOnlyList<string> Languages { get; init; }
}

/// <summary>downloadSubtitle's body (SubtitleDownloadBody): the chosen result's members exactly as the search returned them.</summary>
internal sealed record SiloSubtitleDownloadBody
{
	[JsonPropertyName("media_file_id")] public required string MediaFileId { get; init; }

	[JsonPropertyName("provider")] public required string Provider { get; init; }

	[JsonPropertyName("subtitle_id")] public required string SubtitleId { get; init; }

	[JsonPropertyName("language")] public required string Language { get; init; }

	[JsonPropertyName("release_name")] public required string ReleaseName { get; init; }

	[JsonPropertyName("score")] public required double Score { get; init; }

	[JsonPropertyName("hearing_impaired")] public required bool HearingImpaired { get; init; }

	private sealed record Answer
	{
		[JsonPropertyName("subtitle")] public SiloStoredSubtitle? Subtitle { get; init; }
	}

	/// <summary>SubtitleDownloadResult's one member; an answer without it isn't the contract's.</summary>
	internal static SiloStoredSubtitle Stored(System.Text.Json.JsonElement root) =>
		SiloRoutes.Parse<Answer>(root).Subtitle is { Id.Length: > 0 } stored ? stored : throw new SiloException(SiloFailure.Malformed, 200);
}

/// <summary>
/// Nixie 1.22 (silo routes): Silo's subtitle search for a file (<c>/api/v2/subtitles</c>). The server searches its providers and keeps what
/// is downloaded with the file; no route gives a viewer the subtitle's text, so it reaches a player as a track of the file's next plan.
/// A Jellyfin server has none of it (<see cref="SiloSubtitleSearches.Of"/> is null there).
/// </summary>
public interface ISiloSubtitleSearch
{
	/// <summary>
	/// Whether the server searches for subtitles and this profile may (kept <see cref="SiloClient.RouteCapabilityKept"/>):
	/// <see cref="SiloRouteOutcome.NotOnServer"/> for a server without the route, or one where it isn't <c>available</c> and <c>enabled</c>
	/// (the value is set then too); <see cref="SiloRouteOutcome.NotAllowed"/> for a profile that may not.
	/// </summary>
	Task<SiloRouteResult<SiloSubtitleProviders>> SubtitleProvidersAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Subtitles for the file in these languages (<c>POST /api/v2/subtitles/search</c>; BCP 47 tags or ISO 639 codes, at most
	/// <see cref="SiloClient.SubtitleLanguagesMost"/>). Asked only when <see cref="SubtitleProvidersAsync"/> says it can be; a 404 is then the
	/// file's (<see cref="SiloRouteOutcome.NotFound"/>).
	/// </summary>
	Task<SiloRouteResult<SiloSubtitleSearch>> SearchSubtitlesAsync(string mediaFileId, IReadOnlyList<string> languages, CancellationToken cancellationToken = default);

	/// <summary>
	/// Has the server download <paramref name="chosen"/> for the file (<c>POST /api/v2/subtitles/download</c>): sent once, never again by
	/// itself (the contract: a retry can't recover an uncertain answer). The stored subtitle; it plays from the file's next plan.
	/// </summary>
	Task<SiloRouteResult<SiloStoredSubtitle>> DownloadSubtitleAsync(string mediaFileId, SiloSubtitleFound chosen, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.22 (silo routes): the subtitle search of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloSubtitleSearches
{
	public static ISiloSubtitleSearch? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloSubtitleSearch own => own,
		_ => null,
	};
}

public sealed partial class SiloClient : ISiloSubtitleSearch
{
	/// <summary>The most languages one search names (the contract's most).</summary>
	public const int SubtitleLanguagesMost = 100;

	private readonly KeptCapability<SiloSubtitleProviders> _subtitleProviders = new();

	public async Task<SiloRouteResult<SiloSubtitleProviders>> SubtitleProvidersAsync(CancellationToken cancellationToken = default)
	{
		var read = await CapabilityAsync(_subtitleProviders, "the subtitle search's status", "/api/v2/subtitles/providers/status", SiloRoutes.Parse<SiloSubtitleProviders>, cancellationToken)
			.ConfigureAwait(false);
		if (read is not { Ok: true, Value: { } said })
		{
			return read;
		}

		if (SiloRoutes.Standing(said.State, said.Allowed) is { } standing)
		{
			return new(standing, said, Status: 200, Code: said.State);
		}

		return said.Enabled ? read : new(SiloRouteOutcome.NotOnServer, said, Status: 200, Code: "not_enabled");
	}

	public async Task<SiloRouteResult<SiloSubtitleSearch>> SearchSubtitlesAsync(string mediaFileId, IReadOnlyList<string> languages, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(languages);
		var asked = languages.Select(x => x?.Trim() ?? "").Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(SubtitleLanguagesMost).ToList();
		if (string.IsNullOrWhiteSpace(mediaFileId) || asked.Count == 0)
		{
			return new(SiloRouteOutcome.Invalid, Code: "nothing_to_search");
		}

		var can = await SubtitleProvidersAsync(cancellationToken).ConfigureAwait(false);
		if (!can.Ok)
		{
			return can.As<SiloSubtitleSearch>();
		}

		// natural_idempotent in Silo's contract: asked once more after a short pause
		return await RouteAsync("a subtitle search", HttpMethod.Post, "/api/v2/subtitles/search", new SiloSubtitleSearchBody { MediaFileId = mediaFileId, Languages = asked },
			repeatable: true, named: true, SiloRoutes.Parse<SiloSubtitleSearch>, cancellationToken).ConfigureAwait(false);
	}

	public async Task<SiloRouteResult<SiloStoredSubtitle>> DownloadSubtitleAsync(string mediaFileId, SiloSubtitleFound chosen, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(chosen);
		// the contract's bounds (SubtitleDownloadBody): what Silo would answer 422 to is never sent
		if (string.IsNullOrWhiteSpace(mediaFileId) || chosen.Id is not { Length: > 0 } || chosen.Provider is not { Length: > 0 and <= 128 } || chosen.Language is not { Length: > 0 and <= 64 }
			|| chosen.ReleaseName is null
			|| !SiloLanguagePattern().IsMatch(chosen.Language) // SubtitleDownloadBody.language's pattern is the audio pref's (SiloClient.AudioPrefs.cs)
			|| chosen.ReleaseName.Length > 4096 || !double.IsFinite(chosen.Score))
		{
			return new(SiloRouteOutcome.Invalid, Code: "out_of_bounds");
		}

		var can = await SubtitleProvidersAsync(cancellationToken).ConfigureAwait(false);
		if (!can.Ok)
		{
			return can.As<SiloStoredSubtitle>();
		}

		var body = new SiloSubtitleDownloadBody
		{
			MediaFileId = mediaFileId,
			Provider = chosen.Provider,
			SubtitleId = chosen.Id,
			Language = chosen.Language,
			ReleaseName = chosen.ReleaseName,
			Score = chosen.Score,
			HearingImpaired = chosen.HearingImpaired,
		};
		return await RouteAsync("a subtitle's download", HttpMethod.Post, "/api/v2/subtitles/download", body, repeatable: false, named: true, SiloSubtitleDownloadBody.Stored, cancellationToken)
			.ConfigureAwait(false);
	}
}
