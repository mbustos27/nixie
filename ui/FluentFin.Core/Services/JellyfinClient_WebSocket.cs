﻿using System.Reactive.Disposables;
using System.Reactive.Linq;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

public partial class JellyfinClient
{
	private JellyfinWebSocketClient? _webSocket;

	public IObservable<T> ObserveWebSocket<T>() where T : class, IOutboundWebSocketMessage, new()
	{
		// 1.14.5 (remote, the review of 0bc126d0, m3): a remote command straight from the socket would skip the sender check
		if (RemoteSender.IsRemoteCommandType(typeof(T)))
		{
			throw new NotSupportedException($"{typeof(T).Name} is a remote command: take it from the app's server messages, which check who sent it (RemoteSender)");
		}

		return Observable.Create<T>(observer => _webSocket?.Subscribe<T>(observer.OnNext) ?? Disposable.Empty);
	}

	private void StartWebSocketConnection()
	{
		// settings are recreated on every login, so the socket client is too
		StopWebSocket();
		var socket = new JellyfinWebSocketClient(_settings, new JellyfinWebSocketOptions
		{
			PeriodicMessageInterval = TimeSpan.FromSeconds(1.5),
			IdleTimeout = Timeout.InfiniteTimeSpan
		});
		_webSocket = socket;
		socket.ErrorOccurred += (_, e) => logger.LogError(e.Content, "WebSocket error");
		socket.StateChanged += (_, e) => logger.LogInformation(e.Error, "WebSocket {State}", e.State);
		// 1.14.5 (remote): a remote command reaches the app only from this account (RemoteSender); the rest passes untouched
		var me = UserId;
		var serverMajor = _serverMajor;
		socket.SubscribeAll(message => ForwardServerMessage(message, me, serverMajor, () => ReferenceEquals(_webSocket, socket)));
		socket.Subscribe<Jellyfin.Sdk.Generated.Models.UserUpdatedMessage>(OnUserUpdated);
		socket.Subscribe<Jellyfin.Sdk.Generated.Models.LibraryChangedMessage>(OnLibraryChanged);
		// 1.6.1 (the 1.5.1 review): the socket dials again with the token it has, and the server refuses it every time once the
		// sign-in ended: it stops then, and the next sign-in starts a new one (Initialize)
		_stopWhenSignInEnds = () =>
		{
			if (SignInState.Ended && StopWebSocket(socket))
			{
				logger.LogInformation("[sign-in] the sign-in ended: the websocket stops until the next sign-in");
			}
		};
		SignInState.Changed += _stopWhenSignInEnds;
		// 1.12.2 (sess): another sign-in takes over: a native Silo one (its client never comes here, so the line above never stopped it),
		// or another server or user. The owner's 1.12.0 log: after a Jellyfin sign-out then a native Silo sign-in, this socket redialled
		// the old server with the ended token for minutes. The same user signing in again keeps it until Initialize starts the new one.
		var mine = HomeCache.FileKey(BaseUrl, UserId);
		_stopWhenAnotherSignsIn = (url, user) =>
		{
			if ((SessionInfo.Kind != ServerSessionKind.Jellyfin || HomeCache.FileKey(url, user) != mine) && StopWebSocket(socket))
			{
				logger.LogInformation("[sign-in] another sign-in took over: the websocket stops");
			}
		};
		homeCache.SigningIn += _stopWhenAnotherSignsIn;
	}

	private Action? _stopWhenSignInEnds;
	private Action<string, Guid>? _stopWhenAnotherSignsIn;

	// 1.14.5 (remote): the server's major version, read only when a command with no known sender comes (rare), so the sign-in
	// asks nothing more; a failed read is asked again after a few minutes (ServerMajorRead). Initialize makes a new one.
	private ServerMajorRead _serverMajor = ServerMajorRead.None;
	private readonly Lock _forwarding = new();

	/// <summary>
	/// 1.14.5 (remote): hands a socket message to the app (<c>socketMessageSender</c>) unless it is a remote command from another
	/// account, or one with no known sender on a server below 12 (<see cref="RemoteSender"/>). A dropped one is logged with a
	/// short hash of its sender, never a name or an id.
	/// </summary>
	internal void ForwardServerMessage(IOutboundWebSocketMessage message, Guid me, ServerMajorRead serverMajor, Func<bool>? stillCurrent = null)
	{
		// a failed read counts as below 12 (0) for a few minutes; before a read, Judge asks for one only if it needs it
		var verdict = RemoteSender.Judge(message, me, serverMajor.Known);
		if (verdict == RemoteSender.Verdict.NeedsServerVersion)
		{
			_ = ForwardOnceTheVersionIsKnown(message, me, serverMajor, stillCurrent);
			return;
		}

		Settle(message, verdict);
	}

