namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.22: what Nixie says when Silo asks for a profile's PIN again (403 <c>profile_verification_required</c>), in one place. For a
/// viewer who doesn't run the server: what happened and what to do on this PC, one sentence where one will do. Never the PIN, never
/// the proof.
/// </summary>
public static partial class SiloPinWords
{
	/// <summary>The most characters of a profile's name in a sentence (a name is the account's own text).</summary>
	public const int NameMost = 40;

	private static string? Named(string? profileName) =>
		profileName?.Trim() is { Length: > 0 } name ? name.Length > NameMost ? name[..NameMost].TrimEnd() + "…" : name : null;

	/// <summary>The profile as the words name it: its own name, else "This profile".</summary>
	public static string Who(string? profileName) => Named(profileName) ?? "This profile";

	/// <summary>"Kid needs its PIN": how the page's words read, and the start of the others.</summary>
	public static string NeedsPin(string? profileName) => $"{Who(profileName)} needs its PIN";

	/// <summary>"Kid needs its PIN again".</summary>
	public static string NeedsPinAgain(string? profileName) => $"{NeedsPin(profileName)} again";

	/// <summary>The prompt's title: "Enter Kid's PIN"; with no name kept, "Enter this profile's PIN".</summary>
	public static string PromptTitle(string? profileName) => $"Enter {(Named(profileName) is { } name ? name : "this profile")}'s PIN";

	/// <summary>
	/// While a video plays (the player's notice, in place of "The server refused this playback's report"): no prompt comes over the
	/// video. The place is kept by this run of Nixie and sent once the PIN is entered (the play's own stop, else
	/// <see cref="RecentPlays"/>' owed place): "is saved once you enter it", never "is saved".
	/// </summary>
	public static string WhilePlaying(string? profileName) => $"{NeedsPinAgain(profileName)}. Your place is saved once you enter it.";

	/// <summary>A play that couldn't start for it, with the Enter PIN button beside the words (nothing is playing, so the PIN can be asked for now).</summary>
	public static string BeforePlaying(string? profileName) => $"{NeedsPin(profileName)} before this can play.";

	/// <summary>A page that couldn't load for it, with an Enter PIN button under the words (<see cref="ViewModels.LoadState.PinNeeded"/>).</summary>
	public static string Page(string? profileName) => $"{NeedsPin(profileName)}.";

	/// <summary>The same where the words have no button of their own (a notice): the Account menu's Enter PIN, which every Silo sign-in has.</summary>
	public static string PageNoButton(string? profileName) => $"{NeedsPin(profileName)}. Choose Enter PIN in the Account menu.";
}
