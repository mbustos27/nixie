using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Settings;

/// <summary>
/// Nixie 1.16 (Silo, your way): the playback settings a Silo profile shares with its other apps, as Nixie's Settings &gt; Playback knows them.
/// A null says nothing (the layer below decides); "" is a language's "no preference". Languages are the pickers' codes ("jpn", "fre":
/// <see cref="LocalCultures"/>).
/// </summary>
public sealed record SiloProfileValues(string? AudioLanguage = null, string? SubtitleLanguage = null, UserConfiguration_SubtitleMode? SubtitleMode = null,
	bool? NextEpisode = null)
{
	/// <summary>Says nothing at all.</summary>
	public static SiloProfileValues None { get; } = new();

	/// <summary>What Nixie does when nobody says otherwise (the defaults Settings &gt; Playback always had on Silo).</summary>
	public static SiloProfileValues Defaults { get; } = new("", "", UserConfiguration_SubtitleMode.Default, true);

	/// <summary>These values, and <paramref name="below"/>'s where they say nothing.</summary>
	public SiloProfileValues Over(SiloProfileValues below) => new(AudioLanguage ?? below.AudioLanguage, SubtitleLanguage ?? below.SubtitleLanguage,
		SubtitleMode ?? below.SubtitleMode, NextEpisode ?? below.NextEpisode);

	/// <summary>These values, silent wherever <paramref name="other"/> speaks.</summary>
	public SiloProfileValues Without(SiloProfileValues other) => new(other.AudioLanguage is null ? AudioLanguage : null,
		other.SubtitleLanguage is null ? SubtitleLanguage : null, other.SubtitleMode is null ? SubtitleMode : null, other.NextEpisode is null ? NextEpisode : null);

	/// <summary>These values, only of the settings <paramref name="now"/> and <paramref name="before"/> say the same of.</summary>
	public SiloProfileValues Where(SiloProfileValues now, SiloProfileValues before) => new(now.AudioLanguage == before.AudioLanguage ? AudioLanguage : null,
		now.SubtitleLanguage == before.SubtitleLanguage ? SubtitleLanguage : null, now.SubtitleMode == before.SubtitleMode ? SubtitleMode : null,
		now.NextEpisode == before.NextEpisode ? NextEpisode : null);
}

/// <summary>Where a setting's value came from, for the words beside it.</summary>
public enum SiloSettingOrigin
{
	/// <summary>Nothing says: Nixie's own default.</summary>
	Default,

	/// <summary>The copy of the Silo profile's settings kept on this PC: Silo couldn't be read now.</summary>
	SavedCopy,

	/// <summary>The Silo profile's own value, read now.</summary>
	Silo,

	/// <summary>Nobody set it on Silo: Silo's own default.</summary>
	SiloDefault,

	/// <summary>Set on Silo for this device alone, where it beats the profile's.</summary>
	SiloDevice,

	/// <summary>Kept for this PC only, over the profile's.</summary>
	ThisPc,
}

/// <summary>The settings in force, each with where it came from. <paramref name="Read"/>: Silo answered now.</summary>
public sealed record SiloResolvedSettings(SiloProfileValues Values, SiloSettingOrigin AudioLanguage, SiloSettingOrigin SubtitleLanguage,
	SiloSettingOrigin SubtitleMode, SiloSettingOrigin NextEpisode, bool Read)
{
	/// <summary>Only what is kept for this PC, silent on the rest.</summary>
	public SiloProfileValues ThisPc => new(AudioLanguage == SiloSettingOrigin.ThisPc ? Values.AudioLanguage : null,
		SubtitleLanguage == SiloSettingOrigin.ThisPc ? Values.SubtitleLanguage : null, SubtitleMode == SiloSettingOrigin.ThisPc ? Values.SubtitleMode : null,
		NextEpisode == SiloSettingOrigin.ThisPc ? Values.NextEpisode : null);

	/// <summary>
	/// What <paramref name="picked"/> changes of the settings in force, silent on the rest: this PC's from now on. Default and Smart are two
	/// choices here (only Silo has one word for them).
	/// </summary>
	public SiloProfileValues Changed(SiloProfileValues picked) => new(
		picked.AudioLanguage == Values.AudioLanguage ? null : picked.AudioLanguage,
		picked.SubtitleLanguage == Values.SubtitleLanguage ? null : picked.SubtitleLanguage,
		picked.SubtitleMode == Values.SubtitleMode ? null : picked.SubtitleMode,
		picked.NextEpisode == Values.NextEpisode ? null : picked.NextEpisode);

	/// <summary>The values as the players and Settings read them.</summary>
	public UserConfiguration ToConfiguration() => new()
	{
		AudioLanguagePreference = Values.AudioLanguage,
		SubtitleLanguagePreference = Values.SubtitleLanguage,
		SubtitleMode = Values.SubtitleMode,
		EnableNextEpisodeAutoPlay = Values.NextEpisode,
	};
}

