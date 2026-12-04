using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>What a Silo id is: byte 0 of the Guid Silo's Jellyfin-compatible layer gives it (<see cref="SiloIds"/>).</summary>
public enum SiloIdKind : byte
{
	Library = 1,
	Item = 2,
	MediaSource = 3,
	Season = 4,
	PlaySession = 5,
	Genre = 6,
	Studio = 7,
	Person = 8,
	ImageProxy = 9,
	Collection = 10,
	ThemeSong = 11,
}

/// <summary>
/// Nixie 1.11 (silo, S0): the Guid Nixie keys a native Silo id by, which is <b>the very Guid Silo's Jellyfin-compatible layer gives that
/// id</b>, so the library index, the Journal, the learned skips and the saved collections, all keyed by the layer's Guids since 1.9.1, carry
/// over to the native path with no remap. The rule (Silo's id codec; checked on the QA server: all 42 ids of every kind matched,
/// docs\SILO-NATIVE.md "Ids"), from a <see cref="SiloIdKind"/> and the native id:
/// <list type="number">
/// <item><b>A number</b> (decimal digits that fit 64 bits: a library, a file, a person): byte 0 the kind, bytes 8 to 15 the number big-endian,
/// the rest zero.</item>
/// <item><b>An item's or a season's content id</b> that packs into 15 bytes: byte 0 the kind, then a tag (movie C0, series C1, season C2,
/// episode C3, local C4), and for the provider forms the provider (TMDb 1, IMDb 2, TheTVDB 3), the id's digit count and value as unsigned
/// LEB128 varints (an IMDb id without its "tt"), then the season and episode numbers as varints; the rest zero. A <c>local-</c> id is C4
/// and its 14 hash bytes.</item>
/// <item><b>Anything else</b> (a genre or studio name, a collection, a content id too big to pack): a name-based UUID (version 5) of its
/// UTF-8 text under the kind's namespace.</item>
/// </list>
/// The first two decode back from the Guid alone; the third can't, so each such Guid is kept with its native id in a map saved per server
/// (<see cref="Remember"/>, <see cref="Flush"/>), which a restart reads back.
/// </summary>
public sealed class SiloIds
{
	// the namespaces of Silo's name-based ids (UUID version 5), per kind; a kind with none uses RFC 4122's URL namespace
	private static readonly Dictionary<SiloIdKind, Guid> s_namespaces = new()
	{
		[SiloIdKind.Item] = Guid.Parse("0b6716ca-1f61-5987-b17b-f592f04fd6b3"),
		[SiloIdKind.Season] = Guid.Parse("29831b2b-dad5-5a85-b506-4d1fb2da01ed"),
		[SiloIdKind.PlaySession] = Guid.Parse("75a69ca8-f95f-5e9d-ac0a-d34a37b93eb4"),
		[SiloIdKind.Genre] = Guid.Parse("c0cbb8ea-8331-52c0-b160-15e7cf899fb0"),
		[SiloIdKind.Studio] = Guid.Parse("23712982-b769-592d-9360-b4d3f39654db"),
		[SiloIdKind.Person] = Guid.Parse("a4e7c1d6-3b8f-5a2e-9c01-7d6f4e8b2a13"),
		[SiloIdKind.Collection] = Guid.Parse("7f3c2a91-5b64-5c1d-8e07-9a2f4d6b1c35"),
	};

	private static readonly Guid s_urlNamespace = Guid.Parse("6ba7b811-9dad-11d1-80b4-00c04fd430c8");

	// the layer's user of a household profile: a name-based UUID of "<account id>:<profile id>"
	private static readonly Guid s_profileUserNamespace = Guid.Parse("3dfcc388-bf95-5572-bc16-7f1a375992dd");

	private const byte TagMovie = 0xC0, TagSeries = 0xC1, TagSeason = 0xC2, TagEpisode = 0xC3, TagLocal = 0xC4;
	private const int LocalHashBytes = 14;

	// ---- the rule ----

