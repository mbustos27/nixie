using System.Collections.Concurrent;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Locks;

/// <summary>What the gate says to a play.</summary>
/// <param name="Held">The lock that holds it: nothing starts. Null: it goes.</param>
/// <param name="Play">What to play: as it was asked, or a queue without the titles that are held.</param>
/// <param name="Skipped">The locks whose titles were left out of the queue.</param>
/// <param name="Rest">1.26.1: a list from another device with titles not known yet: <paramref name="Play"/> is its first one, and this the whole list
/// once they are read, without those that are held.</param>
public sealed record GatePass(LockEntry? Held, object Play, IReadOnlyList<LockEntry> Skipped, Task<GateRest>? Rest = null)
{
	/// <summary>The one line for what was left out; null for nothing.</summary>
	public string? SkippedText => TextOf(Skipped);

	internal static string? TextOf(IReadOnlyList<LockEntry> skipped) => skipped switch
	{
		[] => null,
		[var one] => $"Skipped {one.Title.Name}: you and {one.FriendName} watch it together.",
		var more => $"Skipped {more.Count} titles you watch together with a friend.",
	};
}

/// <summary>Nixie 1.26.1: the rest of a list from another device, without the titles that are held (<see cref="GatePass.Rest"/>).</summary>
public sealed record GateRest(MpvQueueRest Queue, IReadOnlyList<LockEntry> Skipped)
{
	public string? SkippedText => GatePass.TextOf(Skipped);
}

/// <summary>What is known of an item: its lock, or that it is under none; or nothing, when the server gave no answer.</summary>
internal readonly record struct LockLook(bool Known, LockEntry? Lock);

/// <summary>
/// Nixie 1.26 (Watch together lock): the one gate every play goes through. Every way to play ends in the player's page, and the page asks here before any
/// player has anything to do; <see cref="WatchLockGuard"/> asks here for what comes after. With nothing locked for who is signed in it costs nothing: no
/// request, no wait. Else an item is read from the server once, and what film or show it is stays known until somebody else signs in.
/// </summary>
/// <param name="read">A title as the server has it, with its shared ids; null when it can't be read.</param>
/// <param name="indexed">A film or a show from the library index in memory; null when it isn't there.</param>
public sealed class WatchLockGate(WatchLocks locks, LockParty party, Func<Guid, Task<BaseItemDto?>> read, Func<Guid, BaseItemDto?>? indexed = null, ILogger? log = null, TimeProvider? time = null)
{
	/// <summary>A remote's queue is looked through this far. The guard holds what comes later.</summary>
	internal const int MostRead = 50;

	/// <summary>How long the player waits for the rest of a remote's queue: less than its own wait for it (20 s).</summary>
	internal TimeSpan RestMost { get; set; } = TimeSpan.FromSeconds(15);

	/// <summary>That many of them are read at a time.</summary>
	private const int AtATime = 3;

	/// <summary>After an answer that didn't come, the guard asks again this much later, and each time twice as late.</summary>
	internal static readonly TimeSpan FirstRest = TimeSpan.FromSeconds(2);
	internal static readonly TimeSpan LongestRest = TimeSpan.FromMinutes(5);

	/// <summary>What may be asked of the server for a look.</summary>
	private enum Ask
	{
		/// <summary>A play waits for it: now.</summary>
		Now,

		/// <summary>The guard, each second: not soon again after a failure.</summary>
		Patiently,

		Nothing,
	}

	private readonly TimeProvider _time = time ?? TimeProvider.System;
	private readonly Lock _lock = new();
	private readonly Dictionary<Guid, PackTitle?> _titles = []; // films and shows by this server's id
	private readonly Dictionary<Guid, Guid?> _under = []; // the film or the show an item is or belongs to; null: neither
	private readonly Dictionary<Guid, (int Times, DateTimeOffset Until)> _rests = []; // items the server gave no answer about
	private string? _of;

	/// <summary>The app's; null in a test host, where nothing is ever held.</summary>
	public static WatchLockGate? App { get; set; }

	public LockParty Party => party;

	/// <summary>A film or a show by the library index in memory; null when it isn't there or has no shared id.</summary>
	public PackTitle? Indexed(Guid id) => FriendSuggest.TitleOf(indexed?.Invoke(id));

	/// <summary>Something is locked for who is signed in, so a play has to be looked at.</summary>
	public bool IsNeeded => locks.Locked.Count > 0;

