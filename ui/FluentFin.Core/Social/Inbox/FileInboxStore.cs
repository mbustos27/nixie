using System.Text.Json;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): <see cref="IInboxStore"/> as one file on this PC (<c>inbox.json</c>). The seed goes through
/// <c>protect</c>/<c>unprotect</c> (DPAPI in the app, plain in tests); names and public keys are as they are. A file that can't be read
/// is never written over or deleted, because friends hold its address: it is moved aside, for the good copy or for a new key the user asked for.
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

	/// <summary>The one before the last write (1.21.1): used when the file itself is damaged.</summary>
	private readonly string _before = path + ".bak";

	public InboxLoad Load()
	{
		try
		{
			if (Read(path) is { } kept)
			{
				return kept;
			}

			if (Read(_before) is not { Saved: not null } good)
			{
				return new InboxLoad(null, File.Exists(path) || File.Exists(_before));
			}

			if (File.Exists(path))
			{
				File.Move(path, Aside(path));
			}

			File.Copy(_before, path, true);
			return good;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new InboxLoad(null, Busy: true); // in use or not allowed: it may be whole, so nothing takes its place
		}
	}

	/// <summary>What the file holds; null when it isn't there, is damaged, or Windows won't open its key.</summary>
	private InboxLoad? Read(string file)
	{
		if (!File.Exists(file))
		{
			return null;
		}

		try
		{
			var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(file));
			return data is { Seed: { } kept, Name: { } name } && Base64Url.TryDecode(kept) is { } raw && unprotect(raw) is { Length: 32 } seed
				? new InboxLoad(new InboxSaved(seed, name, data.Seen ?? [], [.. (data.Contacts ?? []).Where(c => c is { Name: not null, PublicKey.Length: 32 })]))
				: null;
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException or System.Security.Cryptography.CryptographicException)
		{
			return null;
		}
	}

	public bool Save(InboxSaved saved)
	{
		var temp = path + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			var data = new Data(Base64Url.Encode(protect(saved.Seed)), saved.Name, new Dictionary<string, DateTimeOffset>(saved.Seen), [.. saved.Contacts]);
			using (var file = File.Create(temp))
			{
				JsonSerializer.Serialize(file, data);
				file.Flush(true); // on the disk before it takes the old one's place: a power cut leaves one or the other
			}

			if (File.Exists(path))
			{
				File.Copy(path, _before, true);
			}

			File.Move(temp, path, true);
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
		{
			return false;
		}
	}

	public bool SetAside()
	{
		try
		{
			foreach (var file in new[] { path, _before }.Where(File.Exists))
			{
				File.Move(file, Aside(file));
			}

			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private static string Aside(string file) => $"{file}.unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}";
}