	/// <summary>The Guid Silo's Jellyfin-compatible layer gives the native id <paramref name="nativeId"/> of this kind.</summary>
	public static Guid Compat(SiloIdKind kind, string nativeId)
	{
		ArgumentNullException.ThrowIfNull(nativeId);
		if (ulong.TryParse(nativeId, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
		{
			return Numeric(kind, number);
		}

		if (kind is SiloIdKind.Item or SiloIdKind.Season && Pack(nativeId) is { } payload)
		{
			Span<byte> raw = stackalloc byte[16];
			raw.Clear();
			raw[0] = (byte)kind;
			payload.CopyTo(raw[1..]);
			return new Guid(raw, bigEndian: true);
		}

		return NameBased(s_namespaces.GetValueOrDefault(kind, s_urlNamespace), nativeId);
	}

	/// <summary>The layer's user id of a household profile (<c>account/me</c>'s id, the profile's id).</summary>
	public static Guid ProfileUser(string accountId, string profileId) => NameBased(s_profileUserNamespace, $"{accountId}:{profileId}");

	/// <summary>
	/// The native id and kind a Guid of the first two forms stands for (a number, a packed content id); null for a name-based one (only the
	/// map knows it, <see cref="ToNative"/>) or a Guid that isn't Silo's.
	/// </summary>
	public static (SiloIdKind Kind, string NativeId)? Decode(Guid id)
	{
		Span<byte> raw = stackalloc byte[16];
		id.TryWriteBytes(raw, bigEndian: true, out _);
		var kind = (SiloIdKind)raw[0];
		if (!Enum.IsDefined(kind))
		{
			return null;
		}

		if (raw[1..8].IndexOfAnyExcept((byte)0) < 0)
		{
			return (kind, BinaryPrimitives.ReadUInt64BigEndian(raw[8..]).ToString(CultureInfo.InvariantCulture));
		}

		// a packed content id, confirmed by packing it again (a name-based id whose bytes happen to read is not one)
		return kind is SiloIdKind.Item or SiloIdKind.Season && Unpack(raw[1..]) is { } contentId && Compat(kind, contentId) == id ? (kind, contentId) : null;
	}

	private static Guid Numeric(SiloIdKind kind, ulong number)
	{
		Span<byte> raw = stackalloc byte[16];
		raw.Clear();
		raw[0] = (byte)kind;
		BinaryPrimitives.WriteUInt64BigEndian(raw[8..], number);
		return new Guid(raw, bigEndian: true);
	}

	/// <summary>A name-based UUID, version 5 (RFC 9562): SHA-1 of the namespace's bytes and the name's UTF-8.</summary>
	internal static Guid NameBased(Guid ns, string name)
	{
		var bytes = new byte[16 + Encoding.UTF8.GetByteCount(name)];
		ns.TryWriteBytes(bytes, bigEndian: true, out _);
		Encoding.UTF8.GetBytes(name, bytes.AsSpan(16));
		Span<byte> hash = stackalloc byte[20];
		SHA1.HashData(bytes, hash);
		hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
		hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
		return new Guid(hash[..16], bigEndian: true);
	}

	// movie-<p>-<id>, series-<p>-<id>, season-<p>-<id>-<s>, episode-<p>-<id>-<s>-<e>, local-<28 hex>: at most 15 bytes, else null
	private static byte[]? Pack(string contentId)
	{
		var id = contentId.Trim();
		if (id.StartsWith("local-", StringComparison.Ordinal))
		{
			var hex = id["local-".Length..];
			if (hex.Length != LocalHashBytes * 2 || !IsHex(hex))
			{
				return null;
			}

			return [TagLocal, .. Convert.FromHexString(hex)];
		}

		var parts = id.Split('-');
		var (tag, count) = parts[0] switch
		{
			"movie" => (TagMovie, 3),
			"series" => (TagSeries, 3),
			"season" => (TagSeason, 4),
			"episode" => (TagEpisode, 5),
			_ => ((byte)0, 0),
		};
		if (count == 0 || parts.Length != count)
		{
			return null;
		}

		byte provider;
		var digits = parts[2].Trim();
		switch (parts[1])
		{
			case "tmdb":
				provider = 1;
				break;
			case "imdb":
				provider = 2;
				digits = digits.ToLowerInvariant();
				if (!digits.StartsWith("tt", StringComparison.Ordinal))
				{
					return null;
				}

				digits = digits[2..];
				break;
			case "tvdb":
				provider = 3;
				break;
			default:
				return null;
		}

		if (!IsDigits(digits) || !ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
		{
			return null;
		}

		var bytes = new List<byte>(16) { tag, provider };
		Varint(bytes, (ulong)digits.Length);
		Varint(bytes, value);
		foreach (var part in parts.AsSpan(3))
		{
			if (!IsDigits(part) || !ulong.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
			{
				return null;
			}

			Varint(bytes, n);
		}

		return bytes.Count <= 15 ? [.. bytes] : null;
	}

	private static string? Unpack(ReadOnlySpan<byte> payload)
	{
		var tag = payload[0];
		var body = payload[1..];
		if (tag == TagLocal)
		{
			return body.Length == LocalHashBytes ? "local-" + Convert.ToHexStringLower(body) : null;
		}

		var (kind, numbers) = tag switch
		{
			TagMovie => ("movie", 0),
			TagSeries => ("series", 0),
			TagSeason => ("season", 1),
			TagEpisode => ("episode", 2),
			_ => ((string?)null, 0),
		};
		if (kind is null || body.IsEmpty)
		{
			return null;
		}

		var provider = body[0] switch { 1 => "tmdb", 2 => "imdb", 3 => "tvdb", _ => null };
		body = body[1..];
		if (provider is null || !ReadVarint(ref body, out var width) || width is 0 or > 64 || !ReadVarint(ref body, out var value))
		{
			return null;
		}

		var text = new StringBuilder(kind).Append('-').Append(provider).Append('-');
		if (provider == "imdb")
		{
			text.Append("tt");
		}

		text.Append(value.ToString(CultureInfo.InvariantCulture).PadLeft((int)width, '0'));
		for (var i = 0; i < numbers; i++)
		{
			if (!ReadVarint(ref body, out var n))
			{
				return null;
			}

			text.Append('-').Append(n.ToString(CultureInfo.InvariantCulture));
		}

		return text.ToString();
	}

	private static void Varint(List<byte> bytes, ulong value)
	{
		while (value >= 0x80)
		{
			bytes.Add((byte)(value | 0x80));
			value >>= 7;
		}

		bytes.Add((byte)value);
	}

	private static bool ReadVarint(ref ReadOnlySpan<byte> body, out ulong value)
	{
		value = 0;
		for (int i = 0, shift = 0; i < body.Length && shift < 64; i++, shift += 7)
		{
			var b = body[i];
			if (shift == 63 && b > 1)
			{
				return false; // over 64 bits
			}

			value |= (ulong)(b & 0x7F) << shift;
			if (b < 0x80)
			{
				body = body[(i + 1)..];
				return true;
			}
		}

		return false;
	}

	private static bool IsDigits(ReadOnlySpan<char> text) => !text.IsEmpty && text.IndexOfAnyExceptInRange('0', '9') < 0;

	private static bool IsHex(string text) => text.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

	// ---- the saved map of the name-based ones, per server ----

	/// <summary>The map's file format; a file of another version is not read (the ids are made again as they are met).</summary>
	public const int FormatVersion = 1;

	/// <summary>The most entries one server's map keeps (a genre, studio or collection each); past it new ones are kept for the run only.</summary>
	public const int MostSaved = 200_000;

	private static readonly JsonSerializerOptions s_json = new() { WriteIndented = false };

	private readonly Lock _lock = new();

	// the review's Minor 4: one flush at a time, so a flush that copied the map later never loses the disk to one that copied it earlier
	private readonly Lock _flushing = new();
	private readonly Dictionary<Guid, (SiloIdKind Kind, string NativeId)> _named = [];
	private readonly string _file;
	private readonly ILogger _logger;
	private bool _dirty;
	private bool _fullNoted;

	/// <summary>
	/// The map of the server <paramref name="serverKey"/> (Silo's own server id, <c>system/identity</c>), kept in <paramref name="folder"/>
	/// as one file named by a hash of the key (nothing readable about the server). Reads the saved map now; a missing, unreadable or
	/// other-version file is an empty map (logged).
	/// </summary>
	public SiloIds(string folder, string serverKey, ILogger? logger = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(serverKey);
		_logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
		_file = Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("silo-ids|" + serverKey.Trim().ToLowerInvariant())))[..32] + ".json");
		Load();
	}

	/// <summary>The folder the maps live in, under the app's data folder.</summary>
	public static string FolderIn(string applicationData) => Path.Combine(applicationData, "SiloIds");

	/// <summary>How many name-based ids the map holds.</summary>
	public int Count
	{
		get
		{
			lock (_lock)
			{
				return _named.Count;
			}
		}
	}

	/// <summary>
	/// The Guid of a native id (<see cref="Compat"/>); a name-based one is kept in the map, to save at the next <see cref="Flush"/>.
	/// </summary>
	public Guid Remember(SiloIdKind kind, string nativeId)
	{
		var id = Compat(kind, nativeId);
		if (Decode(id) is not null)
		{
			return id; // decodes by itself: nothing to keep
		}

		lock (_lock)
		{
			if (_named.TryGetValue(id, out var had) && had.Kind == kind && had.NativeId == nativeId)
			{
				return id;
			}

			if (_named.Count >= MostSaved && !_named.ContainsKey(id))
			{
				if (!_fullNoted)
				{
					_fullNoted = true;
					_logger.LogWarning("[silo] the id map of this server is full ({Count}); new names are kept for this run only", _named.Count);
				}

				return id;
			}

			_named[id] = (kind, nativeId);
			_dirty = true;
		}

		return id;
	}

	/// <summary>The native id and kind of a Guid: decoded when it can be, else from the map; null when neither knows it.</summary>
	public (SiloIdKind Kind, string NativeId)? ToNative(Guid id)
	{
		if (Decode(id) is { } decoded)
		{
			return decoded;
		}

		lock (_lock)
		{
			return _named.TryGetValue(id, out var named) ? named : null;
		}
	}

	/// <summary>The native id of a Guid of this kind; null when it is another kind's or unknown.</summary>
	public string? ToNative(Guid id, SiloIdKind kind) => ToNative(id) is { } found && found.Kind == kind ? found.NativeId : null;

	/// <summary>Saves the map when something new was kept since the last save (write then rename: a crash never leaves half a file). Never throws.</summary>
	public void Flush()
	{
		lock (_flushing)
		{
			FlushLocked();
		}
	}

	/// <summary>Tests: runs between a flush's copy of the map and its write.</summary>
	internal Action? BeforeWrite { get; set; }

	private void FlushLocked()
	{
		Dictionary<string, SavedId> copy;
		lock (_lock)
		{
			if (!_dirty)
			{
				return;
			}

			copy = _named.ToDictionary(x => x.Key.ToString("N"), x => new SavedId((byte)x.Value.Kind, x.Value.NativeId));
			_dirty = false;
		}

		BeforeWrite?.Invoke();
		var temp = $"{_file}.{Guid.NewGuid():N}.tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
			File.WriteAllText(temp, JsonSerializer.Serialize(new SavedMap(FormatVersion, copy), s_json));
			File.Move(temp, _file, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			lock (_lock)
			{
				_dirty = true; // tried again at the next flush
			}

			_logger.LogWarning("[silo] the id map couldn't be saved ({Error}); it is tried again", ex.GetType().Name);
			try
			{
				File.Delete(temp);
			}
			catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
			{
				// left for the next start
			}
		}
	}

	private void Load()
	{
		try
		{
			if (!File.Exists(_file))
			{
				return;
			}

			var saved = JsonSerializer.Deserialize<SavedMap>(File.ReadAllText(_file), s_json);
			if (saved is null || saved.V != FormatVersion || saved.Ids is null)
			{
				_logger.LogInformation("[silo] the saved id map is of another version; it is made again as ids are met");
				return;
			}

			foreach (var (key, value) in saved.Ids)
			{
				// the review's Minor 3: a null entry (a hand edit, a damaged file) is left out like any other that isn't its own id
				if (value is not null && Guid.TryParseExact(key, "N", out var id) && Enum.IsDefined((SiloIdKind)value.K) && value.V is { Length: > 0 } native
					&& Compat((SiloIdKind)value.K, native) == id && _named.Count < MostSaved)
				{
					_named[id] = ((SiloIdKind)value.K, native); // an entry that isn't its own id (a hand edit, a damaged file) is left out
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			_logger.LogWarning("[silo] the saved id map couldn't be read ({Error}); it is made again as ids are met", ex.GetType().Name);
		}
	}

	private sealed record SavedMap(int V, Dictionary<string, SavedId>? Ids);

	private sealed record SavedId(byte K, string V);
}
