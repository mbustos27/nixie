using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): a suggestion pack sealed for one recipient, as the relay holds it. The relay sees only this text.
/// Layout (bytes, then base64url after "NXS1."): the kind, a one-use X25519 key (32), the nonce (12), the AES-GCM tag (16) and the
/// ciphertext: the sender's key (32), their Ed25519 signature (64), when it was sealed (8, Unix ms) and the Brotli-packed content. The
/// sender is inside, so a row on the relay doesn't say who wrote it. The signature covers the kind, the one-use key, the recipient's key,
/// the time and the content, so nobody can send a copy on to someone else or make it look new. The AES key comes from HKDF of the X25519 secret
/// (recipient's key converted from their Ed25519 one), salted with both public halves. At most <see cref="MaxText"/> characters, the
/// relay's 16 KB; <see cref="Seal"/> drops titles from the end until it fits. The first byte says what is inside: 1 a suggestion pack,
/// 2 a watch code (an invite, or the answer to a direct one), so a friend gets it without copying and pasting,
/// 3 a <see cref="FriendHello"/>.
/// </summary>
public static class SealedPack
{
	public const string Prefix = "NXS1.";
	public const int MaxText = 16 * 1024;
	private const int MaxPacked = 48 * 1024;
	private const int MaxId = 64; // a pack's own id is stored on this PC: 32 characters as Nixie makes them
	private const int Head = 1 + 32;
	private const int Inner = 32 + 64;
	private static readonly byte[] SignedAs = Encoding.ASCII.GetBytes("nixie-inbox-pack-v1\n"); // never the start of a relay request, signed with the same key
	internal const byte KindPack = 1;
	private const byte KindWatch = 2;
	internal const byte KindHello = 3;
	private static readonly byte[] Info = Encoding.ASCII.GetBytes("nixie-inbox-v1");

