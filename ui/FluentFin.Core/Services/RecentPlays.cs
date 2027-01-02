using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace FluentFin.Core.Services;

/// <summary>sg-cw: what a play the mpv player just ended does to the item, by the server's rules (<see cref="ResumeRules"/>).</summary>
public enum PlayGuess
{
	/// <summary>Not known (no runtime, or no position seen): nothing is guessed, the server's answer is waited for.</summary>
	Unknown,

	/// <summary>A resume point (by default 5 to 90 % of an item of 5 minutes or more): in Continue Watching, at its new place.</summary>
	Resumable,

	/// <summary>Watched (past 90 %, to the end, or played past 5 % of a short item): out of Continue Watching and Next Up.</summary>
	Watched,

	/// <summary>Stopped before 5 %: no resume point (the server clears the one it had).</summary>
	NoResumePoint,
}

/// <summary>
/// sg-cw: the server's rules for a resume point (its ServerConfiguration, which an ordinary user may read: QA servers 10.11.11
/// and 12.4.0): under <see cref="MinPercent"/> no resume point, over <see cref="MaxPercent"/> watched, and an item shorter than
/// <see cref="MinDurationTicks"/> watched once started past <see cref="MinPercent"/>.
/// </summary>
public sealed record ResumeRules(double MinPercent, double MaxPercent, long MinDurationTicks)
{
	/// <summary>
	/// 1.25.3: a play that stopped under <see cref="MinPercent"/> keeps its place once watched this long; before it, nothing is known. Null for
	/// Jellyfin, which clears it.
	/// </summary>
	public TimeSpan? KeptOnceWatched { get; init; }

	/// <summary>1.25.3: a native Silo sign-in: a short play keeps its place (<see cref="SiloShortPlay"/>), in a title of any length.</summary>
	public static ResumeRules Silo { get; } = new(5, 90, 0) { KeptOnceWatched = TimeSpan.FromSeconds(SiloShortPlay.WatchedLeast) };

	/// <summary>The rules of <paramref name="client"/>'s sign-in.</summary>
	internal static ResumeRules Of(IJellyfinClient client, ServerConfiguration? configuration) =>
		(client is ServerClient router ? router.Active : client) is SiloClient ? Silo : From(configuration);

	/// <summary>Jellyfin's defaults: 5 %, 90 %, 5 minutes.</summary>
	public static ResumeRules Default { get; } = new(5, 90, TimeSpan.FromMinutes(5).Ticks);

	public static ResumeRules From(ServerConfiguration? configuration) => configuration is null
		? Default
		: new(configuration.MinResumePct ?? Default.MinPercent, configuration.MaxResumePct ?? Default.MaxPercent,
			configuration.MinResumeDurationSeconds is { } seconds ? TimeSpan.FromSeconds(seconds).Ticks : Default.MinDurationTicks);
}

