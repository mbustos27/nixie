using System.Text.Json;
using System.Text.RegularExpressions;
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

	// Nixie 1.14 (1.13's known issue: every Silo episode start waited for it): a show's read in flight. A play starts it as it goes out
	// (MpvQueue.StartAsync), and the backend's get_audio_pref, asked once the episode is read, joins it: one read, begun earlier
	private readonly Dictionary<(string Key, Guid Series), Task<(bool Read, SiloAudioPref? Pref)>> _audioReads = [];

	public Task<(bool Read, SiloAudioPref? Pref)> GetAudioPrefAsync(Guid seriesId, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || session.NativeId(seriesId, SiloIdKind.Item) is not { } contentId)
		{
			return Task.FromResult((false, (SiloAudioPref?)null));
		}

		var key = (HomeKey, seriesId);
		var now = Environment.TickCount64;
		Task<(bool Read, SiloAudioPref? Pref)>? read;
		lock (_audioLock)
		{
			if (_audioPrefs.TryGetValue(key, out var kept) && now - kept.At < (long)AudioPrefKept.TotalMilliseconds)
			{
				return Task.FromResult((true, kept.Pref));
			}

			if (!_audioReads.TryGetValue(key, out read))
			{
				// 124: on the thread pool, whoever asks (a play asks from the UI thread as it goes out). Silo answers 404 for a show
				// with no kept choice, the usual answer, and that came back up through four awaits on the UI thread, thrown again in
				// each (four first-chance lines in the log at the first such play). Here nothing of the read, and no exception of
				// it, runs on the caller's thread; its work starts once this lock is let go
				read = _audioReads[key] = Task.Run(() => ReadAudioPrefAsync(session, key, contentId, now));
			}
		}

		// a caller that stops waiting (the backend's call timed out) leaves the read to finish and be kept, for the next ask
		return read.WaitAsync(cancellationToken);
	}

	private async Task<(bool Read, SiloAudioPref? Pref)> ReadAudioPrefAsync(ISiloHomeSession session, (string, Guid) key, string contentId, long now)
	{
		try
		{
			// optional: a play's start doesn't wait out a pause for it (the backend then keeps to this PC's choice)
			using var doc = await AskAsync(session, HttpMethod.Get, $"/api/v2/audio-prefs/{HomeJson.E(contentId)}", null, repeatable: true, CancellationToken.None, optional: true);
			var pref = PrefOf(doc.RootElement);
			Keep(key, now, pref);
			return (true, pref);
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			Keep(key, now, null); // none kept for the show
			return (true, null);
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("a show's audio choice", ex);
			return (false, null);
		}
		finally
		{
			lock (_audioLock)
			{
				_audioReads.Remove(key);
			}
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
			audio_language = SiloAudioLanguage(pref.Language), // 1.14: one Silo takes, or none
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

	/// <summary>
	/// Nixie 1.14 (1.13's known issue: Silo answered 422 to "English" or "eng,jpn", and the pick was lost there): <paramref name="language"/>
	/// when Silo's <c>AudioPreferenceUpdate.audio_language</c> takes it (an ISO 639 code or a BCP 47 tag: "eng", "pt-BR"), else "" (no
	/// language: the track's signature still names it). The backend sends such a code already (docs\BRIDGE.md section 4); this is the guard.
	/// </summary>
	internal static string SiloAudioLanguage(string? language) =>
		language?.Trim() is { Length: > 0 } text && SiloLanguagePattern().IsMatch(text) ? text : "";

	// Silo's own pattern (its OpenAPI), less the blanks around it (trimmed above)
	[GeneratedRegex("^(?:[A-Za-z]{2,3}(?:[-_][0-9A-Za-z]{1,8})*|[XxIi](?:[-_][0-9A-Za-z]{1,8})+)$", RegexOptions.CultureInvariant)]
	private static partial Regex SiloLanguagePattern();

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