	/// <summary>The lock this item is under, whether or not it may play now. Trailers and other extras are under none.</summary>
	public async Task<LockEntry?> LockOfAsync(BaseItemDto? item) => (await LookAsync(item, Ask.Now).ConfigureAwait(false)).Lock;

	/// <summary>The same for the guard, which asks each second and has to know when nothing is known.</summary>
	internal Task<LockLook> LookAsync(Guid item) => LookAsync(new BaseItemDto { Id = item }, Ask.Patiently);

	private async Task<LockLook> LookAsync(BaseItemDto? item, Ask ask)
	{
		if (locks.Locked is not { Count: > 0 } all || item?.Id is not { } id)
		{
			return new(true, null);
		}

		try
		{
			ForgetOthers(all[0].Profile);
			if (!TryUnder(item, id, out var title))
			{
				if (indexed?.Invoke(id) is { } saved && TryUnder(saved, id, out title))
				{
					item = saved;
				}
				else if (!MayRead(id, ask) || await ReadAsync(id).ConfigureAwait(false) is not { } whole)
				{
					return Unanswered(id, ask);
				}
				else if (!TryUnder(whole, id, out title))
				{
					lock (_lock)
					{
						_under[id] = null; // an episode of no show
					}
				}
				else
				{
					item = whole;
				}
			}

			if (title is not { } at)
			{
				return new(true, null);
			}

			if (all.FirstOrDefault(e => e.Item == at) is { } known)
			{
				return new(true, known);
			}

			if (!TryTitle(at, at == id ? item : null, out var ids))
			{
				if (!MayRead(id, ask) || await ReadAsync(at).ConfigureAwait(false) is not { } whole)
				{
					return Unanswered(id, ask);
				}

				ids = FriendSuggest.TitleOf(whole);
				lock (_lock)
				{
					_titles[at] = ids;
				}
			}

			lock (_lock)
			{
				_rests.Remove(id);
			}

			return new(true, ids is null ? null : all.FirstOrDefault(e => LockEntry.Same(e.Title, ids)));
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			log?.LogWarning("[watch lock] a title couldn't be looked at: {Kind}", ex.GetType().Name);
			return Unanswered(id, ask);
		}
	}

	public Task<LockEntry?> LockOfAsync(Guid item) => LockOfAsync(new BaseItemDto { Id = item });

	/// <summary>The lock that keeps this item from starting now; null when it may.</summary>
	public async Task<LockEntry?> HeldAsync(BaseItemDto? item) => await LockOfAsync(item).ConfigureAwait(false) is { } entry && !party.IsOn(entry) ? entry : null;

	/// <summary>The lock as it is now; null when it is over, or another profile's.</summary>
	internal LockEntry? Now(LockEntry entry) => locks.Locked.FirstOrDefault(e => e.Id == entry.Id && e.FriendId == entry.FriendId);

	/// <summary>Waits until a held title may play: the party is on, or the lock is over. Ends with the token's own exception when the page is left.</summary>
	public async Task UntilFreeAsync(LockEntry held, TimeSpan look, CancellationToken left)
	{
		while (!party.IsOn(held) && Now(held) is not null)
		{
			await Task.Delay(look, left).ConfigureAwait(false);
		}
	}

	/// <summary>The player page's question, with what it was opened for.</summary>
	public async Task<GatePass> PassAsync(object play)
	{
		for (var i = 0; i < 10 && locks.IsUnread; i++)
		{
			await Task.Delay(100).ConfigureAwait(false); // another program has the file open for a moment: nothing is unlocked by that
		}

		if (!IsNeeded)
		{
			return new(null, play, []);
		}

		var pass = play switch
		{
			BaseItemDto item => await OneAsync(play, item).ConfigureAwait(false),
			PlaybackRequest { Dto: { } item } => await OneAsync(play, item).ConfigureAwait(false),
			QueuePlayRequest { Items: { } items } queue when items.Count == queue.Queue.ItemIds.Count => await QueueAsync(queue, items).ConfigureAwait(false),
			QueuePlayRequest queue => await OneAsync(play, queue.First).ConfigureAwait(false), // one show's episodes, around one of them
			BridgePlayRequest remote => await RemoteAsync(remote).ConfigureAwait(false),
			PlayQueueUpdate { Playlist: { } list, PlayingItemIndex: { } at } when at >= 0 && at < list.Count && list[at].ItemId is { } id => await OneAsync(play, new BaseItemDto { Id = id }).ConfigureAwait(false),
			_ => new GatePass(null, play, []),
		};
		if (pass.Held is not null || pass.Skipped.Count > 0)
		{
			log?.LogInformation("[watch lock] {What}", pass.Held is not null ? "held a play" : $"left {pass.Skipped.Count} held titles out of a queue");
		}

		return pass;
	}

