using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S7): what Silo's events socket needs of the native session: Silo's own address, the account's request budget, and
/// the session's authenticated requests. No token passes through here: the ticket stands for one handshake only.
/// </summary>
public interface ISiloEventsHost
{
	/// <summary>Silo's own address (http or https), which the socket's address is made from.</summary>
	string SiloUrl { get; }

	/// <summary>The account's one request budget: a handshake waits out a pause it holds and counts in it. Null for none.</summary>
	SiloBudget? Budget { get; }

	/// <summary>An authenticated read of Silo's own API as the session's profile; the answer's JSON object, to dispose.</summary>
	Task<JsonDocument> GetAsync(string pathAndQuery, CancellationToken cancellationToken);

	/// <summary>createEventsSocketTicket as the session's profile.</summary>
	Task<SiloEventsTicket> TicketAsync(CancellationToken cancellationToken);
}

/// <summary>Nixie 1.11 (silo, S7): what <see cref="SiloEventsSocket"/> tells its owner. Called on the socket's own thread, one at a time.</summary>
public interface ISiloEventsListener
{
	/// <summary>A connection said hello. <paramref name="again"/>: not the socket's first; <paramref name="gap"/>: how long there was none.</summary>
	void OnConnected(bool again, TimeSpan gap);

	/// <summary>A frame of the socket's protocol, read: a snapshot, an event, or a kind this Nixie doesn't know.</summary>
	void OnFrame(SiloEventFrame frame);

	/// <summary>A frame that couldn't be read (not JSON, binary, too big); its channel when that much could be read.</summary>
	void OnUnreadable(string? channel);

	/// <summary>The socket gave up for good (it doesn't dial again): <paramref name="why"/>.</summary>
	void OnEnded(SiloEventsEnd why);
}

/// <summary>Why <see cref="SiloEventsSocket"/> stopped dialling.</summary>
public enum SiloEventsEnd
{
	/// <summary>Stopped by its owner (a sign-out, another sign-in, the app closing).</summary>
	Stopped,

	/// <summary>Silo's live updates are off, refused, or missing on this server.</summary>
	Off,

	/// <summary>The native session is over (Silo refused it, and its refresh).</summary>
	SessionOver,
}

/// <summary>Nixie 1.11 (silo, S7): getEventsCapabilities' answer (EventsCapabilities), the parts Nixie uses.</summary>
public sealed record SiloEventsCapabilities(string State, bool Allowed, bool DeclaredChannels, bool SubscribeFrame, IReadOnlyList<string> Channels)
{
	/// <summary>Live updates can be used: <c>available</c> and allowed for this sign-in.</summary>
	public bool On => State == "available" && Allowed;

	internal static SiloEventsCapabilities Read(JsonElement root)
	{
		var channels = new List<string>();
		if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("channels", out var list) && list.ValueKind == JsonValueKind.Array)
		{
			channels.AddRange(list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));
		}

		return new SiloEventsCapabilities(SiloEventFrame.Text(root, "state") ?? "", SiloEventFrame.Flag(root, "allowed") == true,
			SiloEventFrame.Flag(root, "declared_channels") == true, SiloEventFrame.Flag(root, "subscribe_frame") != false, channels);
	}
}

/// <summary>
/// Nixie 1.11 (silo, S7): one frame of Silo's events socket (<c>silo.events.v2</c>): its <c>type</c> (<c>hello</c>, <c>subscribed</c>,
/// <c>snapshot</c>, <c>event</c>, <c>error</c>...), and for an event its <c>channel</c>, its <c>event</c> name and its <c>data</c>.
/// <see cref="ToString"/> names the kind only, never the payload.
/// </summary>
public sealed class SiloEventFrame
{
	private SiloEventFrame(string type, string? channel, string? name, JsonElement root, int size)
	{
		Type = type;
		Channel = channel;
		Event = name;
		Root = root;
		Size = size;
	}

	/// <summary>The frame's length as it came, in bytes of UTF-8 (for the hourly count of a kind that comes in bursts; never its text).</summary>
	public int Size { get; }

