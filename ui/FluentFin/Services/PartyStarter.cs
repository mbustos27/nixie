using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Social;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.23.12 (Watch together): starts what a friend started, by the app's own play path: the player page with the item, its show's episodes around
/// it (so the next episode follows) and the place to start at. The place is the party's, never this profile's resume point. The window is not taken to
/// the front: one that is behind or minimized flashes in the taskbar.
/// </summary>
/// <param name="signedIn">Somebody is signed in and the pages are up; asked on the window's thread only.</param>
/// <param name="post">Runs work on the window's thread.</param>
/// <param name="playing">The id of the item in the player (32 digits), null while there is none or none yet.</param>
/// <param name="player">The open player as the party sees it, once its item was taken.</param>
public sealed class PartyStarter(

	INavigationServiceCore navigation,
	Func<bool> playerOpen,
	Func<bool> signedIn,
	Action<Action> post,
	Func<string?> playing,
	Func<IWatchPlayer?> player,
	Action attention,
	ILogger logger) : IWatchStarter
{
	private const string PlayerPage = "FluentFin.ViewModels.VideoPlayerViewModel";

	/// <summary>With another player, or mpv's own controls, the party can't move the video.</summary>
	internal const string NoControls = "Watch together needs the mpv player with Nixie's controls. Choose them in Settings, Player.";

	/// <summary>Set where a party can't have this PC's player (see <see cref="NoControls"/>): nothing is started then, and it is said.</summary>
	internal Func<bool> CanFollow { get; init; } = () => true;

	internal Action<string> Say { get; init; } = _ => { };

	/// <summary>1.26 (Watch together lock): the lock that keeps a title from starting in this party; null: it may.</summary>
	internal Func<BaseItemDto, Task<Core.Social.Locks.LockEntry?>> HeldBy { get; init; } = item => Core.Social.Locks.WatchLockGate.App?.HeldAsync(item) ?? Task.FromResult<Core.Social.Locks.LockEntry?>(null);

	private readonly object _lock = new();
	private HashSet<string> _started = []; // the queue the party started last


	/// <summary>How long the player may take to have its item.</summary>
	internal TimeSpan PlayerWait { get; init; } = TimeSpan.FromSeconds(40);

	/// <summary>How long the player page may take to be up, once asked for.</summary>
	internal TimeSpan PageWait { get; init; } = TimeSpan.FromSeconds(5);

	internal TimeSpan Look { get; init; } = TimeSpan.FromMilliseconds(100);

	/// <summary>A player is open on something that is not in the queue the party started. Until the player has its item: what the party asked for.</summary>
	public bool BusyWithOther
	{
		get
		{
			if (!playerOpen())
			{
				return false;
			}

			lock (_lock)
			{
				return playing() is { Length: > 0 } id ? !_started.Contains(Key(id)) : _started.Count == 0;
			}
		}
	}

	private static string Key(string id) => id.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();

	/// <summary>The player closed: a film opened by hand next is not the party's, even before it has its item.</summary>
	public void PlayerClosed()
	{
		lock (_lock)
		{
			_started = [];
		}
	}

	public async Task<bool> StartAsync(FoundTitle title, TimeSpan position, bool paused, Func<bool> still)
	{
		try
		{
			if (!CanFollow())
			{
				post(() => Say(NoControls));
				return false;
			}

			if (Place(title) is not var (item, ids) || item.Id is not { } id)
			{
				return false;
			}

			if (await HeldBy(item).ConfigureAwait(false) is { } withOther)
			{
				post(() => Say(Core.Social.Locks.WatchLockText.Together(withOther))); // 1.26 (Watch together lock): this party is with somebody else
				return false;
			}

			var key = BridgePlayRequest.ToBridgeId(id);
			var before = player();
			var here = false;
			var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			post(() =>
			{
				try
				{
					if (!still() || !signedIn())
					{
						opened.TrySetResult(false); // left, another title or another profile meanwhile: nothing opens over what the person does now
						return;
					}

					lock (_lock)
					{
						_started = [.. ids.Select(BridgePlayRequest.ToBridgeId)];
					}

					if (playerOpen() && playing() is { } now && Key(now) == key)
					{
						here = true; // its own player went on to this episode by itself: not opened over it
						opened.TrySetResult(true);
						return;
					}

					attention();
					opened.TrySetResult(navigation.NavigateTo(PlayerPage,
						new QueuePlayRequest(item, BridgePlayRequest.FromPlaylist(ids, ids.IndexOf(id), position.Ticks, selection: null))));
				}
				catch (Exception ex)
				{
					opened.TrySetException(ex);
				}
			});
			if (!await opened.Task.ConfigureAwait(false))
			{
				return false;
			}

			if (here)
			{
				return true;
			}

			if (!await Until(playerOpen, PageWait).ConfigureAwait(false))
			{
				PlayerClosed();
				return false;
			}

			// taken: a player of its own with this item. Left again meanwhile (Back on the loading screen): not started
			var closed = false;
			var taken = await Until(() => (closed = !playerOpen()) || (player() is { } now && !ReferenceEquals(now, before) && playing() is { } at && Key(at) == key), PlayerWait).ConfigureAwait(false);
			if (closed)
			{
				throw new OperationCanceledException(); // the person's own way out (Back on the loading screen): the party counts it as leaving the title
			}

			if (taken && paused && still() && player() is { } held)
			{
				await held.SetPausedAsync(true).ConfigureAwait(false);
			}

			return true; // not taken in time, and still open: a slow start, or a player the party can't move; its page says what is wrong
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
		{
			logger.LogWarning("Watch party: the title could not be started: {Kind}", ex.GetType().Name); // never the title, nor an address in a message
			return false;
		}
	}

	private async Task<bool> Until(Func<bool> test, TimeSpan wait)
	{
		var sw = System.Diagnostics.Stopwatch.StartNew();
		while (!test())
		{
			if (sw.Elapsed > wait)
			{
				return false;
			}

			await Task.Delay(Look).ConfigureAwait(false);
		}

		return true;
	}

	/// <summary>The item to play and the queue around it: an episode comes with its show's, as the look for it read them.</summary>
	private static (BaseItemDto Item, List<Guid> Ids)? Place(FoundTitle title) =>
		title.Item.Id is not { } id || title.Item.LocationType == BaseItemDto_LocationType.Virtual ? null // listed by the server with no file: nothing to play
			: (title.Item, title.Queue.Contains(id) ? [.. title.Queue] : [id]);
}