/// <summary>Where Silo's answer says a value comes from (its <c>source</c>).</summary>
public enum SiloSource
{
	Profile,
	Default,
	Device,
}

/// <summary>The source of each of Silo's values.</summary>
public sealed record SiloSources(SiloSource AudioLanguage = default, SiloSource SubtitleLanguage = default, SiloSource SubtitleMode = default, SiloSource NextEpisode = default)
{
	/// <summary>With the profile as the source of each setting <paramref name="part"/> names, unless the device's beats it.</summary>
	public SiloSources Saved(SiloProfileValues part)
	{
		static SiloSource Now(bool saved, SiloSource was) => saved && was != SiloSource.Device ? SiloSource.Profile : was;
		return new(Now(part.AudioLanguage is not null, AudioLanguage), Now(part.SubtitleLanguage is not null, SubtitleLanguage),
			Now(part.SubtitleMode is not null, SubtitleMode), Now(part.NextEpisode is not null, NextEpisode));
	}

	/// <summary>The values set for this device alone.</summary>
	public SiloProfileValues OnDevice(SiloProfileValues values) => new(AudioLanguage == SiloSource.Device ? values.AudioLanguage : null,
		SubtitleLanguage == SiloSource.Device ? values.SubtitleLanguage : null, SubtitleMode == SiloSource.Device ? values.SubtitleMode : null,
		NextEpisode == SiloSource.Device ? values.NextEpisode : null);
}

/// <summary>What is kept on this PC for one profile: what the user chose for this PC only, and Silo's values as last read.</summary>
/// <param name="CopyFrom">Where each of the copy's values came from; null in a file of before 1.21.</param>
/// <param name="AutoIsDefault">Silo's one word "auto" is Default here, not Smart: Default is what was saved from this PC last.</param>
public sealed record SiloKeptSettings(SiloProfileValues ThisPc, SiloProfileValues? Copy, SiloSources? CopyFrom = null, bool AutoIsDefault = false)
{
	public static SiloKeptSettings None { get; } = new(SiloProfileValues.None, null);
}

/// <summary>
/// Nixie 1.16 (Silo, your way): the rules of a Silo profile's settings: Silo's keys and words, and which value wins. Only the five keys Nixie
/// for TV has used against a Silo server since TV 1.1 are here (its <c>SiloPreferences</c>); Silo's others wait until their names and values
/// are known, never guessed.
/// </summary>
public static class SiloProfileSettings
{
	internal const string AudioKey = "playback.audio_language";
	internal const string SubtitlesKey = "playback.subtitle_language";
	internal const string ModeKey = "playback.subtitle_mode";
	internal const string ForcedKey = "playback.show_forced_subtitles";
	internal const string NextKey = "playback.auto_play_next";

	/// <summary>The settings resolved for the profile, only the keys Nixie follows.</summary>
	internal static readonly string EffectivePath = "/api/v2/settings/values/effective?"
		+ string.Join('&', new[] { AudioKey, SubtitlesKey, ModeKey, ForcedKey, NextKey }.Select(x => "keys=" + x));

	/// <summary>One setting at the profile's scope: PUT writes it, DELETE takes the profile's own value away.</summary>
	internal static string ValuePath(string key) => $"/api/v2/settings/values/{Uri.EscapeDataString(key)}?scope=profile";

