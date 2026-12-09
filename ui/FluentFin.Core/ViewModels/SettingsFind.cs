namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (qol #14, the QOL pass of 2026-12-07): the words of Settings' "Find a setting" box, and whether a setting's words have them.
/// Every word typed must be in the setting's words (its title, its sentence, its choices' names), in any case and in any order; a group
/// whose title has them shows whole. The page hides what doesn't match and says so when nothing does (SettingsFindFilter).
/// </summary>
public static class SettingsFind
{
	/// <summary>The words typed, apart; none for an empty box (everything shows).</summary>
	public static IReadOnlyList<string> Words(string? query) =>
		[.. (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('"', '\'', ',', '.', ':', ';')).Where(w => w.Length > 0)];

	/// <summary>Every word is in <paramref name="text"/> (no words: true).</summary>
	public static bool Matches(IReadOnlyList<string> words, string? text) =>
		words.Count == 0 || (!string.IsNullOrEmpty(text) && words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

	/// <summary>What the page says when nothing matches.</summary>
	public static string NothingFound(string query) => $"No settings match “{query.Trim()}”.";

	/// <summary>What Narrator hears as the list narrows: "4 settings match" (none: <see cref="NothingFound"/>).</summary>
	public static string Found(int count, string query) => count switch
	{
		0 => NothingFound(query),
		1 => "1 setting matches",
		_ => $"{count} settings match",
	};
}