	public string Type { get; }

	public string? Channel { get; }

	public string? Event { get; }

	/// <summary>The whole frame (a JSON object, cloned: it outlives the read).</summary>
	public JsonElement Root { get; }

	/// <summary>The frame's <c>data</c>; <see cref="JsonValueKind.Undefined"/> when it has none.</summary>
	public JsonElement Data => Root.TryGetProperty("data", out var data) ? data : default;

	public override string ToString() => $"SiloEventFrame {{ type: {Safe(Type)}, channel: {Safe(Channel)}, event: {Safe(Event)} }}";

	/// <summary>
	/// A frame from its UTF-8 text: null when it isn't a JSON object with a string <c>type</c>; <paramref name="channel"/> is its channel
	/// whenever that much could be read.
	/// </summary>
	public static SiloEventFrame? Parse(ReadOnlySpan<byte> utf8, out string? channel)
	{
		channel = null;
		try
		{
			var reader = new Utf8JsonReader(utf8);
			using var doc = JsonDocument.ParseValue(ref reader);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return null;
			}

			channel = Text(root, "channel");
			return Text(root, "type") is { Length: > 0 } type ? new SiloEventFrame(type, channel, Text(root, "event"), root.Clone(), utf8.Length) : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>A string member of an object; null when absent or not a string.</summary>
	public static string? Text(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	/// <summary>A true/false member of an object; null when absent or not a boolean.</summary>
	public static bool? Flag(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;

	/// <summary>A server's word, fit for a log line: at most 40 characters of letters, digits and <c>._:-</c>.</summary>
	public static string Safe(string? text) =>
		text is null ? "none" : new string([.. text.Take(40).Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-' ? c : '?')]);
}

/// <summary>
/// Nixie 1.11 (silo, S7): Silo's events socket for a native sign-in (briefs\silo\moonfin-approach.md "Realtime"), in place of the Jellyfin
/// websocket:
/// <list type="number">
/// <item><b>Capabilities</b> (<c>GET /api/v2/events/capabilities</c>), once: live updates that are off, refused or missing end it quietly.</item>
/// <item><b>A ticket</b> (<c>POST /api/v2/events/ws-ticket</c>) for every handshake: single-use, about 30 s.</item>
/// <item><b>The socket</b> (<c>GET /api/v2/events/ws?channels=user_state,catalog</c>), offering the subprotocols <c>silo.events.v2</c> and
/// <c>silo.ticket.&lt;ticket&gt;</c>: the ticket is never in the address, a log or a message. A hello asking for a subscription gets one.</item>
/// <item><b>Again:</b> a connection Silo ends at its lifetime (<c>4003</c>) is made again at once with a new ticket; any other end waits
/// 1, 2, 4… up to 60 s (and what Silo asks for in Retry-After). A connection that stops answering is given up after its lifetime.</item>
/// <item><b>The end:</b> a session Silo refuses (and its refresh) ends it, as does its owner (<see cref="StopAsync"/>): a sign-out, another
/// sign-in, the app closing.</item>
/// </list>
/// Frames go to the <see cref="ISiloEventsListener"/>; nothing here reads their meaning (<see cref="SiloLive"/> does).
/// </summary>
public sealed class SiloEventsSocket : IAsyncDisposable
{
	public const string Protocol = "silo.events.v2";
	public const string TicketPrefix = "silo.ticket.";
	public const string CapabilitiesPath = "/api/v2/events/capabilities";
	public const string SocketPath = "/api/v2/events/ws";

	/// <summary>The channels Nixie listens to: a profile's marks and progress, and the catalog's titles.</summary>
	public static IReadOnlyList<string> Channels { get; } = ["user_state", "catalog"];

	/// <summary>The longest wait between two tries.</summary>
	public static readonly TimeSpan MostBackoff = TimeSpan.FromSeconds(60);

	/// <summary>A connection that lasted this long was a good one: the next try waits the shortest time again.</summary>
	internal static readonly TimeSpan SteadyFor = TimeSpan.FromSeconds(60);

	/// <summary>A connection lives no longer than its ticket's <c>max_connection_seconds</c> and this (one that stopped answering).</summary>
	internal static readonly TimeSpan LifetimeSlack = TimeSpan.FromSeconds(30);

	/// <summary>The lifetime assumed when a ticket names none.</summary>
	internal static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(10);

	/// <summary>A frame bigger than this isn't read (the socket is dialled again).</summary>
	internal const int MostFrameBytes = 1 << 20;

	/// <summary>Silo's close code at the end of a connection's lifetime (or its token's).</summary>
	public const int LifetimeEnded = 4003;

	/// <summary>Silo's close code when the connection's login session signed out.</summary>
	public const int CredentialInvalid = 4002;

	private readonly ISiloEventsHost _host;
	private readonly ISiloEventsListener _listener;
	private readonly ILogger _logger;
	private readonly CancellationTokenSource _stop = new();
	private readonly Lock _gate = new();
	private Task? _loop;
	private WebSocket? _socket;
	private int _handshakes;

	public SiloEventsSocket(ISiloEventsHost host, ISiloEventsListener listener, ILogger? logger = null)
	{
		_host = host;
		_listener = listener;
		_logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
	}

	// ---- seams (tests) ----

	/// <summary>Opens a websocket to the address, offering the subprotocols; the default is <see cref="ClientWebSocket"/>.</summary>
	internal Func<Uri, IReadOnlyList<string>, CancellationToken, Task<WebSocket>> Connect { get; init; } = ConnectAsync;

	internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = (wait, ct) => Task.Delay(wait, ct);

	/// <summary>0 to 1: where in its ±20% a wait falls.</summary>
	internal Func<double> Jitter { get; init; } = Random.Shared.NextDouble;

	internal TimeProvider Time { get; init; } = TimeProvider.System;

	/// <summary>A lifetime's end (4003) is dialled again at once only after a connection this long; a shorter one waits as any other end.</summary>
	internal TimeSpan ShortestLifetime { get; init; } = TimeSpan.FromSeconds(10);

	/// <summary>Handshakes made (tests).</summary>
	internal int Handshakes => Volatile.Read(ref _handshakes);

	// 1.12.3 logs: Silo ends every connection at its lifetime (5 minutes on Silo's), and each end and reconnect was two lines,
	// about 220 a day. A lifetime's end whose reconnect says hello is counted, and the count logged once an hour (and at the
	// end); one whose reconnect fails is logged at once, with the failure. Only the loop's own flow touches these.
	/// <summary>How often the count of lifetime ends that reconnected at once is logged.</summary>
	internal static readonly TimeSpan RenewalsLoggedEvery = TimeSpan.FromHours(1);

	private int _renewals;
	private DateTimeOffset _renewalsSince;

	private void CountRenewal()
	{
		_renewals++;
		if (Time.GetUtcNow() - _renewalsSince >= RenewalsLoggedEvery)
		{
			LogRenewals();
		}
	}

	private void LogRenewals()
	{
		var now = Time.GetUtcNow();
		if (_renewals > 0)
		{
			_logger.LogInformation("[silo] live updates: Silo renewed the connection {Count} time(s) in the last {Minutes} min (each at its lifetime's end, connected again at once)",
				_renewals, (int)(now - _renewalsSince).TotalMinutes);
		}

		_renewals = 0;
		_renewalsSince = now;
	}
	// end 1.12.3 logs

	/// <summary>Dialling, connected or waiting to dial again.</summary>
	public bool Running => _loop is { IsCompleted: false };

	/// <summary>Done when the socket has stopped for good.</summary>
	public Task Completion => _loop ?? Task.CompletedTask;

	/// <summary>Starts dialling (once).</summary>
	public void Start()
	{
		lock (_gate)
		{
			_loop ??= Task.Run(() => RunAsync(_stop.Token));
		}
	}

	/// <summary>Closes the socket (a normal close, bounded) and stops dialling. Never throws.</summary>
	public async Task StopAsync()
	{
		if (_socket is { State: WebSocketState.Open } open)
		{
			try
			{
				using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(2));
				await open.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", bound.Token).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or IOException)
			{
				// it's going anyway
			}
		}

		await _stop.CancelAsync().ConfigureAwait(false);
		try
		{
			await Completion.ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is OperationCanceledException)
		{
		}
	}

	public async ValueTask DisposeAsync()
	{
		await StopAsync().ConfigureAwait(false);
		_stop.Dispose();
	}

	/// <summary>The socket's address on Silo's: ws for http, wss for https; the channels declared on it when Silo takes them so.</summary>
	public static Uri SocketUri(string siloUrl, bool declared, IReadOnlyList<string> channels)
	{
		var builder = new UriBuilder(siloUrl.TrimEnd('/') + SocketPath);
		builder.Scheme = builder.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
		builder.Query = declared && channels.Count > 0 ? "channels=" + string.Join(",", channels) : "";
		return builder.Uri;
	}

	/// <summary>The wait before try <paramref name="attempt"/> (1, 2, 4… seconds up to <see cref="MostBackoff"/>, ±20%).</summary>
	public static TimeSpan Backoff(int attempt, double jitter)
	{
		var seconds = Math.Min(MostBackoff.TotalSeconds, Math.Pow(2, Math.Clamp(attempt, 1, 16) - 1));
		return TimeSpan.FromSeconds(seconds * (0.8 + 0.4 * Math.Clamp(jitter, 0, 1)));
	}

	/// <summary>
	/// Whether a refusal ends the socket for good: a session Silo refuses (<see cref="SiloEventsEnd.SessionOver"/>), or live updates refused,
	/// missing or needing a newer Nixie (a 4xx other than 408, 409, 425 and 429: <see cref="SiloEventsEnd.Off"/>). Null: try again later.
	/// </summary>
	internal static SiloEventsEnd? EndOf(SiloException ex) => ex.Failure switch
	{
		SiloFailure.Refused => SiloEventsEnd.SessionOver,
		SiloFailure.Busy or SiloFailure.Unreachable or SiloFailure.Malformed => null,
		_ when ex.Status is >= 400 and < 500 and not (408 or 409 or 425 or 429) => SiloEventsEnd.Off,
		_ => null,
	};

	private async Task RunAsync(CancellationToken ct)
	{
		var why = SiloEventsEnd.Stopped;
		try
		{
			why = await LoopAsync(ct).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			why = SiloEventsEnd.Stopped;
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] live updates stopped ({Error})", ex.GetType().Name);
			why = SiloEventsEnd.Off;
		}

		LogRenewals(); // 1.12.3 logs: the count since the last one, at the end

		try
		{
			_listener.OnEnded(why);
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] live updates: their end couldn't be taken ({Error})", ex.GetType().Name);
		}
	}

	private async Task<SiloEventsEnd> LoopAsync(CancellationToken ct)
	{
		// capabilities, once (tried again while Silo can't answer)
		SiloEventsCapabilities caps;
		for (var attempt = 0; ; attempt++)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				using var doc = await _host.GetAsync(CapabilitiesPath, ct).ConfigureAwait(false);
				caps = SiloEventsCapabilities.Read(doc.RootElement);
				break;
			}
			catch (SiloException ex) when (EndOf(ex) is { } end)
			{
				LogEnd(end, "capabilities", ex);
				return end;
			}
			catch (SiloException ex)
			{
				await WaitAsync(attempt + 1, ex.RetryAfter, ct).ConfigureAwait(false);
			}
		}

		var channels = Channels.Where(caps.Channels.Contains).ToList();
		if (!caps.On || channels.Count == 0)
		{
			_logger.LogInformation("[silo] Silo's live updates are off on this server ({State}); rows follow other apps' marks on the next visit", SiloEventFrame.Safe(caps.State));
			return SiloEventsEnd.Off;
		}

		var tries = 0;
		TimeSpan? asked = null;
		DateTimeOffset? lastEnded = null;
		var connected = false;
		// 1.12.3 logs: a lifetime's end not logged yet (how it ended): counted once its reconnect says hello, logged with the failure if it doesn't
		string? renewing = null;
		_renewalsSince = Time.GetUtcNow();
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			if (tries > 0)
			{
				await WaitAsync(tries, asked, ct).ConfigureAwait(false); // the longer of the backoff and what Silo asked for, once
			}

			asked = null;
			// the review's Minor 4: a pause the account's budget holds is waited out before the ticket, not between it and the handshake
			// (a ticket lasts about 30 s; a longer hold left it spent)
			if (_host.Budget is { } budget)
			{
				await budget.WaitAsync(ct).ConfigureAwait(false);
			}

			SiloEventsTicket ticket;
			try
			{
				ticket = await _host.TicketAsync(ct).ConfigureAwait(false);
			}
			catch (SiloException ex) when (EndOf(ex) is { } end)
			{
				RenewalFailed(ref renewing, $"its new ticket was refused ({ex.Status})");
				LogEnd(end, "ticket", ex);
				return end;
			}
			catch (SiloException ex)
			{
				tries++;
				asked = ex.RetryAfter;
				RenewalFailed(ref renewing, $"its new ticket failed ({ex.Status} {SiloEventFrame.Safe(ex.Code)}); again {Again(tries)}");
				continue;
			}

			var ended = await ConnectionAsync(ticket, caps, channels, connected, lastEnded, renewal: renewing is not null, ct).ConfigureAwait(false);
			connected |= ended.Hello;
			lastEnded = Time.GetUtcNow();
			if (!ended.Hello)
			{
				RenewalFailed(ref renewing, "dialling again failed");
			}

			renewing = null;
			// the lifetime's end is the usual one: at once (but not for a "lifetime" of seconds, which would dial in a loop); a connection
			// that lasted is a good one: the shortest wait; else longer each time
			tries = ended.Code == LifetimeEnded && ended.Lasted >= ShortestLifetime ? 0 : ended.Lasted >= SteadyFor ? 1 : tries + 1;
			if (tries == 0 && ended.Code == LifetimeEnded && ended.Hello)
			{
				if (IsRenewal(ended.Lasted, ticket.MaxConnectionSeconds))
				{
					renewing = ended.How; // 1.12.3 logs: said with its reconnect's failure, or counted once it says hello
					continue;
				}

				// 1.12.3 (the logs review's Minor 2): a "lifetime's end" well short of the lifetime is no renewal: said at once (a storm of
				// them showed only in the hour's count), and dialled again at once as before
				_logger.LogInformation("[silo] live updates: the socket closed ({How}) after {Seconds} s, short of its lifetime; again {When}", ended.How,
					((int)ended.Lasted.TotalSeconds).ToString(CultureInfo.InvariantCulture), Again(tries));
				continue;
			}

			_logger.LogInformation("[silo] live updates: the socket closed ({How}); again {When}", ended.How, Again(tries));
		}
	}

