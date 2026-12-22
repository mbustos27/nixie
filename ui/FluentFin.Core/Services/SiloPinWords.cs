namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.22: what Nixie says when Silo asks for a profile's PIN again (403 <c>profile_verification_required</c>), in one place. For a
/// viewer who doesn't run the server: what happened and what to do on this PC. Never the PIN, never the proof.
/// </summary>
public static partial class SiloPinWords
{
	/// <summary>The most characters of a profile's name in a sentence (a name is the account's own text).</summary>
	public const int NameMost = 40;

	/// <summary>The profile as the words name it: its own name, else "This profile".</summary>
	public static string Who(string? profileName) =>
		profileName?.Trim() is { Length: > 0 } name ? name.Length > NameMost ? name[..NameMost].TrimEnd() + "…" : name : "This profile";

	/// <summary>"Kid needs its PIN again": the prompt's title, and how every other sentence starts.</summary>
	public static string NeedsPinAgain(string? profileName) => $"{Who(profileName)} needs its PIN again";

	/// <summary>
	/// While a video plays (the player's notice, in place of "The server refused this playback's report"): no prompt comes over the
	/// video. The place is kept by this run of Nixie (<see cref="RecentPlays"/>' owed places) and sent once the PIN is entered, so
	/// "isn't saved yet", never "is saved".
	/// </summary>
	public static string WhilePlaying(string? profileName) =>
		$"{NeedsPinAgain(profileName)}, so your place isn't saved yet. Enter the PIN after this video and {AppIdentity.Name} saves it.";

	/// <summary>A play that couldn't start for it (nothing is playing, so the PIN can be asked for now).</summary>
	public static string BeforePlaying(string? profileName) => $"{NeedsPinAgain(profileName)} before this can play. Enter it, then play this again.";
}
