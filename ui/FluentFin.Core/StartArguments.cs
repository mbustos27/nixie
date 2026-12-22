using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core;

/// <summary>
/// Nixie 1.21 (friend inbox): what this start was given. Windows opens a <c>nixie://</c> link with <c>Nixie.exe --link "&lt;link&gt;"</c>, and any web
/// page can write one, a quote included, which would end the link and begin switches of its own. So nothing from <see cref="LinkSwitch"/> on
/// counts as an argument (no data folder, no installer), and the link is one of ours or nothing. Every reader of the command line asks here.
/// </summary>
public sealed record StartArguments(string[] Arguments, string? Link, bool OpenedByLink = false)
{
	public const string LinkSwitch = "--link";

	/// <summary>This process's own.</summary>
	public static StartArguments Current { get; } = Read([.. Environment.GetCommandLineArgs().Skip(1)]);

	public static StartArguments Read(IReadOnlyList<string> all)
	{
		var at = all.TakeWhile(a => !string.Equals(a, LinkSwitch, StringComparison.OrdinalIgnoreCase)).Count();
		return new([.. all.Take(at)], at + 1 < all.Count ? LinkOf(all[at + 1]) : null, at < all.Count);
	}

	/// <summary>The link in a second start's command line, as Windows hands it to the Nixie that runs: one text, quotes and all.</summary>
	public static string? LinkIn(string? commandLine)
	{
		var at = commandLine?.IndexOf(FriendLink.Scheme + ":", StringComparison.OrdinalIgnoreCase) ?? -1;
		return at < 0 ? null : LinkOf(new string([.. commandLine![at..].TakeWhile(c => c != '"' && !char.IsWhiteSpace(c))]));
	}

	/// <summary>A friend link as it came, when it names somebody; null for anything else a page could ask for.</summary>
	public static string? LinkOf(string? text) =>
		text is not null && text.StartsWith(FriendLink.Scheme + ":", StringComparison.OrdinalIgnoreCase) && FriendLink.TryParse(text) is not null ? text : null;
}
