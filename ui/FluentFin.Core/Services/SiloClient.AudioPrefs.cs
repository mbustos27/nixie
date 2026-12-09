using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.13 (silo2, #3): the audio a profile picked in a show, as Silo keeps it (<c>AudioPreference</c>): its language, its place among the
/// show's audio tracks (0-based; -1 for none), and the track as it was described (its language, title, codec, channels, layout, default flag).
/// </summary>
public sealed record SiloAudioPref(string Language, int TrackIndex, SiloAudioTrack? Track, DateTimeOffset? UpdatedAt = null);

/// <summary>Nixie 1.13 (silo2, #3): an audio track as the backend describes it (Silo's <c>AudioTrackSignature</c>).</summary>
public sealed record SiloAudioTrack(string? Language, string? Title, string? Codec, int? Channels = null, string? Layout = null, bool? Default = null);

/// <summary>
/// Nixie 1.13 (silo2, #3): the audio picked per show, kept on Silo (<c>/audio-prefs/{series_id}</c>) so it follows the profile to its other
/// devices. Per show only: a library's default language is the qol stream's (Settings, on this PC). The backend asks through the bridge
/// (<c>get_audio_pref</c>, <c>set_audio_pref</c>: docs\BRIDGE.md section 7), and keeps its own per-show choice as the fallback.
/// </summary>
public interface ISiloAudioPrefs
{
	/// <summary>The show's kept audio: (true, the pref), (true, null) when Silo keeps none, (false, null) when it couldn't be read.</summary>
	Task<(bool Read, SiloAudioPref? Pref)> GetAudioPrefAsync(Guid seriesId, CancellationToken cancellationToken = default);

	/// <summary>Keeps <paramref name="pref"/> for the show on Silo; true when Silo took it.</summary>
	Task<bool> SetAudioPrefAsync(Guid seriesId, SiloAudioPref pref, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.13 (silo2): the audio prefs of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloAudioPrefs
{
	public static ISiloAudioPrefs? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloAudioPrefs own => own,
		_ => null,
	};
}

public sealed partial class SiloClient : ISiloAudioPrefs
{
	/// <summary>How long a show's pref is kept in memory (a play of the next episode asks nothing); a write of this PC's replaces it at once.</summary>
	public static readonly TimeSpan AudioPrefKept = TimeSpan.FromMinutes(10);

	private readonly Lock _audioLock = new();
	private readonly Dictionary<(string Key, Guid Series), (long At, SiloAudioPref? Pref)> _audioPrefs = [];

	public async Task<(bool Read, SiloAudioPref? Pref)> GetAudioPrefAsync(Guid seriesId, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || session.NativeId(seriesId, SiloIdKind.Item) is not { } contentId)
		{
			return (false, null);
		}

		var key = (HomeKey, seriesId);
		var now = Environment.TickCount64;
		lock (_audioLock)
		{
			if (_audioPrefs.TryGetValue(key, out var kept) && now - kept.At < (long)AudioPrefKept.TotalMilliseconds)
			{
				return (true, kept.Pref);
			}
		}

		try
		{
			// optional: a play's start doesn't wait out a pause for it (the backend then keeps to this PC's choice)
			using var doc = await AskAsync(session, HttpMethod.Get, $"/api/v2/audio-prefs/{HomeJson.E(contentId)}", null, repeatable: true, cancellationToken, optional: true);
			var pref = PrefOf(doc.RootElement);
			Keep(key, now, pref);
			return (true, pref);
		}
		catch (SiloException ex) when (ex.Status == 404 && !cancellationToken.IsCancellationRequested)
		{
			Keep(key, now, null); // none kept for the show
			return (true, null);
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("a show's audio choice", ex);
			return (false, null);
		}
	}

	public async Task<bool> SetAudioPrefAsync(Guid seriesId, SiloAudioPref pref, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || session.NativeId(seriesId, SiloIdKind.Item) is not { } contentId || pref is null)
		{
			return false;
		}

		// Silo's AudioPreferenceUpdate; natural_idempotent, so asked once more after a short pause. Nulls aren't written
		var body = new
		{
			audio_language = pref.Language ?? "",
			audio_track_index = Math.Max(-1, pref.TrackIndex),
			track_signature = pref.Track is { } t
				? new { language = t.Language, title = t.Title, codec = t.Codec, channels = t.Channels, layout = t.Layout, @default = t.Default }
				: null,
		};

		var taken = await WriteAsync(session, HttpMethod.Put, $"/api/v2/audio-prefs/{HomeJson.E(contentId)}", body, repeatable: true, "a show's audio choice", cancellationToken);
		if (taken)
		{
			Keep((HomeKey, seriesId), Environment.TickCount64, pref with { UpdatedAt = HomeTime.GetUtcNow() });
		}

		return taken;
	}

	private void Keep((string, Guid) key, long at, SiloAudioPref? pref)
	{
		lock (_audioLock)
		{
			if (_audioPrefs.Count > 500)
			{
				_audioPrefs.Clear();
			}

			_audioPrefs[key] = (at, pref);
		}
	}

	// Silo's AudioPreference
	internal static SiloAudioPref? PrefOf(JsonElement root)
	{
		if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("audio_track_index", out var index) || index.ValueKind != JsonValueKind.Number)
		{
			return null;
		}

		SiloAudioTrack? track = null;
		if (root.TryGetProperty("track_signature", out var s) && s.ValueKind == JsonValueKind.Object)
		{
			track = new SiloAudioTrack(HomeJson.Text(s, "language"), HomeJson.Text(s, "title"), HomeJson.Text(s, "codec"),
				s.TryGetProperty("channels", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var channels) ? channels : null,
				HomeJson.Text(s, "layout"), HomeJson.Flag(s, "default"));
		}

		var updated = HomeJson.Text(root, "updated_at") is { } text && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
			System.Globalization.DateTimeStyles.AssumeUniversal, out var when) ? when : (DateTimeOffset?)null;
		return new SiloAudioPref(HomeJson.Text(root, "audio_language") ?? "", index.TryGetInt32(out var i) ? i : -1, track, updated);
	}
}
