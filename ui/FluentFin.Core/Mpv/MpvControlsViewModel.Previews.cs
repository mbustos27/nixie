namespace FluentFin.Core.Mpv;

/// <summary>What the seek bar's preview shows for a time: the server's tile, Nixie's own frame, or the time alone.</summary>
public enum SeekPreviewKind
{
	TimeOnly,
	ServerTile,
	NixieFrame,
}

/// <summary>Nixie 1.15 (bar): the seek bar's preview choice. The frames stream owns <see cref="IFramePreviews"/>.</summary>
public sealed partial class MpvControlsViewModel
{
	/// <summary>Nixie's own frames, when this play can make them (null: it cannot).</summary>
	public IFramePreviews? FramePreviews { get; set; }

	/// <summary>Settings > Playback, "Make previews when the server has none". Off: no frame is asked for.</summary>
	public bool MakeFramePreviews { get; set; }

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
}