/// <summary>
/// sg-cw: a play the mpv player just ended, as the UI saw it from the backend's events (docs/BRIDGE.md §5): where it stopped
/// (the latest <c>position</c> of its play session). Once the backend is done with its Stopped report and the server shows the
/// play (or the wait for it is over), <see cref="Outcome"/> is the report's and <see cref="ServerData"/> the item's user data as
/// the server has it. The server and user are FluentFin's when the play session showed up (the ones Home shows); the rules,
/// the server's when it could be read (else Jellyfin's defaults).
/// </summary>
public sealed record RecentPlay(Guid ItemId, string PlaySessionId, long? PositionTicks, long? RuntimeTicks, string? EndedReason, string? Outcome,
	string? ServerUrl, Guid UserId, DateTimeOffset At, UserItemDataDto? ServerData = null, ResumeRules? Rules = null)
{
	/// <summary>How far the server's resume point may be from where the UI saw the play stop (position events come every ~0.5 s).</summary>
	internal static readonly long PositionTolerance = TimeSpan.FromSeconds(10).Ticks;

	/// <summary>The backend is done with its Stopped report and the server was asked what it made of it: what it answers now is what shows.</summary>
	public bool Reported => Outcome is not null;

	/// <summary>1.25.3: how long it was watched (<see cref="SiloWatched"/>'s count).</summary>
	public TimeSpan Watched { get; init; }

	/// <summary>
	/// Nixie 1.26.1: a short play the server clears (<see cref="PlayGuess.NoResumePoint"/>) that keeps its place, by Silo's rule (<see cref="SiloShortPlay"/>):
	/// watched long enough, and not left for another title.
	/// </summary>
	internal bool KeepsPlace => Guess == PlayGuess.NoResumePoint && string.Equals(EndedReason, "stopped", StringComparison.Ordinal)
		&& Watched >= TimeSpan.FromSeconds(SiloShortPlay.WatchedLeast) && PositionTicks >= TimeSpan.FromSeconds(SiloShortPlay.AtStart).Ticks;

	/// <summary>Nixie 1.26.1: Nixie wrote that place, and the server has it.</summary>
	public bool PlaceKept { get; init; }

	/// <summary>How far in it stopped (0-100), when known.</summary>
	public double? Percent => PositionTicks is { } position && RuntimeTicks is > 0 and var runtime ? Math.Clamp(100.0 * position / runtime, 0, 100) : null;

	/// <summary>What the server will make of it, by its rules (<see cref="Rules"/>; its answer wins all the same).</summary>
	public PlayGuess Guess
	{
		get
		{
			var rules = Rules ?? ResumeRules.Default;
			if (string.Equals(EndedReason, "eof", StringComparison.Ordinal))
			{
				return PlayGuess.Watched;
			}

			if (PlaceKept)
			{
				return PlayGuess.Resumable;
			}

			if (Percent is not { } percent || RuntimeTicks is not { } runtime)
			{
				return PlayGuess.Unknown;
			}

			if (percent < rules.MinPercent)
			{
				if (rules.KeptOnceWatched is { } kept)
				{
					return Watched >= kept && PositionTicks >= TimeSpan.FromSeconds(SiloShortPlay.AtStart).Ticks ? PlayGuess.Resumable : PlayGuess.Unknown;
				}

				return PlayGuess.NoResumePoint;
			}

			if (percent > rules.MaxPercent || runtime < rules.MinDurationTicks)
			{
				return PlayGuess.Watched;
			}

			return PlayGuess.Resumable;
		}
	}

	/// <summary>The server's user data of the item shows this play (it has caught up with the Stopped report).</summary>
	public bool ShownBy(UserItemDataDto? data) => Guess switch
	{
		PlayGuess.Resumable => data?.PlaybackPositionTicks is { } ticks && PositionTicks is { } position && Math.Abs(ticks - position) <= PositionTolerance,
		PlayGuess.Watched => data is { Played: true, PlaybackPositionTicks: null or 0 },
		PlayGuess.NoResumePoint => data is { PlaybackPositionTicks: null or 0 },
		_ => data is not null,
	};

	/// <summary>A play of this server and user (Home shows only its own).</summary>
	public bool IsOf(string? serverUrl, Guid userId) =>
		userId == UserId && MpvPlaybackService.SameServer(ServerUrl, serverUrl);
}

/// <summary>
/// sg-cw: the plays the mpv player just ended, so what shows them is up to date the moment the player closes. The UI never
/// reports playback (the backend does, docs/BRIDGE.md §6); this only listens to the backend's events:
/// <list type="bullet">
/// <item><c>ended</c>: <see cref="Changes"/> says where the play stopped (not yet <see cref="RecentPlay.Reported"/>): Home moves the
/// item at once (<see cref="ViewModels.HomeViewModel"/>);</item>
/// <item><c>reported</c>, <c>sent</c>: the item is read from the server, again after <see cref="CatchUpRetries"/> while its user data
/// does not show the play yet (a server that has not caught up), then <see cref="Changes"/> says it is reported, with the
/// server's user data, which every surface showing the item gets too (<see cref="ItemUserData.Publish"/>: cards, the series
/// and season pages' Play and "Up next"). Another outcome (the server never got it): reported at once, nothing read.</item>
/// </list>
/// Home's view model is made after the player is left (the Back navigation runs the new page first), so the plays of the
/// last <see cref="KeptFor"/> are kept for it (<see cref="Recent"/>). Thread-safe: events come from the backend's reader thread.
/// </summary>
public sealed class RecentPlays : IDisposable
{
	public static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(1);

	private const int MaxSessions = 32;

	private readonly IJellyfinClient _client;
	private readonly TimeProvider _time;
	private readonly IScheduler? _ui;
	private readonly ILogger<RecentPlays>? _logger;
	private readonly Subject<RecentPlay> _changes = new();
	private readonly Lock _lock = new();
	private readonly Lock _publishing = new(); // reader threads and catch-up reads: one OnNext at a time
	private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
	private readonly List<RecentPlay> _recent = [];
	/// <summary>1.7.5 (BH-151-m8): plays whose Stopped report the server refused (the sign-in ended mid-playback), by session.</summary>
	private readonly Dictionary<string, RecentPlay> _owed = new(StringComparer.Ordinal);
	private readonly IDisposable _subscription;
	private Session? _current;
	private Task _catchingUp = Task.CompletedTask;

