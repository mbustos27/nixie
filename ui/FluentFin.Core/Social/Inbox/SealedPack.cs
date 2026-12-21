using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): a suggestion pack sealed for one recipient, as the relay holds it. The relay sees only this text.
/// Layout (bytes, then base64url after "NXS1."): version 1, a one-use X25519 key (32), the nonce (12), the AES-GCM tag (16) and the
/// ciphertext: the sender's key (32), their Ed25519 signature (64) and the Brotli-packed pack. The sender is inside, so a row on the
/// relay doesn't say who wrote it. The signature covers the one-use key, the recipient's key and the pack, so neither a stranger nor the
/// recipient can send a copy on to someone else. The AES key comes from HKDF of the X25519 secret
/// (recipient's key converted from their Ed25519 one), salted with both public halves. At most <see cref="MaxText"/> characters, the
/// relay's 4 KB; <see cref="Seal"/> drops titles from the end until it fits.
/// </summary>
public static class SealedPack
{
	public const string Prefix = "NXS1.";
	public const int MaxText = 4096;
	private const int MaxPacked = 48 * 1024;
	private const int MaxId = 64; // a pack's id is kept for as long as it could come again: 32 characters as Nixie makes them
	private const int Head = 1 + 32;
	private const int Inner = 32 + 64;
	private static readonly byte[] SignedAs = Encoding.ASCII.GetBytes("nixie-inbox-pack-v1\n"); // never the start of a relay request, signed with the same key
	private static readonly byte[] Info = Encoding.ASCII.GetBytes("nixie-inbox-v1");

	/// <summary>The sealed text for <paramref name="to"/>, with as many of the pack's titles as fit; null when not even the note fits, or the key is no key.</summary>
	public static string? Seal(SuggestionPack pack, InboxIdentity from, InboxAddress to)
	{
		ArgumentNullException.ThrowIfNull(pack);
		if (!InboxKeys.IsPoint(to.PublicKey))
		{
			return null;
		}

		var titles = pack.Titles.ToList();
		while (true)
		{
			var text = SealAll(pack with { Titles = titles }, from, to);
			if (text.Length <= MaxText)
			{
				return text;
			}

			if (titles.Count == 0)
			{
				return null;
			}

			titles.RemoveRange(titles.Count - Math.Max(1, titles.Count / 10), Math.Max(1, titles.Count / 10));
		}
	}

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	internal static string SealAll(SuggestionPack pack, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null)
	{
		var plain = Brotli(JsonSerializer.SerializeToUtf8Bytes(pack, SuggestionPack.Options));
		var ephemeral = new X25519PrivateKeyParameters(RandomNumberGenerator.GetBytes(32));
		var ephPub = ephemeral.GeneratePublicKey().GetEncoded();
		var key = Derive(ephemeral, InboxKeys.ToX25519Public(to.PublicKey) ?? throw new ArgumentException("not a key", nameof(to)), ephPub, to.PublicKey);
		var nonce = RandomNumberGenerator.GetBytes(12);
		byte[] header = [1, .. ephPub];
		plain = [.. claimedSender ?? from.Me.PublicKey, .. from.Sign(Signed(ephPub, to.PublicKey, plain)), .. plain];
		var cipher = new byte[plain.Length];
		var tag = new byte[16];
		using (var gcm = new AesGcm(key, 16))
		{
			byte[] aad = [.. header, .. to.PublicKey];
			gcm.Encrypt(nonce, plain, cipher, tag, aad);
		}

		var body = new byte[header.Length + 12 + 16 + cipher.Length];
		header.CopyTo(body, 0);
		nonce.CopyTo(body, header.Length);
		tag.CopyTo(body, header.Length + 12);
		cipher.CopyTo(body, header.Length + 28);
		return Prefix + Base64Url.Encode(body);
	}

