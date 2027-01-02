using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Locks;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.26 (Watch together lock): the player page's side. The page asks the gate before any player has anything to do, and waits with the panel up while a
/// lock holds the title; from then on the guard watches what is in the player, whichever player it is.
/// </summary>
public partial class VideoPlayerViewModel : ILockedPlayer
{
	private readonly CancellationTokenSource _lockLeft = new();
	private WatchLockGuard? _lockGuard;
	private bool _lockWaits; // held before the start: nothing has begun
	private volatile bool _lockHolds; // held in the middle
	private string _lockState = ""; // the backend's last active state
	private Task<GateRest>? _lockRest; // 1.26.1: the rest of a list from another device, while its titles are looked at

	/// <summary>What the page shows while a lock holds the title; null where there are no locks (a test host).</summary>
	[ObservableProperty]
	public partial WatchLockPanel? LockPanel { get; set; }

	/// <summary>The app's panel, or null where the app has none (a test host).</summary>
	internal static Func<WatchLockPanel?> LockPanelOf { get; set; } = () =>
	{
		try
		{
			return new WatchLockPanel(Locator.GetService<WatchFlow>(), Locator.GetService<WatchTogetherSession>(), new FriendsSwitch(Locator.GetService<Core.Social.Inbox.FriendInbox>(), Core.Social.Sync.FriendPresence.App));
		}
		catch (ArgumentException)
		{
			return null;
		}
	};

	/// <summary>mpv draws its own controls in a window of its own, over anything of the page's: it goes while the panel is up.</summary>
	private bool LockHidesVideo => _lockHolds && !UsesFluentFinControls;

	/// <summary>Asks the gate, and waits while it holds the title. What to play; null when the page was left meanwhile.</summary>
	private async Task<object?> PassLockAsync(object parameter)
	{
		if (WatchLockGate.App is not { } gate)
		{
			return parameter;
		}

		_lockWaits = true;
		try
		{
			while (true)
			{
				var pass = await gate.PassAsync(parameter);
				if (_lockLeft.IsCancellationRequested)
				{
					return null;
				}

				if (pass.Held is not { } held)
				{
					_lockWaits = false;
					LockPanel?.Hide();
					if (pass.SkippedText is { } skipped)
					{
						ItemUserData.Say(skipped);
					}

					_lockRest = pass.Rest;
					_lockGuard = new WatchLockGuard(gate, this, TimeSpan.FromSeconds(1), logger);
					this.WhenAnyValue(x => x.MediaPlayer).WhereNotNull().Subscribe(mp => mp.Playing.Subscribe(_ => LookAtLock()).DisposeWith(_disposables)).DisposeWith(_disposables);
					return pass.Play;
				}

				ShowLock(new(held, gate.Party.Gap(held)), LockedItemOf(pass.Play));
				await gate.UntilFreeAsync(held, TimeSpan.FromMilliseconds(500), _lockLeft.Token);
			}
		}
		catch (OperationCanceledException)
		{
			return null;
		}
	}

	// the rest of another device's list for the player, and the one line for what was left out of it
	private async Task<MpvQueueRest> RestOfListAsync(Task<GateRest> reading)
	{
		var rest = await reading;
		if (!_lockLeft.IsCancellationRequested && rest.SkippedText is { } skipped)
		{
			ItemUserData.Say(skipped);
		}

		return rest.Queue;
	}

	private static Guid? LockedItemOf(object play) => play switch
	{
		BaseItemDto dto => dto.Id,
		PlaybackRequest request => request.Dto.Id,
		QueuePlayRequest queue => queue.First.Id,
		BridgePlayRequest remote => Guid.TryParse(remote.StartItemId, out var id) ? id : null,
		PlayQueueUpdate { Playlist: { } list, PlayingItemIndex: { } at } when at >= 0 && at < list.Count => list[at].ItemId,
		_ => null,
	};

	private void ShowLock(LockHold hold, Guid? item)
	{
		LockPanel ??= LockPanelOf();
		LockPanel?.Show(hold, async () => item is { } id ? await WatchTitleRef.OfAsync(await JellyfinClient.GetItem(id), x => JellyfinClient.GetItem(x)) : null,
			() => _ = GoBack?.Invoke() ?? navigationService.GoBack());
	}

	/// <summary>Something happened in the player.</summary>
	private void LookAtLock() => _ = _lockGuard?.LookAsync();

	/// <summary>The page is left, whatever the way. True when the title was still held, so nothing had started.</summary>
	private bool LeaveLock()
	{
		_lockLeft.Cancel();
		_lockGuard?.Dispose();
		_lockGuard = null;
		_lockHolds = false;
		LockPanel?.Dispose();
		LockPanel = null;
		return _lockWaits;
	}

	// ---- the guard's player

	Guid? ILockedPlayer.Item => IsMpv ? (Guid.TryParse(MpvControls?.ItemId ?? _mpvStateItem, out var id) ? id : null) : Playlist.SelectedItem?.Dto.Id;

	bool ILockedPlayer.Plays => IsMpv ? _lockState is Bridge.States.Playing or Bridge.States.Opening : MediaPlayer?.IsPlaying == true;

	Task ILockedPlayer.PauseAsync()
	{
		OnScreen(() =>
		{
			if (!IsMpv)
			{
				MediaPlayer?.Pause();
			}
			else if (MpvControls is { } controls)
			{
				_ = controls.SetPausedForWatch(true);
			}
			else
			{
				_ = SendMpv(_mpvGeneration, Bridge.Commands.Pause, null);
			}
		});
		return Task.CompletedTask;
	}

	void ILockedPlayer.Show(LockHold? hold) => OnScreen(() =>
	{
		if (_lockLeft.IsCancellationRequested)
		{
			return;
		}

		_lockHolds = hold is not null;
		if (hold is null)
		{
			LockPanel?.Hide();
		}
		else
		{
			ShowLock(hold, ((ILockedPlayer)this).Item);
		}

		if (IsMpv && !UsesFluentFinControls && _mpvSawPlayback)
		{
			IsMpvVideoVisible = !LockHidesVideo;
		}
	});

	private static void OnScreen(Action what) => RxSchedulers.MainThreadScheduler.Schedule(what, (_, act) =>
	{
		act();
		return Disposable.Empty;
	});
}
