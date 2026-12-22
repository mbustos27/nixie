using System.Text;

namespace FluentFin.Core;

/// <summary>Which subtitle track's text is wanted: the play it belongs to, and the track's Jellyfin index.</summary>
/// <param name="PlaySessionId">The play's session. Silo's links belong to it; Jellyfin doesn't need it.</param>
public sealed record SubtitleTextAsk(Guid ItemId, string? MediaSourceId, string? PlaySessionId, int Index);

/// <summary>Nixie 1.21 (subtitle tools): reads a subtitle file as text, bounded, so a wrong answer (a video, an endless one) can't fill the memory.</summary>
public static class SubtitleText
{
	/// <summary>The largest file read, in bytes: a film's SubRip is about 0.1 MB.</summary>
	public const int MaxBytes = 4 * 1024 * 1024;

	/// <summary>How long a server may take. Jellyfin takes an embedded track out of the whole file before it answers.</summary>
	public static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

	/// <summary>The stream's text (its byte order mark decides the encoding, else UTF-8); null when it is larger than <see cref="MaxBytes"/>.</summary>
	public static async Task<string?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(stream);
		using var kept = new MemoryStream();
		var buffer = new byte[81920];
		int read;
		while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
		{
			if (kept.Length + read > MaxBytes)
			{
				return null;
			}

			kept.Write(buffer, 0, read);
		}

		kept.Position = 0;
		using var reader = new StreamReader(kept, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
		return await reader.ReadToEndAsync(cancellationToken);
	}
}
