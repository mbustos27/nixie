using System.Globalization;
using System.Text.Json;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.11 (silo, S7): the native sign-in live updates are for (<see cref="SiloClient.LiveTarget"/>). Never a token.</summary>
public sealed record SiloLiveTarget(string Key, string SiloUrl, string ProfileId, Guid UserId);

/// <summary>
/// Nixie 1.11 (silo, S7): live updates for a native Silo sign-in, in place of the Jellyfin websocket (B10). It runs Silo's events socket
/// (<see cref="SiloEventsSocket"/>) while a native sign-in is the app's, and turns its frames into the messages the app already reads from
/// the Jellyfin socket, on the app's one message stream:
/// <list type="bullet">
/// <item><b><c>user_state</c></b> (a mark, a favourite, progress, made in any of the profile's apps): the item's state is read from Silo
/// (<c>catalog/items/{id}</c>, the frame carries no position) and goes out as <see cref="UserDataChangedMessage"/> for its Guid
/// (<see cref="SiloIds"/>, the layer's Guid), with the series' when it names one. Marks and favourites are read at once; progress waits until
/// the item's progress has been quiet a while (a play elsewhere sends it every few seconds), or at once when its play stopped.</item>
/// <item><b>1.12 (B6): the watchlist</b> (<c>user_state</c>'s <c>watchlist</c> change): the title's mark from the frame's <c>in_watchlist</c>,
/// or from a read of it when the frame has none (<see cref="WatchlistHeard"/>); a title read for any frame notes its mark too.</item>
/// <item><b><c>catalog</c></b> (titles added, removed, changed): one <see cref="LibraryChangedMessage"/> per burst, with their Guids.</item>
/// <item><b>Playback ended:</b> the socket doesn't say so, so a stop Silo took (<see cref="ISiloPlayback.Stopped"/>,
/// <see cref="PlaybackStopped"/>) reads the item again as a frame would.</item>
/// <item><b>What it can't read</b> (a frame that isn't JSON, a burst too big, a read that failed, events missed while the socket was down):
/// a quiet reload, the empty message of the channel (Home's saved rows go stale; the library index is checked later). A frame of a kind it
/// doesn't know is logged at debug, its kind only, never its payload.</item>
/// </list>
/// It follows the sign-in (<see cref="Reconcile"/>): it starts with a native sign-in and ends with it (sign-out, another server or profile, a
/// session Silo ends, <see cref="SignInState.Ended"/>), and with the app.
/// </summary>
public sealed class SiloLive : IDisposable
{
	/// <summary>Marks and favourites: read this soon (a burst of them is read once).</summary>
	internal TimeSpan Soon { get; set; } = TimeSpan.FromMilliseconds(300);

	/// <summary>Progress: read once the item has had none for this long (a play sends it every 5 s).</summary>
	internal TimeSpan ProgressQuiet { get; set; } = TimeSpan.FromSeconds(7);