	/// <summary>
	/// What wins, setting by setting: this PC's own choice, then the Silo profile's, then Nixie's default. <paramref name="silo"/> is Silo's
	/// answer now; the saved copy stands in for the whole of it only when there is none (null), never for a setting an answer leaves out.
	/// <paramref name="sources"/>: the answer's (else the copy's).
	/// </summary>
	public static SiloResolvedSettings Resolve(SiloKeptSettings kept, SiloProfileValues? silo, SiloSources? sources = null)
	{
		var profile = silo ?? kept.Copy ?? SiloProfileValues.None;
		if (kept.AutoIsDefault && profile.SubtitleMode == UserConfiguration_SubtitleMode.Smart)
		{
			profile = profile with { SubtitleMode = UserConfiguration_SubtitleMode.Default };
		}

		sources ??= kept.CopyFrom ?? new SiloSources();
		var from = silo is null ? SiloSettingOrigin.SavedCopy : SiloSettingOrigin.Silo;
		SiloSettingOrigin Origin(bool here, bool there, SiloSource source) => here ? SiloSettingOrigin.ThisPc : !there ? SiloSettingOrigin.Default : source switch
		{
			SiloSource.Default => SiloSettingOrigin.SiloDefault,
			SiloSource.Device => SiloSettingOrigin.SiloDevice,
			_ => from,
		};
		return new SiloResolvedSettings(kept.ThisPc.Over(profile).Over(SiloProfileValues.Defaults),
			Origin(kept.ThisPc.AudioLanguage is not null, profile.AudioLanguage is not null, sources.AudioLanguage),
			Origin(kept.ThisPc.SubtitleLanguage is not null, profile.SubtitleLanguage is not null, sources.SubtitleLanguage),
			Origin(kept.ThisPc.SubtitleMode is not null, profile.SubtitleMode is not null, sources.SubtitleMode),
			Origin(kept.ThisPc.NextEpisode is not null, profile.NextEpisode is not null, sources.NextEpisode),
			silo is not null);
	}

	/// <summary>
	/// What changed from <paramref name="before"/> to <paramref name="after"/>, silent where nothing Silo keeps did: Silo has one word ("auto")
	/// for Default and Smart, and one language for a code's two forms ("fre", "fra").
	/// </summary>
	public static SiloProfileValues Changes(SiloProfileValues before, SiloProfileValues after) => new(
		Terminological(after.AudioLanguage) == Terminological(before.AudioLanguage) ? null : after.AudioLanguage,
		Terminological(after.SubtitleLanguage) == Terminological(before.SubtitleLanguage) ? null : after.SubtitleLanguage,
		after.SubtitleMode is { } now && (before.SubtitleMode is not { } was || Words(now) != Words(was)) ? now : null,
		after.NextEpisode == before.NextEpisode ? null : after.NextEpisode);

	/// <summary>Silo's resolved settings (<c>{items: [{key, value, source}]}</c>); null when the answer isn't that. A value not understood says nothing.</summary>
	internal static SiloProfileValues? FromEffective(JsonElement root)
	{
		if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
		{
			return null;
		}

		var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
		foreach (var item in items.EnumerateArray())
		{
			if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String && item.TryGetProperty("value", out var value))
			{
				values[key.GetString()!] = value;
			}
		}

		return new SiloProfileValues(Language(AudioKey), Language(SubtitlesKey), Mode(), Flag(NextKey));