	/// <summary>
	/// Opens one pack for <paramref name="me"/>. A pack whose sender isn't among <paramref name="knownSenders"/> is dropped
	/// (<see cref="OpenResult.Unknown"/>; the relay can't tell), and so is one with a bad signature, a damaged body or titles that
	/// aren't titles. Never throws on bad input.
	/// </summary>
	public static OpenResult Open(string? text, InboxIdentity me, IEnumerable<InboxAddress> knownSenders)
	{
		if (string.IsNullOrEmpty(text) || text.Length > MaxText || !text.StartsWith(Prefix, StringComparison.Ordinal))
		{
			return OpenResult.Bad;
		}

		var all = Base64Url.TryDecode(text[Prefix.Length..]);
		if (all is null || all.Length < Head + 12 + 16 + Inner || all[0] != 1)
		{
			return OpenResult.Bad;
		}

		try
		{
			var ephPub = all[1..Head];
			var secretKey = Derive(new X25519PrivateKeyParameters(me.X25519Private()), ephPub, ephPub, me.Me.PublicKey);
			var nonce = all[Head..(Head + 12)];
			var tag = all[(Head + 12)..(Head + 28)];
			var cipher = all[(Head + 28)..];
			var plain = new byte[cipher.Length];
			using (var gcm = new AesGcm(secretKey, 16))
			{
				byte[] aad = [.. all[..Head], .. me.Me.PublicKey];
				gcm.Decrypt(nonce, cipher, tag, plain, aad);
			}

			var friend = knownSenders.FirstOrDefault(s => s.PublicKey.AsSpan().SequenceEqual(plain.AsSpan(0, 32)));
			if (friend is null)
			{
				return OpenResult.Unknown;
			}

			var packed = plain[Inner..];
			if (!InboxKeys.Verify(friend.PublicKey, Signed(ephPub, me.Me.PublicKey, packed), plain[32..Inner]))
			{
				return OpenResult.Bad;
			}

			var json = Unbrotli(packed);
			var pack = json is null ? null : JsonSerializer.Deserialize<SuggestionPack>(json, SuggestionPack.Options);
			if (pack is null || pack.Titles is null || pack.Id is not { Length: > 0 and <= MaxId } || pack.Version > SuggestionPack.CurrentVersion)
			{
				return OpenResult.Bad;
			}

			return new OpenResult(friend, SuggestionPack.Cleaned(pack), false);
		}
		catch (Exception ex) when (ex is CryptographicException or JsonException or ArgumentException or InvalidDataException or InvalidOperationException)
		{
			return OpenResult.Bad;
		}
	}

	private static byte[] Signed(byte[] ephPub, byte[] recipientEd, byte[] packed) => [.. SignedAs, 1, .. ephPub, .. recipientEd, .. packed];

	// both sides reach the same secret: eph private x recipient X25519 public, or recipient private x eph public
	private static byte[] Derive(X25519PrivateKeyParameters mine, byte[] theirX25519, byte[] ephPub, byte[] recipientEd)
	{
		var secret = new byte[32];
		mine.GenerateSecret(new X25519PublicKeyParameters(theirX25519), secret, 0);
		return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt: [.. ephPub, .. recipientEd], info: Info);
	}

	private static byte[] Brotli(byte[] data)
	{
		using var output = new MemoryStream();
		using (var brotli = new BrotliStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
		{
			brotli.Write(data);
		}

		return output.ToArray();
	}

	private static byte[]? Unbrotli(byte[] data)
	{
		using var input = new MemoryStream(data);
		using var brotli = new BrotliStream(input, CompressionMode.Decompress);
		using var output = new MemoryStream();
		var buffer = new byte[4096];
		int n;
		while ((n = brotli.Read(buffer)) > 0)
		{
			output.Write(buffer, 0, n);
			if (output.Length > MaxPacked)
			{
				return null; // a bomb: a pack is never this big
			}
		}

		return output.ToArray();
	}
}

/// <summary>What <see cref="SealedPack.Open"/> found: the sender and the pack, or why not.</summary>
public sealed record OpenResult(InboxAddress? From, SuggestionPack? Pack, bool IsUnknownSender)
{
	public bool IsOk => Pack is not null;

	public static OpenResult Bad { get; } = new(null, null, false);

	/// <summary>A sender the user hasn't added: dropped, so a stranger who knows a box name can't put anything on Home.</summary>
	public static OpenResult Unknown { get; } = new(null, null, true);
}
