using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Theming;

namespace FluentFin.Core.Settings;

/// <summary>
/// Nixie 1.14: Settings &gt; Appearance &gt; Palette, kept on this PC in the local settings, one pick per layout theme, as the
/// accent color is (<see cref="AccentSettings"/>): <c>PaletteDriveIn</c>, <c>PaletteCinematic</c>, ... The value is the palette's
/// id (<see cref="ThemePalettes"/>). Nothing saved (every install before 1.14), or an id the theme has no palette for, is the
/// theme's own palette, so an update changes nobody's look. Reading never writes.
/// </summary>
public static class PaletteSettings
{
	/// <summary>The setting's name for a theme: "Palette" and the theme's id ("PaletteDriveIn").</summary>
	public static string KeyFor(string themeId) => "Palette" + themeId;

	/// <summary>The palette saved for <paramref name="themeId"/>, the theme's own when there is none.</summary>
	public static ThemePalette Read(ILocalSettingsService settings, string themeId) =>
		ThemePalettes.For(themeId).Find(settings.ReadSettingRaw(KeyFor(themeId)) is JsonValue value && value.TryGetValue<string>(out var id) ? id : null);

	/// <summary>Saves <paramref name="palette"/> for <paramref name="themeId"/> (the theme's own too).</summary>
	public static void Save(ILocalSettingsService settings, string themeId, ThemePalette palette) =>
		settings.SaveSetting(KeyFor(themeId), palette.Id);
}