		string? Text(string key) => values.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
		bool? Flag(string key) => values.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
		string? Language(string key) => !values.TryGetValue(key, out var v) ? null : v.ValueKind == JsonValueKind.Null ? "" : Text(key) is { } text ? PickerCode(text) : null;
		UserConfiguration_SubtitleMode? Mode() => Text(ModeKey)?.ToLowerInvariant() switch
		{
			"auto" => UserConfiguration_SubtitleMode.Smart,
			"always" => UserConfiguration_SubtitleMode.Always,
			"off" => Flag(ForcedKey) == false ? UserConfiguration_SubtitleMode.None : UserConfiguration_SubtitleMode.OnlyForced,
			_ => null,
		};
	}

	/// <summary>Where the answer <see cref="FromEffective"/> read says each value comes from; the profile where it doesn't say.</summary>
	internal static SiloSources SourcesOf(JsonElement root)
	{
		var said = new Dictionary<string, SiloSource>(StringComparer.Ordinal);
		foreach (var item in root.GetProperty("items").EnumerateArray())
		{
			if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String
				&& item.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.String)
			{
				said[key.GetString()!] = source.GetString() switch
				{
					"profile" => SiloSource.Profile,
					"profile_device" => SiloSource.Device,
					_ => SiloSource.Default,
				};
			}
		}

		SiloSource Of(string key) => said.GetValueOrDefault(key);
		// "off" is only forced or none by the second key, which can be the device's alone
		return new(Of(AudioKey), Of(SubtitlesKey), Of(ForcedKey) == SiloSource.Device ? SiloSource.Device : Of(ModeKey), Of(NextKey));
	}

	/// <summary>What of <paramref name="saved"/> isn't what Silo's answer has in force.</summary>
	internal static SiloProfileValues Overruled(SiloProfileValues saved, SiloProfileValues inForce) => saved.Without(saved.Without(Changes(saved, inForce)));

	/// <summary>One write of Silo's settings; <paramref name="Value"/> null takes the profile's own value away.</summary>
	internal sealed record Write(string Key, object? Value);

	/// <summary>
	/// The writes of <paramref name="change"/>, only what it says, a group per setting (all of a group, or the setting isn't saved).
	/// A language Silo wouldn't take has no write (null).
	/// </summary>
	internal static IReadOnlyList<(SiloProfileValues Part, IReadOnlyList<Write>? Writes)> WritesOf(SiloProfileValues change)
	{
		var list = new List<(SiloProfileValues, IReadOnlyList<Write>?)>();
		if (change.AudioLanguage is { } audio)
		{
			list.Add((new(AudioLanguage: audio), LanguageWrite(AudioKey, audio)));
		}

		if (change.SubtitleLanguage is { } subtitles)
		{
			list.Add((new(SubtitleLanguage: subtitles), LanguageWrite(SubtitlesKey, subtitles)));
		}

		if (change.SubtitleMode is { } mode)
		{
			var (word, forced) = Words(mode);
			list.Add((new(SubtitleMode: mode), forced is { } f ? [new(ModeKey, word), new(ForcedKey, f)] : [new(ModeKey, word)]));
		}

		if (change.NextEpisode is { } next)
		{
			list.Add((new(NextEpisode: next), [new(NextKey, next)]));
		}

		return list;
	}

	private static IReadOnlyList<Write>? LanguageWrite(string key, string code) =>
		Terminological(code) is not { Length: > 0 } text ? [new(key, null)] : SiloClient.SiloAudioLanguage(text) is { Length: > 0 } taken ? [new(key, taken)] : null;

	// Silo's subtitle mode and, where the mode says, its forced-subtitles switch (null: left as it is)
	private static (string Word, bool? Forced) Words(UserConfiguration_SubtitleMode mode) => mode switch
	{
		UserConfiguration_SubtitleMode.Always => ("always", null),
		UserConfiguration_SubtitleMode.OnlyForced => ("off", true),
		UserConfiguration_SubtitleMode.None => ("off", false),
		_ => ("auto", null),
	};

	// "fre" as "fra", the form Nixie for TV writes; "" for none
	private static string? Terminological(string? code) =>
		code?.Trim().ToLowerInvariant() is { } text ? TrackLabels.BibliographicCodes.GetValueOrDefault(text, text) : null;

	// Silo's language ("ja", "pt-BR", "eng") as the pickers' three-letter code; "" for "x-silo-original" (each title's own: no preference
	// Nixie can name) and for a language Windows doesn't know
	internal static string PickerCode(string text)
	{
		var primary = text.Split('-', '_')[0].ToLowerInvariant();
		if (primary.Length == 2)
		{
			try
			{
				primary = CultureInfo.GetCultureInfo(primary, predefinedOnly: true).ThreeLetterISOLanguageName;
			}
			catch (CultureNotFoundException)
			{
				return "";
			}
		}

		if (primary.Length != 3 || !primary.All(char.IsAsciiLetterLower))
		{
			return "";
		}

		var bibliographic = TrackLabels.BibliographicCodes.FirstOrDefault(x => x.Value == primary).Key;
		return bibliographic ?? primary;
	}
}

/// <summary>
/// Nixie 1.16 (Silo, your way): each Silo profile's kept settings (<see cref="SiloKeptSettings"/>), a file per sign-in and profile beside the
/// preferences kept before 1.16 (<c>&lt;key&gt;.json</c>), which are read as this PC's own choices where they differ from
/// the old defaults: what somebody chose stays, and what nobody touched follows Silo. That older file is left as it is. No title, name or
/// token is in either. Two windows of one copy share the files, so a change is a read and a write under a lock both take.
/// </summary>
public sealed class SiloProfileSettingsStore(string folder)
{
	private static readonly JsonSerializerOptions s_options = new() { Converters = { new JsonStringEnumConverter() } };
	private readonly Lock _gate = new();
	private readonly Dictionary<string, SiloKeptSettings> _last = new(StringComparer.Ordinal);

	/// <summary>What is kept for the profile of <paramref name="key"/>; null when a file is there and couldn't be read (nothing may be written over it then).</summary>
	public SiloKeptSettings? Read(string key)
	{
		lock (_gate)
		{
			return ReadLocked(key);
		}
	}

