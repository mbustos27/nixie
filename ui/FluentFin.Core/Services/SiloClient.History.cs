using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.13 (silo2, #14): one title of the profile's watch history on Silo: its card, and its latest watch.</summary>
/// <param name="Item">The card (a film, or a show for any of its episodes).</param>
/// <param name="WatchedAt">When the latest watch was recorded.</param>
/// <param name="Finished">Whether that watch counted as finished.</param>
/// <param name="Watched">What was watched: the film itself, or the show's episode (its Guid); null when it can't be told.</param>
public sealed record SiloHistoryEntry(BaseItemDto Item, DateTimeOffset WatchedAt, bool Finished, Guid? Watched);

/// <summary>Nixie 1.13 (silo2, #14): a page of the history, and where the next begins (null: none).</summary>
public sealed record SiloHistoryPage(IReadOnlyList<SiloHistoryEntry> Entries, string? Next);

/// <summary>
/// Nixie 1.13 (silo2, #14): the profile's watch history on Silo (<c>GET /history</c>, most recent watch first) and its Remove
/// (<c>POST /history/remove</c>). A removal hides the title's watches from the history: Silo chooses the cutoff when it runs, and nothing puts
/// them back, so the page asks first and offers no Undo. Silo marks it <c>non_retryable</c>: it is sent once.
/// </summary>
public interface ISiloHistory
{
	/// <summary>One page of the history (<paramref name="cursor"/> from the last; null for the first); null when it couldn't be read.</summary>
	Task<SiloHistoryPage?> ReadHistoryAsync(string? cursor, CancellationToken cancellationToken = default);

	/// <summary>
	/// Takes <paramref name="item"/>'s watches out of the history: a film's, or every episode of a show (or of one season or episode
	/// with <paramref name="wholeShow"/>, its whole show). True when Silo took it.
	/// </summary>
	Task<bool> RemoveFromHistoryAsync(BaseItemDto item, bool wholeShow = false, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.13 (silo2): the history of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloHistory
{
	public static ISiloHistory? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloHistory own => own,
		_ => null,
	};

	/// <summary>The page's title, and the Journal's button to it.</summary>
	public const string Title = "Watch history";

	/// <summary>The card menu's entry on the history page.</summary>
	public const string RemoveText = "Remove from watch history";

	/// <summary>What the removal does, before it runs (the confirm), with the title: a show's card takes every episode of it out.</summary>
	public static ConfirmPrompt RemovePrompt(BaseItemDto item) => new(
		"Remove from watch history?",
		item.Type == BaseItemDto_Type.Series
			? $"{ItemLabels.ActionTarget(item)} and every episode of it leave your watch history on Silo, on every device. This can't be undone."
			: $"{ItemLabels.ActionTarget(item)} leaves your watch history on Silo, on every device. This can't be undone.",
		"Remove");

	/// <summary>The notice once Silo took it.</summary>
	public static string Removed(BaseItemDto item) => $"{ItemLabels.ActionTarget(item)} is out of your watch history.";

	/// <summary>The page while the first page is read.</summary>
	public const string LoadingText = "Reading your watch history on Silo…";

	/// <summary>The page with nothing in the history.</summary>
	public const string EmptyText = "Nothing in your watch history yet. What you watch on Silo, on any device, shows here.";

	/// <summary>The page when the history couldn't be read (rule 11: what Nixie couldn't do, and what the user can do here).</summary>
	public const string FailedText = "Nixie couldn't read your watch history from Silo just now. Go back, then open it again in a minute.";
}

public sealed partial class SiloClient : ISiloHistory
{
	/// <summary>A page of the history (the contract's most).</summary>
	public const int HistoryPage = 100;

	public async Task<SiloHistoryPage?> ReadHistoryAsync(string? cursor, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			return null;
		}

		try
		{
			var path = $"/api/v2/history?limit={HistoryPage.ToString(CultureInfo.InvariantCulture)}&{HomePictures}" + (cursor is null ? "" : "&cursor=" + HomeJson.E(cursor));
			using var doc = await AskAsync(session, HttpMethod.Get, path, null, repeatable: true, cancellationToken, optional: cursor is not null);
			List<SiloHistoryEntry> entries = [];
			HashSet<Guid> seen = [];
			foreach (var card in HomeJson.Items(doc.RootElement))
			{
				if (session.Item(card, null) is not { Id: { } id } item || !seen.Add(id))
				{
					continue;
				}

				var watch = card.TryGetProperty("watch", out var w) && w.ValueKind == JsonValueKind.Object ? w : default;
				var at = HomeJson.Text(watch, "watched_at") is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
					? when
					: DateTimeOffset.MinValue;
				Guid? watched = HomeJson.Text(watch, "media_item_id") is { } media ? SiloIds.Compat(media.StartsWith("season-", StringComparison.Ordinal) ? SiloIdKind.Season : SiloIdKind.Item, media) : null;
				entries.Add(new SiloHistoryEntry(item, at, HomeJson.Flag(watch, "completed") == true, watched));
			}

			session.Saved();
			return new SiloHistoryPage(entries, HomeJson.NextCursor(doc.RootElement));
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the watch history", ex);
			return null;
		}
	}

	public async Task<bool> RemoveFromHistoryAsync(BaseItemDto item, bool wholeShow = false, CancellationToken cancellationToken = default)
	{
		if (item?.Id is not { } id || Writable(id) is not ({ } session, { } contentId))
		{
			return false;
		}

		// non_retryable (the OpenAPI): sent once, whatever comes back; a film or a show removes itself (a show expands to its episodes)
		var body = new { targets = new[] { new { content_id = contentId, scope = wholeShow ? "show" : "item" } } };
		var taken = await WriteAsync(session, HttpMethod.Post, "/api/v2/history/remove", body, repeatable: false, "a removal from the watch history", cancellationToken);
		if (taken)
		{
			_logger.LogInformation("[silo] a title left the watch history");
		}

		return taken;
	}
}
