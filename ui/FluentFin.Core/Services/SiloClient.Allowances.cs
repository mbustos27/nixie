using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.13 (silo2, #13): how another profile of the household stands with a title (Silo's <c>TitleAllowanceProfile.state</c>).</summary>
public enum TitleStanding
{
	/// <summary><c>within_limits</c>: it sees the title.</summary>
	WithinLimits,

	/// <summary><c>allowed</c>, <c>allowed_by_collection</c>: it sees the title through an allowance.</summary>
	Allowed,

	/// <summary><c>above_limit</c>: hidden from it, above its rating or age limit.</summary>
	AboveLimit,

	/// <summary><c>no_library_access</c>: hidden from it, the title's library isn't one it can see.</summary>
	NoLibrary,
}

/// <summary>Nixie 1.13 (silo2, #13): one profile's standing with a title, and the limit behind it (its rating ceiling, its age limit).</summary>
public sealed record SiloTitleStanding(string Profile, TitleStanding Standing, string? MaxRating, int? MaxAge);

/// <summary>
/// Nixie 1.13 (silo2, #13): why a title is hidden from the household's other profiles (<c>catalog/items/{id}/title-allowances</c>). Silo answers
/// it only to a household manager (the account's primary profile), and only while title allowances are offered
/// (<c>/capabilities/title-allowances</c>, read once a sign-in): to anyone else nothing is asked. These are the household's own profiles and
/// limits, set in Silo's own apps; nothing here is the server's administration.
/// </summary>
public interface ISiloTitleAllowances
{
	/// <summary>The household's other profiles that don't see <paramref name="item"/> (a film or show), with why; empty when every one does; null when not offered or not read.</summary>
	Task<IReadOnlyList<SiloTitleStanding>?> HiddenFromAsync(BaseItemDto item, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.13 (silo2, #13): the title allowances of the client in use; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloTitleAllowances
{
	public static ISiloTitleAllowances? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloTitleAllowances own => own,
		_ => null,
	};

	/// <summary>
	/// The title page's line for a household manager: which profiles don't see it, and why, in the household's words (never the server's
	/// administration): "Hidden from Emma (above PG) and Sam (not in their libraries)". Null when every profile sees it.
	/// </summary>
	public static string? Line(IReadOnlyList<SiloTitleStanding>? hidden)
	{
		if (hidden is not { Count: > 0 })
		{
			return null;
		}

		var parts = hidden.Take(4).Select(x => $"{x.Profile} ({Why(x)})").ToList();
		if (hidden.Count > 4)
		{
			parts.Add($"{hidden.Count - 4} more");
		}

		var list = parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " and " + parts[^1];
		return $"Hidden from {list}.";
	}

	/// <summary>Why one profile doesn't see the title.</summary>
	public static string Why(SiloTitleStanding standing) => standing.Standing switch
	{
		TitleStanding.NoLibrary => "not in their libraries",
		_ when !string.IsNullOrEmpty(standing.MaxRating) && standing.MaxAge is { } age => $"above {standing.MaxRating} or age {age}",
		_ when !string.IsNullOrEmpty(standing.MaxRating) => $"above {standing.MaxRating}",
		_ when standing.MaxAge is { } age => $"above age {age}",
		_ => "above its limits",
	};

	/// <summary>
	/// The 1.13 (silo2, #13) words for a title a limited profile can't open (Silo hides what is above the profile's limits, so its page has
	/// nothing to read): what Nixie couldn't do, and why it may be, in place of "Silo doesn't have it any more".
	/// </summary>
	public const string LockedText = "Silo doesn't show it to this profile. It may be above the profile's age or rating limits, or no longer on Silo; go back to pick another.";

	/// <summary>
	/// 1.13 (silo2, #13): the app's sign-in is a native Silo one whose profile has age or rating limits (as last read): a title Silo won't
	/// open may be above them. False on Jellyfin, and while they weren't read.
	/// </summary>
	public static bool LimitedNow() =>
		(Watchlists.App is ServerClient router ? router.Active : Watchlists.App) is SiloClient { LimitsKnown.Any: true };
}

public sealed partial class SiloClient : ISiloTitleAllowances
{
	// the capability, once a sign-in (its key): true when the profile may see standings
	private (string Key, bool May)? _allowances;

	public async Task<IReadOnlyList<SiloTitleStanding>?> HiddenFromAsync(BaseItemDto item, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || item?.Id is not { } id || item.Type is not (BaseItemDto_Type.Movie or BaseItemDto_Type.Series)
			|| ContentIdOf(session, id) is not { } contentId)
		{
			return null;
		}

		var key = HomeKey;
		try
		{
			if (_allowances is not { } known || known.Key != key)
			{
				// optional: the page shows without it
				using var capability = await AskAsync(session, HttpMethod.Get, "/api/v2/capabilities/title-allowances", null, repeatable: true, cancellationToken, optional: true);
				known = (key, HomeJson.Text(capability.RootElement, "state") == "available" && HomeJson.Flag(capability.RootElement, "allowed") == true);
				_allowances = known;
			}

			if (!known.May)
			{
				return null;
			}

			using var doc = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(contentId)}/title-allowances", null, repeatable: true, cancellationToken, optional: true);
			List<SiloTitleStanding> hidden = [];
			foreach (var profile in HomeJson.Items(doc.RootElement))
			{
				var standing = HomeJson.Text(profile, "state") switch
				{
					"above_limit" => TitleStanding.AboveLimit,
					"no_library_access" => TitleStanding.NoLibrary,
					"allowed" or "allowed_by_collection" => TitleStanding.Allowed,
					_ => TitleStanding.WithinLimits,
				};

				if (standing is TitleStanding.AboveLimit or TitleStanding.NoLibrary)
				{
					int? age = profile.TryGetProperty("max_advisory_age", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out var n) ? n : null;
					hidden.Add(new SiloTitleStanding(HomeJson.Text(profile, "name") ?? "A profile", standing, HomeJson.Text(profile, "max_content_rating"), age));
				}
			}

			return hidden;
		}
		catch (SiloException ex) when (ex.Status is 403 or 404 && !cancellationToken.IsCancellationRequested)
		{
			if (ex.Status == 403)
			{
				_allowances = (key, false); // not a household manager after all: nothing is asked again this sign-in
			}

			return null;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the household's title standings", ex);
			return null;
		}
	}
}
