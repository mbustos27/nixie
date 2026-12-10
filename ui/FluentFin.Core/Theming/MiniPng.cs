using System.Buffers.Binary;
using System.IO.Compression;

namespace FluentFin.Core.Theming;

/// <summary>
/// Nixie 1.13 brand: the small PNG and ICO reading and writing the tube's recoloring needs (<see cref="TubeTint"/>), with no
/// imaging library: 8-bit RGBA or RGB PNGs, not interlaced (what tools/icons/make_icons.py writes), in and out; an ICO's PNG
/// entries in and out (the shape make_icons.py's ico_bytes writes). Anything else is refused with
/// <see cref="NotSupportedException"/>, and the caller keeps the icon it had.
/// </summary>
public static class MiniPng
{
	private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

	/// <summary>Whether <paramref name="data"/> starts as a PNG does.</summary>
	public static bool IsPng(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Signature);

	/// <summary>A PNG's pixels, straight (not premultiplied) RGBA, row after row.</summary>
	public static (int Width, int Height, byte[] Rgba) Decode(byte[] png)
	{
		if (!IsPng(png))
		{
			throw new NotSupportedException("not a PNG");
		}

		int width = 0, height = 0, channels = 0;
		using var idat = new MemoryStream();
		var at = 8;
		while (at + 12 <= png.Length)
		{
			var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at, 4));
			var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
			if (length < 0 || at + 12 + length > png.Length)
			{
				throw new NotSupportedException("a PNG chunk runs past the end");
			}

			var body = png.AsSpan(at + 8, length);
			switch (type)
			{
				case "IHDR":
					width = BinaryPrimitives.ReadInt32BigEndian(body[..4]);
					height = BinaryPrimitives.ReadInt32BigEndian(body.Slice(4, 4));
					var (depth, color, interlace) = (body[8], body[9], body[12]);
					if (depth != 8 || interlace != 0 || color is not (6 or 2))
					{
						throw new NotSupportedException($"PNG depth {depth}, color type {color}, interlace {interlace}");
					}

					channels = color == 6 ? 4 : 3;
					break;
				case "PLTE":
					throw new NotSupportedException("a palette PNG");
				case "IDAT":
					idat.Write(body);
					break;
				case "IEND":
					at = png.Length;
					continue;
			}

