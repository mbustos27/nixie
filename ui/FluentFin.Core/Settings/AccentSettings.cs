using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Theming;

namespace FluentFin.Core.Settings;

/// <summary>
/// 1.13: Settings &gt; Appearance &gt; Accent color, kept on this PC in the local settings, one choice per layout theme: each
/// theme remembers its own (<c>AccentDriveIn</c>, <c>AccentCinematic</c>, ...), so switching theme shows that theme's choice.
/// The value is the choice's id (<see cref="AccentChoices"/>); nothing saved, or an id no choice has, is the default
/// (<see cref="AccentChoices.Default"/>: Nixie since 1.13's brand stream). Reading never writes (a theme that was never given
/// a color stays unsaved, so it follows the default; "Theme's own" picked is saved, and kept).
/// </summary>
public static class AccentSettings
{
	/// <summary>The setting's name for a theme: "Accent" and the theme's id ("AccentDriveIn").</summary>
	public static string KeyFor(string themeId) => "Accent" + themeId;

	/// <summary>The choice saved for <paramref name="themeId"/>, the default (Nixie) when there is none.</summary>
	public static AccentChoice Read(ILocalSettingsService settings, string themeId) =>
		AccentChoices.Find(settings.ReadSettingRaw(KeyFor(themeId)) is JsonValue value && value.TryGetValue<string>(out var id) ? id : null);

	/// <summary>Saves <paramref name="choice"/> for <paramref name="themeId"/> (the theme's own too, so a later default never overrides it).</summary>
	public static void Save(ILocalSettingsService settings, string themeId, AccentChoice choice) =>
		settings.SaveSetting(KeyFor(themeId), choice.Id);
}
