using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.22 (silo routes): what the server offers of notifications (NotificationCapabilities, <c>GET /api/v2/notifications/capabilities</c>):
/// the members an app with an inbox reads. Its push, email, Discord and webhook channels don't fit a Windows app and are not read.
/// </summary>
public sealed record SiloNotificationCapabilities
{
	[JsonPropertyName("allowed")] public bool Allowed { get; init; }

	/// <summary><c>available</c>, <c>disabled</c>, <c>not_configured</c> or <c>unsupported</c>.</summary>
	[JsonPropertyName("state")] public string State { get; init; } = "";

	[JsonPropertyName("revision")] public string Revision { get; init; } = "";

	[JsonPropertyName("in_app")] public SiloNotificationInApp InApp { get; init; } = new();

	[JsonPropertyName("series")] public SiloNotificationSeries Series { get; init; } = new();
}

/// <summary>NotificationInAppCapability: whether the inbox is on.</summary>
public sealed record SiloNotificationInApp
{
	[JsonPropertyName("enabled")] public bool Enabled { get; init; }
}

/// <summary>NotificationSeriesCapability: what can be done per show.</summary>
public sealed record SiloNotificationSeries
{
	/// <summary>The list of shows whose new episodes can notify the profile is served.</summary>
	[JsonPropertyName("available")] public bool Available { get; init; }

	/// <summary>One show can be muted and unmuted.</summary>
	[JsonPropertyName("mute")] public bool Mute { get; init; }

	[JsonPropertyName("bulk_mute")] public bool BulkMute { get; init; }
}

/// <summary>
/// Nixie 1.22 (silo routes): one notification of the profile's inbox (NotificationItem). <see cref="Type"/>'s values and
/// <see cref="ReasonFlags"/>' keys are listed in no contract ("clients ignore keys they do not recognize"): a screen shows a type it doesn't
/// know plainly, by the titles the item carries.
/// </summary>
public sealed record SiloNotification
{
	[JsonPropertyName("id")] public string Id { get; init; } = "";

	[JsonPropertyName("type")] public string Type { get; init; } = "";

	[JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; init; }

	/// <summary>When it was read; null while unread.</summary>
	[JsonPropertyName("read_at")] public DateTimeOffset? ReadAt { get; init; }

	[JsonPropertyName("profile_id")] public string ProfileId { get; init; } = "";

	/// <summary>Event-specific reasons, as Silo sent them.</summary>
	[JsonPropertyName("reason_flags")] public IReadOnlyDictionary<string, JsonElement> ReasonFlags { get; init; } = new Dictionary<string, JsonElement>();

	[JsonPropertyName("series_id")] public string? SeriesId { get; init; }

	[JsonPropertyName("series_title")] public string? SeriesTitle { get; init; }

	[JsonPropertyName("episode_id")] public string? EpisodeId { get; init; }

	[JsonPropertyName("season_number")] public long? SeasonNumber { get; init; }

	[JsonPropertyName("episode_number")] public long? EpisodeNumber { get; init; }

	[JsonPropertyName("episode_title")] public string? EpisodeTitle { get; init; }

	[JsonPropertyName("library_id")] public string? LibraryId { get; init; }

	[JsonPropertyName("poster_path")] public string? PosterPath { get; init; }

	/// <summary>A path on the server, or an absolute address.</summary>
	[JsonPropertyName("poster_url")] public string? PosterUrl { get; init; }

	[JsonPropertyName("poster_thumbhash")] public string? PosterThumbhash { get; init; }

	[JsonIgnore] public bool Unread => ReadAt is null;

	/// <summary>Never a title: its type and whether it is read.</summary>
	public override string ToString() => $"SiloNotification {{ {Type}, {(Unread ? "unread" : "read")} }}";
}

