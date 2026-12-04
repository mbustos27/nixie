using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Linq;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Tests;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S10): Sign out and Switch user stop a native Silo sign-in's open plays (a built-in player's, one the backend left)
/// before the native session's token goes. Without it the play stays open on Silo, which ends it 45 s later at an older spot, and a sign-out
/// that ended the session first can't stop it at all.
/// </summary>
public sealed class SiloPlaysSignOutTests
{
	private const string Silo = SiloPlaybackFake.Base;
	private const string Jellyfin = "http://silo.test:8296";

	static SiloPlaysSignOutTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	// one log of what reached Silo, in order: the plays' requests and the session's sign-out
	private sealed class Order
	{
		private readonly Lock _lock = new();
		private readonly List<string> _seen = [];

		public void Add(string what)
		{
			lock (_lock)
			{
				_seen.Add(what);
			}
		}

		public IReadOnlyList<string> Seen
		{
			get
			{
				lock (_lock)
				{
					return [.. _seen];
				}
			}
		}
	}

	private sealed class Recorded(Order order, HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			order.Add(request.Method.Method + " " + request.RequestUri!.AbsolutePath);
			return base.SendAsync(request, cancellationToken);
		}
	}

	private sealed class Accounts(Order order) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			order.Add(request.Method.Method + " " + request.RequestUri!.AbsolutePath);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		}
	}

	private sealed record Rig(TitleBarViewModel Bar, SiloPlays Plays, SiloPlaybackFake Fake, Order Order);

	private static async Task<Rig> SignedInAsync()
	{
		var userId = Guid.NewGuid();
		var order = new Order();
		var user = new SavedUser { Username = "alice", Password = [1] };
		var server = new SavedServer { Id = "srv", PublicUrl = Jellyfin, SiloUrl = Silo, Users = [user] };
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(new ObservableCollection<SavedServer> { server });
		var sessions = new SiloSessions(settings.Object, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(new Accounts(order)), url, budget),
			Protect = text => Encoding.UTF8.GetBytes(text),
			Unprotect = bytes => Encoding.UTF8.GetString(bytes),
		};
		await sessions.KeepAsync(Jellyfin, userId, new SiloKept { SiloUrl = Silo, AccessToken = "n-1", RefreshToken = "r", ProfileId = "p1" }, "alice", remember: true);

		var fake = new SiloPlaybackFake();
		var silo = new SiloClient();
		var plays = silo.BeginPlayback(new SiloApiTransport(new SiloApi(new HttpClient(new Recorded(order, fake)), Silo), "token", SiloPlaybackFake.Profile));

		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.Events).Returns(Observable.Never<BridgeEvent>());
		backend.Setup(x => x.PlaybackInterrupted).Returns(Observable.Never<MpvInterruptedPlayback>());
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.Logout()).Returns(Task.CompletedTask);
		client.SetupGet(x => x.BaseUrl).Returns(Jellyfin);
		client.SetupGet(x => x.UserId).Returns(userId);
		var playback = new MpvPlaybackService(backend.Object, client.Object, NullLogger<MpvPlaybackService>.Instance);
		var bar = new TitleBarViewModel(Mock.Of<INavigationService>(), Mock.Of<INavigationService>(), Mock.Of<INavigationViewService>(), client.Object, playback, settings.Object,
			sessions, silo)
		{
			User = new UserDto { Name = "alice" },
			CurrentServer = server,
		};
		return new Rig(bar, plays, fake, order);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SignOutAndSwitchUser_StopTheOpenPlays_BeforeTheSessionGoes(bool switchUser)
	{
		var rig = await SignedInAsync();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { Player = SiloPlayer.Flyleaf })).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 42, paused: false);

		await (switchUser ? rig.Bar.SwitchUser() : rig.Bar.Logout());

		Assert.Empty(rig.Plays.Open);
		var stop = Assert.Single(rig.Fake.To("DELETE", "/playback/" + session.SessionId));
		Assert.Equal(42.0, stop.Body!["position"]!.GetValue<double>()); // the spot the player last gave
		var seen = rig.Order.Seen;
		var stopAt = seen.ToList().IndexOf("DELETE /api/v2/playback/" + session.SessionId);
		Assert.True(stopAt >= 0);
		if (!switchUser)
		{
			// Sign out ends the session on Silo: its plays' stops go first, while its token is good
			Assert.True(stopAt < seen.ToList().IndexOf("POST /api/v2/auth/logout"), string.Join(" | ", seen));
		}
	}

	[Fact]
	public async Task SignOut_WithNoNativePlays_SendsNoStop()
	{
		var rig = await SignedInAsync();
		await rig.Bar.Logout();
		Assert.Empty(rig.Fake.To("DELETE", "/playback/"));
	}
}