	public RecentPlays(IMpvBackend backend, IJellyfinClient client, ILogger<RecentPlays> logger, SiloSessions? silo = null)
		: this(backend.Events, client, TimeProvider.System, RxSchedulers.MainThreadScheduler, logger, silo)
	{
	}

	/// <param name="ui">Where <see cref="ItemUserData.Publish"/> is raised (the UI thread); null: not raised.</param>
	/// <param name="silo">1.22: the Silo sessions, whose renewed PIN proof sends the places a refused proof left owed; null: none.</param>
	internal RecentPlays(IObservable<BridgeEvent> events, IJellyfinClient client, TimeProvider time, IScheduler? ui, ILogger<RecentPlays>? logger = null, SiloSessions? silo = null)
	{
		_client = client;
		_time = time;
		_ui = ui;
		_logger = logger;
		_silo = silo;
		_subscription = events.Subscribe(Handle);
		SignInState.Changed += OnSignInChanged;
		ItemUserData.Changed += OnUserDataChanged;
		ItemUserData.MarkedByHand += OnMarkedByHand;
		if (silo is not null)
		{
			silo.ProofRenewed += OnProofRenewed;
		}
	}

	// 1.22: a PIN profile's proof Silo refused mid-play is no ended sign-in (nobody signs in again): the places its refused stops left
	// owed are sent once the PIN is entered again (SiloSessions.ProofRenewed), by the same rules as after Sign in again
	private readonly SiloSessions? _silo;
	private int _proofRenewals;

	private void OnProofRenewed(object? sender, string key)
	{
		Interlocked.Increment(ref _proofRenewals);
		lock (_lock)
		{
			if (_owed.Count > 0)
			{
				StartSendingLocked();
			}
		}
	}

	/// <summary>1.7.5 (BH-151-m8): how long a refused play's place is kept for a new sign-in (a later one doesn't write an old place).</summary>
	internal static readonly TimeSpan OwedFor = TimeSpan.FromHours(12);

	/// <summary>Completes when the places sent after the last new sign-in are written (tests).</summary>
	internal Task SendingOwed { get; private set; } = Task.CompletedTask;

