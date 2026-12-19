namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15: Nixie's own seek-bar frames, for an item whose server has no previews. The seek bar asks
/// (<see cref="Hover"/>), looks (<see cref="Cached"/>) and is told when a frame is ready (<see cref="FrameReady"/>);
/// the manners (one request at a time, a rest first, keyframes only, off after a refusal) live behind it.
/// </summary>
public interface IFramePreviews : IDisposable
{
	/// <summary>The frame at <paramref name="ticks"/> as an encoded image, or null (not made: off, refused, not direct play, replaced by a newer ask, cancelled). Applies the rest first; a newer call replaces this one; cancelling it drops the request if it has not gone out.</summary>
	Task<byte[]?> FrameAtAsync(long ticks, CancellationToken cancel);

	/// <summary>A frame for the bucket of this time was stored (any thread): the bucket's start, in ticks.</summary>
	event Action<long>? FrameReady;

	/// <summary>Why no frames are being made right now (null: they are, or can be). For logs and tests; never shown as a fault.</summary>
	string? OffReason { get; }

	/// <summary>The stored frame (an encoded image) for the bucket of <paramref name="ticks"/>, null when there is none yet.</summary>
	byte[]? Cached(long ticks);

	/// <summary>The pointer is at this time on the bar: after it rests, one frame is made if allowed. A newer call replaces an older one.</summary>
	void Hover(long ticks);

	/// <summary>The pointer left the bar (or the drag ended): nothing pending or in flight is kept.</summary>
	void Leave();

	/// <summary>Pause, minimize, standby, the switch turned off: the reader is let go and anything in flight is cancelled. Frames kept; the next hover opens it again.</summary>
	void Release();

	/// <summary>The play ended: the reader and every kept frame are dropped, and a refusal is forgotten.</summary>
	void Reset();
}

/// <summary>What <see cref="FramePreviews"/> asks the controls before each frame.</summary>
/// <param name="Enabled">"Make previews when the server has none" is on.</param>
/// <param name="StreamAddress">The playing item's own address (never logged), null when none is known.</param>
/// <param name="HasServerPreviews">The server's own previews exist for this item: Nixie makes none.</param>
/// <param name="MainBusy">The main stream is opening, stalled or reopening: it comes first.</param>
public readonly record struct FrameContext(bool Enabled, string? StreamAddress, bool HasServerPreviews, bool MainBusy)
{
	/// <summary>The address carries the token (<c>ApiKey</c>, <c>st</c>): a stray <c>{Context}</c> in a log line must not print it.</summary>
	public override string ToString() => $"FrameContext {{ Enabled = {Enabled}, StreamAddress = {(StreamAddress is null ? "none" : "(hidden)")}, HasServerPreviews = {HasServerPreviews}, MainBusy = {MainBusy} }}";
}

/// <summary>Makes one frame. The real one is a second, hidden libmpv core (<c>FluentFin.Mpv.MpvFrameReader</c>); tests use a fake.</summary>
public interface IFrameGrabber
{
	/// <summary>
	/// An encoded image of the keyframe at or before <paramref name="positionTicks"/>; null when none could be made (not a
	/// refusal). Throws <see cref="FrameRefusedException"/> when the server refused or limited the read.
	/// </summary>
	Task<byte[]?> GrabAsync(string streamAddress, long positionTicks, CancellationToken cancel);

	/// <summary>Lets the reader go (its core, its connection). Safe to call at any time and more than once; a later grab opens it again.</summary>
	void Release();
}

/// <summary>The server refused or rate-limited a preview read: previews stay off for the rest of the play.</summary>
public sealed class FrameRefusedException(string reason) : Exception(reason);
