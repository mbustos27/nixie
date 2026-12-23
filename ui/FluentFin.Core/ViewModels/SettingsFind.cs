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

	/// <summary>
	/// Nixie 1.23 (settings pass): the words of a row an expander makes from its list (ItemsSource): a Collections switch, a skip rule, a
	/// saved sign-in. The find read only the rows written in the page (Items), so "Spotlight", "Franchises" and the other 30 or so
	/// switches under Collections' three expanders, each a setting, said "No settings match". Null for a row it doesn't know.
	/// </summary>
	public static string? RowWords(object? row) => row switch
	{
		SmartCollections.CollectionSwitch s => $"{s.Name} · {s.Description}",
		Mpv.SkipRuleRow r => $"{r.Title} · {r.Detail}",
		Settings.SavedUser u => u.Username,
		// a saved server, before the page has made its card (a list made as it scrolls into view): its name, address and sign-ins,
		// and what every such card says (SavedServerCardWords)
		Settings.SavedServer s => string.Join(" · ", new[] { s.DisplayName, s.PublicUrl }.Concat(s.Users.Select(u => u.Username)).Concat(SavedServerCardWords)),
		_ => null,
	};

	/// <summary>
	/// Nixie 1.23 (the settings pass's second review): what every saved server's card says, whatever the server: its Remove card and
	/// the two buttons. The page writes them inside the card, which it makes only once the card is in view and open, so the find
	/// knew a server by its name, address and sign-ins alone: "sign-ins", "saved" and "remove server" found nothing (until this
	/// branch the group's note matched them). SettingsPass123Tests holds these to the page's own text.
	/// </summary>
	public static IReadOnlyList<string> SavedServerCardWords { get; } =
	[
		"Remove this server",
		"Forgets this server and the sign-ins saved for it on this PC. Nothing changes on the server.",
		"Remove server",
		"Remove sign-in",
	];

	/// <summary>
	/// Nixie 1.23 (settings pass): whether a list is found by what is inside it (a row, "What is sent") and not by its own title and
	/// sentence (<paramref name="own"/>; <paramref name="all"/>: those and its rows). Such a list opens, so the setting typed is on
	/// screen. Not for a letter or two, which are inside every list: the page would open and shut its lists at each key.
	/// </summary>
	public static bool FoundInside(IReadOnlyList<string> words, string? own, string? all) =>
		words.Sum(w => w.Length) >= 3 && Matches(words, all) && !Matches(words, own);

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
