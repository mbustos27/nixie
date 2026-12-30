using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social;

/// <summary>
/// After 1.23.11 (docs/WATCH-TOGETHER.md, "Both sides"): the watch party as the app's window has it. It says what is happening on every page, and it makes
/// pressing play enough: when the other side starts a film or an episode, it is found in this library, under this profile's own limits, and started here
/// at their position. Join was the consent. Something the person here chose to watch is never replaced without asking, and a title they left is not
/// started again by itself. One of these per app.
/// </summary>
public sealed class WatchParty : IWatchParty, IDisposable
{
	public const string WatchToo = "Watch it too";
	public const string TryAgain = "Try again";

	private enum Phase { None, Looking, Asking, Starting, Started, Missing, Failed, Left, On }

	private readonly WatchTogetherSession _session;
	private readonly IWatchTitles? _titles;
	private readonly IWatchStarter _starter;
	private readonly ILogger? _log;
	private readonly TimeProvider _time;
	private readonly object _lock = new(); // the session is read before it is taken, never under it
	private readonly SemaphoreSlim _starting = new(1, 1); // one title is started at a time: a page that opens is not raced by the next
	private CancellationTokenSource? _run;
	private CancellationTokenSource? _endedShown;
	private Phase _phase;
	private string? _key;
	private FoundTitle? _found;
	private TitleLookup _why;
	private string? _said;
	private DateTimeOffset _since;
	private bool _followed; // the title before this one was watched together
	private IWatchPlayer? _inStepIn; // and in this player: one that goes on to the next episode stays the same
	private bool _out; // the person left the party's title: nothing starts here until they press, or the other side has stopped
	private DateTimeOffset? _off;
	private bool _wasActive;
	private bool _disposed;

	public WatchParty(WatchTogetherSession session, IWatchTitles? titles, IWatchStarter starter, ILogger<WatchParty>? log = null, TimeProvider? time = null)
	{
		(_session, _titles, _starter, _log, _time) = (session, titles, starter, log, time ?? TimeProvider.System);
		_wasActive = session.IsActive;
		session.Place = PlaceNow;
		session.Stepped = Step;
		session.StartClosed = Closed;
		session.Changed += OnSession;
	}

	/// <summary>How long the line of an ended party stays.</summary>
	internal TimeSpan EndedFor { get; set; } = TimeSpan.FromSeconds(8);

	/// <summary>With an episode watched together to its end: how long this side's own player has to go on to the next by itself before it is started here.</summary>
	internal TimeSpan OwnNext { get; set; } = TimeSpan.FromSeconds(1.5);

	/// <summary>And at most, while that player is between two titles: which one it opens is known in a moment.</summary>
	internal TimeSpan OwnNextMost { get; set; } = TimeSpan.FromSeconds(10);

	/// <summary>How long a started title may take to be in the player.</summary>
	internal TimeSpan StartWithin { get; set; } = TimeSpan.FromSeconds(30);

	/// <summary>A title that couldn't be looked for (the library isn't read yet, the server didn't answer) is looked for again after this.</summary>
	internal TimeSpan LookAgain { get; set; } = TimeSpan.FromSeconds(10);

