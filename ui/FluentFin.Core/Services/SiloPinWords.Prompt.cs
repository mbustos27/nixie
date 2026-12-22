namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22: the PIN prompt's own words (<see cref="ViewModels.SiloPinPromptViewModel"/>) and its buttons'.</summary>
public static partial class SiloPinWords
{
	// ---- the prompt (SiloPinPromptViewModel)

	/// <summary>Under the prompt's title.</summary>
	public const string PromptBody = "Silo asked for it again. Enter the PIN to keep using this profile; Not now leaves it locked until you do.";

	public const string EnterPin = "Enter this profile's PIN.";

	/// <summary>The sign-in's words without "pick another profile" (the prompt has no list).</summary>
	public const string WrongPin = "That PIN isn't right. Check it and try again. Five wrong PINs within five minutes lock this profile for five minutes.";

	/// <summary>Silo's lockout (429 with how long to wait), in plain words.</summary>
	public static string Locked(TimeSpan? retryAfter) => retryAfter is { } wait && wait > TimeSpan.Zero
		? $"Too many wrong PINs. This profile is locked for about {Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))} minute{(Math.Ceiling(wait.TotalMinutes) > 1 ? "s" : "")}; try again then."
		: "Too many wrong PINs. This profile is locked for a few minutes; try again then.";

	public const string Busy = "Silo was too busy to check the PIN just now. Wait a moment, then try again.";

	public const string Unreachable = "Can't reach Silo right now. Check this PC's connection, then try again.";

	public const string CouldNotCheck = "Silo couldn't check the PIN. Try again; if it keeps happening, the app's log has the details.";

	/// <summary>The profile was switched or signed out while the prompt was open: its PIN is for a profile no longer in use.</summary>
	public const string NotInUse = "This profile isn't the one in use any more. Close this to go on.";

	/// <summary>A page that couldn't load for it, with an Enter PIN button under the words (<see cref="ViewModels.LoadState.PinNeeded"/>).</summary>
	public const string PageLocked = "This profile needs its PIN again. Select Enter PIN to go on.";

	/// <summary>The page's and the player's button.</summary>
	public const string EnterPinButton = "Enter PIN";
}
