namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15 (stream <c>frames</c>): Nixie's own seek-bar frames when the server has no previews. This part holds what the
/// seek bar needs (Hover, Leave, Cached, FrameReady) and what lets the reader go (pause, minimize, standby, the switch off).
/// The page creates the <see cref="FramePreviews"/> with the real reader and sets <see cref="Frames"/>; with none set, nothing
/// here does anything.
/// </summary>
public sealed partial class MpvControlsViewModel
{
	/// <summary>Set by the page: the frame maker (null: none, as when the switch is off or the player is mpv's own).</summary>
	public IFramePreviews? Frames { get; set; }

	/// <summary>Set by the page: "Make previews when the server has none" (<c>SettingKeys.MakeFramePreviews</c>), read each time.</summary>
	public Func<bool>? MakeFramePreviewsOn { get; set; }

	/// <summary>Set by the page: the playing item's own address, read from the main core (never logged), null when unknown.</summary>
	public Func<string?>? PlayingStreamAddress { get; set; }

	/// <summary>What the frame maker asks before each frame: the switch, the address, the server's own previews, and whether the main stream is busy.</summary>
	public FrameContext FrameContextNow() =>
		new(MakeFramePreviewsOn?.Invoke() == true, PlayingStreamAddress?.Invoke(), Trickplay is { IsValid: true }, IsOpening);

	/// <summary>The pointer is at <paramref name="ticks"/> on the bar (hover or drag): a frame follows when it rests and one is allowed.</summary>
	public void FrameHover(long ticks) => Frames?.Hover(ticks);

	/// <summary>The pointer left the bar or the drag ended.</summary>
	public void FrameLeave() => Frames?.Leave();

	/// <summary>The stored frame for this time, null when none.</summary>
	public byte[]? CachedFrame(long ticks) => Frames?.Cached(ticks);

	/// <summary>The window was minimized or the PC is going to standby: the reader is let go (it opens again on the next hover).</summary>
	public void ReleaseFrames() => Frames?.Release();

	/// <summary>"Make previews when the server has none" changed: turned off, a frame in flight is cancelled and the reader let go.</summary>
	public void FramePreviewSettingChanged()
	{
		if (MakeFramePreviewsOn?.Invoke() != true)
		{
			Frames?.Release();
		}
	}

	/// <summary>The play ended or another item began: the reader and the kept frames go.</summary>
	public void ResetFrames() => Frames?.Reset();

	partial void OnIsPausedChanged(bool value)
	{
		// the reader costs the server a connection: a paused play lets it go (a hover while paused opens it again)
		if (value)
		{
			Frames?.Release();
		}
	}
}