/// <summary>
/// Nixie 1.22 (silo routes): syncNotifications' answer (NotificationSyncOutputBody): a page of the inbox, the cursor to ask with next time
/// (<see cref="SyncCursor"/>), and the unread count.
/// </summary>
public sealed record SiloNotificationSync
{
	/// <summary>The answer is the inbox as it stands (a first sync, or one whose cursor Silo no longer knows), not changes since a cursor.</summary>
	[JsonPropertyName("initial_snapshot")] public bool InitialSnapshot { get; init; }

	[JsonPropertyName("items")] public IReadOnlyList<SiloNotification> Items { get; init; } = [];

	[JsonPropertyName("sync_cursor")] public string SyncCursor { get; init; } = "";

	[JsonPropertyName("unread_count")] public long UnreadCount { get; init; }

	[JsonPropertyName("page")] public SiloPage? Page { get; init; }

	public override string ToString() => $"SiloNotificationSync {{ {Items.Count} items, {UnreadCount.ToString(CultureInfo.InvariantCulture)} unread }}";
}

/// <summary>
/// Nixie 1.22 (silo routes): listNotifications' answer (NotificationListOutputBody): a page of the inbox and the cutoff a "mark all read"
/// sends back (<see cref="ReadCutoff"/>).
/// </summary>
public sealed record SiloNotificationList
{
	[JsonPropertyName("items")] public IReadOnlyList<SiloNotification> Items { get; init; } = [];

	[JsonPropertyName("read_cutoff")] public string ReadCutoff { get; init; } = "";

	[JsonPropertyName("page")] public SiloPage? Page { get; init; }

	public override string ToString() => $"SiloNotificationList {{ {Items.Count} items }}";
}

/// <summary>markNotificationsRead's body (NotificationReadAllInputBody).</summary>
internal sealed record SiloNotificationReadAllBody
{
	[JsonPropertyName("through")] public required string Through { get; init; }
}

/// <summary>
/// Nixie 1.22 (silo routes): the profile's notification inbox on Silo (<c>/api/v2/notifications</c>): plain requests with a sync cursor, no
/// socket. Every call asks the capability first (kept <see cref="SiloClient.RouteCapabilityKept"/>): a server without the inbox, or with it
/// off, answers <see cref="SiloRouteOutcome.NotOnServer"/> with nothing more sent, so a bell hides itself. A Jellyfin server has none of it
/// (<see cref="SiloNotifications.Of"/> is null there).
/// </summary>
public interface ISiloNotifications
{
	/// <summary>
	/// Whether the profile has an inbox here: <see cref="SiloRouteOutcome.NotOnServer"/> for a server without the route, or where it isn't
	/// <c>available</c> with <c>in_app.enabled</c> (the value is set then too); <see cref="SiloRouteOutcome.NotAllowed"/> for a profile that may not.
	/// </summary>
	Task<SiloRouteResult<SiloNotificationCapabilities>> NotificationCapabilitiesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// A page of the inbox since <paramref name="cursor"/> (<c>GET /api/v2/notifications/sync</c>; null: from the start), at most
	/// <paramref name="limit"/> items (1 to <see cref="SiloClient.NotificationsPageMost"/>).
	/// </summary>
	Task<SiloRouteResult<SiloNotificationSync>> SyncNotificationsAsync(string? cursor = null, int limit = SiloClient.NotificationsPage, CancellationToken cancellationToken = default);

	/// <summary>A page of the inbox (<c>GET /api/v2/notifications</c>), all of it or the unread ones, with the cutoff "mark all read" sends back.</summary>
	Task<SiloRouteResult<SiloNotificationList>> ListNotificationsAsync(bool unreadOnly = false, string? cursor = null, int limit = SiloClient.NotificationsPage,
		CancellationToken cancellationToken = default);

	/// <summary>How many are unread (<c>GET /api/v2/notifications/unread-count</c>), for a bell's badge.</summary>
	Task<SiloRouteResult<long>> UnreadNotificationsAsync(CancellationToken cancellationToken = default);

