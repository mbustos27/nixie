namespace FluentFin.Core.Mpv;

/// <summary>Nixie 1.15 setup seam: Nixie's own seek-bar frames (the frames stream adds the members).</summary>
public interface IFramePreviews
{
	/// <summary>
	/// Nixie 1.15 (bar): the frame at <paramref name="ticks"/> of the playing item, as an encoded image (PNG or JPEG), or null
	/// (not made: refused, rate limited, transcoding, released). The reader does its own manners (the rest before the first
	/// request, one at a time, keyframes only); the bar only cancels <paramref name="cancel"/> when the pointer moves on, leaves
	/// or the switch goes off.
	/// </summary>
	Task<byte[]?> FrameAtAsync(long ticks, CancellationToken cancel);
}
