namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22: the PIN prompt's own words (<see cref="ViewModels.SiloPinPromptViewModel"/>) and its buttons'.</summary>
public static partial class SiloPinWords
{
	// ---- the prompt (SiloPinPromptViewModel): a title, the PIN box, Continue and Not now; no text under the title

	/// <summary>The PIN box's name.</summary>
	public const string PinBox = "PIN";

	public const string EnterPin = "Enter this profile's PIN.";

	/// <summary>
	/// A wrong PIN. Nothing about how many tries are left: Nixie can't count them (Silo counts every device's and every window's, and
	/// its five minutes are its own), and a count that is wrong is worse than none. Silo's own lock is said when it comes (<see cref="Locked"/>).
	/// </summary>
	public const string WrongPin = "That PIN isn't right.";

	/// <summary>Silo's lockout (429 with how long to wait), in plain words.</summary>
	public static string Locked(TimeSpan? retryAfter) => retryAfter is { } wait && wait > TimeSpan.Zero
		? $"Too many wrong PINs. This profile is locked for about {Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))} minute{(Math.Ceiling(wait.TotalMinutes) > 1 ? "s" : "")}; try again then."
		: "Too many wrong PINs. This profile is locked for a few minutes; try again then.";

	public const string Busy = "Silo was too busy to check the PIN just now; try again in a moment.";

	public const string Unreachable = "Can't reach Silo right now; check this PC's connection, then try again.";

	public const string CouldNotCheck = "Silo couldn't check the PIN; try again, and if it keeps happening the app's log has the details.";

	/// <summary>The profile was switched or signed out while the prompt was open: its PIN is for a profile no longer in use.</summary>
	public const string NotInUse = "This profile isn't the one in use any more; close this to go on.";

	/// <summary>The page's and the player's button.</summary>
	public const string EnterPinButton = "Enter PIN";
}
