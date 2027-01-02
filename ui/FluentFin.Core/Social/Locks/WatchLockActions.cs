using FluentFin.Core.Services;
using FluentFin.Core.Social.Inbox;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social.Locks;

/// <summary>Nixie 1.26 (Watch together lock): a title's menu line for it, and what a press on a menu, a title's page or the Friends page does.</summary>
public static class WatchLockActions
{
	private const string Ask = "ask:";

	/// <summary>Said when the title can't be read from the server.</summary>
	public const string CouldNotRead = "Nixie couldn't read this title from the server, so nobody was asked. Try again in a moment.";

	/// <summary>
	/// The line of a film's or a show's menu; null: none. With nothing asked yet it asks a friend, by name with one of them; else it says where the lock
	/// stands and opens to what can be done.
	/// </summary>
	public static ItemMenuEntry? MenuFor(BaseItemDto dto, WatchLocks? locks, FriendInbox? inbox, DateTimeOffset? at = null)
	{
		if (locks is null || dto.Type is not (BaseItemDto_Type.Movie or BaseItemDto_Type.Series) || dto.Id is null)
		{
			return null;
		}

		var now = at ?? DateTimeOffset.UtcNow;
		var title = TitleOf(dto);
		if (locks.Of(title, dto.Id) is { } entry)
		{
			return new(ItemMenuCommand.WatchLock, WatchLockText.MenuLine(entry), locks.LineOf(entry, now), [.. WatchLockText.Offers(entry, now).Select(o => new ItemMenuChoice(o.Verb, o.Text))]);
		}

		if ((title is null && !SharedIds.Unread(dto)) || inbox?.Recipients() is not { Count: > 0 } friends)
		{
			return null;
		}

		return new(ItemMenuCommand.WatchLock, WatchLockText.AskText(friends is [var one] ? one.Name : null), WatchLockText.AskDetail,
			friends.Count > 1 ? [.. friends.Select(f => new ItemMenuChoice(Ask + f.Id, f.Name))] : null);
	}

	/// <summary>The title by its shared ids, also for a card that came without them, when the library index has it.</summary>
	public static PackTitle? TitleOf(BaseItemDto dto) => FriendSuggest.TitleOf(dto) ?? (dto.Id is { } id ? WatchLockGate.App?.Indexed(id) : null);

	/// <summary>A press in the menu. <paramref name="choice"/>: the one picked of several; null: the line itself, with one friend to ask.</summary>
	public static async Task<string> RunAsync(BaseItemDto? dto, string? choice, WatchLocks? locks, FriendInbox? inbox, Func<Guid, Task<BaseItemDto?>> getItem)
	{
		if (dto is null || locks is null)
		{
			return WatchLocks.GoneText;
		}

		if (choice is not null && !choice.StartsWith(Ask, StringComparison.Ordinal))
		{
			return locks.Of(TitleOf(dto), dto.Id) is { } entry ? Do(locks, entry, choice, dto.Id) : WatchLocks.GoneText;
		}

		if (inbox?.Recipients().Where(f => choice is null || f.Id == choice[Ask.Length..]).ToList() is not [var friend, ..])
		{
			return WatchFlow.InboxOffText;
		}

		if (!await SharedIds.ReadAsync(dto, getItem))
		{
			return CouldNotRead;
		}

		return FriendSuggest.TitleOf(dto) is { } title ? locks.Ask(friend, title, dto.Id).Text : WatchLocks.NoIdsText;
	}

	/// <summary>Does one of <see cref="WatchLockText.Offers"/> and gives what to say.</summary>
	public static string Do(WatchLocks locks, LockEntry entry, string verb, Guid? item = null) => verb switch
	{
		WatchLockText.Yes => locks.Answer(entry, yes: true, item),
		WatchLockText.No => locks.Answer(entry, yes: false),
		WatchLockText.End => locks.AskToEnd(entry),
		WatchLockText.Keep => locks.KeepIt(entry),
		WatchLockText.Alone => locks.EndAlone(entry),
		_ => locks.TakeBack(entry),
	} is var answer ? answer.Text : "";
}

/// <summary>
/// What a friend said about a lock, as one line in the window. It waits while a film plays; then the newest word about each title is said, and several at once
/// are one line. The title is named only for who may read its name.
/// </summary>
public sealed class WatchLockNews : IDisposable
{
	private readonly WatchLocks _locks;
	private readonly Func<bool> _canSay;
	private readonly Func<bool> _mayName;
	private readonly Action<string> _say;
	private readonly Func<bool> _onFriends;
	private readonly Dictionary<string, (string Line, bool Asks)> _waits = [];

	/// <param name="onFriends">The Friends page is open: the question is on it already, so no line sends anybody there.</param>
	public WatchLockNews(WatchLocks locks, Func<bool> canSay, Func<bool> mayName, Action<string> say, Func<bool>? onFriends = null)
	{
		(_locks, _canSay, _mayName, _say, _onFriends) = (locks, canSay, mayName, say, onFriends ?? (() => false));
		locks.Heard += OnHeard;
	}

	private void OnHeard(LockEntry? before, LockEntry now)
	{
		if (!_locks.Concerns(now))
		{
			return; // another profile's
		}

		var name = _mayName() ? now.Title.Name : now.Title.Kind == PackTitle.Movie ? "a film" : "a show";
		var line = Line(before, now, name);
		lock (_waits)
		{
			if (line is null)
			{
				_waits.Remove(now.Id); // a question taken back before it was said
				return;
			}

			_waits[now.Id] = (line, now.State is LockState.Question or LockState.EndQuestion);
		}

		Look();
	}

	internal static string? Line(LockEntry? before, LockEntry now, string title) => now.State switch
	{
		LockState.Question => $"{now.FriendName} wants to watch {title} only together with you.",
		LockState.Locked when before is not { IsLocked: true } => $"{now.FriendName} said yes. You watch {title} together.",
		LockState.Locked when now.EndDeclined => $"{now.FriendName} wants to keep watching {title} together.",
		LockState.Declined when before?.State == LockState.Asked => $"{now.FriendName} said no to watching {title} only together.",
		LockState.EndQuestion => $"{now.FriendName} asks to end watching {title} only together.",
		LockState.Ended or LockState.Declined when before is { IsLocked: true } => $"You and {now.FriendName} can each watch {title} alone again.",
		_ => null,
	};

	internal int Waits
	{
		get
		{
			lock (_waits)
			{
				return _waits.Count;
			}
		}
	}

	/// <summary>Says what waits, when it can be said: the app calls it when a film closes.</summary>
	public void Look()
	{
		string line;
		lock (_waits)
		{
			if (_waits.Count == 0 || !_canSay())
			{
				return;
			}

			var there = _onFriends();
			line = _waits.Count == 1 ? _waits.Values.First() is var (one, asks) && asks && !there ? $"{one} Open Friends to answer." : one
				: there ? "Friends answered about what you watch together." : "Friends answered about what you watch together. Open Friends to see it.";
			_waits.Clear();
		}

		_say(line);
	}

	public void Dispose() => _locks.Heard -= OnHeard;
}