	/// <summary>Catalog changes: gathered this long into one message.</summary>
	internal TimeSpan CatalogWindow { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>
	/// A quiet reload goes out at most once in this long, per channel. One asked for inside that time is not lost (124: it was, so a
	/// change that came 1.5 s after a reload left Home marked fresh for up to five minutes): one more goes out when the time is up.
	/// </summary>
	internal TimeSpan ReloadEvery { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>The catalog channel's event for titles' details changed (a scan or a metadata refresh on the server sends hundreds an hour).</summary>
	internal const string MetadataUpdated = "metadata.updated";

	/// <summary>124: <see cref="MetadataUpdated"/> frames are gathered until none came for this long, then one quiet reload of the catalog.</summary>
	internal TimeSpan MetadataQuiet { get; set; } = TimeSpan.FromSeconds(10);

	/// <summary>124: while <see cref="MetadataUpdated"/> frames keep coming (a long scan), one quiet reload goes out at least this often.</summary>
	internal TimeSpan MetadataAtLeast { get; set; } = TimeSpan.FromMinutes(1);

	/// <summary>124: <see cref="MetadataUpdated"/> frames are counted in the log this often (one line, not one a frame).</summary>
	internal TimeSpan MetadataCountEvery { get; set; } = TimeSpan.FromHours(1);

	/// <summary>
	/// More titles than this waiting for a read or being read, or taken for a read in <see cref="ReadWindow"/>: a quiet reload in place of
	/// their reads (a season or two marked at once is read title by title; a whole series, or a scan's marks, is one reload).
	/// </summary>
	internal const int MostPendingReads = 50;

	/// <summary>The window <see cref="MostPendingReads"/> counts titles taken for a read in.</summary>
	internal TimeSpan ReadWindow { get; set; } = TimeSpan.FromMinutes(5);

	/// <summary>The clock of <see cref="ReadWindow"/> (tests).</summary>
	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	/// <summary>A catalog message names at most this many titles; a bigger burst names none (the readers only need to know).</summary>
	internal const int MostCatalogIds = 500;

	private readonly IObserver<IOutboundWebSocketMessage> _messages;
	private readonly ILogger _logger;
	private readonly Lock _gate = new();
	private readonly Lock _publishing = new();
	private readonly List<Action> _unsubscribe = [];
	private Connection? _current;
	private bool _disposed;

	/// <summary>
	/// The app's: it follows the native sign-in from the start, and hears the stops of <paramref name="playback"/> when the app has one
	/// registered (else whoever makes one calls <see cref="Watch"/>).
	/// </summary>
	public SiloLive(IObserver<IOutboundWebSocketMessage> messages, SiloClient client, SiloSessions sessions, HomeCache homeCache, ILogger<SiloLive>? logger = null,
		ISiloPlayback? playback = null)
		: this(messages, logger)
	{
		if (playback is not null)
		{
			_unsubscribe.Add(Watch(playback).Dispose);
		}

		_client = client;
		WatchlistHeard = client.WatchlistHeard; // 1.12 (B6): the marks of the sign-in's watchlist
		NotInterestedHeard = client.NotInterestedHeard; // 1.13 (silo2, #1): the cards' Not interested marks
		// 1.11 (S10): the plays of whichever native session is current (one SiloPlays per session: SiloClient.BeginPlayback)
		_unsubscribe.Add(Watch(client).Dispose);
		TargetNow = () => client.LiveTarget(sessions);
		HostOf = target => new SessionsHost(sessions, target);
		Action<string, Guid> signIn = (_, _) => Reconcile();
		EventHandler changed = (_, _) => Reconcile();
		Action ended = Reconcile;
		homeCache.SigningIn += signIn; // both clients' Initialize: a sign-in of either kind, with its client in place
		homeCache.Forgetting += signIn; // a sign-out
		sessions.Changed += changed; // a native session kept, ended, refused or another's
		SignInState.Changed += ended;
		_unsubscribe.AddRange([() => homeCache.SigningIn -= signIn, () => homeCache.Forgetting -= signIn, () => sessions.Changed -= changed, () => SignInState.Changed -= ended]);
		Reconcile();
	}

	/// <summary>Tests: no sign-in until <see cref="TargetNow"/> and <see cref="HostOf"/> say.</summary>
	internal SiloLive(IObserver<IOutboundWebSocketMessage> messages, ILogger? logger = null)
	{
		_messages = messages;
		_logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
		HostOf = _ => throw new InvalidOperationException("no host");
		CreateSocket = (host, listener) => new SiloEventsSocket(host, listener, _logger);
	}

	private readonly SiloClient? _client;

	// ---- seams (tests) ----

	/// <summary>The native sign-in to listen for now; null for none.</summary>
	internal Func<SiloLiveTarget?> TargetNow { get; set; } = () => null;

	internal Func<SiloLiveTarget, ISiloEventsHost> HostOf { get; set; }

	internal Func<ISiloEventsHost, ISiloEventsListener, SiloEventsSocket> CreateSocket { get; set; }

	internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (wait, ct) => Task.Delay(wait, ct);

	/// <summary>1.12 (B6): a title's watchlist mark, as a frame or a read said (the app's: <see cref="SiloClient.WatchlistHeard"/>; tests count them).</summary>
	internal Action<Guid, bool> WatchlistHeard { get; set; } = (_, _) => { };

	/// <summary>1.13 (silo2, #1): a title's Not interested mark, as a frame said (the app's: <see cref="SiloClient.NotInterestedHeard"/>; tests count them).</summary>
	internal Action<Guid, bool> NotInterestedHeard { get; set; } = (_, _) => { };

	/// <summary>Library-level changes: the views are read again (S2's <see cref="SiloClient.ForgetViews"/>; tests count them).</summary>
	internal Action? OnLibrariesChanged { get; set; }

	/// <summary>The sign-in listened for now (tests).</summary>
	internal SiloLiveTarget? Target => _current?.Target;

	/// <summary>The socket of the sign-in listened for now (tests).</summary>
	internal SiloEventsSocket? Socket => _current?.Socket;

	/// <summary>Every read and stop under way has finished (tests).</summary>
	internal Task Settled()
	{
		var current = _current;
		return current is null ? Task.CompletedTask : current.Settled();
	}

	/// <summary>Whether the events socket is dialling, open or waiting to dial again.</summary>
	public bool Running => _current?.Socket?.Running == true;

	/// <summary>
	/// The socket follows the sign-in: one for the native sign-in there is now (<see cref="SiloClient.LiveTarget"/>), started when it came,
	/// ended when it went, and made again for another server, user or profile, or for a sign-in made again after its socket gave up (a
	/// session Silo ended, live updates that were off). A token's refresh changes nothing. Never throws.
	/// </summary>
	public void Reconcile() => Reconcile(again: true);

	// again: false from a socket's own end, which may only stop it (else a refused ticket would dial again for ever).
	// The review's Minor 2: the target is read, and the new connection made and started, under the lock: two sign-in changes at once
	// are applied one after the other, each with the target there is then, so a stale target never wins and no socket is left running
	// unseen (one started after it was replaced). Starting only starts the socket's task; stopping the old one waits outside the lock.
	private void Reconcile(bool again)
	{
		Connection? old;
		lock (_gate)
		{
			SiloLiveTarget? target = null;
			if (!_disposed)
			{
				try
				{
					target = TargetNow();
				}
				catch (Exception ex)
				{
					_logger.LogWarning("[silo] live updates: whose sign-in it is couldn't be read ({Error})", ex.GetType().Name);
				}
			}

			if (_current?.Target == target && !(again && _current?.Ended is SiloEventsEnd.SessionOver or SiloEventsEnd.Off))
			{
				return;
			}

			old = _current;
			_current = null;
			if (target is not null)
			{
				try
				{
					var started = new Connection(this, target, HostOf(target));
					_current = started;
					_logger.LogInformation("[silo] live updates: on for this native sign-in");
					started.Start();
				}
				catch (Exception ex)
				{
					_logger.LogWarning("[silo] live updates couldn't start ({Error})", ex.GetType().Name);
					_current = null;
				}
			}
		}

		if (old is not null)
		{
			_logger.LogInformation("[silo] live updates: off for the sign-in that ended or changed");
			_ = old.StopAsync();
		}
	}

	/// <summary>
	/// A play session's stop that Silo took (<see cref="ISiloPlayback.Stopped"/>): the socket doesn't say so, so the item's state is read again
	/// at once and goes out as UserDataChanged, as the Jellyfin socket's did after a stop report. Nothing without a native sign-in.
	/// </summary>
	public void PlaybackStopped(string contentId)
	{
		if (_current is { } current && Ids.IsContentId(contentId))
		{
			current.Schedule(contentId, Soon, trailing: false);
		}
	}

	/// <summary>Listens to <paramref name="playback"/>'s stops (<see cref="PlaybackStopped"/>) until disposed.</summary>
	public IDisposable Watch(ISiloPlayback playback)
	{
		ArgumentNullException.ThrowIfNull(playback);
		EventHandler<SiloPlaybackStopped> stopped = (_, e) => PlaybackStopped(e.ContentId);
		playback.Stopped += stopped;
		return System.Reactive.Disposables.Disposable.Create(() => playback.Stopped -= stopped);
	}

	/// <summary>1.11 (S10): listens to the stops of <paramref name="client"/>'s plays, whichever session's (<see cref="SiloClient.PlaybackStopped"/>), until disposed.</summary>
	public IDisposable Watch(SiloClient client)
	{
		ArgumentNullException.ThrowIfNull(client);
		EventHandler<SiloPlaybackStopped> stopped = (_, e) => PlaybackStopped(e.ContentId);
		client.PlaybackStopped += stopped;
		return System.Reactive.Disposables.Disposable.Create(() => client.PlaybackStopped -= stopped);
	}

	/// <summary>
	/// The review's Minor 3: the app is closing (its close sequence, before the host stops): the socket gets a normal close, waited for at
	/// most <paramref name="bound"/> (3 s), and the sign-in is no longer followed. Never throws; once only.
	/// </summary>
	public async Task CloseAsync(TimeSpan? bound = null)
	{
		Connection? current;
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
			current = _current;
			_current = null;
		}

		foreach (var unsubscribe in _unsubscribe)
		{
			unsubscribe();
		}

		if (current is not null)
		{
			try
			{
				await Task.WhenAny(current.StopAsync(), Task.Delay(bound ?? TimeSpan.FromSeconds(3))).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				_logger.LogInformation("[silo] live updates: the socket's close didn't finish ({Error}); it goes with the app", ex.GetType().Name);
			}

			_logger.LogInformation("[silo] live updates: closed with the app");
		}
	}

	/// <summary>Ends the socket (bounded) and stops following the sign-in (<see cref="CloseAsync"/>).</summary>
	public void Dispose() => CloseAsync().Wait(TimeSpan.FromSeconds(4));

	// 1.12 (B6): a watchlist mark, only from the sign-in listened for now
	private void Heard(Connection from, Guid itemId, bool on)
	{
		if (ReferenceEquals(Volatile.Read(ref _current), from))
		{
			WatchlistHeard(itemId, on);
		}
	}

	// 1.13 (silo2, #1): only from the sign-in listened for now
	private void NotInterestedFrom(Connection from, Guid itemId, bool marked)
	{
		if (ReferenceEquals(Volatile.Read(ref _current), from))
		{
			NotInterestedHeard(itemId, marked);
		}
	}

	/// <summary>1.12 (B6): a title's <c>user_state.in_watchlist</c>; null when its state doesn't say.</summary>
	internal static bool? WatchlistOf(JsonElement root) =>
		root.ValueKind == JsonValueKind.Object && root.TryGetProperty("user_state", out var state) ? SiloEventFrame.Flag(state, "in_watchlist") : null;

	// one message at a time on the app's stream (Rx's rule), and only from the sign-in listened for now
	private void Publish(Connection from, IOutboundWebSocketMessage message)
	{
		lock (_publishing)
		{
			if (!ReferenceEquals(Volatile.Read(ref _current), from))
			{
				return; // a sign-in that's over: what it read goes nowhere
			}

			try
			{
				_messages.OnNext(message);
			}
			catch (Exception ex)
			{
				_logger.LogWarning("[silo] live updates: a page couldn't take a change ({Error})", ex.GetType().Name);
			}
		}
	}

	/// <summary>The item's state as Jellyfin's UserDataChanged carries it, from Silo's detail of it; null when it has no viewer's state.</summary>
	internal static UserItemDataDto? UserDataOf(string contentId, JsonElement root)
	{
		if (!root.TryGetProperty("user_state", out var state) || state.ValueKind != JsonValueKind.Object)
		{
			return null; // no profile's state: nothing to say (a guess would clear real marks)
		}

		var data = root.TryGetProperty("user_data", out var d) && d.ValueKind == JsonValueKind.Object ? d : default;
		var whole = SiloEventFrame.Text(root, "type") is "series" or "season";
		var position = whole ? 0 : Math.Max(0, Number(data, "position_seconds") ?? Number(root, "position_seconds") ?? 0);
		var duration = Number(data, "duration_seconds") ?? Number(root, "duration_seconds");
		var ticks = (long)Math.Round(position * TimeSpan.TicksPerSecond);
		return new UserItemDataDto
		{
			ItemId = Ids.GuidOf(contentId),
			Key = contentId,
			Played = SiloEventFrame.Flag(state, "played") ?? SiloEventFrame.Flag(data, "played") ?? false,
			IsFavorite = SiloEventFrame.Flag(state, "is_favorite") ?? false,
			PlaybackPositionTicks = ticks,
			PlayedPercentage = ticks > 0 && duration is > 0 and var total ? Math.Clamp(100 * position / total, 0, 100) : null,
			UnplayedItemCount = whole ? (int?)(Number(state, "unplayed_count") ?? Number(data, "unplayed_count")) : null,
			LastPlayedDate = SiloEventFrame.Text(root, "progress_updated_at") is { } at && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : null,
		};
	}

	private static double? Number(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;

	/// <summary>Content ids: the Guid Nixie keys them by (the layer's, <see cref="SiloIds.Compat"/>), and which strings are one.</summary>
	internal static class Ids
	{
		/// <summary>A content id fit to read and key: 1 to 200 characters of letters, digits and <c>._:-</c>.</summary>
		public static bool IsContentId(string? id) =>
			id is { Length: > 0 and <= 200 } && id.AsSpan().IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._:-") < 0;

		/// <summary>A season's content id is a season's Guid; any other title's, an item's.</summary>
		public static Guid GuidOf(string contentId) =>
			SiloIds.Compat(contentId.StartsWith("season-", StringComparison.Ordinal) ? SiloIdKind.Season : SiloIdKind.Item, contentId);

		/// <summary>A library's id (a number) is a library's Guid; null for anything else.</summary>
		public static Guid? LibraryOf(string? id) => id is { Length: > 0 and <= 20 } && id.All(char.IsAsciiDigit) ? SiloIds.Compat(SiloIdKind.Library, id) : null;
	}

	/// <summary>The socket's way to Silo through the kept native session (<see cref="SiloSessions"/>, refreshed and replayed there).</summary>
	internal sealed class SessionsHost(SiloSessions sessions, SiloLiveTarget target) : ISiloEventsHost
	{
		public string SiloUrl => target.SiloUrl;

		public SiloBudget? Budget => sessions.Budget(target.Key);

		public Task<JsonDocument> GetAsync(string pathAndQuery, CancellationToken cancellationToken) => sessions.GetAsync(target.Key, pathAndQuery, cancellationToken);

		public Task<SiloEventsTicket> TicketAsync(CancellationToken cancellationToken) => sessions.EventsTicketAsync(target.Key, cancellationToken);
	}

	/// <summary>One native sign-in's live updates: its socket, its reads waiting, its catalog burst.</summary>
	private sealed class Connection(SiloLive live, SiloLiveTarget target, ISiloEventsHost host) : ISiloEventsListener
	{
		private readonly CancellationTokenSource _cancel = new();
		private readonly SemaphoreSlim _reads = new(2, 2);
		private readonly Lock _lock = new();
		private readonly Dictionary<string, (long Version, bool Soon)> _due = new(StringComparer.Ordinal);
		private readonly Queue<DateTimeOffset> _taken = new(); // when each title of the read window was taken for a read
		private int _reading; // reads out of _due: waiting for a slot or under way, counted until they finish
		private DateTimeOffset _overflowLogged = DateTimeOffset.MinValue;
		private readonly List<Task> _work = [];
		private readonly HashSet<string> _added = [], _removed = [], _updated = [], _folders = [];
		private bool _catalogDue, _catalogOverflow;
		private long _version;
		private readonly Dictionary<string, DateTimeOffset> _reloaded = new(StringComparer.Ordinal);

		public SiloLiveTarget Target { get; } = target;

		public SiloEventsSocket? Socket { get; private set; }

		private ILogger Log => live._logger;

		private bool _stopped;

		/// <summary>Starts the socket; nothing once this connection was stopped (it never dials after it was replaced).</summary>
		public void Start()
		{
			SiloEventsSocket socket;
			lock (_lock)
			{
				if (_stopped || _cancel.IsCancellationRequested)
				{
					return;
				}

				Socket = socket = live.CreateSocket(host, this);
			}

			socket.Start(); // a stop between these two lines still finds the socket, and its stopped token ends the loop at once
		}

		public async Task StopAsync()
		{
			SiloEventsSocket? socket;
			lock (_lock)
			{
				_stopped = true; // a Start after this does nothing; one before it left the socket here for the stop
				socket = Socket;
			}

			await _cancel.CancelAsync().ConfigureAwait(false);
			if (socket is not null)
			{
				await socket.StopAsync().ConfigureAwait(false);
			}
		}

		public Task Settled()
		{
			lock (_lock)
			{
				return Task.WhenAll([.. _work]);
			}
		}

		private void Track(Task task)
		{
			lock (_lock)
			{
				_work.RemoveAll(x => x.IsCompleted);
				_work.Add(task);
			}
		}

		// ---- the socket's news ----

		public void OnConnected(bool again, TimeSpan gap)
		{
			if (again)
			{
				// the review's Minor 4: changes made while there was no socket (a lifetime's end and the next connection, a 1 s wait) never
				// come: after every reconnect the rows and the index look again when next shown (at most one each in ReloadEvery)
				Reload("user_state");
				Reload("catalog");
			}
		}

		public void OnFrame(SiloEventFrame frame)
		{
			switch (frame.Type, frame.Channel)
			{
				case ("event", "user_state"):
					OnUserState(frame);
					break;
				case ("event", "catalog"):
					OnCatalog(frame);
					break;
				case ("snapshot", _):
				case ("ping", _):
				case ("pong", _):
					break; // a snapshot carries nothing today (data null); the rows are read as they are shown
				default:
					Log.LogDebug("[silo] live updates: a frame of a kind this Nixie doesn't know ({Kind}), not read", frame);
					break;
			}
		}

		public void OnUnreadable(string? channel)
		{
			Log.LogDebug("[silo] live updates: a frame couldn't be read (channel {Channel}); a quiet reload", SiloEventFrame.Safe(channel));
			Reload(channel == "catalog" ? "catalog" : "user_state");
		}

		/// <summary>Why this sign-in's socket gave up (null while it hasn't).</summary>
		public SiloEventsEnd? Ended { get; private set; }

		public void OnEnded(SiloEventsEnd why)
		{
			Ended = why;
			if (why == SiloEventsEnd.SessionOver)
			{
				live.Reconcile(again: false); // the session's own end says so too (SiloSessions.Changed); this one in case it was already gone
			}
		}

		private void OnUserState(SiloEventFrame frame)
		{
			var data = frame.Data;
			if (frame.Event != "user_state.changed" || data.ValueKind != JsonValueKind.Object)
			{
				Log.LogDebug("[silo] live updates: a user_state frame of a kind this Nixie doesn't know ({Kind}); a quiet reload", frame);
				Reload("user_state");
				return;
			}

			if (SiloEventFrame.Text(data, "profile_id") is { } profile && profile != Target.ProfileId)
			{
				return; // another profile's: never this one's rows
			}

			if (SiloEventFrame.Text(data, "content_id") is not { } contentId || !Ids.IsContentId(contentId))
			{
				Reload("user_state");
				return;
			}

			var series = SiloEventFrame.Text(data, "series_id") is { } s && Ids.IsContentId(s) && s != contentId ? s : null;
			switch (SiloEventFrame.Text(data, "change"))
			{
				case "progress" when SiloEventFrame.Flag(data, "playback_stopped") != true:
					Schedule(contentId, live.ProgressQuiet, trailing: true);
					if (series is not null)
					{
						Schedule(series, live.ProgressQuiet, trailing: true);
					}

					break;
				case "home_dismissal" or "not_interested":
					// 1.13 (silo2, #1): a mark made in Silo's own apps: the card's mark follows when the frame carries it
					if (SiloEventFrame.Text(data, "change") == "not_interested" && SiloEventFrame.Flag(data, "not_interested") is { } marked)
					{
						live.NotInterestedFrom(this, Ids.GuidOf(contentId), marked);
					}

					Reload("user_state"); // Home's rows, read again as they're shown (Silo keeps the item's own state as it was)
					break;
				case "in_watchlist" or "watchlist":
					// 1.12 (B6): the mark, from the frame when it carries it, else from the title's state read soon (a burst is read once)
					if (SiloEventFrame.Flag(data, "in_watchlist") is { } on)
					{
						live.Heard(this, Ids.GuidOf(contentId), on);
					}
					else
					{
						Schedule(contentId, live.Soon, trailing: false);
					}

					break;
				case var change:
					if (change is not ("watched" or "favorite" or "progress"))
					{
						Log.LogDebug("[silo] live updates: a change of a kind this Nixie doesn't know ({Change}); the item is read again", SiloEventFrame.Safe(change));
					}

					Schedule(contentId, live.Soon, trailing: false);
					if (series is not null)
					{
						Schedule(series, live.Soon, trailing: false);
					}

					break;
			}
		}

		private void OnCatalog(SiloEventFrame frame)
		{
			var data = frame.Data;
			if (frame.Event == MetadataUpdated)
			{
				OnMetadata(frame.Size); // 124: a known kind: gathered, one reload once they go quiet, counted hourly
				return;
			}

			if (frame.Event != "catalog.item.changed" || data.ValueKind != JsonValueKind.Object)
			{
				if (frame.Event?.Contains("librar", StringComparison.Ordinal) == true)
				{
					live.LibrariesChangedNow(); // a library itself: the views too
				}
				else
				{
					Log.LogDebug("[silo] live updates: a catalog frame of a kind this Nixie doesn't know ({Kind}); a quiet reload", frame);
				}

				Reload("catalog");
				return;
			}

			if (SiloEventFrame.Text(data, "content_id") is not { } contentId || !Ids.IsContentId(contentId))
			{
				Reload("catalog");
				return;
			}

			var id = Ids.GuidOf(contentId).ToString("N");
			var start = false;
			lock (_lock)
			{
				var set = SiloEventFrame.Text(data, "change") switch { "added" => _added, "removed" => _removed, _ => _updated };
				if (_added.Count + _removed.Count + _updated.Count < MostCatalogIds)
				{
					set.Add(id);
				}
				else
				{
					_catalogOverflow = true;
				}

				if (Ids.LibraryOf(SiloEventFrame.Text(data, "library_id")) is { } library)
				{
					_folders.Add(library.ToString("N"));
				}

				start = !_catalogDue;
				_catalogDue = true;
			}

			if (start)
			{
				Track(FlushCatalogAsync());
			}
		}

		private async Task FlushCatalogAsync()
		{
			try
			{
				await live.Delay(live.CatalogWindow, _cancel.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			LibraryUpdateInfo info;
			lock (_lock)
			{
				info = _catalogOverflow
					? new LibraryUpdateInfo { ItemsAdded = [], ItemsRemoved = [], ItemsUpdated = [], FoldersAddedTo = [], FoldersRemovedFrom = [], CollectionFolders = [] }
					: new LibraryUpdateInfo
					{
						ItemsAdded = [.. _added], ItemsRemoved = [.. _removed], ItemsUpdated = [.. _updated],
						FoldersAddedTo = _added.Count > 0 ? [.. _folders] : [], FoldersRemovedFrom = _removed.Count > 0 ? [.. _folders] : [], CollectionFolders = [],
					};
				_added.Clear();
				_removed.Clear();
				_updated.Clear();
				_folders.Clear();
				_catalogDue = false;
				_catalogOverflow = false;
			}

			live.Publish(this, new LibraryChangedMessage { Data = info });
		}

		// ---- reads of an item's state ----

		/// <summary>
		/// The item's state is read <paramref name="after"/> from now: a soon read already coming stays; a trailing one (progress) starts its wait
		/// again at every frame, and never puts off a soon one. A title more than <see cref="MostPendingReads"/> (waiting, being read, or taken
		/// in <see cref="ReadWindow"/>), or any once the account's budget for the hour is spent (<see cref="SiloBudget.Spent"/>), is a quiet
		/// reload instead, and the reads still waiting go with it.
		/// </summary>
		public void Schedule(string contentId, TimeSpan after, bool trailing)
		{
			long version;
			string? why = null;
			lock (_lock)
			{
				if (_cancel.IsCancellationRequested)
				{
					return;
				}

				if (_due.TryGetValue(contentId, out var pending) && pending.Soon)
				{
					return; // a read is coming soon: it reads what this frame changed
				}

				var now = live.Now();
				while (_taken.Count > 0 && now - _taken.Peek() >= live.ReadWindow)
				{
					_taken.Dequeue();
				}

				var fresh = !_due.ContainsKey(contentId); // not a progress read waiting already
				why = !fresh ? null
					: host.Budget?.Spent == true ? "the hour's requests are spent"
					: _due.Count + _reading >= MostPendingReads || _taken.Count >= MostPendingReads ? $"more than {MostPendingReads} titles changed"
					: null;
				if (why is not null)
				{
					_due.Clear(); // the reads still waiting go too: the reload covers them
					_version++;
					version = -1;
					if (now - _overflowLogged >= live.ReadWindow)
					{
						_overflowLogged = now;
						Log.LogInformation("[silo] live updates: {Why}; a quiet reload in place of the titles' reads", why);
					}
				}
				else
				{
					if (fresh)
					{
						_taken.Enqueue(now);
					}

					version = ++_version;
					_due[contentId] = (version, !trailing);
				}
			}

			if (version < 0)
			{
				Reload("user_state");
				return;
			}

			Track(ReadAfterAsync(contentId, version, after));
		}

		private async Task ReadAfterAsync(string contentId, long version, TimeSpan after)
		{
			try
			{
				await live.Delay(after, _cancel.Token).ConfigureAwait(false);
				lock (_lock)
				{
					if (!_due.TryGetValue(contentId, out var pending) || pending.Version != version)
					{
						return; // a later frame's read took its place
					}

					_due.Remove(contentId);
					_reading++; // counted until it finishes: the cap sees reads queued for a slot
				}

				try
				{
					await _reads.WaitAsync(_cancel.Token).ConfigureAwait(false);
					try
					{
						await ReadAsync(contentId).ConfigureAwait(false);
					}
					finally
					{
						_reads.Release();
					}
				}
				finally
				{
					lock (_lock)
					{
						_reading--;
					}
				}
			}
			catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
			{
				// the sign-in is over
			}
		}

		private async Task ReadAsync(string contentId)
		{
			if (host.Budget?.Spent == true)
			{
				Reload("user_state"); // the hour's requests are spent: markers, the catalog and recommendations come first
				return;
			}

			UserItemDataDto? state;
			try
			{
				using var doc = await host.GetAsync("/api/v2/catalog/items/" + Uri.EscapeDataString(contentId), _cancel.Token).ConfigureAwait(false);
				state = UserDataOf(contentId, doc.RootElement);
				if (WatchlistOf(doc.RootElement) is { } on)
				{
					live.Heard(this, Ids.GuidOf(contentId), on); // 1.12 (B6): its watchlist mark too
				}
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Refused)
			{
				return; // the session is over: its end stops this sign-in's updates
			}
			catch (SiloException ex)
			{
				Log.LogInformation("[silo] live updates: a changed title couldn't be read ({Failure} {Status}); a quiet reload", ex.Failure, ex.Status);
				Reload("user_state");
				return;
			}

			if (state is null)
			{
				Reload("user_state");
				return;
			}

			live.Publish(this, new UserDataChangedMessage { Data = new UserDataChangeInfo { UserId = Target.UserId, UserDataList = [state] } });
		}

		/// <summary>
		/// A quiet reload of a channel: its empty message (UserDataChanged with no item: Home's saved rows go stale; LibraryChanged with nothing
		/// named: the library index is checked later too). At most one per channel in <see cref="ReloadEvery"/>.
		/// </summary>
		private void Reload(string channel)
		{
			TimeSpan? later = null;
			lock (_lock)
			{
				var now = live.Now();
				if (_reloaded.TryGetValue(channel, out var last) && now - last < live.ReloadEvery)
				{
					// 124: inside the window of the reload before: not sent now, and not lost: one more when the window ends (a page
					// may have read its rows between that reload and this change). One waiting covers every ask until it goes
					if (!_reloadWaiting.Add(channel))
					{
						return;
					}

					var left = live.ReloadEvery - (now - last);
					later = left > live.ReloadEvery ? live.ReloadEvery : left; // a clock stepped back never makes the wait longer
				}
				else
				{
					_reloaded[channel] = now;
				}
			}

			if (later is { } wait)
			{
				Track(ReloadAfterAsync(channel, wait));
				return;
			}

			SendReload(channel);
		}

		private readonly HashSet<string> _reloadWaiting = new(StringComparer.Ordinal);

		private async Task ReloadAfterAsync(string channel, TimeSpan wait)
		{
			try
			{
				await live.Delay(wait, _cancel.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			lock (_lock)
			{
				_reloadWaiting.Remove(channel);
				_reloaded[channel] = live.Now();
			}

			SendReload(channel);
		}

		// ---- 124: titles' details changed (catalog / metadata.updated) ----

		private bool _metadataDue;
		private DateTimeOffset _metadataFirst, _metadataLast, _metadataSaid = DateTimeOffset.MinValue;
		private int _metadataCount, _metadataLargest;

		/// <summary>
		/// A <see cref="MetadataUpdated"/> frame: no request and no reload of its own. The frames are gathered: one quiet reload of
		/// the catalog once none came for <see cref="MetadataQuiet"/>, and at least one every <see cref="MetadataAtLeast"/> while they
		/// keep coming. The log has one line for the first, then one count every <see cref="MetadataCountEvery"/> (with the largest
		/// frame's size), never a line a frame: a day of scans wrote 939.
		/// </summary>
		private void OnMetadata(int size)
		{
			var start = false;
			(int Count, int Largest, double Minutes)? count = null;
			var first = false;
			lock (_lock)
			{
				if (_cancel.IsCancellationRequested)
				{
					return;
				}

				var now = live.Now();
				_metadataCount++;
				_metadataLargest = Math.Max(_metadataLargest, size);
				_metadataLast = now;
				if (!_metadataDue)
				{
					_metadataDue = true;
					_metadataFirst = now;
					start = true;
				}

				if (_metadataSaid == DateTimeOffset.MinValue)
				{
					first = true;
				}
				else if (now - _metadataSaid >= live.MetadataCountEvery)
				{
					count = (_metadataCount, _metadataLargest, (now - _metadataSaid).TotalMinutes);
				}

				if (first || count is not null)
				{
					_metadataSaid = now;
					_metadataCount = 0;
					_metadataLargest = 0;
				}
			}

			if (first)
			{
				Log.LogInformation("[silo] live updates: the server says titles' details changed ({Kind}, {Bytes} bytes); Home and the library look again once these go quiet, and they are counted here once an hour",
					MetadataUpdated, size);
			}
			else if (count is { } said)
			{
				Log.LogInformation("[silo] live updates: {Count} {Kind} frame(s) in the last {Minutes:0} min (the largest {Bytes} bytes)", said.Count, MetadataUpdated, said.Minutes, said.Largest);
			}

			if (start)
			{
				Track(FlushMetadataAsync());
			}
		}

		private async Task FlushMetadataAsync()
		{
			try
			{
				while (true)
				{
					TimeSpan wait;
					lock (_lock)
					{
						var quiet = _metadataLast + live.MetadataQuiet;
						var most = _metadataFirst + live.MetadataAtLeast;
						wait = (quiet < most ? quiet : most) - live.Now();
						if (wait <= TimeSpan.Zero)
						{
							_metadataDue = false; // the next frame starts the next gathering
							break;
						}
					}

					await live.Delay(wait, _cancel.Token).ConfigureAwait(false);
				}
			}
			catch (OperationCanceledException)
			{
				return;
			}

			Reload("catalog");
		}

		private void SendReload(string channel)
		{
			live.Publish(this, channel == "catalog"
				? new LibraryChangedMessage { Data = new LibraryUpdateInfo { ItemsAdded = [], ItemsRemoved = [], ItemsUpdated = [], FoldersAddedTo = [], FoldersRemovedFrom = [], CollectionFolders = [] } }
				: new UserDataChangedMessage { Data = new UserDataChangeInfo { UserId = Target.UserId, UserDataList = [] } });
		}
	}

	private void LibrariesChangedNow()
	{
		if (OnLibrariesChanged is { } seam)
		{
			seam();
		}
		else
		{
			_client?.ForgetViews(); // S2: the views are read again at the next ask, and the top bar is told
		}
	}
}
