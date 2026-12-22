using System.Net;
using System.Reactive.Linq;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.ViewModels;
using FluentFin.Views;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Major 1), the app's side: the title bar tells the PIN gate which page shows, so the prompt
/// Silo's refusal asks for never opens over a video (the player page: its full screen, mini player and Cinematic are that page) and
/// opens once when the player is left. The gate's own rules are FluentFin.Core.Tests' SiloPinGateTests.
/// </summary>
public sealed class SiloPinPromptTests
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private static readonly string Key = HomeCache.FileKey(Silo, Kid);

	/// <summary>A Silo that takes no proof: every request as a profile is 403 profile_verification_required.</summary>
	private sealed class RefusingSilo : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
			{
				Content = new StringContent("""{"type":"https://siloserver.org/docs/api/v2/problems/profile_verification_required","title":"x","status":403}""", Encoding.UTF8, "application/problem+json"),
			});
	}

	private readonly SiloSessions _sessions;
	private readonly SiloPinGate _gate;
	private readonly List<TaskCompletionSource<SiloPinAnswer>> _prompts = [];
	private readonly TitleBarViewModel _bar;

	public SiloPinPromptTests()
	{
		var silo = new RefusingSilo();
		_sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(silo, disposeHandler: false), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		_sessions.UseNative(Silo, Kid, SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 100_000) { AccountId = "acct-1" }, "p-kid", "old-proof", "Kid", DateTimeOffset.UtcNow), "qa", remembered: false);
		_gate = new SiloPinGate(_sessions)
		{
			Ask = (_, _) =>
			{
				var prompt = new TaskCompletionSource<SiloPinAnswer>();
				_prompts.Add(prompt);
				return prompt.Task;
			},
		};

		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.Events).Returns(Observable.Never<BridgeEvent>());
		backend.Setup(x => x.PlaybackInterrupted).Returns(Observable.Never<MpvInterruptedPlayback>());
		var client = new Mock<IJellyfinClient>();
		var playback = new MpvPlaybackService(backend.Object, client.Object, NullLogger<MpvPlaybackService>.Instance);
		_bar = new TitleBarViewModel(Mock.Of<INavigationService>(), Mock.Of<INavigationService>(), Mock.Of<INavigationViewService>(), client.Object, playback, pinGate: _gate)
		{
			User = new UserDto { Name = "Kid" },
		};
	}

	private Task Refused() => Assert.ThrowsAsync<SiloException>(() => _sessions.GetAsync(Key, "/api/v2/catalog?limit=1"));

	[Fact]
	public async Task WhileAVideoPlays_NoPromptOpens_AndLeavingThePlayerOpensItOnce()
	{
		_bar.OnPageShown(typeof(SeasonPage));
		_bar.OnPageShown(typeof(VideoPlayerPage)); // Play: the player page (full screen and the mini player are this page too)

		await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(Refused))); // progress reports, the next episode's read, ...
		_bar.IsVisible = false; // full screen in
		_bar.IsVisible = true;  // and out
		_bar.OnPageShown(typeof(VideoPlayerPage)); // the queue's next video
		await Refused();

		Assert.Empty(_prompts);
		Assert.True(_gate.IsWaiting);
		Assert.False(_bar.IsAccountShown); // and no Account menu over the video either

		_bar.OnPageShown(typeof(SeasonPage)); // Back from the player
		Assert.Single(_prompts);
		Assert.True(_gate.IsOpen);

		// Not now: closed, and neither another page, another play nor more refusals open it by itself again
		_prompts[0].SetResult(SiloPinAnswer.Declined);
		_bar.OnPageShown(typeof(VideoPlayerPage));
		await Refused();
		_bar.OnPageShown(typeof(SeasonPage));
		_bar.OnPageShown(null);
		Assert.Single(_prompts);
		Assert.NotNull(_sessions.ProofRefusalOf(Key)); // the pages still say it, with Enter PIN
	}

	[Fact]
	public async Task OffThePlayer_ThirtyRefusalsOpenOnePrompt()
	{
		_bar.OnPageShown(typeof(SeasonPage));

		await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(Refused)));

		Assert.Single(_prompts);
		_bar.OnPageShown(typeof(SeasonPage)); // a refresh of the page, the prompt still open
		Assert.Single(_prompts);
	}
}
