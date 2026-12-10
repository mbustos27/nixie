using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Hints;

namespace FluentFin.Core.Outside;

/// <summary>
/// Nixie 1.13 (clear; the owner, 2026-12-07: "most people aren't going to schlep to the settings to activate things like tmdb"): TMDb's
/// export files and Wikidata's lists are on by default. They are public lists, the same for everyone, fetched with no key and no
/// sign-in, and matched on this PC (nothing about the server, the account or the library is sent). Trakt and TMDb trending stay off
/// until the user says yes (they're offered where they help), as does the online intro lookup (it sends a show's ids).
/// <para>
/// An install from before 1.13 has the old default (off) written in its settings: <see cref="ReadSetting"/> stores what it returns.
/// Once per install, a saved off becomes on unless the source was ever used (its cache folder <c>Outside\&lt;source&gt;</c> exists: then
/// off was the user's own choice, and stays). Whatever is turned on this way, or on a new install, is said once on Home
/// (<see cref="OnceHints.OutsideOn"/>, with "Turn off").
/// </para>
/// </summary>
public static class OutsideDefaults
{
	/// <summary>Set once the 1.13 default was applied to this settings file.</summary>
	public const string MarkerKey = "OutsideLookupsDefaultOn";

	/// <summary>The sources on by default from 1.13.</summary>
	public static IReadOnlyList<OutsideSourceId> OnByDefault { get; } = [OutsideSourceId.TmdbExports, OutsideSourceId.Wikidata];

	/// <summary>
	/// What to do with a source's saved switch: true to turn it on (a saved off that was never the user's choice), null to leave it
	/// (nothing saved: the new default applies; on; or an off the user chose after using it).
	/// </summary>
	public static bool? Decide(JsonNode? saved, bool everUsed) =>
		saved?.GetValueKind() == JsonValueKind.False && !everUsed ? true : null;

	/// <summary>
	/// Applies the new default once to <paramref name="settings"/>, reading <paramref name="cache"/> for sources used before. Queues
	/// the Home hint when a source is on by this (or by the new default on a new install).
	/// </summary>
	public static void Apply(ILocalSettingsService settings, OutsideCache? cache)
	{
		if (settings.ReadSettingRaw(MarkerKey) is not null)
		{
			return;
		}

		var told = false;
		foreach (var id in OnByDefault)
		{
			var key = OutsideSettingKeys.For(id);
			var saved = settings.ReadSettingRaw(key.Name);
			if (Decide(saved, cache is not null && EverUsed(cache, id)) is { } value)
			{
				settings.SaveSetting(key.Name, value);
				told = true;
			}
			else if (saved is null)
			{
				told = true; // a new install: on by the new default
			}
		}

		if (told)
		{
			OnceHints.Queue(settings, OnceHints.OutsideOn);
		}

		settings.SaveSetting(MarkerKey, true);
	}

	/// <summary>
	/// Whether <paramref name="id"/> was ever on here: its folder in the cache (made by its first list, fetched only while on). The
	/// folder alone, not its files: the cache's purge, which runs at start before this, deletes a list past its age (Wikidata's after
	/// 60 days) and keeps the folder, so an off chosen in 1.7 would otherwise be turned on again (review of 1.13 clear, Major 1).
	/// </summary>
	public static bool EverUsed(OutsideCache cache, OutsideSourceId id)
	{
		try
		{
			return Directory.Exists(Path.Combine(cache.Root, OutsideSources.Get(id).Key));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return true; // can't tell: keep what the user had
		}
	}

	/// <summary>The hint's "Turn off": both lookups off (Settings has them).</summary>
	public static void TurnOff(OutsideHub hub)
	{
		foreach (var id in OnByDefault)
		{
			hub.SetOn(id, false);
		}
	}
}