	/// <summary>Marks one read (<c>POST /api/v2/notifications/{id}/read</c>, 204). <see cref="SiloRouteOutcome.NotFound"/> for one the inbox doesn't have.</summary>
	Task<SiloRouteResult<bool>> MarkNotificationReadAsync(string id, CancellationToken cancellationToken = default);

	/// <summary>
	/// Marks all read up to <paramref name="through"/> (<c>POST /api/v2/notifications/read-all</c>, 204): a list's
	/// <see cref="SiloNotificationList.ReadCutoff"/>, so what arrived after the list was read stays unread.
	/// </summary>
	Task<SiloRouteResult<bool>> MarkNotificationsReadAsync(string through, CancellationToken cancellationToken = default);

	/// <summary>
	/// Mutes (<c>PUT</c>) or unmutes (<c>DELETE /api/v2/notifications/series/{series_id}/mute</c>) a show's new-episode notifications for the
	/// profile, by its Silo content id (a notification's <see cref="SiloNotification.SeriesId"/>). <see cref="SiloRouteOutcome.NotOnServer"/>
	/// with nothing sent when the capability says one show can't be muted; <see cref="SiloRouteOutcome.NotFound"/> for a show the profile may
	/// not see, or an item that isn't a show.
	/// </summary>
	Task<SiloRouteResult<bool>> MuteSeriesNotificationsAsync(string seriesContentId, bool muted, CancellationToken cancellationToken = default);

	/// <summary>The same for a show as the pages know it (its Guid); <see cref="SiloRouteOutcome.NotFound"/> with nothing sent for one with no Silo id.</summary>
	Task<SiloRouteResult<bool>> MuteSeriesNotificationsAsync(Guid seriesId, bool muted, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.22 (silo routes): the inbox of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloNotifications
{
	public static ISiloNotifications? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloNotifications own => own,
		_ => null,
	};
}

public sealed partial class SiloClient : ISiloNotifications
{
	/// <summary>A page of the inbox when the caller names no size (the contract's default).</summary>
	public const int NotificationsPage = 50;

	/// <summary>The most a page holds (the contract's most).</summary>
	public const int NotificationsPageMost = 200;

	private readonly KeptCapability<SiloNotificationCapabilities> _notificationCapabilities = new();

	private sealed record NotificationCount
	{
		[JsonPropertyName("count")] public long? Count { get; init; }
	}

	public async Task<SiloRouteResult<SiloNotificationCapabilities>> NotificationCapabilitiesAsync(CancellationToken cancellationToken = default)
	{
		var read = await CapabilityAsync(_notificationCapabilities, "the notifications' capabilities", "/api/v2/notifications/capabilities", SiloRoutes.Parse<SiloNotificationCapabilities>,
			cancellationToken).ConfigureAwait(false);
		if (read is not { Ok: true, Value: { } said })
		{
			return read;
		}

		if (SiloRoutes.Standing(said.State, said.Allowed) is { } standing)
		{
			return new(standing, said, Status: 200, Code: said.State);
		}

		return said.InApp?.Enabled == true ? read : new(SiloRouteOutcome.NotOnServer, said, Status: 200, Code: "no_inbox");
	}

	// the inbox's calls ask the capability first: without it, the call's own outcome is the capability's
	private async Task<SiloRouteResult<T>> InboxAsync<T>(string what, HttpMethod method, string path, object? body, bool named, Func<JsonElement, T> read, CancellationToken cancellationToken,
		bool optional = false, Func<SiloNotificationCapabilities, bool>? needs = null)
	{
		var can = await NotificationCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
		if (!can.Ok)
		{
			return can.As<T>();
		}

		if (needs is not null && can.Value is { } said && !needs(said))
		{
			return new(SiloRouteOutcome.NotOnServer, Status: 200, Code: "not_offered");
		}

		// every one of them is a read or natural_idempotent in Silo's contract: asked once more after a short pause
		return await RouteAsync(what, method, path, body, repeatable: true, named, read, cancellationToken, optional).ConfigureAwait(false);
	}