	/// <summary>How long to wait before reading the item again while the server does not show the play (then its answer wins).</summary>
	internal IReadOnlyList<TimeSpan> CatchUpRetries { get; set; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

	/// <summary>A play ended (where it stopped), and again once it is reported (what the server has). From any thread.</summary>
	public IObservable<RecentPlay> Changes => _changes.AsObservable();

	/// <summary>Completes when the reads after the reports so far are done (tests).</summary>
	internal Task CatchingUp
	{
		get
		{
			lock (_lock)
			{
				return _catchingUp;
			}
		}
	}

	private Task _places = Task.CompletedTask;

	// short plays the server took the stop of, by session, until their place is written (KeepPlaceAsync); one marked by hand meanwhile leaves
	private readonly Dictionary<string, Guid> _keeping = new(StringComparer.Ordinal);
	private bool _closing;

	/// <summary>
	/// Nixie 1.26.1: the app closes: before the backend's shutdown, which reports the play with no <c>ended</c> before it (docs/BRIDGE.md §3). From
	/// now on a play reported like that was stopped.
	/// </summary>
	public void Closing()
	{
		lock (_lock)
		{
			_closing = true;
		}
	}

	/// <summary>
	/// Nixie 1.26.1: the places of short plays still being written (<see cref="RecentPlay.KeepsPlace"/>), for the app's close: 2 s at most. Not what
	/// is shown of them: that waits for the UI thread, which Windows ending the session holds. Never throws.
	/// </summary>
	public async Task PlacesAsync()
	{
		Task places;
		lock (_lock)
		{
			places = _places;
		}

		await Task.WhenAny(places, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
	}

	/// <summary>The plays of this server and user that ended in the last <see cref="KeptFor"/>, the latest of each item, oldest first.</summary>
	public IReadOnlyList<RecentPlay> Recent(string? serverUrl, Guid userId)
	{
		var since = _time.GetUtcNow() - KeptFor;
		lock (_lock)
		{
			return [.. _recent.Where(x => x.At >= since && x.IsOf(serverUrl, userId))
				.GroupBy(x => x.ItemId).Select(g => g.Last()).OrderBy(x => x.At)];
		}
	}

	/// <summary>1.25.1: a play of this server and user the player showed is not reported yet: it still plays, or its stop is on its way.</summary>
	public bool IsPlaying(string? serverUrl, Guid userId)
	{
		lock (_lock)
		{
			return _sessions.Values.Any(x => userId == x.UserId && MpvPlaybackService.SameServer(x.ServerUrl, serverUrl));
		}
	}

	public void Dispose()
	{
		SignInState.Changed -= OnSignInChanged;
		ItemUserData.Changed -= OnUserDataChanged;
		ItemUserData.MarkedByHand -= OnMarkedByHand;
		if (_silo is not null)
		{
			_silo.ProofRenewed -= OnProofRenewed;
		}

		_subscription.Dispose();
		_changes.Dispose();
	}

	// never throws: it shares the backend's event stream with the player page, which a throw here would cut off
	private void Handle(BridgeEvent e)
	{
		try
		{
			Follow(e);
		}
		catch (Exception ex)
		{
			_logger?.LogWarning(ex, "The mpv event {Event} could not be followed for the rows the play changes", e.Name);
		}
	}

	private void Follow(BridgeEvent e)
	{
		RecentPlay? changed;
		try
		{
			lock (_lock)
			{
				changed = e.Name switch
				{
					Bridge.Events.Hello => Forget(),
					Bridge.Events.State => OnState(e),
					Bridge.Events.Position => OnPosition(e),
					Bridge.Events.Ended => OnEnded(e),
					Bridge.Events.Reported => OnReported(e),
					Bridge.Events.Error => OnError(e),
					_ => null,
				};
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
		{
			return; // an event this version cannot read changes nothing
		}

		if (changed is null)
		{
			return;
		}

		if (changed.Outcome == BridgeReported.Sent)
		{
			// the server took the report: reported once it shows it (CatchUpAsync)
			var placed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			lock (_lock)
			{
				var catchUp = Task.Run(() => CatchUpAsync(changed, placed));
				_catchingUp = _catchingUp.IsCompleted ? catchUp : Task.WhenAll(_catchingUp, catchUp);
				if (_keeping.ContainsKey(changed.PlaySessionId))
				{
					_places = _places.IsCompleted ? placed.Task : Task.WhenAll(_places, placed.Task);
				}
			}
			return;
		}

		Emit(changed);
	}

	private void Emit(RecentPlay play)
	{
		lock (_lock)
		{
			var since = _time.GetUtcNow() - KeptFor;
			_recent.RemoveAll(x => x.At < since || x.PlaySessionId == play.PlaySessionId);
			_recent.Add(play);
		}

		if (WindowLife.IsGone)
		{
			return; // 1.26.1
		}

		lock (_publishing)
		{
			_changes.OnNext(play);
		}
	}

	// a new backend process: the sessions of the old one never get their ended or reported
	private RecentPlay? Forget()
	{
		_sessions.Clear();
		_current = null;
		return null;
	}

	private RecentPlay? OnState(BridgeEvent e)
	{
		if (e.DataAs<BridgeState>() is not { IsActive: true, PlaySessionId: { Length: > 0 } playSessionId } state || !Guid.TryParse(state.ItemId, out var itemId))
		{
			return null;
		}

		if (!_sessions.TryGetValue(playSessionId, out var session))
		{
			if (_sessions.Count >= MaxSessions)
			{
				_sessions.Remove(_sessions.Values.MinBy(x => x.Order)!.PlaySessionId);
			}

			session = _sessions[playSessionId] = new Session(playSessionId, itemId, _client.BaseUrl, _client.UserId) { Rules = Task.Run(ReadRulesAsync) };
			// 1.7.5 (the review of BH-151-m8): the item plays again: a place still owed from an earlier play is older than this one
			DropOwed(itemId);
		}

		if (state.DurationTicks is > 0)
		{
			session.RuntimeTicks = state.DurationTicks;
		}

		// an opening snapshot always says 0 (docs/BRIDGE.md §6): only a playing or paused one says where it is
		if (state.State is Bridge.States.Playing or Bridge.States.Paused && state.PositionTicks > 0 && session.EndedReason is null)
		{
			session.Saw(state.PositionTicks, _time.GetUtcNow(), state.State == Bridge.States.Paused);
		}

		_current = session;
		return null;
	}

	private RecentPlay? OnPosition(BridgeEvent e)
	{
		if (_current is not { EndedReason: null } session || e.Data is not JsonObject data)
		{
			return null;
		}

		if (data["durationTicks"]?.GetValueKind() == JsonValueKind.Number && data["durationTicks"]!.GetValue<long>() is > 0 and var duration)
		{
			session.RuntimeTicks = duration;
		}

		if (data["positionTicks"]?.GetValueKind() == JsonValueKind.Number && data["positionTicks"]!.GetValue<long>() is >= 0 and var position)
		{
			session.Saw(position, _time.GetUtcNow());
		}

		return null;
	}

	private RecentPlay? OnEnded(BridgeEvent e)
	{
		if (e.DataAs<BridgeEnded>() is not { } ended || !Guid.TryParse(ended.ItemId, out var itemId))
		{
			return null;
		}

		// the newest session of that item that has not ended
		if (_sessions.Values.Where(x => x.ItemId == itemId && x.EndedReason is null).MaxBy(x => x.Order) is not { } session)
		{
			return null;
		}

		session.EndedReason = ended.Reason ?? "";
		return session.Play(null, _time.GetUtcNow());
	}

	private RecentPlay? OnReported(BridgeEvent e)
	{
		if (e.DataAs<BridgeReported>() is not { PlaySessionId: { Length: > 0 } playSessionId } reported || !_sessions.Remove(playSessionId, out var session))
		{
			return null; // a session no state showed: nothing seen of it
		}

		if (ReferenceEquals(_current, session))
		{
			_current = null;
		}

		if (_closing && reported.Outcome == BridgeReported.Sent)
		{
			session.EndedReason ??= "stopped";
		}

		var play = session.Play(reported.Outcome ?? "", _time.GetUtcNow());
		if (play.KeepsPlace && reported.Outcome == BridgeReported.Sent && !session.Marked)
		{
			_keeping[play.PlaySessionId] = play.ItemId;
		}

		if (session.Refused && reported.Outcome == BridgeReported.Failed && play.PositionTicks is not null)
		{
			// 1.7.5 (BH-151-m8): its place is sent after the user signs in again (SendOwedAsync)
			if (_owed.Count >= MaxSessions)
			{
				_owed.Remove(_owed.Values.MinBy(x => x.At)!.PlaySessionId);
			}

			_owed[play.PlaySessionId] = play;

			// 1.7.5 (the review): signed in again while it still played (the player's own Sign in again, a saved sign-in, then
			// Back): the stop was refused after the new sign-in came, so it is sent now, not at some later sign-in
			// 1.22: or the PIN was entered again while its stop was on its way (the stop went with the refused proof)
			if ((!SignInState.Ended && SignInState.Generation != session.RefusedGeneration) || Volatile.Read(ref _proofRenewals) != session.RefusedRenewal)
			{
				StartSendingLocked();
			}
		}

		return play;
	}

	/// <summary>1.7.5 (the review of BH-151-m8): the places owed for <paramref name="itemId"/> are dropped (a newer play or mark).</summary>
	private void DropOwed(Guid itemId)
	{
		foreach (var key in _owed.Where(x => x.Value.ItemId == itemId).Select(x => x.Key).ToList())
		{
			_owed.Remove(key);
		}
	}

	// 1.7.5 (the review of BH-151-m8): a Mark watched or unwatched (or the server's newer answer) of an item whose place is owed:
	// the place would undo it (a watched mark or a resume point back), so it is dropped.
	// 1.8.1 (BH-175-q3): unless it is a change told again, the same answer saying the same: Back to a page kept from before a
	// mark tells the page what it missed (NavigationService.Replay publishes those answers again), and a mark made before the
	// play then dropped the place a refused stop still owed, before Sign in again could send it. An answer is acted on once,
	// when it is first heard: one heard before the place was owed is older than the play
	private void OnUserDataChanged(object? sender, ItemUserDataChangedEventArgs e)
	{
		if (e.Failed)
		{
			return;
		}

		var said = Heard.Of(e.UserData);
		lock (_lock)
		{
			if (_heard.TryGetValue(e.UserData, out var before) && before == said)
			{
				return; // told again: acted on when first heard
			}

			_heard.AddOrUpdate(e.UserData, said);
			DropOwed(e.ItemId);
			if (e.StartOver == StartOverStep.Done)
			{
				_recent.Clear(); // 1.26: one of its episodes, just played, was shown at its old place for up to a minute (which show a play is of isn't known here)
				_keeping.Clear(); // 1.26.1
			}
		}
	}

	// 1.26.1: marked watched or unwatched, or its progress reset, since it stopped: the place a short play left would undo that
	private void OnMarkedByHand(BaseItemDto dto, IReadOnlyList<Guid>? episodes)
	{
		bool IsMarked(Guid item) => item == dto.Id || episodes?.Contains(item) == true;
		lock (_lock)
		{
			foreach (var key in _keeping.Where(x => IsMarked(x.Value)).Select(x => x.Key).ToList())
			{
				_keeping.Remove(key);
			}

			foreach (var session in _sessions.Values.Where(x => x.EndedReason is not null && IsMarked(x.ItemId)))
			{
				session.Marked = true;
			}
		}
	}

	/// <summary>1.8.1 (BH-175-q3): the user data answers heard so far, with what each said when heard (one changed since is new).</summary>
	private readonly System.Runtime.CompilerServices.ConditionalWeakTable<UserItemDataDto, Heard> _heard = new();

	private sealed record Heard(bool? Played, long? PositionTicks, DateTimeOffset? LastPlayed, bool? Favorite)
	{
		public static Heard Of(UserItemDataDto data) => new(data.Played, data.PlaybackPositionTicks, data.LastPlayedDate, data.IsFavorite);
	}

	// 1.7.5 (BH-151-m8): the server refused the playing item's progress or Stopped report (auth_failed, docs/BRIDGE.md §5: once
	// per play session, 401 or 403): its Stopped may be refused too, and then its place is owed to the next sign-in
	private RecentPlay? OnError(BridgeEvent e)
	{
		if (e.DataAs<BridgeError>() is { Code: "auth_failed" } && _current is { } session)
		{
			session.Refused = true;
			session.RefusedGeneration = SignInState.Generation; // 1.7.5: the sign-in the refusal came under
			session.RefusedRenewal = Volatile.Read(ref _proofRenewals); // 1.22: and the PIN proof it came under
		}

		return null;
	}

	// 1.7.5 (BH-151-m8): a new sign-in (Sign in again): the places of the plays it ended are sent, for the same server and user
	private void OnSignInChanged()
	{
		if (SignInState.Ended)
		{
			return;
		}

		lock (_lock)
		{
			if (_owed.Count == 0)
			{
				return;
			}

			StartSendingLocked();
		}
	}

	// under _lock
	private void StartSendingLocked()
	{
		var sending = Task.Run(SendOwedAsync);
		SendingOwed = SendingOwed.IsCompleted ? sending : Task.WhenAll(SendingOwed, sending);
	}

	/// <summary>
	/// 1.7.5 (BH-151-m8): after Sign in again, each play whose Stopped report the ended sign-in refused gets the place the player
	/// last saw, by the server's rules (<see cref="RecentPlay.Guess"/>): watched, its resume point, or none; with the time it
	/// stopped as its last play. A play of the item since (a later last play on the server) is never overwritten. It writes the
	/// item's user data (as Mark as watched does), not a playback report: the backend is the one reporter.
	/// </summary>
	private async Task SendOwedAsync()
	{
		// 1.22 (the review of the PIN prompt): a Silo play's own stop, sent again with the new proof, goes first, and a place Silo took
		// with it is no longer owed: both went together, and a title finished could be written to Silo's history twice
		if (_silo is { } silo && await silo.HeldStopsResent.ConfigureAwait(false) is { Count: > 0 } stopped)
		{
			lock (_lock)
			{
				foreach (var playSessionId in stopped)
				{
					_owed.Remove(playSessionId);
				}
			}
		}

		List<RecentPlay> due;
		var since = _time.GetUtcNow() - OwedFor;
		lock (_lock)
		{
			due = [.. _owed.Values.Where(x => x.At >= since && x.IsOf(_client.BaseUrl, _client.UserId)).OrderBy(x => x.At)];
			foreach (var play in _owed.Values.Where(x => x.At < since || due.Contains(x)).ToList())
			{
				_owed.Remove(play.PlaySessionId);
			}
		}

		foreach (var play in due.GroupBy(x => x.ItemId).Select(g => g.Last()))
		{
			try
			{
				var watch = System.Diagnostics.Stopwatch.StartNew();
				var now = (await _client.GetItem(play.ItemId))?.UserData;
				if (now is null)
				{
					// not read: its watched state isn't known, so nothing is written over it
					_logger?.LogInformation("[plays] {ItemId} couldn't be read after the new sign-in: its refused stop's place isn't sent", play.ItemId);
					continue;
				}

				if (now.LastPlayedDate is { } last && last > play.At)
				{
					_logger?.LogInformation("[plays] {ItemId} was played again since its refused stop: its place is the server's", play.ItemId);
					continue;
				}

				var (played, position) = play.Guess switch
				{
					PlayGuess.Watched => (true, 0L),
					PlayGuess.Resumable => (now.Played ?? false, play.PositionTicks ?? 0),
					PlayGuess.NoResumePoint => (now.Played ?? false, 0L),
					_ => (false, -1L),
				};
				if (position < 0)
				{
					continue; // not known where it stopped: nothing guessed
				}

				var answer = await _client.SetPlace(play.ItemId, played, position, play.At);
				_logger?.LogInformation("[plays] the place of {ItemId}, whose stop the ended sign-in refused, {Result} after the new sign-in in {Ms} ms ({Guess})",
					play.ItemId, answer is null ? "couldn't be sent" : "was sent", watch.ElapsedMilliseconds, play.Guess);
				if (answer is not null && _ui is not null)
				{
					_ui.Schedule(() =>
					{
						if (play.IsOf(_client.BaseUrl, _client.UserId))
						{
							ItemUserData.Publish(play.ItemId, answer);
						}
					});
				}
			}
			catch (Exception ex)
			{
				_logger?.LogInformation("[plays] the place of {ItemId} couldn't be sent after the new sign-in: {Error}", play.ItemId, ex.GetType().Name);
			}
		}
	}

	// the server's resume rules, read as the play starts (a setting changed meanwhile counts); Jellyfin's defaults when they cannot be
	private async Task<ResumeRules> ReadRulesAsync()
	{
		try
		{
			return ResumeRules.Of(_client, await _client.GetConfiguration());
		}
		catch (Exception)
		{
			return ResumeRules.Default;
		}
	}

	// the server took the Stopped report: its user data of the item, read again while it does not show the play yet (at most
	// CatchUpRetries more times), then the play is reported with it, and every surface showing the item gets it (UI thread)
	private async Task CatchUpAsync(RecentPlay play, TaskCompletionSource placed)
	{
		UserItemDataDto? data = null;
		try
		{
			for (var attempt = 0; ; attempt++)
			{
				if (!play.IsOf(_client.BaseUrl, _client.UserId))
				{
					break; // signed in elsewhere since: not this server's to read
				}

				var item = await _client.GetItem(play.ItemId);
				data = item?.UserData;
				if (item is not null && play.Guess == PlayGuess.Watched && play.ShownBy(data) && play.IsOf(_client.BaseUrl, _client.UserId))
				{
					HomeReads.FinishedHere(_client, item); // 1.26: before anything reads the rows or the show's page again
				}

				if (play.ShownBy(data) || attempt >= CatchUpRetries.Count)
				{
					break;
				}

				_logger?.LogInformation("The server does not show the play of {ItemId} yet; asking again in {Delay}", play.ItemId, CatchUpRetries[attempt]);
				await Task.Delay(CatchUpRetries[attempt], _time);
			}
		}
		catch (Exception ex)
		{
			_logger?.LogInformation("The played item {ItemId} could not be read again after its stop report: {Error}", play.ItemId, ex.GetType().Name);
		}

		var (written, now) = await KeepPlaceAsync(play, data).ConfigureAwait(false);
		placed.SetResult(); // the close waits for no more than this
		if (written)
		{
			// not read back: what was read before the write is no news of it, so it is read again, and told to nobody until it is known
			for (var attempt = 0; now is null && attempt < CatchUpRetries.Count; attempt++)
			{
				await Task.Delay(CatchUpRetries[attempt], _time).ConfigureAwait(false);
				now = await ReadBackAsync(play).ConfigureAwait(false);
			}

			(play, data) = (play with { PlaceKept = now is { PlaybackPositionTicks: > 0 } }, now);
		}

		play = play with { ServerData = data };
		Emit(play);
		if (data is null || _ui is null)
		{
			return;
		}

		var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_ui.Schedule(() =>
		{
			try
			{
				if (play.IsOf(_client.BaseUrl, _client.UserId))
				{
					ItemUserData.Publish(play.ItemId, data);
				}
			}
			catch (Exception ex)
			{
				_logger?.LogWarning(ex, "Showing the played item {ItemId} as the server has it failed", play.ItemId);
			}
			finally
			{
				done.SetResult();
			}
		});
		await done.Task;
	}

	/// <summary>
	/// Nixie 1.26.1: Jellyfin clears the place of a play that stops under its share of the title (5 %: a minute of an episode). As for Silo
	/// (<see cref="SiloShortPlay"/>), Nixie writes it once the server has the stop, but only where the server then holds nothing: a place another
	/// device left since, and a title watched, stay as they are. The position alone is written (as an Undo writes it), no playback report:
	/// the backend is the one reporter. Written: it was sent; Now: the item as the server has it then, null when it couldn't be read. Never throws.
	/// </summary>
	private async Task<(bool Written, UserItemDataDto? Now)> KeepPlaceAsync(RecentPlay play, UserItemDataDto? held)
	{
		if (!StillKeeps(play) || held is not { Played: not true, PlaybackPositionTicks: null or 0 } || !play.IsOf(_client.BaseUrl, _client.UserId)
			|| play.PositionTicks is not { } position)
		{
			return default;
		}

		try
		{
			await _client.SetResumePosition(play.ItemId, position).ConfigureAwait(false);
		}
		catch (Exception)
		{
			// refused, or taken with no answer: the read says
		}

		// read back whatever it answered: a server that drops a small place answers the write all the same
		var now = await ReadBackAsync(play).ConfigureAwait(false);
		_logger?.LogInformation("[plays] the place of a short play of {ItemId}: {What}", play.ItemId,
			now is null ? "sent, not known to be kept (not read back)" : now.PlaybackPositionTicks is > 0 ? "written by Nixie" : "not kept");
		return (true, now);
	}

	private async Task<UserItemDataDto?> ReadBackAsync(RecentPlay play)
	{
		try
		{
			return play.IsOf(_client.BaseUrl, _client.UserId) ? (await _client.GetItem(play.ItemId).ConfigureAwait(false))?.UserData : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	// its place is its own to keep: not marked by hand since, nor the same title started again here (then its place is that play's)
	private bool StillKeeps(RecentPlay play)
	{
		lock (_lock)
		{
			return _keeping.Remove(play.PlaySessionId) && !_sessions.Values.Any(x => x.ItemId == play.ItemId);
		}
	}

	private sealed class Session(string playSessionId, Guid itemId, string? serverUrl, Guid userId)
	{
		private static long s_orders;

		public string PlaySessionId { get; } = playSessionId;

		public Guid ItemId { get; } = itemId;

		public string? ServerUrl { get; } = serverUrl;

		public Guid UserId { get; } = userId;

		public long Order { get; } = Interlocked.Increment(ref s_orders);

		public long? PositionTicks { get; private set; }

		private readonly SiloWatched _watched = new();
		private DateTimeOffset _seenAt;
		private bool _paused;

		public void Saw(long position, DateTimeOffset at, bool? paused = null)
		{
			if (PositionTicks is { } from && !_paused)
			{
				_watched.Played(TimeSpan.FromTicks(from).TotalSeconds, TimeSpan.FromTicks(position).TotalSeconds, at - _seenAt);
			}

			(PositionTicks, _seenAt, _paused) = (position, at, paused ?? _paused);
		}

		public long? RuntimeTicks { get; set; }

		public string? EndedReason { get; set; }

		/// <summary>1.26.1: marked by hand since it ended.</summary>
		public bool Marked { get; set; }

		/// <summary>1.7.5 (BH-151-m8): the server refused its reports (<c>auth_failed</c>).</summary>
		public bool Refused { get; set; }

		/// <summary>1.7.5 (the review): <see cref="SignInState.Generation"/> when its reports were refused.</summary>
		public int RefusedGeneration { get; set; }

		/// <summary>1.22: how many PIN proofs had been renewed when its reports were refused.</summary>
		public int RefusedRenewal { get; set; }

		public Task<ResumeRules>? Rules { get; init; }

		public RecentPlay Play(string? outcome, DateTimeOffset at) =>
			new(ItemId, PlaySessionId, PositionTicks, RuntimeTicks, EndedReason, outcome, ServerUrl, UserId, at,
				Rules: Rules is { IsCompletedSuccessfully: true } rules ? rules.Result : null) { Watched = TimeSpan.FromSeconds(_watched.Seconds) };
	}
}