	/// <summary>What is kept, or what was last read or written here while the file can't be read (another program holds it).</summary>
	public SiloKeptSettings InForce(string key)
	{
		lock (_gate)
		{
			return ReadLocked(key) ?? _last.GetValueOrDefault(key, SiloKeptSettings.None);
		}
	}

	/// <summary>Changes what is kept; false when it couldn't be read or written (what was kept stays). Can wait 5 s for another window: never on the UI thread.</summary>
	public bool Change(string key, Func<SiloKeptSettings, SiloKeptSettings> change)
	{
		// the windows' lock first: a read here (Settings opening) never waits behind another window's write
		var windows = TakeWindowsLock(key);
		try
		{
			lock (_gate)
			{
				return ChangeLocked(key, change);
			}
		}
		finally
		{
			windows?.ReleaseMutex();
			windows?.Dispose();
		}
	}

	private bool ChangeLocked(string key, Func<SiloKeptSettings, SiloKeptSettings> change)
	{
		if (ReadLocked(key) is not { } kept)
		{
			return false;
		}

		var path = PathOf(key);
		var changed = change(kept);
		if (changed == kept && File.Exists(path))
		{
			return true;
		}

		var temp = $"{path}.{Guid.NewGuid():N}.tmp";
		try
		{
			Directory.CreateDirectory(folder);
			File.WriteAllText(temp, JsonSerializer.Serialize(changed, s_options));
			File.Move(temp, path, overwrite: true);
			_last[key] = changed;
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			try
			{
				File.Delete(temp);
			}
			catch (Exception left) when (left is IOException or UnauthorizedAccessException)
			{
				// a temp file left behind holds nothing the next write needs
			}

			return false;
		}
	}

	// the lock every window of the copy takes, as LocalSettingsService's; null when it can't be had (5 s): the change goes on without it
	private Mutex? TakeWindowsLock(string key)
	{
		if (!OperatingSystem.IsWindows())
		{
			return null;
		}

		Mutex? mutex = null;
		try
		{
			mutex = new Mutex(false, LockName(key));
			if (mutex.WaitOne(TimeSpan.FromSeconds(5)))
			{
				return mutex;
			}
		}
		catch (AbandonedMutexException)
		{
			return mutex; // a window that ended mid-write left it: it's this one's now
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
		{
			// none to be had here
		}

		mutex?.Dispose();
		return null;
	}

	internal string LockName(string key) =>
		@"Local\Nixie.SiloProfile." + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(PathOf(key)).ToLowerInvariant())))[..32];

	private string PathOf(string key) => Path.Combine(folder, key + ".profile.json");

	private SiloKeptSettings? ReadLocked(string key) => ReadFile(key) is { } kept ? _last[key] = kept : null;

	private SiloKeptSettings? ReadFile(string key)
	{
		try
		{
			if (File.Exists(PathOf(key)))
			{
				try
				{
					var kept = JsonSerializer.Deserialize<SiloKeptSettings>(File.ReadAllText(PathOf(key)), s_options);
					return (kept ?? SiloKeptSettings.None) with { ThisPc = kept?.ThisPc ?? SiloProfileValues.None };
				}
				catch (JsonException)
				{
					File.Copy(PathOf(key), PathOf(key) + ".corrupt", overwrite: true); // damaged: kept aside, as LocalSettings.json is
					return Before116(key);
				}
			}

			return Before116(key);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private sealed record Older(string? Audio, string? Subtitles, string? SubtitleMode, bool? NextEpisode);

	// the file before 1.16 always wrote all four, so only what differs from the defaults was chosen
	private SiloKeptSettings Before116(string key)
	{
		var path = Path.Combine(folder, key + ".json");
		if (!File.Exists(path))
		{
			return SiloKeptSettings.None;
		}

		try
		{
			if (JsonSerializer.Deserialize<Older>(File.ReadAllText(path)) is not { } older)
			{
				return SiloKeptSettings.None;
			}

			UserConfiguration_SubtitleMode? mode = Enum.TryParse<UserConfiguration_SubtitleMode>(older.SubtitleMode, out var m) && m != SiloProfileValues.Defaults.SubtitleMode ? m : null;
			return new SiloKeptSettings(new SiloProfileValues(older.Audio is { Length: > 0 } a ? a : null, older.Subtitles is { Length: > 0 } s ? s : null, mode,
				older.NextEpisode == false ? false : null), null);
		}
		catch (JsonException)
		{
			return SiloKeptSettings.None;
		}
	}
}