			at += 12 + length;
		}

		if (width <= 0 || height <= 0 || channels == 0 || width > 4096 || height > 4096)
		{
			throw new NotSupportedException("no usable PNG header");
		}

		idat.Position = 0;
		var stride = width * channels;
		var raw = new byte[(stride + 1) * height];
		using (var z = new ZLibStream(idat, CompressionMode.Decompress))
		{
			z.ReadExactly(raw);
		}

		var rgba = new byte[width * height * 4];
		var prior = new byte[stride];
		var row = new byte[stride];
		for (var y = 0; y < height; y++)
		{
			var filter = raw[y * (stride + 1)];
			Array.Copy(raw, y * (stride + 1) + 1, row, 0, stride);
			Unfilter(filter, row, prior, channels);
			for (var x = 0; x < width; x++)
			{
				var o = (y * width + x) * 4;
				rgba[o] = row[x * channels];
				rgba[o + 1] = row[x * channels + 1];
				rgba[o + 2] = row[x * channels + 2];
				rgba[o + 3] = channels == 4 ? row[x * channels + 3] : (byte)255;
			}

			(prior, row) = (row, prior);
		}

		return (width, height, rgba);
	}

	private static void Unfilter(byte filter, byte[] row, byte[] prior, int bpp)
	{
		for (var i = 0; i < row.Length; i++)
		{
			int a = i >= bpp ? row[i - bpp] : 0, b = prior[i], c = i >= bpp ? prior[i - bpp] : 0;
			row[i] = filter switch
			{
				0 => row[i],
				1 => (byte)(row[i] + a),
				2 => (byte)(row[i] + b),
				3 => (byte)(row[i] + ((a + b) >> 1)),
				4 => (byte)(row[i] + Paeth(a, b, c)),
				_ => throw new NotSupportedException($"PNG filter {filter}"),
			};
		}
	}

	private static int Paeth(int a, int b, int c)
	{
		var p = a + b - c;
		int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
		return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
	}

	/// <summary>An 8-bit RGBA PNG of these pixels (straight alpha), each row with the filter that suits it best.</summary>
	public static byte[] Encode(int width, int height, byte[] rgba)
	{
		ArgumentOutOfRangeException.ThrowIfNotEqual(rgba.Length, width * height * 4);
		var stride = width * 4;
		using var filtered = new MemoryStream();
		var prior = new byte[stride];
		var row = new byte[stride];
		var trial = new byte[stride];
		var best = new byte[stride];
		for (var y = 0; y < height; y++)
		{
			Array.Copy(rgba, y * stride, row, 0, stride);
			// the filter with the smallest sum of absolute values (libpng's own heuristic)
			var bestSum = long.MaxValue;
			byte bestFilter = 0;
			for (byte f = 0; f <= 4; f++)
			{
				long sum = 0;
				for (var i = 0; i < stride; i++)
				{
					int a = i >= 4 ? row[i - 4] : 0, b = prior[i], c = i >= 4 ? prior[i - 4] : 0;
					var v = (byte)(row[i] - f switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) >> 1, _ => Paeth(a, b, c) });
					trial[i] = v;
					sum += v < 128 ? v : 256 - v;
				}

				if (sum < bestSum)
				{
					bestSum = sum;
					bestFilter = f;
					(best, trial) = (trial, best);
				}
			}

			filtered.WriteByte(bestFilter);
			filtered.Write(best, 0, stride);
			(prior, row) = (row, prior);
		}

		using var compressed = new MemoryStream();
		using (var z = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
		{
			filtered.Position = 0;
			filtered.CopyTo(z);
		}

		using var png = new MemoryStream();
		png.Write(Signature);
		var header = new byte[13];
		BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
		BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
		header[8] = 8;  // bit depth
		header[9] = 6;  // RGBA
		WriteChunk(png, "IHDR", header);
		WriteChunk(png, "IDAT", compressed.ToArray());
		WriteChunk(png, "IEND", []);
		return png.ToArray();
	}

	private static void WriteChunk(Stream to, string type, byte[] body)
	{
		Span<byte> four = stackalloc byte[4];
		BinaryPrimitives.WriteInt32BigEndian(four, body.Length);
		to.Write(four);
		var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
		to.Write(typeBytes);
		to.Write(body);
		BinaryPrimitives.WriteUInt32BigEndian(four, Crc32(typeBytes, body));
		to.Write(four);
	}

	private static readonly uint[] CrcTable = MakeCrcTable();

	private static uint[] MakeCrcTable()
	{
		var table = new uint[256];
		for (uint n = 0; n < 256; n++)
		{
			var c = n;
			for (var k = 0; k < 8; k++)
			{
				c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
			}

			table[n] = c;
		}

		return table;
	}

	private static uint Crc32(byte[] type, byte[] body)
	{
		var c = 0xFFFFFFFFu;
		foreach (var b in type)
		{
			c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
		}

		foreach (var b in body)
		{
			c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
		}

		return c ^ 0xFFFFFFFFu;
	}

	/// <summary>An ICO's entries: the size its directory gives (0 is 256) and the image's bytes (a PNG, in Nixie.ico).</summary>
	public static List<(int Size, byte[] Image)> ReadIco(byte[] ico)
	{
		if (ico.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2, 2)) != 1)
		{
			throw new NotSupportedException("not an ICO");
		}

		var count = BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4, 2));
		var entries = new List<(int, byte[])>(count);
		for (var i = 0; i < count; i++)
		{
			var entry = 6 + 16 * i;
			if (entry + 16 > ico.Length)
			{
				throw new NotSupportedException("an ICO entry runs past the end");
			}

			var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(ico.AsSpan(entry + 8, 4));
			var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(ico.AsSpan(entry + 12, 4));
			if (length <= 0 || offset < 0 || offset + length > ico.Length)
			{
				throw new NotSupportedException("an ICO image runs past the end");
			}

			entries.Add((ico[entry] is 0 ? 256 : ico[entry], ico.AsSpan(offset, length).ToArray()));
		}

		return entries;
	}

	/// <summary>An ICO of PNG entries, in the order given (make_icons.py's ico_bytes: 32 bits a pixel, one plane).</summary>
	public static byte[] WriteIco(IReadOnlyList<(int Size, byte[] Image)> entries)
	{
		using var ico = new MemoryStream();
		Span<byte> head = stackalloc byte[6];
		BinaryPrimitives.WriteUInt16LittleEndian(head[..2], 0);
		BinaryPrimitives.WriteUInt16LittleEndian(head.Slice(2, 2), 1);
		BinaryPrimitives.WriteUInt16LittleEndian(head.Slice(4, 2), (ushort)entries.Count);
		ico.Write(head);
		var offset = 6 + 16 * entries.Count;
		Span<byte> dir = stackalloc byte[16];
		foreach (var (size, image) in entries)
		{
			dir.Clear();
			dir[0] = dir[1] = size >= 256 ? (byte)0 : (byte)size;
			BinaryPrimitives.WriteUInt16LittleEndian(dir.Slice(4, 2), 1);
			BinaryPrimitives.WriteUInt16LittleEndian(dir.Slice(6, 2), 32);
			BinaryPrimitives.WriteUInt32LittleEndian(dir.Slice(8, 4), (uint)image.Length);
			BinaryPrimitives.WriteUInt32LittleEndian(dir.Slice(12, 4), (uint)offset);
			ico.Write(dir);
			offset += image.Length;
		}

		foreach (var (_, image) in entries)
		{
			ico.Write(image);
		}

		return ico.ToArray();
	}
}
