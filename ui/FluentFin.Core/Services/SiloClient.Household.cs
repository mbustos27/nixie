using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22 (silo routes): a page's cursor state (PageInfo); absent for a bounded list.</summary>
public sealed record SiloPage
{
	[JsonPropertyName("has_more")] public bool HasMore { get; init; }

	/// <summary>The cursor of the next page; absent on the last one.</summary>
	[JsonPropertyName("next_cursor")] public string? NextCursor { get; init; }

	/// <summary>The next page's cursor when there is one.</summary>
	[JsonIgnore] public string? Next => HasMore && !string.IsNullOrEmpty(NextCursor) ? NextCursor : null;
}

/// <summary>
/// Nixie 1.22 (silo routes): something playing on the signed-in account (PlaybackSession), the members "On your other devices" and Continue
/// here need: what plays, where it is, who plays it and on what. The session's network details (the address, the user agent), its login
/// name and its transcode's inner workings are not read: nothing here shows them.
/// </summary>
public sealed record SiloHouseholdSession
{
	/// <summary>The playback session.</summary>
	[JsonPropertyName("id")] public string Id { get; init; } = "";

	/// <summary>The content id of what plays (the episode for an episode); empty when unknown.</summary>
	[JsonPropertyName("media_item_id")] public string MediaItemId { get; init; } = "";

	[JsonPropertyName("media_file_id")] public string MediaFileId { get; init; } = "";

	/// <summary>The episode's or the item's title; empty when unknown.</summary>
	[JsonPropertyName("media_title")] public string MediaTitle { get; init; } = "";

	/// <summary><c>episode</c>, or the catalog item's type; empty when unknown.</summary>
	[JsonPropertyName("media_type")] public string MediaType { get; init; } = "";

	/// <summary>The show's title for an episode; empty otherwise.</summary>
	[JsonPropertyName("series_title")] public string SeriesTitle { get; init; } = "";

	[JsonPropertyName("season_number")] public long? SeasonNumber { get; init; }

	[JsonPropertyName("episode_number")] public long? EpisodeNumber { get; init; }

	[JsonPropertyName("position_seconds")] public double PositionSeconds { get; init; }

	/// <summary>The length in seconds of what <see cref="PositionSeconds"/> is measured against; null when unknown.</summary>
	[JsonPropertyName("file_duration")] public long? FileDurationSeconds { get; init; }

	[JsonPropertyName("is_paused")] public bool IsPaused { get; init; }

	[JsonPropertyName("started_at")] public DateTimeOffset? StartedAt { get; init; }

	[JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; init; }

	/// <summary>The profile playing; null when the session carries none.</summary>
	[JsonPropertyName("profile_id")] public string? ProfileId { get; init; }

	[JsonPropertyName("profile_name")] public string ProfileName { get; init; } = "";

	/// <summary>The app, as a display label (its name and version); empty when unknown.</summary>
	[JsonPropertyName("client_label")] public string ClientLabel { get; init; } = "";

	[JsonPropertyName("client_name")] public string ClientName { get; init; } = "";

	/// <summary>Whether the session takes remote control (Nixie sends none: its frames are in no contract).</summary>
	[JsonPropertyName("has_playback_control")] public bool HasPlaybackControl { get; init; }

	/// <summary>The title's card-size poster as a path on the server; empty when there is none.</summary>
	[JsonPropertyName("poster_url")] public string PosterUrl { get; init; } = "";

	/// <summary><c>direct</c>, <c>remux</c>, <c>direct_stream</c> or <c>transcode</c>; empty when unknown.</summary>
	[JsonPropertyName("effective_play_method")] public string EffectivePlayMethod { get; init; } = "";

	[JsonPropertyName("is_jellyfin_client")] public bool IsJellyfinClient { get; init; }

	/// <summary>Never a title, a name or an address.</summary>
	public override string ToString() => $"SiloHouseholdSession {{ {(IsPaused ? "paused" : "playing")}, {MediaType} }}";
}

/// <summary>Nixie 1.22 (silo routes): listHouseholdSessions' answer (PlaybackSessionCollection).</summary>
public sealed record SiloHouseholdSessions
{
	[JsonPropertyName("items")] public IReadOnlyList<SiloHouseholdSession> Items { get; init; } = [];

	[JsonPropertyName("page")] public SiloPage? Page { get; init; }

	public override string ToString() => $"SiloHouseholdSessions {{ {Items.Count} }}";
}

/// <summary>
/// Nixie 1.22 (silo routes): what is playing on the signed-in account's devices (<c>GET /api/v2/profiles/household/sessions</c>), read only.
/// Silo serves it "for a household manager": a profile that isn't one is expected to get a 403, which is a normal outcome here
/// (<see cref="SiloRouteOutcome.NotAllowed"/>: the screen hides itself or falls back to the profile's own progress), never an error. A
/// Jellyfin server has none of it (<see cref="SiloHousehold.Of"/> is null there).
/// </summary>
public interface ISiloHousehold
{
	/// <summary>The account's live playback sessions, this device's own among them (the caller leaves it out by its session id).</summary>
	Task<SiloRouteResult<SiloHouseholdSessions>> HouseholdSessionsAsync(CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.22 (silo routes): the household's sessions of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloHousehold
{
	public static ISiloHousehold? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloHousehold own => own,
		_ => null,
	};
}

public sealed partial class SiloClient : ISiloHousehold
{
	// optional: a row a page can do without isn't asked once the hour's reads are spent or while a pause holds them (it is Busy then)
	public Task<SiloRouteResult<SiloHouseholdSessions>> HouseholdSessionsAsync(CancellationToken cancellationToken = default) =>
		RouteAsync("the household's sessions", HttpMethod.Get, "/api/v2/profiles/household/sessions", null, repeatable: true, named: false, SiloRoutes.Parse<SiloHouseholdSessions>,
			cancellationToken, optional: true);
}
