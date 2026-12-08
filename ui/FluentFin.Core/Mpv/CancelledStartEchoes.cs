namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.12.3 (logs): a cancelled start's echoes, in the log. Back while a video starts sends <c>stop</c>; mpv is still
/// opening the stream, the stop cuts it, and its demuxer says so ("Expected element … not found", "corrupted STTS atom",
/// "avformat_open_input() failed"). Logged as mpv said them (Warning, Error), they read as a broken file after every
/// cancelled start. For <see cref="Window"/> after a stop that cancelled a start, until the next start, the demuxer's and the
/// stream's warnings and errors are logged as Information, saying what they are; anything else (a load that fails with no
/// stop, mpv's own player lines) keeps its level. The backend does the same with its own lines (cancelled_start.py).
/// </summary>
public sealed class CancelledStartEchoes(TimeProvider time)
{
	/// <summary>The app's: the playback service opens and closes it, the in-process mpv's log reads it.</summary>
	public static CancelledStartEchoes Shared { get; } = new(TimeProvider.System);

	/// <summary>How long after a cancelled start mpv's demuxer lines are its side effect (the cut stream fails within a second).</summary>
	public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

	/// <summary>What the line says it is.</summary>
	public const string Note = "after a cancelled start: its side effect, not a fault";

	private long _until = long.MinValue;

	/// <summary>A stop cancelled a start: its echoes come now.</summary>
	public void Cancelled() => Interlocked.Exchange(ref _until, time.GetTimestamp() + (long)(Window.TotalSeconds * time.TimestampFrequency));

	/// <summary>A new start: its own lines are its own.</summary>
	public void Starting() => Interlocked.Exchange(ref _until, long.MinValue);

	/// <summary>What a loud demuxer line in the window is (<see cref="Note"/>), else null: the line is logged as mpv said it.</summary>
	public string? NoteFor(string? mpvLevel, string? prefix) =>
		mpvLevel is "fatal" or "error" or "warn" && IsDemuxer(prefix) && time.GetTimestamp() < Interlocked.Read(ref _until) ? Note : null;

	/// <summary>Whether an mpv log prefix is a demuxer's, a stream's or FFmpeg's: the ones that read the stream a stop cuts.</summary>
	public static bool IsDemuxer(string? prefix) =>
		prefix is "lavf" or "mkv" or "demux" or "file" or "cache" or "stream" or "curl"
		|| prefix?.StartsWith("ffmpeg", StringComparison.Ordinal) == true
		|| prefix?.StartsWith("demux/", StringComparison.Ordinal) == true
		|| prefix?.StartsWith("stream/", StringComparison.Ordinal) == true;
}
