using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Locks;

/// <summary>A lock that holds what is in the player, and why now.</summary>
/// <param name="Gap">What became of the party, when one was on.</param>
public sealed record LockHold(LockEntry Lock, PartyGap Gap);

/// <summary>A player as the guard needs it, whichever it is.</summary>
public interface ILockedPlayer
{
	/// <summary>What is in it; null between two titles.</summary>
	Guid? Item { get; }

	/// <summary>It plays, or is about to.</summary>
	bool Plays { get; }

	Task PauseAsync();

	/// <summary>Shows what holds the title, or takes that away again (null). Nothing plays on by itself: that is the person's.</summary>
	void Show(LockHold? hold);
}

/// <summary>
/// Nixie 1.26 (Watch together lock): watches what is in an open player. The gate asks once, before a play; this is for all that comes after without asking: the
/// next episode, by itself or from mpv's own controls, a lock agreed in the middle of a film, and a party that ends or whose friend is gone too long. It
/// looks each second and whenever something happened, and pauses what may not play, as often as it is started.
/// </summary>
public sealed class WatchLockGuard : IDisposable
{
	private readonly WatchLockGate _gate;
	private readonly ILockedPlayer _player;
	private readonly ILogger? _log;
	private readonly SemaphoreSlim _turn = new(1, 1);
	private readonly Timer? _timer;
	private LockHold? _hold;
	private Guid? _held; // the item it was for
	private volatile bool _over;

	/// <param name="every">Null: no timer, for tests.</param>
	public WatchLockGuard(WatchLockGate gate, ILockedPlayer player, TimeSpan? every, ILogger? log = null)
	{
		(_gate, _player, _log) = (gate, player, log);
		_timer = every is { } pace ? new Timer(_ => _ = LookAsync(), null, pace, pace) : null;
	}

	/// <summary>What holds the title now.</summary>
	public LockHold? Hold => _hold;

	/// <summary>Something happened: the player's state or item, the party, a lock. Never throws.</summary>
	public async Task LookAsync()
	{
		if (_over || (_hold is null && !_gate.IsNeeded))
		{
			return;
		}

		await _turn.WaitAsync().ConfigureAwait(false);
		try
		{
			if (_over)
			{
				return;
			}

			var hold = await HoldNowAsync().ConfigureAwait(false);
			if (_over || (hold is null && _player.Item is null))
			{
				return; // between two titles: what was held stays as it is until the next is known
			}

			if (hold is not null && _player.Plays)
			{
				await _player.PauseAsync().ConfigureAwait(false);
			}

			if (hold?.Lock.Id != _hold?.Lock.Id)
			{
				_log?.LogInformation("[watch lock] {What}", hold is null ? "the title may play again" : $"paused: {hold.Gap}");
				_hold = hold;
				_player.Show(hold);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_log?.LogWarning("[watch lock] the player couldn't be looked at: {Kind}", ex.GetType().Name);
		}
		finally
		{
			_turn.Release();
		}
	}

	private async Task<LockHold?> HoldNowAsync()
	{
		if (_player.Item is not { } item)
		{
			return null;
		}

		var look = await _gate.LookAsync(item).ConfigureAwait(false);
		// with no answer from the server, what held this same item holds it still; an item never read well plays
		var entry = look.Known ? look.Lock : _hold is { } before && _held == item ? _gate.Now(before.Lock) : null;
		if (entry is null || _gate.Party.Holds(entry) || _player.Item != item)
		{
			return null;
		}

		_held = item;
		return new(entry, _gate.Party.Gap(entry));
	}

	public void Dispose()
	{
		_over = true;
		_timer?.Dispose();
	}
}