	private async Task<GatePass> OneAsync(object play, BaseItemDto item) => new(await HeldAsync(item).ConfigureAwait(false), play, []);

	private async Task<GatePass> QueueAsync(QueuePlayRequest queue, IReadOnlyList<BaseItemDto> items)
	{
		var held = await HeldOfAsync(items).ConfigureAwait(false);
		var start = queue.Queue.StartIndex;
		if (held.All(h => h is null) || (!queue.AnyStart && held[start] is not null))
		{
			return new(held[start], queue, []);
		}

		var first = Enumerable.Range(start, items.Count - start).Concat(Enumerable.Range(0, start)).Cast<int?>().FirstOrDefault(i => held[i!.Value] is null);
		if (first is not { } at)
		{
			return new(held[start], queue, []); // every one of them is held: the first says so
		}

		var (kept, place) = Without(queue.Queue, held, at);
		kept = at == start ? kept : kept with { StartPositionTicks = items[at].UserData?.PlaybackPositionTicks ?? 0 };
		return new(null, queue with { First = items[at], Queue = kept with { StartIndex = place }, Items = [.. items.Where((_, i) => held[i] is null)] }, Skipped(held));
	}

	private async Task<GatePass> RemoteAsync(BridgePlayRequest remote)
	{
		var ids = remote.ItemIds.Select(x => Guid.TryParse(x, out var id) ? id : Guid.Empty).ToList();
		var start = Math.Clamp(remote.StartIndex, 0, Math.Max(0, ids.Count - 1));
		var held = new LockEntry?[ids.Count];
		if (ids.Count > 0 && await HeldAsync(new BaseItemDto { Id = ids[start] }).ConfigureAwait(false) is { } first)
		{
			return new(first, remote, []);
		}

		// only the first is waited for. What is known of the rest without a request is left out now. With any not known, the first goes alone and the others
		// follow once they are read, without the held ones (1.26.1: the list stopped at them). The guard holds what is further on, or can't be read
		List<Guid> unknown = [];
		for (var i = start + 1; i < ids.Count && i < start + MostRead; i++)
		{
			var look = await LookAsync(new BaseItemDto { Id = ids[i] }, Ask.Nothing).ConfigureAwait(false);
			held[i] = look.Lock is { } entry && !party.IsOn(entry) ? entry : null;
			if (!look.Known)
			{
				unknown.Add(ids[i]);
			}
		}

		if (unknown.Count > 0)
		{
			return new(null, remote with { ItemIds = [remote.ItemIds[start]], StartIndex = 0, QueueFollows = true }, [], RestAsync(remote, ids, start, held, unknown));
		}

		var (kept, place) = Without(remote, held, start);
		return new(null, kept with { StartIndex = place }, Skipped(held));
	}

	private async Task<GateRest> RestAsync(BridgePlayRequest remote, List<Guid> ids, int start, LockEntry?[] held, List<Guid> unknown)
	{
		var found = new ConcurrentDictionary<Guid, LockEntry>();
		var reading = Parallel.ForEachAsync(unknown, new ParallelOptions { MaxDegreeOfParallelism = AtATime }, async (id, _) =>
		{
			if ((await LookAsync(id).ConfigureAwait(false)).Lock is { } entry && !party.IsOn(entry))
			{
				found[id] = entry;
			}
		});
		await Task.WhenAny(reading, Task.Delay(RestMost)).ConfigureAwait(false); // a very slow server: what is known by then; the guard has the rest
		for (var i = start + 1; i < ids.Count; i++)
		{
			held[i] ??= found.GetValueOrDefault(ids[i]);
		}

		var (kept, place) = Without(remote, held, start);
		if (Skipped(held) is { Count: > 0 } skipped)
		{
			log?.LogInformation("[watch lock] left {Count} held titles out of a queue", skipped.Count);
			return new(new(kept.ItemIds, place, null), skipped);
		}

		return new(new(kept.ItemIds, place, null), []);
	}