	private async Task ForwardOnceTheVersionIsKnown(IOutboundWebSocketMessage message, Guid me, ServerMajorRead serverMajor, Func<bool>? stillCurrent)
	{
		try
		{
			var major = await serverMajor.Read(); // never throws; null (not read) counts as below 12
			if (stillCurrent?.Invoke() == false)
			{
				logger.LogInformation("[remote] {Command} was dropped: the sign-in it came for has ended", RemoteSender.Describe(message));
				return;
			}

			Settle(message, RemoteSender.Judge(message, me, major ?? 0));
		}
		catch (Exception ex)
		{
			// off the socket's own thread: what the app does with the message must not end up unobserved
			logger.LogError(ex, "[remote] {Command} could not be handed on", RemoteSender.Describe(message));
		}
	}

	private void Settle(IOutboundWebSocketMessage message, RemoteSender.Verdict verdict)
	{
		switch (verdict)
		{
			case RemoteSender.Verdict.Take:
				lock (_forwarding) // the socket's thread and a version read's continuation never hand messages on at once
				{
					socketMessageSender.OnNext(message);
				}
				break;
			case RemoteSender.Verdict.FromAnotherAccount:
				RemoteSender.IsRemoteCommand(message, out var sender, out _);
				logger.LogWarning("[remote] {Command} from another account was dropped (sender {Sender})", RemoteSender.Describe(message), RemoteSender.ShortHash(sender));
				break;
			default:
				logger.LogInformation("[remote] {Command} with no known sender was dropped: this server (below {Major}) doesn't check who sends it",
					RemoteSender.Describe(message), RemoteSender.ChecksOwnershipFromMajor);
				break;
		}
	}

	/// <summary>1.14.5 (remote): the server's major version from its public info; null when it can't be read (logged, never thrown).</summary>
	internal async Task<int?> ReadServerMajor()
	{
		try
		{
			var info = await _jellyfinApiClient.System.Info.Public.GetAsync();
			var major = RemoteSender.MajorOf(info?.Version);
			logger.LogInformation("[remote] the server's major version is {Major}", major?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown");
			return major;
		}
		catch (Exception ex)
		{
			logger.LogInformation("[remote] the server's version could not be read ({Error}): commands with no known sender are dropped, and it is asked again in a few minutes", ex.GetType().Name);
			return null;
		}
	}

	/// <summary>1.6.1 tests: whether a websocket is open or dialling.</summary>
	internal bool WebSocketRunning => _webSocket is not null;

	// fluentfin-mpv: this user's library access or view order may have changed: read the views again (GetUserViews)
	internal void OnUserUpdated(Jellyfin.Sdk.Generated.Models.UserUpdatedMessage message)
	{
		if (message.Data?.Id == UserId)
		{
			ForgetUserViews();
			if (message.Data.Policy is { } policy)
			{
				SessionInfo.SetPolicy(UserId, policy); // Jellyfin 12 sends this for a changed parental control too (10.x doesn't)
			}
		}
	}

	// fluentfin-mpv: a library may have been added, removed or renamed from another client: read the views again
	// (GetUserViews). Also sent for items added or changed in a library, so it costs at most one views request per use.
	internal void OnLibraryChanged(Jellyfin.Sdk.Generated.Models.LibraryChangedMessage message) => ForgetUserViews();

	/// <summary>Tests: the websocket closes (a client left behind kept reconnecting to the next test's fake server).</summary>
	internal void StopWebSocket()
	{
		if (_webSocket is { } socket)
		{
			StopWebSocket(socket);
		}
	}

	/// <summary>1.6.1: closes <paramref name="socket"/> if it is still this client's; false when another took its place.</summary>
	private bool StopWebSocket(JellyfinWebSocketClient socket)
	{
		if (!ReferenceEquals(Interlocked.CompareExchange(ref _webSocket, null, socket), socket))
		{
			return false;
		}

		if (Interlocked.Exchange(ref _stopWhenSignInEnds, null) is { } watch)
		{
			SignInState.Changed -= watch;
		}

		if (Interlocked.Exchange(ref _stopWhenAnotherSignsIn, null) is { } other)
		{
			homeCache.SigningIn -= other; // 1.12.2 (sess)
		}

		socket.Dispose();
		return true;
	}

	/// <summary>1.12.2 (sess): Sign out: the socket stops with the sign-in (it dialled on with the ended token, refused each time).</summary>
	private void StopWebSocketAtSignOut()
	{
		if (_webSocket is { } socket && StopWebSocket(socket))
		{
			logger.LogInformation("[sign-in] Sign out: the websocket stops until the next sign-in");
		}
	}
}
