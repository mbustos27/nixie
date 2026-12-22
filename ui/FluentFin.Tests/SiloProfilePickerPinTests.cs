using System.Net;
using System.Text;
using FluentFin.Core.Services;
using FluentFin.ViewModels;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Minor 3): "Who's watching" read "Silo refused the proof" once, when the picker was made. A
/// refusal that came while it was open left the profile in use with no PIN box, and Continue just closed the dialog; and a refusal
/// Silo had stopped giving stayed for the whole run. Both are read live now.
/// </summary>
public sealed class SiloProfilePickerPinTests
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private static readonly string Key = HomeCache.FileKey(Silo, Kid);

	/// <summary>The account's profiles, a PIN check that issues "new-proof", and reads as a profile that want <see cref="Wanted"/>.</summary>
	private sealed class PinSilo : HttpMessageHandler
	{
		public string Wanted = "old-proof";
		public int PinChecks;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			if (path == "/api/v2/profiles")
			{
				return Json(HttpStatusCode.OK, """{"items":[{"id":"p-main","name":"Main","has_pin":false,"is_primary":true},{"id":"p-kid","name":"Kid","has_pin":true,"is_primary":false}]}""");
			}

			if (path.EndsWith("/verify-pin", StringComparison.Ordinal))
			{
				PinChecks++;
				return Json(HttpStatusCode.OK, """{"valid":true,"profile_token":"new-proof","expires_at":null}""");
			}

			return request.Headers.TryGetValues("X-Profile-Token", out var shown) && shown.Single() == Wanted
				? Json(HttpStatusCode.OK, """{"items":[]}""")
				: Json(HttpStatusCode.Forbidden, """{"type":"https://siloserver.org/docs/api/v2/problems/profile_verification_required","title":"x","status":403}""", "application/problem+json");
		}

		private static Task<HttpResponseMessage> Json(HttpStatusCode status, string body, string type = "application/json") =>
			Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, type) });
	}

	private readonly PinSilo _silo = new();
	private readonly SiloSessions _sessions;

	public SiloProfilePickerPinTests()
	{
		_sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo, disposeHandler: false), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		_sessions.UseNative(Silo, Kid, SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 100_000) { AccountId = "acct-1" }, "p-kid", "old-proof", "Kid", DateTimeOffset.UtcNow), "qa", remembered: false);
	}

	private async Task Read() => (await _sessions.GetAsync(Key, "/api/v2/catalog?limit=1")).Dispose();

	[Fact]
	public async Task ARefusalThatComesWhileWhosWatchingIsOpen_ShowsThePinBox_AndContinueChecksThePin()
	{
		using var picker = new SiloProfilePickerViewModel(_sessions, Key, "p-kid");
		Assert.True(await picker.LoadAsync());
		Assert.Equal(("Kid, PIN, in use", false, ""), (picker.Selected?.Label, picker.ShowPin, picker.ErrorMessage));
		var changed = new List<string?>();
		picker.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

		_silo.Wanted = "new-proof"; // Silo stops taking the proof in use, and a page's read hears it while the dialog is open
		await Assert.ThrowsAsync<SiloException>(Read);

		Assert.True(picker.ShowPin);                                     // the PIN box is there
		Assert.Contains(nameof(SiloProfilePickerViewModel.ShowPin), changed); // and the dialog was told to show it
		Assert.Equal(SiloProfilePickerViewModel.PinAgain, picker.ErrorMessage);

		// Continue with no PIN asks for it; it closed the dialog with nothing done before
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal((SiloProfilePickerViewModel.EnterPin, 0), (picker.ErrorMessage, _silo.PinChecks));
		picker.Pin = "1234";
		var pick = await picker.ConfirmAsync();
		Assert.Equal(("p-kid", "new-proof", 1), (pick?.Profile.Id, pick?.ProfileToken, _silo.PinChecks));
	}

	[Fact]
	public async Task ARefusalSiloStoppedGiving_IsNoLongerAskedFor()
	{
		_silo.Wanted = "new-proof";
		await Assert.ThrowsAsync<SiloException>(Read);
		var number = _sessions.ProofRefusalOf(Key)!.Number;
		Assert.True(_sessions.ProofRefused(Key));

		_silo.Wanted = "old-proof"; // Silo takes the proof in use again; a page's read goes through
		await Read();

		Assert.False(_sessions.ProofRefused(Key));
		Assert.Null(_sessions.ProofRefusalOf(Key));
		using (var picker = new SiloProfilePickerViewModel(_sessions, Key, "p-kid"))
		{
			Assert.True(await picker.LoadAsync());
			Assert.Equal((false, ""), (picker.ShowPin, picker.ErrorMessage)); // no PIN box, no "needs this profile's PIN again"
			Assert.Null(await picker.ConfirmAsync());                        // the profile in use: nothing to switch
			Assert.Equal(("", 0), (picker.ErrorMessage, _silo.PinChecks));
		}

		// refused again later: it counts again, as the same refusal (a prompt closed for it doesn't open by itself again)
		var noted = new List<SiloProofRefusal>();
		_sessions.ProofRefusalNoted += (_, refusal) => noted.Add(refusal);
		_silo.Wanted = "new-proof";
		await Assert.ThrowsAsync<SiloException>(Read);
		Assert.Equal(number, Assert.Single(noted).Number);
		Assert.True(_sessions.ProofRefused(Key));
	}

	[Fact]
	public async Task AClosedPicker_NoLongerListens()
	{
		var picker = new SiloProfilePickerViewModel(_sessions, Key, "p-kid");
		Assert.True(await picker.LoadAsync());
		var changed = 0;
		picker.PropertyChanged += (_, _) => changed++;
		picker.Dispose();

		_silo.Wanted = "new-proof";
		await Assert.ThrowsAsync<SiloException>(Read);

		Assert.Equal(0, changed);
	}
}
