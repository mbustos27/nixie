using System.Text.Json;

namespace FluentFin.Core.Social;

/// <summary>One received pack in the inbox. Kept on this PC only.</summary>
public sealed record InboxItem(string PackId, string FromId, DateTimeOffset ReceivedAt, SuggestionPack Pack, bool Seen = false, bool Dismissed = false)
{
	/// <summary>1.21 (friend inbox): who sent it, for a friend who isn't in this store's own list; null for a pasted one.</summary>
	public string? FromName { get; init; }
}

/// <summary>1.23: what <see cref="SocialStore.RemoveFriend"/> took out, held in memory until the Undo is gone: the friend's code (null for a friend of the inbox) and what they had sent.</summary>
public sealed record RemovedFriend(string? Code, IReadOnlyList<InboxItem> Sent);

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
	private Data? _loaded;
	private bool _fileWasDamaged;
	private bool _fileUnread;
	private string? _identityNotice;

	private Data D => _loaded ??= Read();

	/// <summary>
	/// A file that can't be read is kept (copied beside itself as <c>.damaged-...</c>) and the store starts empty, instead of quietly
	/// replacing it: the person's key is in it.
	/// </summary>
	private Data Read()
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? new Data() : new Data();
		}
		catch (JsonException)
		{
			_fileWasDamaged = true;
			KeepACopy();
			return new Data();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// 1.20.1: a file something else holds (a backup, a virus scanner) is not a damaged one: it is never written over, so the
			// person's key and friends are back the next time Nixie starts
			_fileUnread = true;
			return new Data();
		}
	}

	private void KeepACopy()
	{
		try
		{
			File.Copy(path, $"{path}.damaged-{DateTime.UtcNow:yyyyMMddHHmmss}", true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	/// <summary>True when the last write to the file failed (a full disk, a locked file): what was just done holds until Nixie closes, then it is gone.</summary>
	public bool SaveFailed { get; private set; }

	/// <summary>Said once: this PC's friend code is not the one it had (the key couldn't be read back: a damaged file, or Windows no longer opens it). Null otherwise.</summary>
	public string? TakeIdentityNotice()
	{
		lock (_lock)
		{
			var notice = _identityNotice;
			_identityNotice = null;
			return notice;
		}
	}

	private void Save()
	{
		var data = D; // read first: whether the file could be read decides whether it may be written
		if (_fileUnread)
		{
			SaveFailed = true;
			return;
		}

		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			var temp = path + ".tmp";
			File.WriteAllText(temp, JsonSerializer.Serialize(data));
			File.Move(temp, path, true);
			SaveFailed = false;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			SaveFailed = true;
		}
	}

	/// <summary>This PC's person, made on first use with <paramref name="defaultName"/>.</summary>
	public SocialIdentity Identity(string defaultName)
	{
		lock (_lock)
		{
			if (D.MyKey is { } key && Base64Url.TryDecode(key) is { } raw && unprotect(raw) is { } plain
				&& SocialIdentity.Load(plain, D.MyName ?? defaultName) is { } mine)
			{
				return mine;
			}

			// a key that was there but can't be read back is a lost friend code: the old file is kept, and the person is told once
			if (D.MyKey is not null || _fileWasDamaged)
			{
				if (!_fileWasDamaged)
				{
					KeepACopy();
				}

				_identityNotice = "Your friend code changed. Send your friends the new one.";
			}
			else if (_fileUnread)
			{
				_identityNotice = "Nixie couldn't read your friends on this PC. Restart Nixie to get them and your friend code back.";
			}

			var created = SocialIdentity.Create(defaultName);
			D.MyName = created.Name;
			D.MyKey = Base64Url.Encode(protect(created.ExportPrivate()));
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
			D.MyName = clean;
			Save();
			return true;
		}
	}

	public IReadOnlyList<Friend> Friends()
	{
		lock (_lock)
		{
			return [.. D.Friends.Select(f => Friend.TryParse(f.Key)).OfType<Friend>()];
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
			D.Friends.RemoveAll(f => Friend.TryParse(f.Key)?.Id == friend.Id);
			if (D.Friends.Count >= MaxFriends)
			{
				return false;
			}

			D.Friends.Add(new FriendRow(friend.Name, friend.ToCode()));
			Save();
			return true;
		}
	}

	/// <summary>Removes a friend and what they sent. What it took out comes back, for an Undo (1.23).</summary>
	public RemovedFriend RemoveFriend(string friendId)
	{
		lock (_lock)
		{
			var removed = new RemovedFriend(D.Friends.FirstOrDefault(f => Friend.TryParse(f.Key)?.Id == friendId)?.Key, [.. D.Inbox.Where(i => i.FromId == friendId)]);
			D.Friends.RemoveAll(f => Friend.TryParse(f.Key)?.Id == friendId);
			D.Inbox.RemoveAll(i => i.FromId == friendId);
			Save();
			return removed;
		}
	}

	/// <summary>1.23: Undo of <see cref="RemoveFriend"/>: the friend and what they had sent are back, unless they are there again already.</summary>
	public void PutBack(RemovedFriend removed)
	{
		lock (_lock)
		{
			if (removed.Code is { } code && Friend.TryParse(code) is { } friend && D.Friends.Count < MaxFriends && !D.Friends.Any(f => Friend.TryParse(f.Key)?.Id == friend.Id))
			{
				D.Friends.Add(new FriendRow(friend.Name, code));
			}

			D.Inbox = [.. D.Inbox.Concat(removed.Sent.Where(s => !D.Inbox.Any(i => i.PackId == s.PackId))).OrderByDescending(i => i.ReceivedAt).Take(MaxInbox)];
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
			var content = ContentKey(result.Pack!);
			var had = D.Inbox.FindIndex(i => i.FromId == result.From!.Id && (i.PackId == result.Pack!.Id || ContentKey(i.Pack) == content));
			if (had >= 0 && !D.Inbox[had].Dismissed)
			{
				return result with { Duplicate = true }; // the same pack again, or the same titles from the same friend: nothing is added
			}

			if (had >= 0)
			{
				D.Inbox.RemoveAt(had); // 1.20.1: dismissed before, and pasted again: it is wanted now
			}

			D.Inbox.Add(new InboxItem(result.Pack!.Id, result.From!.Id, now, result.Pack));
			D.Inbox = [.. D.Inbox.OrderByDescending(i => i.ReceivedAt).Take(MaxInbox)];
			Save();
		}

		return result;
	}

	/// <summary>1.21 (friend inbox): raised on any thread when <see cref="Deliver"/> kept something: Home's row and the Friends page follow.</summary>
	public event Action? Delivered;

	/// <summary>
	/// 1.21 (friend inbox): keeps a pack that came through the inbox (opened and checked there). False when these titles from this friend are here already,
	/// dismissed ones too: a friend can't push back what was put away.
	/// </summary>
	/// <exception cref="IOException">It couldn't be written, and nothing was kept: the relay still has it.</exception>
	public bool Deliver(string fromId, string fromName, SuggestionPack pack, DateTimeOffset now)
	{
		lock (_lock)
		{
			var content = ContentKey(pack);
			if (D.Inbox.Any(i => i.FromId == fromId && (i.PackId == pack.Id || ContentKey(i.Pack) == content)))
			{
				return false;
			}

			var before = D.Inbox;
			D.Inbox = [.. before.Append(new InboxItem(pack.Id, fromId, now, pack) { FromName = fromName }).OrderByDescending(i => i.ReceivedAt).Take(MaxInbox)];
			Save();
			if (SaveFailed)
			{
				D.Inbox = before;
				throw new IOException("the suggestion couldn't be saved");
			}
		}

		Delivered?.Invoke();
		return true;
	}

	/// <summary>What a pack holds, whatever its id or order: the same titles, so a repeat with a new id is still a repeat.</summary>
	private static string ContentKey(SuggestionPack pack) =>
		string.Join('|', pack.Titles.Select(t => $"{t.Kind}:{t.Tmdb}:{t.Imdb}:{t.Tvdb}").Order(StringComparer.Ordinal));

	public IReadOnlyList<InboxItem> Inbox(bool includeDismissed = false)
	{
		lock (_lock)
		{
			return [.. D.Inbox.Where(i => includeDismissed || !i.Dismissed).OrderByDescending(i => i.ReceivedAt)];
		}
	}

	public int NewCount()
	{
		lock (_lock)
		{
			return D.Inbox.Count(i => !i.Seen && !i.Dismissed);
		}
	}

	public void MarkAllSeen() => Change(i => i with { Seen = true }, _ => true);

	public void Dismiss(string packId) => Change(i => i with { Dismissed = true }, i => i.PackId == packId);

	public void Undismiss(string packId) => Change(i => i with { Dismissed = false }, i => i.PackId == packId);

	private void Change(Func<InboxItem, InboxItem> change, Func<InboxItem, bool> where)
	{
		lock (_lock)
		{
			D.Inbox = [.. D.Inbox.Select(i => where(i) ? change(i) : i)];
			Save();
		}
	}
}