	/// <summary>
	/// 1.12.3 (the logs review's Minor 2): whether a connection Silo ended at its lifetime (<see cref="LifetimeEnded"/>) is one of the hour's
	/// routine renewals: it lasted <see cref="SteadyFor"/> at least, or most of its ticket's lifetime (<paramref name="maxConnectionSeconds"/>,
	/// 0: none named). Any shorter one is said at once.
	/// </summary>
	internal static bool IsRenewal(TimeSpan lasted, int maxConnectionSeconds) =>
		lasted >= SteadyFor || (maxConnectionSeconds > 0 && lasted.TotalSeconds >= maxConnectionSeconds * 0.9);

	private static string Again(int tries) =>
		tries == 0 ? "at once" : $"in about {Backoff(tries, 0.5).TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s";

	/// <summary>1.12.3 logs: a lifetime's end whose reconnect failed is said at once, with how.</summary>
	private void RenewalFailed(ref string? renewing, string how)
	{
		if (renewing is null)
		{
			return;
		}

		_logger.LogInformation("[silo] live updates: the socket closed ({How}) at its lifetime's end, and {Failed}", renewing, how);
		renewing = null;
	}

	private Task WaitAsync(int attempt, TimeSpan? asked, CancellationToken ct)
	{
		var wait = Backoff(attempt, Jitter());
		return Delay(asked is { } more && more > wait ? more : wait, ct);
	}

