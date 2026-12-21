using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;

namespace FluentFin.Core.Social.Inbox;

/// <summary>One use of the envelope. The kind byte, the HKDF label and the signed text's start differ per use, so a value sealed for one is never read as another.</summary>
/// <param name="SignedAs">What the signed text starts with; never the start of a relay request, which the same key signs.</param>
/// <param name="PadTo">Above 0: the packed text gets a length in front and zeros up to a multiple of this, so its size says little.</param>
internal sealed record EnvelopeKind(string Prefix, byte Kind, string Label, string SignedAs, int MaxText, int MaxPlain, int PadTo = 0);

/// <summary>What <see cref="SealedEnvelope.Open"/> found: the sender, the bytes and the sealing's stamp; or nothing, and whether the sender is just someone not added.</summary>
internal readonly record struct EnvelopeResult(InboxAddress? From, byte[]? Plain, SealStamp? Stamp, bool IsUnknownSender);

/// <summary>
/// Nixie 1.21: bytes sealed for one recipient, as the relay holds them. Layout (then base64url after the prefix): the kind, a one-use X25519
/// key (32), the nonce (12), the AES-GCM tag (16) and the ciphertext: the sender's key (32), their Ed25519 signature (64), when it was sealed
/// (8, Unix ms) and the Brotli-packed content. The sender is inside, so the text itself doesn't say who wrote it. The signature covers the kind, the
/// one-use key, the recipient's key, the time and the content, so nobody can send a copy on to someone else or make it look new. The AES key comes
/// from HKDF of the X25519 secret (the recipient's key converted from their Ed25519 one), salted with both public halves.
/// </summary>
internal static class SealedEnvelope
{
	private const int Head = 1 + 32;
	private const int Inner = 32 + 64;

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	/// <param name="at">When it is sealed: now, unless a test says otherwise.</param>
	public static string Seal(EnvelopeKind kind, byte[] data, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null, DateTimeOffset? at = null)
	{
		byte[] content = [.. new byte[8], .. Pad(Brotli(data), kind.PadTo)];
		BinaryPrimitives.WriteInt64BigEndian(content, (at ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds());
		var ephemeral = new X25519PrivateKeyParameters(RandomNumberGenerator.GetBytes(32));
		var ephPub = ephemeral.GeneratePublicKey().GetEncoded();
		var key = Derive(kind, ephemeral, InboxKeys.ToX25519Public(to.PublicKey) ?? throw new ArgumentException("not a key", nameof(to)), ephPub, to.PublicKey);
		var nonce = RandomNumberGenerator.GetBytes(12);
		byte[] header = [kind.Kind, .. ephPub];
		byte[] plain = [.. claimedSender ?? from.Me.PublicKey, .. from.Sign(Signed(kind, ephPub, to.PublicKey, content)), .. content];
		var cipher = new byte[plain.Length];
		var tag = new byte[16];
		using (var gcm = new AesGcm(key, 16))
		{
			byte[] aad = [.. header, .. to.PublicKey];
			gcm.Encrypt(nonce, plain, cipher, tag, aad);
		}

		return kind.Prefix + Base64Url.Encode([.. header, .. nonce, .. tag, .. cipher]);
	}

	/// <summary>Opens one value for <paramref name="me"/>, only from one of <paramref name="knownSenders"/> (the relay can't tell who is one). Never throws on bad input.</summary>
	public static EnvelopeResult Open(EnvelopeKind kind, string? text, InboxIdentity me, IEnumerable<InboxAddress> knownSenders)
	{
		if (string.IsNullOrEmpty(text) || text.Length > kind.MaxText || !text.StartsWith(kind.Prefix, StringComparison.Ordinal))
		{
			return default;
		}

		var all = Base64Url.TryDecode(text[kind.Prefix.Length..]);
		if (all is null || all.Length < Head + 12 + 16 + Inner + 8 || all[0] != kind.Kind)
		{
			return default;
		}

		try
		{
			var ephPub = all[1..Head];
			var key = Derive(kind, new X25519PrivateKeyParameters(me.X25519Private()), ephPub, ephPub, me.Me.PublicKey);
			var plain = new byte[all.Length - Head - 28];
			using (var gcm = new AesGcm(key, 16))
			{
				byte[] aad = [.. all[..Head], .. me.Me.PublicKey];
				gcm.Decrypt(all.AsSpan(Head, 12), all.AsSpan(Head + 28), all.AsSpan(Head + 12, 16), plain, aad);
			}

			var friend = knownSenders.FirstOrDefault(s => s.PublicKey.AsSpan().SequenceEqual(plain.AsSpan(0, 32)));
			if (friend is null)
			{
				return new EnvelopeResult(null, null, null, true);
			}

			var content = plain[Inner..];
			if (!InboxKeys.Verify(friend.PublicKey, Signed(kind, ephPub, me.Me.PublicKey, content), plain[32..Inner]))
			{
				return default;
			}

			// signed, so the relay can change neither: one name for each sealing, and when it was
			var stamp = new SealStamp(Convert.ToHexStringLower(SHA256.HashData([.. friend.PublicKey, .. ephPub])), DateTimeOffset.FromUnixTimeMilliseconds(BinaryPrimitives.ReadInt64BigEndian(content)));
			return Unpad(content[8..], kind.PadTo) is { } packed && Unbrotli(packed, kind.MaxPlain) is { } data ? new EnvelopeResult(friend, data, stamp, false) : default;
		}
		catch (Exception ex) when (ex is CryptographicException or ArgumentException or InvalidDataException or InvalidOperationException)
		{
			return default;
		}
	}

	private static byte[] Signed(EnvelopeKind kind, byte[] ephPub, byte[] recipientEd, byte[] content) =>
		[.. Encoding.ASCII.GetBytes(kind.SignedAs + "\n"), kind.Kind, .. ephPub, .. recipientEd, .. content];

	// both sides reach the same secret: eph private x recipient X25519 public, or recipient private x eph public
	private static byte[] Derive(EnvelopeKind kind, X25519PrivateKeyParameters mine, byte[] theirX25519, byte[] ephPub, byte[] recipientEd)
	{
		var secret = new byte[32];
		mine.GenerateSecret(new X25519PublicKeyParameters(theirX25519), secret, 0);
		return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt: [.. ephPub, .. recipientEd], info: Encoding.ASCII.GetBytes(kind.Label));
	}

	private static byte[] Pad(byte[] data, int to)
	{
		if (to == 0)
		{
			return data;
		}

		var padded = new byte[(data.Length + 4 + to - 1) / to * to];
		BinaryPrimitives.WriteInt32BigEndian(padded, data.Length);
		data.CopyTo(padded, 4);
		return padded;
	}

	private static byte[]? Unpad(byte[] data, int to)
	{
		if (to == 0)
		{
			return data;
		}

		var length = data.Length < 4 ? -1 : BinaryPrimitives.ReadInt32BigEndian(data);
		return length < 0 || length > data.Length - 4 ? null : data[4..(4 + length)];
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

	private static byte[]? Unbrotli(byte[] data, int max)
	{
		using var input = new MemoryStream(data);
		using var brotli = new BrotliStream(input, CompressionMode.Decompress);
		using var output = new MemoryStream();
		var buffer = new byte[4096];
		int n;
		while ((n = brotli.Read(buffer)) > 0)
		{
			output.Write(buffer, 0, n);
			if (output.Length > max)
			{
				return null; // a bomb: nothing Nixie seals is ever this big
			}
		}

		return output.ToArray();
	}
}
