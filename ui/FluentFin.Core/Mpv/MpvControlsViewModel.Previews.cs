namespace FluentFin.Core.Mpv;

/// <summary>What the seek bar's preview shows for a time: the server's tile, Nixie's own frame, or the time alone.</summary>
public enum SeekPreviewKind
{
	TimeOnly,
	ServerTile,
	NixieFrame,
}

/// <summary>
/// Nixie 1.15: the seek bar's preview choice (bar stream) and the frame maker's hooks (frames stream): what it is asked
/// (<see cref="FrameContextNow"/>) and what lets its reader go (pause, minimize, standby, the switch off, the play's end).
/// </summary>
public sealed partial class MpvControlsViewModel
{
	private bool _makeFramePreviews;

	/// <summary>Nixie's own frames, when this play can make them (null: it cannot).</summary>
	public IFramePreviews? FramePreviews { get; set; }

	/// <summary>
	/// Settings > Playback, "Make previews when the server has none". Off: no frame is asked for, and turning it off
	/// cancels a frame in flight and lets the reader go (a switch turned off stops in-flight work too).
	/// </summary>
	public bool MakeFramePreviews
	{
		get => _makeFramePreviews;
		set
		{
			_makeFramePreviews = value;
			if (!value)
			{
				FramePreviews?.Release();
			}
		}
	}

	/// <summary>Set by the page: the playing item's own address, read from the main core (never logged), null when unknown.</summary>
	public Func<string?>? PlayingStreamAddress { get; set; }

	/// <summary>
	/// The server's tiles first, then Nixie's frame (the switch on and a reader present), then the time alone. The time is
	/// always shown; the picture only adds to it.
	/// </summary>
	public SeekPreviewKind PreviewKindAt(long ticks) =>
		PreviewAt(ticks) is not null ? SeekPreviewKind.ServerTile
		: MakeFramePreviews && FramePreviews is not null ? SeekPreviewKind.NixieFrame
		: SeekPreviewKind.TimeOnly;

	/// <summary>
	/// Nixie's frame at <paramref name="ticks"/>, only when <see cref="PreviewKindAt"/> says so (the server's tiles win; the
	/// switch off asks nothing). Null: show the time alone. A reader that throws is the same as none.
	/// </summary>
	public async Task<byte[]?> FrameAtAsync(long ticks, CancellationToken cancel)
	{
		if (PreviewKindAt(ticks) is not SeekPreviewKind.NixieFrame || FramePreviews is not { } reader)
		{
			return null;
		}

		try
		{
			return await reader.FrameAtAsync(ticks, cancel);
		}
		catch (OperationCanceledException)
		{
			return null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	/// <summary>
	/// What the frame maker asks before each frame (the page gives it to <see cref="FramePreviews"/> as its context): the switch,
	/// the address, the server's own previews, and whether the main stream is still opening.
	/// </summary>
	public FrameContext FrameContextNow() =>
		new(MakeFramePreviews, PlayingStreamAddress?.Invoke(), Trickplay is { IsValid: true }, IsOpening);

	/// <summary>The window was minimized or the PC is going to standby: the reader is let go (it opens again on the next ask).</summary>
	public void ReleaseFrames() => FramePreviews?.Release();

	/// <summary>The play ended or another item began: the reader and the kept frames go, and a refusal is forgotten.</summary>
	public void ResetFrames() => FramePreviews?.Reset();

	partial void OnIsPausedChanged(bool value)
	{
		// the reader costs the server a connection: a paused play lets it go (a hover while paused opens it again)
		if (value)
		{
			FramePreviews?.Release();
		}
	}
}