	/// <summary>The player at something else, or closed, for this long: the person left the party's title. Less is one page making room for the next.</summary>
	internal TimeSpan LeftAfter { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>How long what somebody did is said.</summary>
	private static readonly TimeSpan SayActFor = TimeSpan.FromSeconds(5);

	public PartyView Now { get; private set; } = PartyView.None;

	public event Action? Changed;

	/// <summary>The looks and starts under way, for tests.</summary>
	internal Task Working { get; private set; } = Task.CompletedTask;

	public Task ActAsync()
	{
		if (_disposed || _session.Want is not { IsOpening: false } want)
		{
			return Task.CompletedTask;
		}

		lock (_lock)
		{
			if (_key != want.Key || _phase is not (Phase.Asking or Phase.Failed or Phase.Left))
			{
				return Task.CompletedTask; // a second press, or one for a title that has changed since
			}

			_out = false;
		}

		_log?.LogInformation("[watch party] this side asked to watch it too");
		Begin(want, asked: true, followed: false);
		Refresh();
		return Task.CompletedTask;
	}

	public void Leave()
	{
		try
		{
			_session.Leave(null);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_log?.LogWarning("[watch party] leaving failed: {Kind}", ex.GetType().Name);
		}
	}

	private PartyPlace PlaceNow()
	{
		lock (_lock)
		{
			return _phase switch
			{
				Phase.Looking => _out ? PartyPlace.None : PartyPlace.Loading,
				Phase.Starting or Phase.Started => PartyPlace.Loading,
				Phase.Missing => PartyPlace.Missing,
				Phase.Asking => PartyPlace.Asked,
				_ => PartyPlace.None,
			};
		}
	}

	/// <summary>One step of a connected party, on the session's tick.</summary>
	private void Step()
	{
		if (_disposed)
		{
			return;
		}

		var (want, inStep, now, player) = (_session.Want, _session.InStep, _time.GetUtcNow(), _session.Player);
		if (want is null)
		{
			Forget(); // nothing plays, or this side leads: whoever left the last title is in again for the next
		}
		else if (!want.IsOpening)
		{
			var (begin, again, followed) = (false, false, false);
			lock (_lock)
			{
				if (_key != want.Key)
				{
					// another player than the one they watched together in: opened by the person while the leader was between two titles, so it is asked about
					(begin, followed) = (!inStep, _followed && (player is null || ReferenceEquals(player, _inStepIn)));
					(_key, _found, _off) = (want.Key, null, null);
				}
				else if (!inStep)
				{
					switch (_phase)
					{
						case Phase.On:
							_off ??= now;
							if (now - _off >= LeftAfter)
							{
								(_phase, _out, _followed) = (Phase.Left, true, false);
								_log?.LogInformation("[watch party] this side left the title: the party goes on");
							}

							break;
						case Phase.Started when now - _since >= StartWithin:
							_phase = Phase.Failed;
							_session.PartyStarts = false;
							_log?.LogInformation("[watch party] the title was started and never came to the player");
							break;
						case Phase.Missing when _why is TitleLookup.NotRead or TitleLookup.NoAnswer or TitleLookup.NeedsSilo && now - _since >= LookAgain && Working.IsCompleted:
							(begin, again, followed) = (true, true, _followed);
							break;
					}
				}

				if (inStep)
				{
					(_phase, _followed, _out, _off, _inStepIn) = (Phase.On, true, false, null, player);
					_session.PartyStarts = false;
				}
			}

			if (inStep)
			{
				Cancel();
			}
			else if (begin)
			{
				Begin(want, asked: false, followed, again);
			}
		}

		Refresh();
	}

	/// <summary>The person closed the player while the party's title was still opening in it: they left the title, as one who closes it later does.</summary>
	private void Closed()
	{
		lock (_lock)
		{
			if (_phase is not (Phase.Starting or Phase.Started))
			{
				return;
			}

			(_phase, _out, _followed) = (Phase.Left, true, false);
		}

		_session.PartyStarts = false;
		_log?.LogInformation("[watch party] this side left the title while it opened: the party goes on");
	}

	private void Forget()
	{
		Cancel();
		lock (_lock)
		{
			(_phase, _key, _found, _followed, _out, _off, _inStepIn) = (Phase.None, null, null, false, false, null, null);
		}
	}

	private void Cancel()
	{
		CancellationTokenSource? run;
		lock (_lock)
		{
			(run, _run) = (_run, null);
		}

		run?.Cancel();
	}

	/// <param name="again">Another look for a title that couldn't be looked for: the other side doesn't wait for it, and the line stays.</param>
	private void Begin(PartyWant want, bool asked, bool followed, bool again = false)
	{
		Cancel();
		var run = new CancellationTokenSource();
		lock (_lock)
		{
			_run = run;
			_phase = again ? _phase : Phase.Looking;
		}

		Working = Task.Run(() => RunAsync(want, asked, followed, again, run.Token));
	}

	/// <summary>The title is still the one to follow, and it is still this person at this PC: a late answer for another starts nothing.</summary>
	private bool IsCurrent(PartyWant want, CancellationToken cancel) => !cancel.IsCancellationRequested && _session.Want?.Key == want.Key && _session.IsSamePerson && !_disposed;

	/// <summary>
	/// A start under way still has its reason: the party, its title and the person are the same, and they didn't back out. Not the look's cancel: that comes
	/// when the title is in step too, which calls nothing off.
	/// </summary>
	private bool IsWanted(PartyWant want)
	{
		lock (_lock)
		{
			if (_out || _disposed)
			{
				return false;
			}
		}

		return _session.Want?.Key == want.Key && _session.IsSamePerson;
	}

	private async Task RunAsync(PartyWant want, bool asked, bool followed, bool again, CancellationToken cancel)
	{
		try
		{
			var clock = System.Diagnostics.Stopwatch.StartNew();
			FoundTitle? found;
			lock (_lock)
			{
				found = _key == want.Key ? _found : null;
			}

			var why = TitleLookup.Found;
			if (found is null)
			{
				(found, why) = want.Ref is null || _titles is null ? (null, TitleLookup.NoIds) : await _titles.LookAsync(want.Ref, cancel).WaitAsync(cancel).ConfigureAwait(false);
				if (!IsCurrent(want, cancel))
				{
					return;
				}

				var from = why is TitleLookup.NoAnswer or TitleLookup.NeedsSilo ? _titles?.NoAnswerFrom : null;
				var said = $"{want.Key} {why} {from}";
				if (Interlocked.Exchange(ref _said, said) != said || !again) // every 10 s the same: said once
				{
					_log?.LogInformation("[watch party] the friend's {Kind}: {Why}{From}, looked for {Ms} ms", want.Ref is null ? "title" : want.Ref.IsEpisode ? "episode" : "film", why,
						string.IsNullOrEmpty(from) ? "" : $" ({from})", clock.ElapsedMilliseconds);
				}
			}

			if (found is null)
			{
				Set(want, Phase.Missing, why: why);
				return;
			}

			Set(want, Phase.Looking, found);
			bool left;
			lock (_lock)
			{
				left = _out;
			}

			if (!asked && (left || (!followed && _starter.BusyWithOther)))
			{
				Set(want, Phase.Asking, found);
				return;
			}

			// its own player may go on to the next episode by itself; one that is opening something is given longer to say what
			for (var from = clock.Elapsed; followed && !asked && !_session.InStep
				&& clock.Elapsed - from < (_session.Player is { Loading: true, Title: null } ? OwnNextMost : OwnNext);)
			{
				await Task.Delay(TimeSpan.FromMilliseconds(50), cancel).ConfigureAwait(false);
			}

			await _starting.WaitAsync(cancel).ConfigureAwait(false);
			try
			{
				if (IsCurrent(want, cancel) && !_session.InStep)
				{
					await StartAsync(want, found).ConfigureAwait(false);
				}
			}
			finally
			{
				_starting.Release();
			}
		}
		catch (OperationCanceledException)
		{
			// another title, or the party is over
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_log?.LogWarning("[watch party] the friend's title could not be started: {Kind}", ex.GetType().Name);
			Set(want, Phase.Failed);
		}
		finally
		{
			Refresh();
		}
	}

	private async Task StartAsync(PartyWant want, FoundTitle found)
	{
		Set(want, Phase.Starting, found);
		Refresh();
		_session.PartyStarts = true;
		var (ok, over) = (false, false);
		try
		{
			var leader = _session.Leader;
			ok = await _starter.StartAsync(found, _session.LeaderPosition(), leader?.Paused == true, () => !Volatile.Read(ref over) && IsWanted(want)).WaitAsync(StartWithin).ConfigureAwait(false);
			if (ok && leader is { Paused: true, Hold: not LinkHold.None })
			{
				_session.StartedHeld(want.Key);
			}
		}
		catch (OperationCanceledException)
		{
			Closed(); // the starter's word for a player closed by the person before the party had it
		}
		finally
		{
			Volatile.Write(ref over, true); // given up: it doesn't open later over whatever is done then
			_log?.LogInformation("[watch party] started the friend's title here: {Ok}", ok);
			if (!ok)
			{
				_session.PartyStarts = false;
			}

			lock (_lock)
			{
				if (_key == want.Key && _phase == Phase.Starting)
				{
					(_phase, _since) = (ok ? Phase.Started : Phase.Failed, _time.GetUtcNow());
				}
			}
		}
	}

	private void Set(PartyWant want, Phase phase, FoundTitle? found = null, TitleLookup why = TitleLookup.Found)
	{
		lock (_lock)
		{
			if (_key == want.Key && _phase != Phase.On)
			{
				(_phase, _found, _why, _since) = (phase, found ?? _found, why, _time.GetUtcNow());
			}
		}
	}

	// ---- what the window shows

	private void OnSession()
	{
		if (!_session.IsActive)
		{
			Forget();
			_session.PartyStarts = false;
		}

		Refresh();
	}

	private void Refresh()
	{
		if (_disposed)
		{
			return;
		}

		var view = _session.IsActive ? View() : null;
		view = view is null ? null : view with { Line = PartyText.Sentence(view.Line), Detail = PartyText.Sentence(view.Detail) };
		CancellationTokenSource? ended = null;
		lock (_lock)
		{
			if (view is not null)
			{
				_wasActive = true;
				_endedShown?.Cancel();
				_endedShown = null;
			}
			else if (_wasActive)
			{
				_wasActive = false;
				var line = _session.Status;
				view = line.Length == 0 ? PartyView.None : new PartyView(PartyStage.Ended, Now.With, line, "", "", false); // "": it never began, and its own screen says why
				_endedShown = ended = line.Length == 0 ? null : new CancellationTokenSource();
			}

			if (view is null || view == Now)
			{
				return;
			}

			Now = view;
		}

		Raise();
		if (ended is not null)
		{
			_ = ClearAsync(ended);
		}
	}

	private async Task ClearAsync(CancellationTokenSource ended)
	{
		try
		{
			await Task.Delay(EndedFor, ended.Token).ConfigureAwait(false);
			lock (_lock)
			{
				if (_endedShown != ended)
				{
					return;
				}

				_endedShown = null;
				Now = PartyView.None;
			}

			Raise();
		}
		catch (OperationCanceledException)
		{
			// a new party
		}
	}

	private void Raise()
	{
		try
		{
			Changed?.Invoke();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_log?.LogWarning("[watch party] a listener failed: {Kind}", ex.GetType().Name);
		}
	}

	private PartyView View()
	{
		var who = _session.Who;
		var older = _session.FriendIsOlder ? _session.Role == WatchRole.Host ? PartyText.OlderFriend(who) : PartyText.OlderHost(who) : "";
		if (!_session.IsConnected)
		{
			var status = _session.Status;
			if (_session.Role == WatchRole.Guest || (_session.With is { } to && status == PartyText.Connecting(to)))
			{
				return Make(PartyStage.Connecting, $"Connecting to {who}.");
			}

			var needs = status.EndsWith(PartyText.RoomNeeds, StringComparison.Ordinal);
			return Make(PartyStage.Inviting, needs ? status[..^PartyText.RoomNeeds.Length].TrimEnd() : status, needs ? PartyText.RoomNeeds : "");
		}

		if (_session.IsReconnecting)
		{
			return Make(PartyStage.Reconnecting, $"Reconnecting to {who}.");
		}

		if (_session.Leads)
		{
			return Leading(who, older);
		}

		if (_session.Want is not { } want)
		{
			return _session.FriendIsOlder
				? Make(PartyStage.WaitingForTitle, _session.Role == WatchRole.Host ? "Waiting for you to play something." : $"Waiting for {who} to start something.", older)
				: Make(PartyStage.WaitingForTitle, $"Waiting for {who} to start something.", "Whatever either of you plays starts for both.");
		}

		Phase phase;
		FoundTitle? found;
		TitleLookup why;
		lock (_lock)
		{
			(phase, found, why) = _key == want.Key ? (_phase, _found, _why) : (Phase.Looking, null, TitleLookup.Found);
		}

		if (_session.InStep)
		{
			return Following(who, older);
		}

		if (want.IsOpening)
		{
			return Make(PartyStage.WaitingForTitle, $"{who} is opening something.");
		}

		var name = WatchTitle.NameOf(found?.Item);
		return phase switch
		{
			Phase.Missing when why is TitleLookup.NotRead or TitleLookup.NoAnswer => Make(PartyStage.TitleMissing, $"{who} is watching something.", "Nixie can't look for it here right now. It tries again by itself."),
			Phase.Missing when why is TitleLookup.NeedsSilo => Make(PartyStage.TitleMissing, $"{who} is watching something.", "Nixie can't look for it here until you sign in to Silo too, in Settings."),
			// with an IMDb id too: it may be an episode's, and nothing here can tell
			Phase.Missing when _session.FriendIsOlder => Make(PartyStage.TitleMissing, $"{who} is watching something.", $"{who}'s Nixie is older and can't say which title. Once the same one is open here, the two go together."),
			Phase.Missing => Make(PartyStage.TitleMissing, $"{who} is watching something that isn't available here.", "The party goes on."),
			Phase.Asking when !_starter.BusyWithOther => Make(PartyStage.AskToSwitch, $"{who} is watching {name ?? "something"}.", "", WatchToo),
			Phase.Asking => Make(PartyStage.AskToSwitch, $"{who} started {name ?? "something"}.", "You're watching something else.", WatchToo),
			Phase.Failed => Make(PartyStage.AskToSwitch, $"Nixie couldn't start {name ?? $"what {who} is watching"}.", "", TryAgain),
			Phase.On => Make(PartyStage.Watching, $"{who} is watching {name ?? "something"}."), // one page makes room for the next, or they left: known in a moment
			Phase.Left => Make(PartyStage.AskToSwitch, $"{who} is watching {name ?? "something"}.", "", WatchToo),
			_ => Make(PartyStage.Starting, $"{who} is watching {name ?? "something"}.", found is null ? "Looking for it here." : "Starting it here."),
		};

		PartyView Make(PartyStage stage, string line, string detail = "", string action = "") => new(stage, _session.With ?? "", line, detail, action, true);
	}

	private PartyView Leading(string who, string older)
	{
		var player = _session.Player;
		var title = player?.Name ?? "";
		if (_session.IsHolding)
		{
			return new(PartyStage.Holding, _session.With ?? "", $"Waiting for {who} to load.", title, "", true);
		}

		var friend = _session.Friend;
		var state = _session.FriendIsOlder ? older : friend?.Place switch
		{
			PartyPlace.Watching when friend.Drift.Duration() < TimeSpan.FromSeconds(0.5) => "In sync.",
			PartyPlace.Watching => $"{who} is {WatchTogetherSession.SyncText(friend.Drift)}",
			PartyPlace.Loading => $"{who} is loading it.",
			PartyPlace.Missing => $"It isn't available to {who}.",
			PartyPlace.Asked => $"{who} is watching something else.",
			PartyPlace.None => $"{who} isn't watching it.",
			_ => "",
		};
		return new(PartyStage.Watching, _session.With ?? "", ActLine(who, player?.Paused == true) ?? $"Watching with {who}.", Join(title, state), "", true);
	}

	private PartyView Following(string who, string older)
	{
		var player = _session.Player;
		var title = player?.Name ?? "";
		var leader = _session.Leader;
		if (_session.IsPastWaiting)
		{
			return new(PartyStage.Watching, _session.With ?? "", $"{who} is still loading.", title, "", true);
		}

		if (leader?.Hold == LinkHold.Loading)
		{
			return new(PartyStage.Holding, _session.With ?? "", $"Waiting for {who} to load.", title, "", true);
		}

		if (player?.Loading == true || leader?.Hold == LinkHold.Waiting)
		{
			return new(PartyStage.Holding, _session.With ?? "", leader?.Hold == LinkHold.Waiting ? $"Loading. {who} is waiting for you." : "Loading.", title, "", true);
		}

		var drift = _session.Drift.Duration() < TimeSpan.FromSeconds(0.5) ? "In sync." : WatchTogetherSession.SyncText(_session.Drift);
		return new(PartyStage.Watching, _session.With ?? "", ActLine(who, leader?.Paused == true) ?? $"Watching with {who}.", older.Length > 0 ? Join(title, $"{drift} {older}") : Join(title, drift), "", true);
	}

	private static string Join(string title, string state) => string.Join(" · ", new[] { title, state }.Where(x => x.Length > 0));

	/// <summary>Who paused it, for as long as it is paused; who played it or moved it, for a moment.</summary>
	private string? ActLine(string who, bool paused)
	{
		if (_session.LastAct is not { } act || (act.Kind == PartyActKind.Paused ? !paused : _time.GetUtcNow() - act.At > SayActFor))
		{
			return paused ? "Paused." : null;
		}

		var name = act.Mine ? "You" : who;
		return act.Kind switch
		{
			PartyActKind.Paused => $"{name} paused.",
			PartyActKind.Played => $"{name} pressed play.",
			_ => act.To is { } to ? $"{name} went to {Mpv.MpvControlsViewModel.FormatTime(to)}." : null,
		};
	}

	public void Dispose()
	{
		_disposed = true;
		Cancel();
		_session.Changed -= OnSession;
		_session.Stepped = null;
		_session.StartClosed = null;
		_session.Place = null;
		_session.PartyStarts = false;
		lock (_lock)
		{
			_endedShown?.Cancel();
			_endedShown = null;
		}
	}
}
