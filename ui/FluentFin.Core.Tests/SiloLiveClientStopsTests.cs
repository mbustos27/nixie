using System.Collections.Concurrent;
using System.Reactive.Subjects;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S10): the live rows hear the ends of the native session's plays, whichever session's plays they are
/// (<see cref="SiloLive.Watch(SiloClient)"/>, which the app's <see cref="SiloLive"/> does from the start). Without it a play stopped in Nixie
/// leaves Home at the spot from before it (Silo's events socket doesn't say a play ended).
/// </summary>
public sealed class SiloLiveClientStopsTests : IDisposable
{
	private static readonly Guid User = Guid.Parse("5a1f0000-0000-4000-8000-000000000009");
	private const string Profile = "prof-a";

	private readonly FakeSiloEvents _events = new();
	private readonly Subject<IOutboundWebSocketMessage> _stream = new();
	private readonly ConcurrentQueue<IOutboundWebSocketMessage> _messages = new();
	private readonly SiloSessions _sessions = new(null, null, null);
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-s10-live-" + Guid.NewGuid().ToString("N"));
	private SiloLive? _live;

	public SiloLiveClientStopsTests() => _stream.Subscribe(_messages.Enqueue);

	public void Dispose()
	{
		_live?.Dispose();
		_events.Dispose();
		try
		{
			TestFolder.Delete(_folder); // a save may still be writing behind a test that ended
		}
		catch (DirectoryNotFoundException)
		{
		}
	}

	private IReadOnlyList<UserItemDataDto> Changes => [.. _messages.OfType<UserDataChangedMessage>().SelectMany(x => x.Data?.UserDataList ?? [])];

	[Fact]
	public async Task APlayTheClientStopped_ReadsTheItemAtOnce()
	{
		_events.CapsState = "disabled"; // even with live updates off
		_events.Items[SiloPlaybackFake.Content] = FakeSiloEvents.Film(SiloPlaybackFake.Content, position: 1200);
		var target = new SiloLiveTarget(HomeCache.FileKey(_events.Url, User), _events.Url, Profile, User);
		await _sessions.KeepAsync(_events.Url, User, new SiloKept { SiloUrl = _events.Url, AccessToken = "fake-access-" + Guid.NewGuid().ToString("N"), ProfileId = Profile }, null, remember: false);
		_live = new SiloLive(_stream)
		{
			TargetNow = () => target,
			HostOf = t => new SiloLive.SessionsHost(_sessions, t),
			Soon = TimeSpan.FromMilliseconds(20),
		};
		_live.Reconcile();

		var client = new SiloClient();
		using var watching = _live.Watch(client);
		var plays = client.BeginPlayback(new SiloApiTransport(new SiloApi(new HttpClient(new SiloPlaybackFake()), SiloPlaybackFake.Base), "token", SiloPlaybackFake.Profile));
		var session = (await plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await client.StopPlaysAsync();

		await SiloLiveTests.Until(() => Changes.Count == 1, "the stopped play's state");
		Assert.Equal((SiloPlaybackFake.Item, 1200L * TimeSpan.TicksPerSecond), (Changes[0].ItemId!.Value, Changes[0].PlaybackPositionTicks!.Value));
		Assert.Equal(SiloPlayEnd.Stopped, session.Ended);
	}

	[Fact]
	public void TheAppsLiveUpdates_ListenToTheClientsPlays_FromTheStart()
	{
		var client = new SiloClient();
		using var home = new HomeCache(_folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);
		Assert.Equal(0, Listeners(client));
		using (new SiloLive(_stream, client, _sessions, home))
		{
			Assert.Equal(1, Listeners(client));
		}

		Assert.Equal(0, Listeners(client)); // and stops with it
	}

	private static int Listeners(SiloClient client) =>
		(typeof(SiloClient).GetField(nameof(SiloClient.PlaybackStopped), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
			.GetValue(client) as Delegate)?.GetInvocationList().Length ?? 0;
}