	private static string PageQuery(string? cursor, int limit) =>
		"limit=" + Math.Clamp(limit, 1, NotificationsPageMost).ToString(CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(cursor) ? "" : "&cursor=" + HomeJson.E(cursor));

	public Task<SiloRouteResult<SiloNotificationSync>> SyncNotificationsAsync(string? cursor = null, int limit = NotificationsPage, CancellationToken cancellationToken = default) =>
		InboxAsync("the notifications' sync", HttpMethod.Get, "/api/v2/notifications/sync?" + PageQuery(cursor, limit), null, named: false, SiloRoutes.Parse<SiloNotificationSync>,
			cancellationToken, optional: true);

	public Task<SiloRouteResult<SiloNotificationList>> ListNotificationsAsync(bool unreadOnly = false, string? cursor = null, int limit = NotificationsPage,
		CancellationToken cancellationToken = default) =>
		InboxAsync("the notifications' list", HttpMethod.Get, "/api/v2/notifications?" + PageQuery(cursor, limit) + (unreadOnly ? "&status=unread" : ""), null, named: false,
			SiloRoutes.Parse<SiloNotificationList>, cancellationToken);

	public Task<SiloRouteResult<long>> UnreadNotificationsAsync(CancellationToken cancellationToken = default) =>
		InboxAsync("the unread notifications' count", HttpMethod.Get, "/api/v2/notifications/unread-count", null, named: false,
			root => SiloRoutes.Parse<NotificationCount>(root).Count is { } count and >= 0 ? count : throw new SiloException(SiloFailure.Malformed, 200), cancellationToken, optional: true);

	public Task<SiloRouteResult<bool>> MarkNotificationReadAsync(string id, CancellationToken cancellationToken = default) =>
		string.IsNullOrWhiteSpace(id)
			? Task.FromResult(new SiloRouteResult<bool>(SiloRouteOutcome.Invalid, Code: "no_id"))
			: InboxAsync("a notification's read mark", HttpMethod.Post, $"/api/v2/notifications/{HomeJson.E(id)}/read", null, named: true, _ => true, cancellationToken);

	public Task<SiloRouteResult<bool>> MarkNotificationsReadAsync(string through, CancellationToken cancellationToken = default) =>
		string.IsNullOrWhiteSpace(through)
			? Task.FromResult(new SiloRouteResult<bool>(SiloRouteOutcome.Invalid, Code: "no_cutoff"))
			: InboxAsync("the notifications' read-all", HttpMethod.Post, "/api/v2/notifications/read-all", new SiloNotificationReadAllBody { Through = through }, named: false, _ => true,
				cancellationToken);

	public Task<SiloRouteResult<bool>> MuteSeriesNotificationsAsync(string seriesContentId, bool muted, CancellationToken cancellationToken = default) =>
		string.IsNullOrWhiteSpace(seriesContentId)
			? Task.FromResult(new SiloRouteResult<bool>(SiloRouteOutcome.Invalid, Code: "no_id"))
			: InboxAsync(muted ? "a show's notifications' mute" : "a show's notifications' unmute", muted ? HttpMethod.Put : HttpMethod.Delete,
				$"/api/v2/notifications/series/{HomeJson.E(seriesContentId)}/mute", null, named: true, _ => true, cancellationToken, needs: said => said.Series?.Mute == true);

	public Task<SiloRouteResult<bool>> MuteSeriesNotificationsAsync(Guid seriesId, bool muted, CancellationToken cancellationToken = default) =>
		HomeSession is not { } session ? Task.FromResult(new SiloRouteResult<bool>(SiloRouteOutcome.SignedOut, Code: "no_session"))
		: session.NativeId(seriesId, SiloIdKind.Item) is { } contentId ? MuteSeriesNotificationsAsync(contentId, muted, cancellationToken)
		: Task.FromResult(new SiloRouteResult<bool>(SiloRouteOutcome.NotFound, Code: "no_silo_id"));
}
