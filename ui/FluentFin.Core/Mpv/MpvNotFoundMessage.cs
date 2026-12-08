namespace FluentFin.Core.Mpv;

/// <summary>
/// fluentfin-mpv (release 1.0): what the player page says when the backend's <c>connect</c> answers <c>mpv_not_found</c>
/// (docs/BRIDGE.md section 2): mpv's controls are chosen, or the app fell back to them, and there is no mpv.exe to run.
/// A plain sentence with what to do instead of the backend's error. 1.2.0: it says Nixie, and when Nixie's
/// own controls were chosen but cannot be had on this PC (the fallback) it no longer says to switch to them.
/// </summary>
public static class MpvNotFoundMessage
{
	public const string Code = "mpv_not_found";

	public const string Text =
		"mpv isn't installed on this PC, and mpv's player controls need it. Switch to Nixie's controls in " +
		"Settings > Playback > Player controls, or install mpv: winget install mpv-player.mpv-CI.MSVC";

	/// <summary>
	/// Nixie's controls were chosen but cannot be used on this PC, so mpv's were tried: switching back is no help. 1.12.3: also
	/// when mpv's controls were chosen on a PC where Nixie's can't be used (libmpv doesn't load): switching is no help there either.
	/// </summary>
	public const string FellBackText =
		"mpv isn't installed on this PC, and Nixie's own player controls can't be used here either, so nothing can play. " +
		"Install mpv: winget install mpv-player.mpv-CI.MSVC";

	/// <summary>
	/// <see cref="Text"/> (or <see cref="FellBackText"/> when Nixie's controls <paramref name="fellBack"/> to mpv's) for a
	/// refused <c>connect</c> with <see cref="Code"/>, else null.
	/// </summary>
	public static string? For(Exception exception, bool fellBack = false) =>
		exception is BridgeCommandException { Command: Bridge.Commands.Connect, Code: Code } ? fellBack ? FellBackText : Text : null;
}
