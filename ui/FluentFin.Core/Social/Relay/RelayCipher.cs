using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FluentFin.Core.Social.Relay;

/// <summary>
/// Nixie 1.21 (Watch together through the relay): the frames. A hello ("H.") is sealed with a key made from the invite's secret and carries a fresh nonce and
/// the sender's name; every frame after it ("S.counter.") with a key per direction from the secret and both nonces, and a counter that must rise. The relay
/// has no key, so it can read, change and replay nothing. One of these per hello: <see cref="Restart"/> begins again when a friend comes back.
/// </summary>
internal sealed class RelayCipher(byte[] secret, bool host)
{
	private const int NonceSize = 12;
	private const int TagSize = 16;

	private byte[]? _mine;
	private byte[]? _theirs;
	private byte[]? _sendKey;
	private byte[]? _receiveKey;
	private long _sent;
	private long _received;

	public bool IsReady => _sendKey is not null;

	/// <summary>Drops the keys and gives the hello to send.</summary>
	public string Restart(string name)
	{
		(_mine, _theirs, _sendKey, _receiveKey, _sent, _received) = (RandomNumberGenerator.GetBytes(16), null, null, null, 0, 0);
		var plain = JsonSerializer.SerializeToUtf8Bytes(new Hello(Convert.ToBase64String(_mine), Friend.CleanName(name)));
		var nonce = RandomNumberGenerator.GetBytes(NonceSize);
		return "H." + Base64Url.Encode([.. nonce, .. Encrypt(HelloKey(host), nonce, plain)]);
	}

	/// <summary>The friend's hello: their name, and the keys are made. Null when it isn't one made with this secret, or one was already taken.</summary>
	public string? TakeHello(string frame)
	{
		if (_mine is null || _theirs is not null || !frame.StartsWith("H.", StringComparison.Ordinal) || Base64Url.TryDecode(frame[2..]) is not { Length: > NonceSize + TagSize } bytes
			|| Decrypt(HelloKey(!host), bytes[..NonceSize], bytes[NonceSize..]) is not { } plain)
		{
			return null;
		}

		try
		{
			if (JsonSerializer.Deserialize<Hello>(plain) is not { N: { } n } hello || Convert.FromBase64String(n) is not { Length: 16 } nonce)
			{
				return null;
			}

			_theirs = nonce;
			byte[] both = host ? [.. _mine, .. nonce] : [.. nonce, .. _mine];
			_sendKey = Key(host ? "h2g" : "g2h", both);
			_receiveKey = Key(host ? "g2h" : "h2g", both);
			return Friend.CleanName(hello.Name) is { Length: > 0 } name ? name : "A friend";
		}
		catch (Exception ex) when (ex is JsonException or FormatException)
		{
			return null;
		}
	}

	public string? Seal(string json)
	{
		if (_sendKey is null)
		{
			return null;
		}

		var counter = ++_sent;
		return string.Create(CultureInfo.InvariantCulture, $"S.{counter}.{Base64Url.Encode(Encrypt(_sendKey, CounterNonce(counter), Encoding.UTF8.GetBytes(json)))}");
	}

	public string? Open(string frame)
	{
		var part = frame.Split('.');
		if (_receiveKey is null || part.Length != 3 || part[0] != "S" || !long.TryParse(part[1], NumberStyles.None, CultureInfo.InvariantCulture, out var counter) || counter <= _received
			|| Base64Url.TryDecode(part[2]) is not { Length: >= TagSize } bytes || Decrypt(_receiveKey, CounterNonce(counter), bytes) is not { } plain)
		{
			return null;
		}

		_received = counter;
		return Encoding.UTF8.GetString(plain);
	}

	private byte[] HelloKey(bool fromHost) => Key(fromHost ? "hello-host" : "hello-guest", []);

	private byte[] Key(string label, byte[] salt) => HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, Encoding.ASCII.GetBytes("nixie-relay-v1|" + label));

	private static byte[] CounterNonce(long counter)
	{
		var nonce = new byte[NonceSize];
		BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(NonceSize - 8), counter);
		return nonce;
	}

	private static byte[] Encrypt(byte[] key, byte[] nonce, byte[] plain)
	{
		var all = new byte[TagSize + plain.Length];
		using var gcm = new AesGcm(key, TagSize);
		gcm.Encrypt(nonce, plain, all.AsSpan(TagSize), all.AsSpan(0, TagSize));
		return all;
	}

	private static byte[]? Decrypt(byte[] key, byte[] nonce, byte[] all)
	{
		var plain = new byte[all.Length - TagSize];
		try
		{
			using var gcm = new AesGcm(key, TagSize);
			gcm.Decrypt(nonce, all.AsSpan(TagSize), all.AsSpan(0, TagSize), plain);
			return plain;
		}
		catch (CryptographicException)
		{
			return null;
		}
	}

	private sealed record Hello(string? N, string? Name);
}
