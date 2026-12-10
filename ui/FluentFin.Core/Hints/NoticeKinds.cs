using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Hints;

/// <summary>
/// Nixie 1.13 (clear; qol pass 2 #18: "every one has an X and a 'don't show again' for the kind"): the notices that say what was just
/// done, with an Undo, each have an X and "Don't show these again", which turns that kind off; Settings &gt; Appearance shows them
/// again. Turned off, the thing is still done and nothing is said (its Undo goes with the notice). A failure is never hidden: a notice
/// that says something couldn't be done shows whatever is turned off (rule 11: it says what Nixie couldn't do). Kept on this PC in
/// the settings file (<see cref="Key"/>). The other notices: the once-only hints and offers have an X and never come back; the update
/// notice has Remind me tomorrow and Skip this version.
/// </summary>
public static class NoticeKinds
{
	/// <summary>The kinds turned off (a JSON array of ids).</summary>
	public const string Key = "HiddenNotices";

	/// <summary>Home's notice after a title left Continue watching or Up next (removed, or its show hidden on Silo), with Undo.</summary>
	public const string HomeRemoved = "home-removed";

	/// <summary>
	/// The window's notice after a change to a title, with Undo: a series or season marked watched or not, progress reset, a Silo
	/// watchlist or "not interested".
	/// </summary>
	public const string Changes = "changes";

	/// <summary>Every kind, in the order Settings names them.</summary>
	public static IReadOnlyList<string> All { get; } = [HomeRemoved, Changes];

	/// <summary>The notice's button (and its Narrator name: the words on it).</summary>
	public const string HideText = "Don't show these again";

	/// <summary>The button's tooltip and Narrator help text: which notices, and the way back.</summary>
	public static string HideHelp(string kind) => $"No more notices {About(kind)}. Settings > Appearance shows them again.";

	/// <summary>Settings' button that shows them again.</summary>
	public const string ShowAgainText = "Show them again";

	/// <summary>The kinds as Settings names them.</summary>
	public static string About(string kind) => kind switch
	{
		HomeRemoved => "after a title leaves Continue watching or Up next",
		Changes => "after a change to a title (watched, progress, watchlist)",
		_ => "of this kind",
	};

	/// <summary>What the notice says once its kind is off, in its place (no Undo): where they come back.</summary>
	public static string HiddenSaid(string kind) => $"Turned off: notices {About(kind)}. Settings > Appearance shows them again.";

	/// <summary>The kinds turned off, in <see cref="All"/>'s order (unknown ids, from a later version, left out).</summary>
	public static IReadOnlyList<string> Hidden(ILocalSettingsService? settings)
	{
		if (settings?.ReadSettingRaw(Key) is not JsonArray array)
		{
			return [];
		}

		var ids = array.Select(x => x?.GetValueKind() == System.Text.Json.JsonValueKind.String ? x.GetValue<string>() : null).OfType<string>().ToHashSet();
		return [.. All.Where(ids.Contains)];
	}

	public static bool IsHidden(ILocalSettingsService? settings, string kind) => Hidden(settings).Contains(kind);

	/// <summary>The notice's "Don't show these again": <paramref name="kind"/> is not said again (until Settings shows them again).</summary>
	public static void Hide(ILocalSettingsService settings, string kind)
	{
		if (All.Contains(kind) && !IsHidden(settings, kind))
		{
			settings.SaveSetting(Key, (List<string>)[.. Hidden(settings), kind]);
		}
	}

	/// <summary>Settings' "Show them again": every kind is said again.</summary>
	public static void ShowAll(ILocalSettingsService settings)
	{
		if (Hidden(settings).Count > 0)
		{
			settings.SaveSetting(Key, new List<string>());
		}
	}

	/// <summary>Settings' line: which notices are off, or that every one shows.</summary>
	public static string SettingsText(IReadOnlyList<string> hidden) => hidden.Count switch
	{
		0 => "Every notice shows. \"Don't show these again\" on a notice turns its kind off. A failure is always said.",
		_ => $"Turned off: notices {string.Join(", and ", hidden.Select(About))}. A failure is always said.",
	};
}

/// <summary>Nixie 1.13 (clear): Settings &gt; Appearance's Notices card: which kinds are off, and "Show them again".</summary>
public sealed partial class NoticeSettingsViewModel(ILocalSettingsService? settings) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
	public string Header => "Notices";

	public string Text => NoticeKinds.SettingsText(NoticeKinds.Hidden(settings));

	public string ShowAgainText => NoticeKinds.ShowAgainText;

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	public void ShowAgain()
	{
		if (settings is null)
		{
			return;
		}

		NoticeKinds.ShowAll(settings);
		OnPropertyChanged(nameof(Text));
	}
}
