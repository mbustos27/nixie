using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Hints;

/// <summary>Nixie 1.13 (clear): one line said once on Home, with an X (and, for some, one button).</summary>
/// <param name="Action">The button's words, or null for none (the X alone).</param>
public sealed record OnceHint(string Id, string Title, string Message, string? Action = null);

/// <summary>
/// Nixie 1.13 (clear; the owner: "ways to make the app more understandable", qol pass 2 §5 #13 and §6): the hints Nixie says once, on
/// Home, one at a time, each with an X; a hint seen (closed, or its button pressed) never comes back. Facts only, no tour (the pass's
/// "not worth doing"). Kept on this PC in the settings file:
/// <list type="bullet">
/// <item><see cref="HomeTour"/>: a new install's first Home says what the top bar holds.</item>
/// <item><see cref="OutsideOn"/>: TMDb's and Wikidata's public lists went on by default (<see cref="Outside.OutsideDefaults"/>): said
/// once, with "Turn off".</item>
/// </list>
/// A harness run says <see cref="DoneKey"/> (offscreen\prepare.ps1) so no hint moves a page it measures, unless it asks for them.
/// </summary>
public static class OnceHints
{
	/// <summary>The hints queued and not seen yet, in order (a JSON array of ids).</summary>
	public const string QueuedKey = "QueuedHints";

	/// <summary>The hints seen (a JSON array of ids).</summary>
	public const string SeenKey = "SeenHints";

	/// <summary>Set once <see cref="Start"/> decided this install's first hints.</summary>
	public const string StartedKey = "HintsStarted";

	/// <summary>Every hint counts as seen (the harness's runs).</summary>
	public const string DoneKey = "HintsDone";

	public const string HomeTour = "home-tour";

	public const string OutsideOn = "outside-on";

	// ---- the once-only offers made where they help (not on Home): their answer is kept with the hints, and a harness run has none

	/// <summary>The Collections page's offer of the trending rows (<see cref="Outside.TrendingOffer"/>), until its X.</summary>
	public const string TrendingOffer = "trending-offer";

	/// <summary>The player's offer of the online intro lookup on an episode with no intro times (<c>MpvControlsViewModel.LookupOffer</c>), once.</summary>
	public const string IntroLookupOffer = "intro-lookup-offer";

	/// <summary>Whether the offer <paramref name="id"/> may be made: not answered yet, and not a harness run (<see cref="DoneKey"/>).</summary>
	public static bool MayOffer(ILocalSettingsService settings, string id) =>
		settings.ReadSettingRaw(DoneKey)?.GetValueKind() != System.Text.Json.JsonValueKind.True && !Read(settings, SeenKey).Contains(id);

	/// <summary>The hint's words, or null for an id this version doesn't know (one a later version queued).</summary>
	public static OnceHint? Describe(string id) => id switch
	{
		HomeTour => new(HomeTour, "Getting around",
			"The top bar has Home, up to three libraries you pick, Collections, Libraries and search. Settings and the Journal are in the account menu at the top right."),
		OutsideOn => new(OutsideOn, "Franchise names and awards are on",
			$"{AppIdentity.Name} downloads TMDb's public franchise list and Wikidata's award lists and matches them on this PC. A request asks for the same lists everyone gets "
			+ $"and names {AppIdentity.Name}, its version and its GitHub page: nothing about you, the server or what you watch. Like any web request, TMDb and Wikidata see this PC's internet address.",
			TurnOffText),
		_ => null,
	};

	/// <summary><see cref="OutsideOn"/>'s button: both lookups off.</summary>
	public const string TurnOffText = "Turn off";

	/// <summary>
	/// At the app's start, once per install: a new one (no server saved yet) gets <see cref="HomeTour"/>; an install used before 1.13
	/// doesn't (its user knows the top bar).
	/// </summary>
	public static void Start(ILocalSettingsService settings)
	{
		if (settings.ReadSettingRaw(StartedKey) is not null)
		{
			return;
		}

		if (settings.ReadSettingRaw(Settings.SettingKeys.Servers.Name) is not JsonArray { Count: > 0 })
		{
			Queue(settings, HomeTour, first: true);
		}

		settings.SaveSetting(StartedKey, true);
	}

	/// <summary>Queues <paramref name="id"/> (once: a hint queued or seen already isn't queued again).</summary>
	public static void Queue(ILocalSettingsService settings, string id, bool first = false)
	{
		var queued = Read(settings, QueuedKey);
		if (queued.Contains(id) || Read(settings, SeenKey).Contains(id))
		{
			return;
		}

		if (first)
		{
			queued.Insert(0, id);
		}
		else
		{
			queued.Add(id);
		}

		settings.SaveSetting(QueuedKey, queued);
	}

	/// <summary>The hint to show on Home now: the first queued one not seen that this version can say; null for none.</summary>
	public static OnceHint? Next(ILocalSettingsService settings)
	{
		if (settings.ReadSettingRaw(DoneKey)?.GetValueKind() == System.Text.Json.JsonValueKind.True)
		{
			return null;
		}

		var seen = Read(settings, SeenKey);
		return Read(settings, QueuedKey).Where(id => !seen.Contains(id)).Select(Describe).OfType<OnceHint>().FirstOrDefault();
	}

	/// <summary><paramref name="id"/> was closed or answered: it never shows again.</summary>
	public static void Seen(ILocalSettingsService settings, string id)
	{
		var seen = Read(settings, SeenKey);
		if (!seen.Contains(id))
		{
			seen.Add(id);
			settings.SaveSetting(SeenKey, seen);
		}

		var queued = Read(settings, QueuedKey);
		if (queued.Remove(id))
		{
			settings.SaveSetting(QueuedKey, queued);
		}
	}

	private static List<string> Read(ILocalSettingsService settings, string key) =>
		settings.ReadSettingRaw(key) is JsonArray array
			? [.. array.Select(x => x?.GetValueKind() == System.Text.Json.JsonValueKind.String ? x.GetValue<string>() : null).OfType<string>()]
			: [];
}