	private static (BridgePlayRequest Queue, int Start) Without(BridgePlayRequest queue, IReadOnlyList<LockEntry?> held, int start) =>
		(queue with { ItemIds = [.. queue.ItemIds.Where((_, i) => held[i] is null)] }, held.Take(start).Count(h => h is null));

	private static IReadOnlyList<LockEntry> Skipped(IEnumerable<LockEntry?> held) => [.. held.OfType<LockEntry>().DistinctBy(e => e.Id)];

	private async Task<LockEntry?[]> HeldOfAsync(IReadOnlyList<BaseItemDto> items)
	{
		var held = new LockEntry?[items.Count];
		for (var i = 0; i < items.Count; i++)
		{
			held[i] = await HeldAsync(items[i]).ConfigureAwait(false); // a show is read once, and mostly from the index
		}

		return held;
	}

	/// <summary>The first of <paramref name="items"/> from <paramref name="start"/> on that may play: for a player with no queue of its own. <paramref name="start"/> when none may.</summary>
	public async Task<(int Start, string? Skipped)> FirstFreeAsync(IReadOnlyList<BaseItemDto> items, int start)
	{
		List<LockEntry> skipped = [];
		for (var i = start; IsNeeded && i < items.Count; i++)
		{
			if (await HeldAsync(items[i]).ConfigureAwait(false) is not { } held)
			{
				return (i, new GatePass(null, items, [.. skipped.DistinctBy(e => e.Id)]).SkippedText);
			}

			skipped.Add(held);
		}

		return (start, null);
	}

	// ---- which film or show an item is

	private void ForgetOthers(string? profile)
	{
		lock (_lock)
		{
			if (_of != profile)
			{
				_titles.Clear();
				_under.Clear();
				_rests.Clear();
				_of = profile;
			}
		}
	}

	/// <summary>Forgets what was read, as another sign-in does (for tests).</summary>
	internal void Forget() => ForgetOthers("");

	private async Task<BaseItemDto?> ReadAsync(Guid id) => await read(id).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

	private bool MayRead(Guid id, Ask ask)
	{
		lock (_lock)
		{
			return ask == Ask.Now || (ask == Ask.Patiently && (!_rests.TryGetValue(id, out var rest) || _time.GetUtcNow() >= rest.Until));
		}
	}

	/// <summary>Nothing is known: that is not "no lock". After a failure the next try of the guard's is later each time.</summary>
	private LockLook Unanswered(Guid id, Ask ask)
	{
		lock (_lock)
		{
			if (MayRead(id, ask))
			{
				var times = _rests.GetValueOrDefault(id).Times + 1;
				_rests[id] = (times, _time.GetUtcNow() + TimeSpan.FromTicks(Math.Min(LongestRest.Ticks, FirstRest.Ticks << Math.Min(times - 1, 20))));
				log?.LogInformation("[watch lock] a title couldn't be read, {Times} in a row", times);
			}
		}

		return new(false, null);
	}

	/// <summary>The film or the show an item is or belongs to, without a request. False: it has to be read.</summary>
	private bool TryUnder(BaseItemDto item, Guid id, out Guid? title)
	{
		lock (_lock)
		{
			if (_under.TryGetValue(id, out title))
			{
				return true;
			}

			title = item.Type switch
			{
				BaseItemDto_Type.Movie or BaseItemDto_Type.Series => id,
				BaseItemDto_Type.Episode or BaseItemDto_Type.Season => item.SeriesId,
				_ => null,
			};
			if (item.Type is null || (title is null && item.Type is BaseItemDto_Type.Episode or BaseItemDto_Type.Season))
			{
				return false;
			}

			_under[id] = title;
			return true;
		}
	}

	/// <summary>The shared ids of a film or a show, without a request. False: it has to be read.</summary>
	private bool TryTitle(Guid id, BaseItemDto? item, out PackTitle? title)
	{
		lock (_lock)
		{
			if (_titles.TryGetValue(id, out title))
			{
				return true;
			}
		}

		title = FriendSuggest.TitleOf(item) ?? FriendSuggest.TitleOf(indexed?.Invoke(id));
		if (title is null)
		{
			return false;
		}

		lock (_lock)
		{
			_titles[id] = title;
		}

		return true;
	}
}
