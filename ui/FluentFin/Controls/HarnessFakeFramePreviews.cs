using System.IO.Compression;
using FluentFin.Core.Mpv;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.15 (bar), the off-screen harness only (HarnessPointer's Preview 4): a stand-in for the frames stream's reader. A 16:9
/// PNG whose colour follows the time, after a short wait, so the bar's rows see the picture arrive and fade in. Never made in a
/// release package: only the dev-build pointer hook creates it.
/// </summary>
internal sealed class HarnessFakeFramePreviews : IFramePreviews
{
	public event Action<long>? FrameReady { add { } remove { } }
	public string? OffReason => null;
	public byte[]? Cached(long ticks) => null;
	public void Hover(long ticks) { }
	public void Leave() { }
	public void Release() { }
	public void Reset() { }
	public void Dispose() { }

	public async Task<byte[]?> FrameAtAsync(long ticks, CancellationToken cancel)
	{
		await Task.Delay(60, cancel);
		return Png(160, 90, (byte)(ticks / TimeSpan.TicksPerSecond % 200 + 40));
	}

	/// <summary>A truecolour PNG, a horizontal ramp of <paramref name="tint"/>.</summary>
	internal static byte[] Png(int width, int height, byte tint)
	{
		using var raw = new MemoryStream();
		for (var y = 0; y < height; y++)
		{
			raw.WriteByte(0);
			for (var x = 0; x < width; x++)
			{
				raw.WriteByte((byte)(x * 255 / width));
				raw.WriteByte(tint);
				raw.WriteByte((byte)(y * 255 / height));
			}
		}

		using var data = new MemoryStream();
		using (var z = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
		{
			z.Write(raw.ToArray());
		}

		using var png = new MemoryStream();
		png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
		var header = new byte[13];
		WriteInt(header, 0, width);
		WriteInt(header, 4, height);
		header[8] = 8; // bit depth
		header[9] = 2; // truecolour
		Chunk(png, "IHDR", header);
		Chunk(png, "IDAT", data.ToArray());
		Chunk(png, "IEND", []);
		return png.ToArray();
	}

	private static uint Crc32(byte[] bytes)
	{
		var crc = 0xFFFFFFFFu;
		foreach (var b in bytes)
		{
			crc ^= b;
			for (var k = 0; k < 8; k++)
			{
				crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
			}
		}

		return ~crc;
	}

	private static void WriteInt(byte[] to, int at, int value)
	{
		to[at] = (byte)(value >> 24);
		to[at + 1] = (byte)(value >> 16);
		to[at + 2] = (byte)(value >> 8);
		to[at + 3] = (byte)value;
	}

	private static void Chunk(Stream to, string type, byte[] body)
	{
		var length = new byte[4];
		WriteInt(length, 0, body.Length);
		to.Write(length);
		var typed = new byte[4 + body.Length];
		System.Text.Encoding.ASCII.GetBytes(type).CopyTo(typed, 0);
		body.CopyTo(typed, 4);
		to.Write(typed);
		var crc = new byte[4];
		WriteInt(crc, 0, unchecked((int)Crc32(typed)));
		to.Write(crc);
	}
}
