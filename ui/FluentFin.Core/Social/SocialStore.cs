using System.Text.Json;

namespace FluentFin.Core.Social;

/// <summary>One received pack in the inbox. Kept on this PC only.</summary>
public sealed record InboxItem(string PackId, string FromId, DateTimeOffset ReceivedAt, SuggestionPack Pack, bool Seen = false, bool Dismissed = false);

/// <summary>
/// Nixie 1.19 (social): friends, the inbox of packs and dismissals, in one small file on this PC (never sent anywhere). The person's
/// key is stored through <c>protect</c>/<c>unprotect</c> (DPAPI in the app, plain in tests). Never throws on a damaged file: it starts empty.
/// </summary>
public sealed class SocialStore(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]?> unprotect)
{
	/// <summary>The app's store: <c>social.json</c> in its data folder, the key protected for this Windows user (DPAPI).</summary>
	[System.Runtime.Versioning.SupportedOSPlatform("windows")]
	public static SocialStore ForApp(string folder) => new(Path.Combine(folder, "social.json"),
		b => System.Security.Cryptography.ProtectedData.Protect(b, null, System.Security.Cryptography.DataProtectionScope.CurrentUser),
		b =>
		{
			try
			{
				return System.Security.Cryptography.ProtectedData.Unprotect(b, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
			}
			catch (System.Security.Cryptography.CryptographicException)
			{
				return null;
			}
		});

	public const int MaxInbox = 200;
	public const int MaxFriends = 100;

	private sealed class Data
	{
		public string? MyName { get; set; }
		public string? MyKey { get; set; }
		public List<FriendRow> Friends { get; set; } = [];
		public List<InboxItem> Inbox { get; set; } = [];
	}

	private sealed record FriendRow(string Name, string Key);

	private readonly Lock _lock = new();
	private Data _data = Read(path);

	private static Data Read(string path)
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? new Data() : new Data();
		}
		catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
		{
			return new Data();
		}
	}

	private void Save()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		var temp = path + ".tmp";
		File.WriteAllText(temp, JsonSerializer.Serialize(_data));
		File.Move(temp, path, true);
	}

	/// <summary>This PC's person, made on first use with <paramref name="defaultName"/>.</summary>
	public SocialIdentity Identity(string defaultName)
	{
		lock (_lock)
		{
			if (_data.MyKey is { } key && Base64Url.TryDecode(key) is { } raw && unprotect(raw) is { } plain
				&& SocialIdentity.Load(plain, _data.MyName ?? defaultName) is { } mine)
			{
				return mine;
			}

			var created = SocialIdentity.Create(defaultName);
			_data.MyName = created.Name;
			_data.MyKey = Base64Url.Encode(protect(created.ExportPrivate()));
			Save();
			return created;
		}
	}

	/// <summary>Renames this PC's person (the friend code changes with it; the key, and so the id, stays). Empty names are refused.</summary>
	public bool SetMyName(string? name)
	{
		var clean = Friend.CleanName(name);
		if (clean.Length == 0)
		{
			return false;
		}

		lock (_lock)
		{
			_data.MyName = clean;
			Save();
			return true;
		}
	}

	public IReadOnlyList<Friend> Friends()
	{
		lock (_lock)
		{
			return [.. _data.Friends.Select(f => Friend.TryParse(f.Key)).OfType<Friend>()];
		}
	}

	/// <summary>Adds a friend from a pasted code. False for a bad code, for yourself, or past the limit; a known friend is renamed (the key is the person).</summary>
	public bool AddFriend(string? code, Friend? me = null)
	{
		var friend = Friend.TryParse(code);
		if (friend is null || (me is not null && friend.Id == me.Id))
		{
			return false;
		}

		lock (_lock)
		{
			_data.Friends.RemoveAll(f => Friend.TryParse(f.Key)?.Id == friend.Id);
			if (_data.Friends.Count >= MaxFriends)
			{
				return false;
			}

			_data.Friends.Add(new FriendRow(friend.Name, friend.ToCode()));
			Save();
			return true;
		}
	}

	/// <summary>Removes a friend and what they sent.</summary>
	public void RemoveFriend(string friendId)
	{
		lock (_lock)
		{
			_data.Friends.RemoveAll(f => Friend.TryParse(f.Key)?.Id == friendId);
			_data.Inbox.RemoveAll(i => i.FromId == friendId);
			Save();
		}
	}

	/// <summary>Reads a pasted pack into the inbox. The same pack twice adds nothing.</summary>
	public PackReadResult Receive(string? text, DateTimeOffset now)
	{
		var result = SuggestionPack.Decode(text, Friends());
		if (!result.IsOk)
		{
			return result;
		}

		lock (_lock)
		{
			if (!_data.Inbox.Any(i => i.PackId == result.Pack!.Id))
			{
				_data.Inbox.Add(new InboxItem(result.Pack!.Id, result.From!.Id, now, result.Pack));
				_data.Inbox = [.. _data.Inbox.OrderByDescending(i => i.ReceivedAt).Take(MaxInbox)];
				Save();
			}
		}

		return result;
	}

	public IReadOnlyList<InboxItem> Inbox(bool includeDismissed = false)
	{
		lock (_lock)
		{
			return [.. _data.Inbox.Where(i => includeDismissed || !i.Dismissed).OrderByDescending(i => i.ReceivedAt)];
		}
	}

	public int NewCount()
	{
		lock (_lock)
		{
			return _data.Inbox.Count(i => !i.Seen && !i.Dismissed);
		}
	}

	public void MarkAllSeen() => Change(i => i with { Seen = true }, _ => true);

	public void Dismiss(string packId) => Change(i => i with { Dismissed = true }, i => i.PackId == packId);

	public void Undismiss(string packId) => Change(i => i with { Dismissed = false }, i => i.PackId == packId);

	private void Change(Func<InboxItem, InboxItem> change, Func<InboxItem, bool> where)
	{
		lock (_lock)
		{
			_data.Inbox = [.. _data.Inbox.Select(i => where(i) ? change(i) : i)];
			Save();
		}
	}
}
