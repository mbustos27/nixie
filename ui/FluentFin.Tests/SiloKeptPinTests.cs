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
/// Nixie 1.22 (the review of 1.21.1's S1, Minor 2): a "Sign in to Silo too" session (kept beside a Jellyfin sign-in) acting as a PIN
/// profile had no way to enter the PIN again: Switch profile is a native Silo sign-in's, and the page's words sent the person there.
/// It gets the same prompt, the Account menu has Enter PIN while the PIN is asked for, and the words name that.
/// </summary>
public sealed class SiloKeptPinTests
{
	private const string Jellyfin = "http://jellyfin.test:8096";
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid User = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
	private static readonly string Key = HomeCache.FileKey(Jellyfin, User);

	/// <summary>A PIN check that issues "new-proof", and requests as a profile that want it.</summary>
	private sealed class PinSilo : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (request.RequestUri!.AbsolutePath.EndsWith("/verify-pin", StringComparison.Ordinal))
			{
				return Json(HttpStatusCode.OK, """{"valid":true,"profile_token":"new-proof","expires_at":null}""");
			}

			return request.Headers.TryGetValues("X-Profile-Token", out var shown) && shown.Single() == "new-proof"
				? Json(HttpStatusCode.OK, """{"items":[]}""")
				: Json(HttpStatusCode.Forbidden, """{"type":"https://siloserver.org/docs/api/v2/problems/profile_verification_required","title":"x","status":403}""", "application/problem+json");
		}

		private static Task<HttpResponseMessage> Json(HttpStatusCode status, string body, string type = "application/json") =>
			Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, type) });
	}

	[Fact]
	public async Task ASignInToSiloTooSession_GetsThePrompt_AndTheAccountMenusEnterPin()
	{
		var silo = new PinSilo();
		var sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(silo, disposeHandler: false), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		await sessions.KeepAsync(Jellyfin, User, SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 100_000) { AccountId = "acct-1" }, "p-kid", "old-proof", "Kid", DateTimeOffset.UtcNow), savedName: null, remember: false);
		Assert.False(sessions.IsNative(Key)); // beside a Jellyfin sign-in: no Switch profile

		var prompts = new List<(SiloProofRefusal Refusal, TaskCompletionSource<SiloPinAnswer> Answer)>();
		var gate = new SiloPinGate(sessions)
		{
			Ask = (refusal, _) =>
			{
				prompts.Add((refusal, new TaskCompletionSource<SiloPinAnswer>()));
				return prompts[^1].Answer.Task;
			},
		};
		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.Events).Returns(Observable.Never<BridgeEvent>());
		backend.Setup(x => x.PlaybackInterrupted).Returns(Observable.Never<MpvInterruptedPlayback>());
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns(Jellyfin);
		client.SetupGet(x => x.UserId).Returns(User);
		var bar = new TitleBarViewModel(Mock.Of<INavigationService>(), Mock.Of<INavigationService>(), Mock.Of<INavigationViewService>(), client.Object,
			new MpvPlaybackService(backend.Object, client.Object, NullLogger<MpvPlaybackService>.Instance), silo: sessions, pinGate: gate)
		{
			User = new UserDto { Name = "alice" },
		};
		bar.OnPageShown(typeof(SeasonPage));
		Assert.False(bar.IsEnterPinShown); // nothing asks for a PIN: no such item in the menu

		// Silo stops taking the proof: the same prompt as a native sign-in's, by itself, once
		await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(Key, "/api/v2/catalog?limit=1"));
		Assert.Equal((Key, "p-kid", "Kid"), (prompts.Single().Refusal.Key, prompts[0].Refusal.ProfileId, prompts[0].Refusal.ProfileName));
		prompts[0].Answer.SetResult(SiloPinAnswer.Declined); // Not now

		// the Account menu: no Switch profile on this sign-in, and Enter PIN while the PIN is asked for
		bar.RefreshPinNeeded(); // (the menu opening)
		Assert.Equal((false, true), (bar.IsProfileSwitchShown, bar.IsEnterPinShown));
		Assert.Equal("Kid needs its PIN. Choose Enter PIN in the Account menu.", SiloPinWords.PageNoButton(prompts[0].Refusal.ProfileName)); // a notice's words: no button of its own

		// Enter PIN opens the prompt again (it was closed); the PIN's proof goes on with the same kept session
		var entering = bar.EnterPinCommand.ExecuteAsync(null);
		Assert.Equal(2, prompts.Count);
		var prompt = new SiloPinPromptViewModel(sessions, prompts[1].Refusal) { Pin = "1234" };
		Assert.True(await prompt.ConfirmAsync());
		prompts[1].Answer.SetResult(SiloPinAnswer.Renewed);
		await entering;

		Assert.False(bar.IsEnterPinShown); // gone from the menu again
		Assert.Null(sessions.ProofRefusalNow());
		Assert.False(sessions.IsNative(Key));
		(await sessions.GetAsync(Key, "/api/v2/catalog?limit=1")).Dispose(); // with the new proof
		Assert.Equal(2, prompts.Count);

		// and signed out of it, the menu has no Enter PIN
		bar.User = null;
		bar.RefreshPinNeeded();
		Assert.False(bar.IsEnterPinShown);
	}
}