	/// <summary>The sealed text for <paramref name="to"/>, with as many of the pack's titles as fit; null when not even the note fits, or the key is no key.</summary>
	/// <param name="at">When it is sealed: now, unless a test says otherwise.</param>
	public static string? Seal(SuggestionPack pack, InboxIdentity from, InboxAddress to, DateTimeOffset? at = null)
	{
		ArgumentNullException.ThrowIfNull(pack);
		if (!InboxKeys.IsPoint(to.PublicKey))
		{
			return null;
		}

		var titles = pack.Titles.ToList();
		while (true)
		{
			var text = SealAll(pack with { Titles = titles }, from, to, at: at);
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

	/// <summary>A watch code sealed for <paramref name="to"/>: an invite (<c>NXW1-</c>) or an answer (<c>NXA1-</c>), as its own ToCode wrote it; null for anything else.</summary>
	public static string? SealWatch(string code, InboxIdentity from, InboxAddress to, DateTimeOffset? at = null) =>
		IsWatchCode(code) && InboxKeys.IsPoint(to.PublicKey) ? SealBytes(KindWatch, Encoding.ASCII.GetBytes(code), from, to, null, at) : null;

	private static bool IsWatchCode(string? code) =>
		code is { Length: <= WatchInvite.MaxCode } && (code.StartsWith(WatchInvite.Prefix, StringComparison.Ordinal) || code.StartsWith(Punch.PunchAnswer.Prefix, StringComparison.Ordinal))
		&& code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	internal static string SealAll(SuggestionPack pack, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null, DateTimeOffset? at = null) =>
		SealBytes(KindPack, JsonSerializer.SerializeToUtf8Bytes(pack, SuggestionPack.Options), from, to, claimedSender, at);

	internal static string SealBytes(byte kind, byte[] content, InboxIdentity from, InboxAddress to, byte[]? claimedSender, DateTimeOffset? at)
	{
		byte[] plain = [.. new byte[8], .. Brotli(content)];
		BinaryPrimitives.WriteInt64BigEndian(plain, (at ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds());
		var ephemeral = new X25519PrivateKeyParameters(RandomNumberGenerator.GetBytes(32));
		var ephPub = ephemeral.GeneratePublicKey().GetEncoded();
		var key = Derive(ephemeral, InboxKeys.ToX25519Public(to.PublicKey) ?? throw new ArgumentException("not a key", nameof(to)), ephPub, to.PublicKey);
		var nonce = RandomNumberGenerator.GetBytes(12);
		byte[] header = [kind, .. ephPub];
		plain = [.. claimedSender ?? from.Me.PublicKey, .. from.Sign(Signed(kind, ephPub, to.PublicKey, plain)), .. plain];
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
		if (Unseal(text, me) is not { Kind: KindPack or KindWatch } sealing)
		{
			return OpenResult.Bad;
		}

		var friend = knownSenders.FirstOrDefault(s => s.PublicKey.AsSpan().SequenceEqual(sealing.Sender));
		if (friend is null)
		{
			return OpenResult.Unknown;
		}

		try
		{
			var (json, stamp) = (sealing.Content, sealing.Stamp);
			if (sealing.Kind == KindWatch)
			{
				var code = json is null ? null : Encoding.ASCII.GetString(json);
				return IsWatchCode(code) ? new OpenResult(friend, null, false, code) { Stamp = stamp } : OpenResult.Bad;
			}

			var pack = json is null ? null : JsonSerializer.Deserialize<SuggestionPack>(json, SuggestionPack.Options);
			if (pack is null || pack.Titles is null || pack.Id is not { Length: > 0 and <= MaxId } || pack.Version > SuggestionPack.CurrentVersion)
			{
				return OpenResult.Bad;
			}

			return new OpenResult(friend, SuggestionPack.Cleaned(pack), false) { Stamp = stamp };
		}
		catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
		{
			return OpenResult.Bad;
		}
	}

	/// <summary>
	/// Decrypts what was sealed to <paramref name="me"/> and checks that the sender named inside signed it; null otherwise. It doesn't say whether
	/// that sender is anyone the user knows. Never throws.
	/// </summary>
	internal static Unsealed? Unseal(string? text, InboxIdentity me)
	{
		if (string.IsNullOrEmpty(text) || text.Length > MaxText || !text.StartsWith(Prefix, StringComparison.Ordinal))
		{
			return null;
		}

		var all = Base64Url.TryDecode(text[Prefix.Length..]);
		if (all is null || all.Length < Head + 12 + 16 + Inner + 8)
		{
			return null;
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

			var sender = plain[..32];
			var content = plain[Inner..];
			if (!InboxKeys.Verify(sender, Signed(all[0], ephPub, me.Me.PublicKey, content), plain[32..Inner]))
			{
				return null;
			}

			// signed, so the relay can change neither: one name for each sealing, and when it was
			var stamp = new SealStamp(Convert.ToHexStringLower(SHA256.HashData([.. sender, .. ephPub])), DateTimeOffset.FromUnixTimeMilliseconds(BinaryPrimitives.ReadInt64BigEndian(content)));
			return new Unsealed(all[0], sender, stamp, Unbrotli(content[8..]));
		}
		catch (Exception ex) when (ex is CryptographicException or ArgumentException or InvalidDataException or InvalidOperationException)
		{
			return null;
		}
	}

	private static byte[] Signed(byte kind, byte[] ephPub, byte[] recipientEd, byte[] content) => [.. SignedAs, kind, .. ephPub, .. recipientEd, .. content];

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

/// <summary>What was inside a sealed text: its kind, the key that signed it, and the content (null when it doesn't unpack).</summary>
internal sealed record Unsealed(byte Kind, byte[] Sender, SealStamp Stamp, byte[]? Content);

/// <summary>Which sealing a pack is and when it was made, both signed by the sender: how <see cref="InboxSeen"/> knows one that comes again.</summary>
public sealed record SealStamp(string Id, DateTimeOffset At);

/// <summary>What <see cref="SealedPack.Open"/> found: the sender and the pack or the watch code, or why not.</summary>
public sealed record OpenResult(InboxAddress? From, SuggestionPack? Pack, bool IsUnknownSender, string? WatchCode = null)
{
	public SealStamp? Stamp { get; init; }

	public bool IsOk => Pack is not null || WatchCode is not null;

	public static OpenResult Bad { get; } = new(null, null, false);

	/// <summary>A sender the user hasn't added: dropped, so a stranger who knows a box name can't put anything on Home.</summary>
	public static OpenResult Unknown { get; } = new(null, null, true);
}
