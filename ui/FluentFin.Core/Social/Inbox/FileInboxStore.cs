using System.Text.Json;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): <see cref="IInboxStore"/> as one file on this PC (<c>inbox.json</c>). The seed goes through
/// <c>protect</c>/<c>unprotect</c> (DPAPI in the app, plain in tests); names and public keys are as they are. A file that can't be read
/// is never written over: friends hold its address.
/// </summary>
public sealed class FileInboxStore(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]?> unprotect) : IInboxStore
{
	public const string FileName = "inbox.json";

	/// <summary>The app's store in its data folder, the seed protected for this Windows user (DPAPI).</summary>
	[System.Runtime.Versioning.SupportedOSPlatform("windows")]
	public static FileInboxStore ForApp(string folder) => new(Path.Combine(folder, FileName),
		b => System.Security.Cryptography.ProtectedData.Protect(b, null, System.Security.Cryptography.DataProtectionScope.CurrentUser),
		b => System.Security.Cryptography.ProtectedData.Unprotect(b, null, System.Security.Cryptography.DataProtectionScope.CurrentUser));

	private sealed record Data(string? Seed, string? Name, Dictionary<string, DateTimeOffset>? Seen, List<InboxContact>? Contacts);

	public InboxLoad Load()
	{
		try
		{
			if (!File.Exists(path))
			{
				return new InboxLoad(null);
			}

			var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(path));
			return data is { Seed: { } kept, Name: { } name } && Base64Url.TryDecode(kept) is { } raw && unprotect(raw) is { Length: 32 } seed
				? new InboxLoad(new InboxSaved(seed, name, data.Seen ?? [], [.. (data.Contacts ?? []).Where(c => c is { Name: not null, PublicKey.Length: 32 })]))
				: new InboxLoad(null, true);
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
		{
			return new InboxLoad(null, true);
		}
	}

	public bool Save(InboxSaved saved)
	{
		var temp = path + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			var data = new Data(Base64Url.Encode(protect(saved.Seed)), saved.Name, new Dictionary<string, DateTimeOffset>(saved.Seen), [.. saved.Contacts]);
			File.WriteAllText(temp, JsonSerializer.Serialize(data));
			File.Move(temp, path, true);
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
		{
			return false;
		}
	}
}
