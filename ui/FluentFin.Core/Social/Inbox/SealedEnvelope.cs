using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;

namespace FluentFin.Core.Social.Inbox;

/// <summary>One use of the envelope. The version byte and the HKDF label differ per use, so a value sealed for one is never read as another.</summary>
/// <param name="PadTo">Above 0: the packed text gets a length in front and zeros up to a multiple of this, so its size says little.</param>
internal sealed record EnvelopeKind(string Prefix, byte Version, string Label, int MaxText, int MaxPlain, int PadTo = 0);

/// <summary>What <see cref="SealedEnvelope.Open"/> found: the sender and the bytes; or nothing, and whether the sender is just someone not added.</summary>
internal readonly record struct EnvelopeResult(InboxAddress? From, byte[]? Plain, bool IsUnknownSender);

/// <summary>
/// Nixie 1.21: bytes sealed for one recipient, as the relay holds them. Layout (then base64url after the prefix): version, the sender's key (32), a
/// one-use X25519 key (32), the nonce (12), the AES-GCM tag (16), the ciphertext (Brotli), and an Ed25519 signature (64) by the sender over
/// everything before it plus the recipient's key, so a copied value can't be sent on to someone else. The AES key comes from HKDF of the X25519
/// secret (the recipient's key converted from their Ed25519 one), salted with both public halves.
/// </summary>
internal static class SealedEnvelope
{
	private const int HeaderSize = 1 + 32 + 32;
	private const int NonceSize = 12;
	private const int TagSize = 16;
	private const int SignatureSize = 64;

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	public static string Seal(EnvelopeKind kind, byte[] data, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null)
	{
		var plain = Pad(Brotli(data), kind.PadTo);
		var ephemeral = new X25519PrivateKeyParameters(RandomNumberGenerator.GetBytes(32));
		var ephPub = ephemeral.GeneratePublicKey().GetEncoded();
		var key = Derive(kind, ephemeral, InboxKeys.ToX25519Public(to.PublicKey) ?? throw new ArgumentException("not a key", nameof(to)), ephPub, to.PublicKey);
		byte[] header = [kind.Version, .. claimedSender ?? from.Me.PublicKey, .. ephPub];
		var nonce = RandomNumberGenerator.GetBytes(NonceSize);
		var cipher = new byte[plain.Length];
		var tag = new byte[TagSize];
		using (var gcm = new AesGcm(key, TagSize))
		{
			byte[] aad = [.. header, .. to.PublicKey];
			gcm.Encrypt(nonce, plain, cipher, tag, aad);
		}

		byte[] body = [.. header, .. nonce, .. tag, .. cipher];
		var signature = from.Sign([.. body, .. to.PublicKey]);
		return kind.Prefix + Base64Url.Encode([.. body, .. signature]);
	}

	/// <summary>Opens one value for <paramref name="me"/>, only from one of <paramref name="knownSenders"/> (the relay can't tell who is one). Never throws on bad input.</summary>
	public static EnvelopeResult Open(EnvelopeKind kind, string? text, InboxIdentity me, IEnumerable<InboxAddress> knownSenders)
	{
		if (string.IsNullOrEmpty(text) || text.Length > kind.MaxText || !text.StartsWith(kind.Prefix, StringComparison.Ordinal))
		{
			return default;
		}

		var all = Base64Url.TryDecode(text[kind.Prefix.Length..]);
		if (all is null || all.Length < HeaderSize + NonceSize + TagSize + SignatureSize || all[0] != kind.Version)
		{
			return default;
		}

		var body = all[..^SignatureSize];
		var sender = all[1..33];
		var friend = knownSenders.FirstOrDefault(s => s.PublicKey.AsSpan().SequenceEqual(sender));
		if (friend is null)
		{
			return new EnvelopeResult(null, null, true);
		}

		if (!InboxKeys.Verify(friend.PublicKey, [.. body, .. me.Me.PublicKey], all[^SignatureSize..]))
		{
			return default;
		}

		try
		{
			var ephPub = all[33..HeaderSize];
			var key = Derive(kind, new X25519PrivateKeyParameters(me.X25519Private()), ephPub, ephPub, me.Me.PublicKey);
			var cipher = body[(HeaderSize + NonceSize + TagSize)..];
			var plain = new byte[cipher.Length];
			using (var gcm = new AesGcm(key, TagSize))
			{
				byte[] aad = [.. body[..HeaderSize], .. me.Me.PublicKey];
				gcm.Decrypt(body.AsSpan(HeaderSize, NonceSize), cipher, body.AsSpan(HeaderSize + NonceSize, TagSize), plain, aad);
			}

			return Unpad(plain, kind.PadTo) is { } packed && Unbrotli(packed, kind.MaxPlain) is { } data ? new EnvelopeResult(friend, data, false) : default;
		}
		catch (Exception ex) when (ex is CryptographicException or ArgumentException or InvalidDataException or InvalidOperationException)
		{
			return default;
		}
	}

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