	private void LogEnd(SiloEventsEnd end, string step, SiloException ex)
	{
		if (end == SiloEventsEnd.SessionOver)
		{
			_logger.LogInformation("[silo] live updates ended with the session (its {Step} was refused)", step);
		}
		else
		{
			_logger.LogInformation("[silo] Silo's live updates are off for this sign-in ({Step}: {Status} {Code})", step, ex.Status, SiloEventFrame.Safe(ex.Code));
		}
	}

	private readonly record struct Ended(string How, int? Code, bool Hello, TimeSpan Lasted);

	private async Task<Ended> ConnectionAsync(SiloEventsTicket ticket, SiloEventsCapabilities caps, IReadOnlyList<string> channels, bool again, DateTimeOffset? lastEnded,
		bool renewal, CancellationToken ct)
	{
		WebSocket socket;
		var opened = Time.GetUtcNow();
		try
		{
			socket = await Connect(SocketUri(_host.SiloUrl, caps.DeclaredChannels, channels), [Protocol, TicketPrefix + ticket.Ticket], ct).ConfigureAwait(false);
		}
		catch (Exception ex) when (!ct.IsCancellationRequested && ex is WebSocketException or HttpRequestException or IOException or ArgumentException or OperationCanceledException)
		{
			_host.Budget?.Count();
			return new Ended($"handshake refused: {ex.GetType().Name}{(ex is HandshakeRefused refused ? " " + refused.Status : "")}", null, false, TimeSpan.Zero);
		}

		_host.Budget?.Count();
		Interlocked.Increment(ref _handshakes);
		_socket = socket;
		var hello = false;
		using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);
		life.CancelAfter((ticket.MaxConnectionSeconds > 0 ? TimeSpan.FromSeconds(ticket.MaxConnectionSeconds) : DefaultLifetime) + LifetimeSlack);
		var buffer = new byte[16 * 1024];
		try
		{
			while (true)
			{
				var (type, bytes) = await ReceiveAsync(socket, buffer, life.Token).ConfigureAwait(false);
				if (type == WebSocketMessageType.Close)
				{
					var code = (int?)socket.CloseStatus;
					return new Ended($"closed {code?.ToString(CultureInfo.InvariantCulture) ?? "without a code"} {SiloEventFrame.Safe(socket.CloseStatusDescription)}", code, hello, Time.GetUtcNow() - opened);
				}

				if (bytes is null)
				{
					_listener.OnUnreadable(null); // too big: not read, and the socket is dialled again
					socket.Abort();
					return new Ended("a frame too big", null, hello, Time.GetUtcNow() - opened);
				}

				if (type != WebSocketMessageType.Text || SiloEventFrame.Parse(bytes, out var channel) is not { } frame)
				{
					_listener.OnUnreadable(type == WebSocketMessageType.Text ? Read(bytes) : null);
					continue;
				}

				switch (frame.Type)
				{
					case "hello":
						hello = true;
						if (SiloEventFrame.Text(frame.Root, "required_action") == "subscribe" || !caps.DeclaredChannels)
						{
							await SubscribeAsync(socket, channels, life.Token).ConfigureAwait(false);
						}

						if (renewal)
						{
							CountRenewal(); // 1.12.3 logs: the lifetime's routine end and its reconnect, in the hour's count
						}
						else
						{
							_logger.LogInformation("[silo] live updates: connected");
						}

						_listener.OnConnected(again, lastEnded is { } last ? Time.GetUtcNow() - last : TimeSpan.Zero);
						break;
					case "subscribed":
						if (frame.Root.TryGetProperty("rejected", out var rejected) && rejected.ValueKind == JsonValueKind.Array && rejected.GetArrayLength() > 0)
						{
							_logger.LogInformation("[silo] live updates: Silo refused {Count} channel(s): {Channels}", rejected.GetArrayLength(),
								string.Join(", ", rejected.EnumerateArray().Select(x => SiloEventFrame.Safe(SiloEventFrame.Text(x, "channel")))));
						}

						break;
					case "error":
						_logger.LogInformation("[silo] live updates: Silo said {Code}", SiloEventFrame.Safe(SiloEventFrame.Text(frame.Root, "code")));
						break;
					default:
						_listener.OnFrame(frame);
						break;
				}
			}
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			socket.Abort(); // past its lifetime with no end from Silo: a connection that stopped answering (a sleep, a network gone)
			return new Ended("no answer past its lifetime", null, hello, Time.GetUtcNow() - opened);
		}
		catch (Exception ex) when (!ct.IsCancellationRequested && ex is WebSocketException or IOException or ObjectDisposedException)
		{
			return new Ended($"dropped ({ex.GetType().Name})", null, hello, Time.GetUtcNow() - opened);
		}
		finally
		{
			_socket = null;
			socket.Dispose();
		}
	}

	// the channel of a frame that isn't wholly readable, when its start reads (else null)
	private static string? Read(byte[] bytes)
	{
		_ = SiloEventFrame.Parse(bytes, out var channel);
		return channel;
	}

	private static async Task SubscribeAsync(WebSocket socket, IReadOnlyList<string> channels, CancellationToken ct)
	{
		var frame = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["type"] = "subscribe", ["channels"] = channels });
		await socket.SendAsync(frame, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
	}

	// one whole message; (Close, null) at the close; (type, null) for one bigger than MostFrameBytes
	private static async Task<(WebSocketMessageType Type, byte[]? Bytes)> ReceiveAsync(WebSocket socket, byte[] buffer, CancellationToken ct)
	{
		using var message = new MemoryStream();
		while (true)
		{
			var result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
			if (result.MessageType == WebSocketMessageType.Close)
			{
				return (WebSocketMessageType.Close, null);
			}

			if (message.Length + result.Count > MostFrameBytes)
			{
				return (result.MessageType, null);
			}

			message.Write(buffer, 0, result.Count);
			if (result.EndOfMessage)
			{
				return (result.MessageType, message.ToArray());
			}
		}
	}

	/// <summary>The handshake's HTTP status, when Silo refused it (a stale ticket is 401).</summary>
	internal sealed class HandshakeRefused(int status) : IOException("the handshake was refused")
	{
		public int Status { get; } = status;
	}

	private static async Task<WebSocket> ConnectAsync(Uri uri, IReadOnlyList<string> protocols, CancellationToken ct)
	{
		var socket = new ClientWebSocket();
		foreach (var protocol in protocols)
		{
			socket.Options.AddSubProtocol(protocol);
		}

		socket.Options.CollectHttpResponseDetails = true; // the status of a refused handshake, for the log
		socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
		socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(20); // a connection that stops answering pings is given up
		using var bound = CancellationTokenSource.CreateLinkedTokenSource(ct);
		bound.CancelAfter(TimeSpan.FromSeconds(15));
		try
		{
			await socket.ConnectAsync(uri, bound.Token).ConfigureAwait(false);
		}
		catch (WebSocketException) when (socket.HttpStatusCode is var status && (int)status is >= 300)
		{
			socket.Dispose();
			throw new HandshakeRefused((int)status);
		}
		catch
		{
			socket.Dispose();
			throw;
		}

		if (socket.SubProtocol != Protocol)
		{
			socket.Abort();
			socket.Dispose();
			throw new WebSocketException("Silo chose another protocol");
		}

		return socket;
	}
}
