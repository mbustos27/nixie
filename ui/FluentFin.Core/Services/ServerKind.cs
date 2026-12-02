using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.9.1 (silo): whether the server is a Silo server, from what a detail read already holds (no request of its own): Silo
/// gives an item's <c>Path</c> and each <c>MediaSources[].Path</c> a stand-in <c>/silo/{n}.{container}</c> and each version a
/// media-source id that is not the item's id (jellycompat-api.md 477-500; seen on the local Silo QA server). A real Jellyfin gives a
/// real path (or none to a non-administrator) and the item's own id to the first version. Used for logs and, later, for the
/// quirks (no playlists, no remote control); nothing is switched off by it yet.
/// </summary>
public static class ServerKind
{
	/// <summary>True when the item's paths are Silo's stand-ins.</summary>
	public static bool LooksLikeSilo(BaseItemDto? item)
	{
		if (item is null)
		{
			return false;
		}

		static bool Stand(string? path) => path is not null && path.StartsWith("/silo/", StringComparison.Ordinal);
		return Stand(item.Path) || (item.MediaSources?.Any(x => Stand(x.Path)) ?? false);
	}

	// the servers (by address) a read showed to be Silo: per server, so signing in to another one never carries it over
	private static readonly HashSet<string> s_silo = new(StringComparer.OrdinalIgnoreCase);

	private static string? Key(string? serverUrl) => Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) ? uri.Authority : null;

	/// <summary>Whether a read of this server showed it to be Silo.</summary>
	public static bool IsSilo(string? serverUrl)
	{
		lock (s_silo)
		{
			return Key(serverUrl) is { } key && s_silo.Contains(key);
		}
	}

	internal static void Note(BaseItemDto? item, ILogger logger, string? serverUrl)
	{
		if (Key(serverUrl) is { } key && LooksLikeSilo(item))
		{
			bool added;
			lock (s_silo)
			{
				added = s_silo.Add(key);
			}

			if (added)
			{
				logger.LogInformation("The server looks like a Silo server (stand-in file paths)");
			}
		}
	}

	/// <summary>A server is signed in to afresh: what was seen of it is forgotten (it may be another server at that address).</summary>
	internal static void Forget(string? serverUrl)
	{
		lock (s_silo)
		{
			if (Key(serverUrl) is { } key)
			{
				s_silo.Remove(key);
			}
		}
	}

	internal static void ForgetAll()
	{
		lock (s_silo)
		{
			s_silo.Clear();
		}
	}
}
