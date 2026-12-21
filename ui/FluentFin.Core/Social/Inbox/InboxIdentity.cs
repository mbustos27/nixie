using System.Numerics;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox, docs/FRIEND-INBOX.md): who an inbox box belongs to: a name and one Ed25519 public key (32 bytes). The key
/// signs requests to the relay Worker and, converted to X25519, seals packs to its owner, so one key is the whole address. The relay
/// names a box by <see cref="BoxHash"/>. Written "NXI1-" and base64url (name length, name, key), like a friend code but not the same one:
/// the friend code's P-256 key (1.19) can't sign for the relay, which verifies Ed25519.
/// </summary>
public sealed record InboxAddress(string Name, byte[] PublicKey)
{
	public const string Prefix = "NXI1-";

	/// <summary>The box's name on the relay: SHA-256 of the key as 64 lowercase hex characters (the Worker's <c>keyHash</c>).</summary>
	public string BoxHash => Convert.ToHexString(SHA256.HashData(PublicKey)).ToLowerInvariant();

	/// <summary>The friend id 1.19's store uses for the same person: 128 bits of the key's hash, as hex.</summary>
	public string Id => Convert.ToHexString(SHA256.HashData(PublicKey), 0, 16).ToLowerInvariant();

	/// <summary>
	/// The key in 16 letters and digits (80 bits of its hash), for two people to compare: a name is whatever its maker typed, this isn't. Without 0, 1, I
	/// and O, which look alike.
	/// </summary>
	public string Fingerprint => KeyFingerprint.Of(PublicKey);

	public string ToCode()
	{
		var name = System.Text.Encoding.UTF8.GetBytes(Friend.CleanName(Name));
		var bytes = new byte[1 + name.Length + 32];
		bytes[0] = (byte)name.Length;
		name.CopyTo(bytes, 1);
		PublicKey.CopyTo(bytes, 1 + name.Length);
		return Prefix + Base64Url.Encode(bytes);
	}

	/// <summary>A pasted address; null when it isn't a whole, valid one (never throws).</summary>
	public static InboxAddress? TryParse(string? code)
	{
		if (string.IsNullOrWhiteSpace(code))
		{
			return null;
		}

		var text = new string(code.Where(c => !char.IsWhiteSpace(c)).ToArray());
		if (!text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > 300)
		{
			return null;
		}

		var bytes = Base64Url.TryDecode(text[Prefix.Length..]);
		if (bytes is null || bytes.Length < 2 || bytes[0] == 0 || bytes[0] > Friend.MaxName * 4 || bytes.Length != 1 + bytes[0] + 32)
		{
			return null;
		}

		string name;
		try
		{
			name = new System.Text.UTF8Encoding(false, true).GetString(bytes, 1, bytes[0]);
		}
		catch (ArgumentException)
		{
			return null;
		}

		var key = bytes[(1 + bytes[0])..];
		var clean = Friend.CleanName(name);
		return clean.Length == 0 || !InboxKeys.IsPoint(key) ? null : new InboxAddress(clean, key);
	}
}

/// <summary>This PC's inbox key: a 32-byte Ed25519 seed (kept by the caller, protected like the friend key) and the address it makes.</summary>
public sealed class InboxIdentity
{
	private readonly byte[] _seed;

	private InboxIdentity(byte[] seed, string name)
	{
		_seed = seed;
		var pub = new Ed25519PrivateKeyParameters(seed).GeneratePublicKey().GetEncoded();
		Me = new InboxAddress(Friend.CleanName(name), pub);
	}

	public InboxAddress Me { get; }

	public static InboxIdentity Create(string name) => new(RandomNumberGenerator.GetBytes(32), name);

	/// <summary>From a kept seed; null when it isn't 32 bytes.</summary>
	public static InboxIdentity? Load(byte[] seed, string name) => seed is { Length: 32 } ? new InboxIdentity([.. seed], name) : null;

	public byte[] ExportSeed() => [.. _seed];

	public byte[] Sign(byte[] data)
	{
		var signer = new Ed25519Signer();
		signer.Init(true, new Ed25519PrivateKeyParameters(_seed));
		signer.BlockUpdate(data, 0, data.Length);
		return signer.GenerateSignature();
	}

	/// <summary>The X25519 private scalar for the Ed25519 seed: the first half of SHA-512 of the seed (the key's own clamped scalar).</summary>
	internal byte[] X25519Private() => SHA512.HashData(_seed)[..32];
}

internal static class KeyFingerprint
{
	private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

	/// <summary>"K7QF 2M9D XH4T PB6W". 80 bits, because making another key with the same one must stay out of reach.</summary>
	public static string Of(byte[] publicKey)
	{
		var bits = new BigInteger(SHA256.HashData((byte[])[.. "nixie-fingerprint-v1"u8, .. publicKey]).AsSpan(0, 10), isUnsigned: true, isBigEndian: true);
		var text = string.Concat(Enumerable.Range(0, 16).Select(i => Letters[(int)(bits >> (75 - 5 * i) & 31)]));
		return string.Join(' ', text.Chunk(4).Select(group => new string(group)));
	}
}

internal static class InboxKeys
{
	private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

	public static bool Verify(byte[] publicKey, byte[] data, byte[] signature)
	{
		try
		{
			var signer = new Ed25519Signer();
			signer.Init(false, new Ed25519PublicKeyParameters(publicKey));
			signer.BlockUpdate(data, 0, data.Length);
			return signer.VerifySignature(signature);
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Org.BouncyCastle.Crypto.CryptoException)
		{
			return false;
		}
	}

	/// <summary>
	/// True for 32 bytes that make an Ed25519 public key: a point of the prime-order group. The few small-order points are refused: anyone can
	/// sign as such a "key", and sealing to one has no secret.
	/// </summary>
	public static bool IsPoint(byte[] key)
	{
		if (key.Length != 32)
		{
			return false;
		}

		try
		{
			return Org.BouncyCastle.Math.EC.Rfc8032.Ed25519.ValidatePublicKeyFull(key, 0) && ToX25519Public(key) is not null;
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
		{
			return false;
		}
	}

	/// <summary>The Montgomery u of an Ed25519 public key: (1 + y) / (1 - y) mod p; null for y = 1 (the identity, no key).</summary>
	public static byte[]? ToX25519Public(byte[] ed)
	{
		var y = new BigInteger(ed, isUnsigned: true, isBigEndian: false) & ((BigInteger.One << 255) - 1);
		var den = ((BigInteger.One - y) % P + P) % P;
		if (den.IsZero)
		{
			return null;
		}

		var u = (BigInteger.One + y) % P * BigInteger.ModPow(den, P - 2, P) % P;
		var bytes = u.ToByteArray(isUnsigned: true, isBigEndian: false);
		var padded = new byte[32];
		bytes.CopyTo(padded, 0);
		return padded;
	}
}
