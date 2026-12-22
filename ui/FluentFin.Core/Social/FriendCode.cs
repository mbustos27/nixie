using System.Security.Cryptography;
using System.Text;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social): who a friend is, with no server and no account. A person's friend code is their name and the PUBLIC half of a
/// key pair made on their PC ("NXF1-" and base64url). Their suggestion packs are signed with the private half, which never leaves
/// the PC, so a pack says who it is from and can't be changed on the way. No token, password or server id is in a code.
/// </summary>
public sealed record Friend(string Name, byte[] PublicKey)
{
	public const string Prefix = "NXF1-";
	public const int MaxName = 32;

	/// <summary>A stable id from the key (128 bits as 32 hex characters), what packs and the store use: it picks which key verifies a pack, so it is not short.</summary>
	public string Id => Convert.ToHexString(SHA256.HashData(PublicKey), 0, 16).ToLowerInvariant();

	public string ToCode()
	{
		var name = Encoding.UTF8.GetBytes(CleanName(Name));
		var bytes = new byte[1 + name.Length + PublicKey.Length];
		bytes[0] = (byte)name.Length;
		name.CopyTo(bytes, 1);
		PublicKey.CopyTo(bytes, 1 + name.Length);
		return Prefix + Base64Url.Encode(bytes);
	}

	/// <summary>Reads a pasted code (spaces and line breaks tolerated); null when it isn't a whole, valid one.</summary>
	public static Friend? TryParse(string? code)
	{
		if (string.IsNullOrWhiteSpace(code))
		{
			return null;
		}

		var text = new string(code.Where(c => !char.IsWhiteSpace(c)).ToArray());
		if (!text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > 400)
		{
			return null;
		}

		var bytes = Base64Url.TryDecode(text[Prefix.Length..]);
		if (bytes is null || bytes.Length < 2)
		{
			return null;
		}

		var nameLength = bytes[0];
		if (nameLength == 0 || nameLength > MaxName * 4 || bytes.Length != 1 + nameLength + 64)
		{
			return null;
		}

		string name;
		try
		{
			name = new UTF8Encoding(false, true).GetString(bytes, 1, nameLength);
		}
		catch (ArgumentException)
		{
			return null;
		}

		var key = bytes[(1 + nameLength)..];
		return CleanName(name).Length == 0 || !SocialKeys.IsValidPublicKey(key) ? null : new Friend(CleanName(name), key);
	}

	/// <summary>A name with no control or invisible formatting characters (bidi overrides, zero-width), trimmed and cut to <see cref="MaxName"/> whole characters.</summary>
	public static string CleanName(string? name) => Cut(Strip(name), MaxName);

	/// <summary>Text without control characters, format characters (U+202E and the other bidi marks, zero-width joiners and spaces, tags) and line or paragraph separators, trimmed.</summary>
	public static string Strip(string? text)
	{
		var clean = new StringBuilder();
		foreach (var rune in (text ?? "").EnumerateRunes())
		{
			if (!Rune.IsControl(rune) && Rune.GetUnicodeCategory(rune) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator
				or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.OtherNotAssigned or System.Globalization.UnicodeCategory.PrivateUse))
			{
				clean.Append(rune.ToString());
			}
		}

		return clean.ToString().Trim();
	}

	/// <summary>At most <paramref name="max"/> UTF-16 units, never inside a surrogate pair or a letter with its accents.</summary>
	public static string Cut(string text, int max)
	{
		if (text.Length <= max)
		{
			return text;
		}

		var end = 0;
		var elements = System.Globalization.StringInfo.GetTextElementEnumerator(text);
		while (elements.MoveNext())
		{
			var next = elements.ElementIndex + ((string)elements.Current).Length;
			if (next > max)
			{
				break;
			}

			end = next;
		}

		return text[..end].TrimEnd();
	}
}

/// <summary>This PC's person: a name and a P-256 key pair. The private half is kept by the caller (the store protects it).</summary>
public sealed class SocialIdentity : IDisposable
{
	private readonly ECDsa _key;

	private SocialIdentity(ECDsa key, string name)
	{
		_key = key;
		Name = Friend.CleanName(name);
	}

	public string Name { get; }

	public Friend Me => new(Name, SocialKeys.PublicOf(_key));

	public static SocialIdentity Create(string name) => new(ECDsa.Create(ECCurve.NamedCurves.nistP256), name);

	public static SocialIdentity? Load(byte[] pkcs8, string name)
	{
		try
		{
			var key = ECDsa.Create();
			key.ImportPkcs8PrivateKey(pkcs8, out _);
			return new SocialIdentity(key, name);
		}
		catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
		{
			return null;
		}
	}

	public byte[] ExportPrivate() => _key.ExportPkcs8PrivateKey();

	public byte[] Sign(byte[] data) => _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

	public void Dispose() => _key.Dispose();
}

internal static class SocialKeys
{
	/// <summary>X then Y, 32 bytes each.</summary>
	public static byte[] PublicOf(ECDsa key)
	{
		var p = key.ExportParameters(false);
		return [.. p.Q.X!, .. p.Q.Y!];
	}

	public static bool IsValidPublicKey(byte[] xy)
	{
		if (xy.Length != 64)
		{
			return false;
		}

		try
		{
			using var key = Import(xy);
			return true;
		}
		catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
		{
			return false;
		}
	}

	public static ECDsa Import(byte[] xy) => ECDsa.Create(new ECParameters
	{
		Curve = ECCurve.NamedCurves.nistP256,
		Q = new ECPoint { X = xy[..32], Y = xy[32..] },
	});

	public static bool Verify(byte[] publicKey, byte[] data, byte[] signature)
	{
		try
		{
			using var key = Import(publicKey);
			return key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
		}
		catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
		{
			return false;
		}
	}
}

/// <summary>Nixie 1.21.1: a code or link as it was pasted: a chat or an email breaks a long one into lines, and no code holds a space.</summary>
public static class PastedCode
{
	public static string Join(string? text) => new([.. (text ?? "").Where(c => !char.IsWhiteSpace(c))]);
}

internal static class Base64Url
{
	public static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

	public static byte[]? TryDecode(string text)
	{
		var s = text.Replace('-', '+').Replace('_', '/');
		s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
		try
		{
			return Convert.FromBase64String(s);
		}
		catch (FormatException)
		{
			return null;
		}
	}
}
