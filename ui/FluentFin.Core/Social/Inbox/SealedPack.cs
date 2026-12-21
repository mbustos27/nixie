using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): a suggestion pack sealed for one recipient, as the relay holds it. The relay sees only this text.
/// Layout (bytes, then base64url after "NXS1."): version 1, the sender's key (32), a one-use X25519 key (32), the nonce (12),
/// the AES-GCM tag (16), the ciphertext (a Brotli-packed pack), and an Ed25519 signature (64) by the sender over everything before it
/// plus the recipient's key, so a copied pack can't be sent on to someone else. The AES key comes from HKDF of the X25519 secret
/// (recipient's key converted from their Ed25519 one), salted with both public halves. At most <see cref="MaxText"/> characters, the
/// relay's 16 KB; <see cref="Seal"/> drops titles from the end until it fits. The first byte says what is inside: 1 a suggestion pack,
/// 2 a watch code (an invite, or the answer to a direct one), so a friend gets it without copying and pasting.
/// </summary>
public static class SealedPack
{
	public const string Prefix = "NXS1.";
	public const int MaxText = 16 * 1024;
	private const int MaxPacked = 48 * 1024;
	private const byte KindPack = 1;
	private const byte KindWatch = 2;
	private static readonly byte[] Info = Encoding.ASCII.GetBytes("nixie-inbox-v1");

	/// <summary>The sealed text for <paramref name="to"/>, with as many of the pack's titles as fit; null when not even the note fits.</summary>
	public static string? Seal(SuggestionPack pack, InboxIdentity from, InboxAddress to)
	{
		ArgumentNullException.ThrowIfNull(pack);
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

	/// <summary>A watch code sealed for <paramref name="to"/>: an invite (<c>NXW1-</c>) or an answer (<c>NXA1-</c>), as its own ToCode wrote it; null for anything else.</summary>
	public static string? SealWatch(string code, InboxIdentity from, InboxAddress to) =>
		IsWatchCode(code) ? SealBytes(KindWatch, Encoding.ASCII.GetBytes(code), from, to, null) : null;

	private static bool IsWatchCode(string? code) =>
		code is { Length: <= WatchInvite.MaxCode } && (code.StartsWith(WatchInvite.Prefix, StringComparison.Ordinal) || code.StartsWith(Punch.PunchAnswer.Prefix, StringComparison.Ordinal))
		&& code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	internal static string SealAll(SuggestionPack pack, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null) =>
		SealBytes(KindPack, JsonSerializer.SerializeToUtf8Bytes(pack, SuggestionPack.Options), from, to, claimedSender);

	private static string SealBytes(byte kind, byte[] content, InboxIdentity from, InboxAddress to, byte[]? claimedSender)
	{
		var plain = Brotli(content);
		var ephemeral = new X25519PrivateKeyParameters(RandomNumberGenerator.GetBytes(32));
		var ephPub = ephemeral.GeneratePublicKey().GetEncoded();
		var key = Derive(ephemeral, InboxKeys.ToX25519Public(to.PublicKey) ?? throw new ArgumentException("not a key", nameof(to)), ephPub, to.PublicKey);
		var nonce = RandomNumberGenerator.GetBytes(12);
		var header = Header(kind, claimedSender ?? from.Me.PublicKey, ephPub);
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
		var signature = from.Sign([.. body, .. to.PublicKey]);
		return Prefix + Base64Url.Encode([.. body, .. signature]);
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
		if (all is null || all.Length < 1 + 32 + 32 + 12 + 16 + 64 || all[0] is not (KindPack or KindWatch))
		{
			return OpenResult.Bad;
		}

		var body = all[..^64];
		var signature = all[^64..];
		var sender = all[1..33];
		var friend = knownSenders.FirstOrDefault(s => s.PublicKey.AsSpan().SequenceEqual(sender));
		if (friend is null)
		{
			return OpenResult.Unknown;
		}

		if (!InboxKeys.Verify(friend.PublicKey, [.. body, .. me.Me.PublicKey], signature))
		{
			return OpenResult.Bad;
		}

		try
		{
			var ephPub = all[33..65];
			var secretKey = Derive(new X25519PrivateKeyParameters(me.X25519Private()), ephPub, ephPub, me.Me.PublicKey);
			var nonce = all[65..77];
			var tag = all[77..93];
			var cipher = body[93..];
			var plain = new byte[cipher.Length];
			using (var gcm = new AesGcm(secretKey, 16))
			{
				byte[] aad = [.. body[..65], .. me.Me.PublicKey];
				gcm.Decrypt(nonce, cipher, tag, plain, aad);
			}

			var json = Unbrotli(plain);
			if (all[0] == KindWatch)
			{
				var code = json is null ? null : Encoding.ASCII.GetString(json);
				return IsWatchCode(code) ? new OpenResult(friend, null, false, code) : OpenResult.Bad;
			}

			var pack = json is null ? null : JsonSerializer.Deserialize<SuggestionPack>(json, SuggestionPack.Options);
			if (pack is null || pack.Titles is null || string.IsNullOrEmpty(pack.Id) || pack.Version > SuggestionPack.CurrentVersion)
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

	private static byte[] Header(byte kind, byte[] sender, byte[] ephPub) => [kind, .. sender, .. ephPub];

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

/// <summary>What <see cref="SealedPack.Open"/> found: the sender and the pack or the watch code, or why not.</summary>
public sealed record OpenResult(InboxAddress? From, SuggestionPack? Pack, bool IsUnknownSender, string? WatchCode = null)
{
	public bool IsOk => Pack is not null || WatchCode is not null;

	public static OpenResult Bad { get; } = new(null, null, false);

	/// <summary>A sender the user hasn't added: dropped, so a stranger who knows a box name can't put anything on Home.</summary>
	public static OpenResult Unknown { get; } = new(null, null, true);
}
