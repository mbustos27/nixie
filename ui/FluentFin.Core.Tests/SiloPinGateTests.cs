using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Major 1): when Silo asks for the profile's PIN again nothing opened: the person had to read
/// the page's words and find Account > Switch profile. Now one prompt opens by itself (<see cref="SiloPinGate"/>): one however many
/// requests were refused, never again by itself once closed, never over a video, and a wrong PIN is said and never sent again by
/// itself. The prompt here is the gate's <c>Ask</c>, answered by the test as a person would.
/// </summary>
public sealed class SiloPinGateTests
{
	private const string Silo = "http://silo.test:8290";
	private const string Read = "/api/v2/catalog?limit=1";
	private const string VerifyPin = "/api/v2/profiles/p-kid/verify-pin";
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private static readonly string Key = HomeCache.FileKey(Silo, Kid);

	private readonly FakeNativeSilo _silo = new() { ProofWanted = "pin-proof" }; // what the PIN 1234 gets; the session's own is older
	private readonly SiloSessions _sessions;
	private readonly SiloPinGate _gate;
	private readonly List<TaskCompletionSource<SiloPinAnswer>> _prompts = [];
	private readonly List<SiloProofRefusal> _asked = [];
	private readonly List<CancellationToken> _closed = [];
	private DateTimeOffset _now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

	private sealed class Clock(Func<DateTimeOffset> now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now();
	}

	public SiloPinGateTests()
	{
		_sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo, disposeHandler: false), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		var kept = SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 100_000) { AccountId = "acct-1" }, "p-kid", "old-proof", "Kid", DateTimeOffset.UtcNow);
		_sessions.UseNative(Silo, Kid, kept, "qa", remembered: false);
		_gate = new SiloPinGate(_sessions, null, new Clock(() => _now))
		{
			Ask = (refusal, closed) =>
			{
				lock (_prompts)
				{
					var prompt = new TaskCompletionSource<SiloPinAnswer>();
					_prompts.Add(prompt);
					_asked.Add(refusal);
					_closed.Add(closed);
					return prompt.Task;
				}
			},
		};
	}

	private int Prompts
	{
		get
		{
			lock (_prompts)
			{
				return _prompts.Count;
			}
		}
	}

	private Task Refused() => Assert.ThrowsAsync<SiloException>(() => _sessions.GetAsync(Key, Read));

	[Fact]
	public async Task ThirtyRefusalsAtOnce_OpenOnePrompt_AndOnceClosedItDoesNotOpenByItselfAgain()
	{
		await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(Refused)));

		Assert.Equal(1, Prompts);
		Assert.True(_gate.IsOpen);
		Assert.Equal((Key, "p-kid", "Kid"), (_asked[0].Key, _asked[0].ProfileId, _asked[0].ProfileName));
		Assert.Equal("Enter Kid's PIN", SiloPinWords.PromptTitle(_asked[0].ProfileName));
		await Refused(); // more while it is open: still the one
		Assert.Equal(1, Prompts);

		// Not now: it closes, and no later refusal, page or return from the player opens it again by itself
		_prompts[0].SetResult(SiloPinAnswer.Declined);
		Assert.False(_gate.IsOpen);
		await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(Refused)));
		_gate.OverVideo(true);
		_gate.OverVideo(false);
		Assert.Equal(1, Prompts);
		Assert.False(_gate.IsWaiting);
		Assert.NotNull(_sessions.ProofRefusalOf(Key)); // the page's words and the Account menu still say it

		// the person asks (a page's Enter PIN, the Account menu): it opens
		var asked = _gate.AskNowAsync(Key);
		Assert.Equal(2, Prompts);
		Assert.Equal(SiloPinAnswer.NotShown, await _gate.AskNowAsync(Key)); // and only one at a time
		Assert.Equal(2, Prompts);
		_prompts[1].SetResult(SiloPinAnswer.Declined);
		Assert.Equal(SiloPinAnswer.Declined, await asked);
		Assert.Equal(SiloPinAnswer.NotShown, await _gate.AskNowAsync(null));
	}

	[Fact]
	public async Task OverAVideo_NothingOpens_ItWaitsUntilThePlayerIsLeft_ThenOpensOnce()
	{
		_gate.OverVideo(true); // the player page: full screen, mini player and Cinematic are that page too

		await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(Refused)));
		Assert.Equal(0, Prompts);
		Assert.True(_gate.IsWaiting);
		_gate.OverVideo(true); // another video after this one (the queue's next): still the player
		await Refused();
		Assert.Equal(0, Prompts);

		_gate.OverVideo(false); // the player is left
		Assert.Equal(1, Prompts);
		Assert.False(_gate.IsWaiting);
		_gate.OverVideo(false); // the next page, the prompt still open
		Assert.Equal(1, Prompts);

		_prompts[0].SetResult(SiloPinAnswer.Declined);
		_gate.OverVideo(true);
		_gate.OverVideo(false);
		Assert.Equal(1, Prompts);
	}

	// the 1.22 stopper "a dialog over a playing video", its other half: the prompt never OPENED over a video, but one that was open
	// stayed when a video STARTED under it (another device's Play, or a SyncPlay group's, over the Jellyfin socket of a sign-in that
	// has "Sign in to Silo too": WebSocketMessageHandler navigates to the player with no click)
	[Fact]
	public async Task AVideoStartsUnderTheOpenPrompt_ItCloses_WaitsForThePlayerToBeLeft_ThenOpensOnce()
	{
		await Refused();
		Assert.Equal(1, Prompts);
		using var hides = _closed[0].Register(() => _prompts[0].TrySetResult(SiloPinAnswer.NotShown)); // the dialog hides when its token is cancelled

		_gate.OverVideo(true); // the player page shows under the prompt
		Assert.True(_closed[0].IsCancellationRequested);
		Assert.False(_gate.IsOpen);
		Assert.True(_gate.IsWaiting);
		await Refused(); // refused again while it plays, and the queue's next video
		_gate.OverVideo(true);
		Assert.Equal(1, Prompts);

		_gate.OverVideo(false); // the player is left: the prompt again, once
		Assert.Equal(2, Prompts);
		Assert.True(_gate.IsOpen);
		Assert.False(_gate.IsWaiting);
		_gate.OverVideo(false);
		Assert.Equal(2, Prompts);

		// one the person asked for (a page's Enter PIN, the Account menu) is no different
		_prompts[1].SetResult(SiloPinAnswer.Declined);
		var asked = _gate.AskNowAsync(Key);
		Assert.Equal(3, Prompts);
		using var hidesToo = _closed[2].Register(() => _prompts[2].TrySetResult(SiloPinAnswer.NotShown));
		_gate.OverVideo(true);
		Assert.Equal(SiloPinAnswer.NotShown, await asked);
		Assert.True(_gate.IsWaiting);
		_gate.OverVideo(false);
		Assert.Equal(4, Prompts);

		// and Not now on that one is still Not now: nothing opens by itself after the next video
		_prompts[3].SetResult(SiloPinAnswer.Declined);
		_gate.OverVideo(true);
		_gate.OverVideo(false);
		Assert.Equal(4, Prompts);
		Assert.False(_gate.IsWaiting);
	}

	[Fact]
	public async Task APromptThatCouldNotBeShown_IsAskedForAtTheNextPage_NotLost()
	{
		await Refused();
		_prompts[0].SetResult(SiloPinAnswer.NotShown); // another dialog was open

		Assert.True(_gate.IsWaiting);
		_gate.OverVideo(false); // the next page shown
		Assert.Equal(2, Prompts);

		// and one whose showing throws is no different
		_gate.Ask = (_, _) => throw new InvalidOperationException("no window");
		_prompts[1].SetResult(SiloPinAnswer.NotShown);
		_gate.OverVideo(false);
		Assert.True(_gate.IsWaiting);
		Assert.False(_gate.IsOpen);
	}

	[Fact]
	public async Task AWrongPin_IsSaid_AndNeverSentAgainByItself_ALockSaysHowLong_AndTheRightPinGoesOnInPlace()
	{
		var renewed = 0;
		_gate.Renewed += (_, _) => renewed++;
		await Refused();
		var prompt = new SiloPinPromptViewModel(_sessions, _asked[0]);
		Assert.Equal("Enter Kid's PIN", prompt.Title);

		// nothing typed: nothing sent
		Assert.False(await prompt.ConfirmAsync());
		Assert.Equal(SiloPinWords.EnterPin, prompt.ErrorMessage);
		Assert.Equal(0, _silo.Count(VerifyPin));

		// a wrong PIN: said, the box emptied, the prompt stays, and it is not sent again by itself
		prompt.Pin = "0000";
		Assert.False(await prompt.ConfirmAsync());
		Assert.Equal("That PIN isn't right.", prompt.ErrorMessage);
		Assert.Equal("", prompt.Pin);
		Assert.True(prompt.CanContinue);
		await Task.Delay(150);
		await Refused(); // and a refusal meanwhile neither opens another prompt nor checks anything
		Assert.Equal((1, 1, 1), (_silo.Count(VerifyPin), prompt.Checks, Prompts));
		Assert.False(await prompt.ConfirmAsync()); // Continue with the emptied box sends nothing
		Assert.Equal(1, _silo.Count(VerifyPin));

		// the profile locked (the fifth wrong one): Silo's wait in plain words, once
		_silo.PinLocked = true;
		prompt.Pin = "1234";
		Assert.False(await prompt.ConfirmAsync());
		Assert.Equal("Too many wrong PINs. This profile is locked for about 4 minutes; try again then.", prompt.ErrorMessage);
		Assert.Equal(2, _silo.Count(VerifyPin));
		Assert.Equal(0, renewed);

		// the right PIN: its proof is in use with the same session, key and profile; nothing was signed in again
		_silo.PinLocked = false;
		prompt.Pin = "1234";
		Assert.True(await prompt.ConfirmAsync());
		_prompts[0].SetResult(SiloPinAnswer.Renewed);
		Assert.Equal("", prompt.ErrorMessage);
		Assert.Equal(1, renewed);
		Assert.Null(_sessions.ProofRefusalOf(Key));
		Assert.True(_sessions.IsNative(Key));
		(await _sessions.GetAsync(Key, Read)).Dispose();
		Assert.Equal("pin-proof", _silo.Of("/api/v2/catalog").Last().ProfileToken);
		Assert.Equal((0, 0), (_silo.Refreshes, _silo.Count("/api/v2/auth/logout")));
		Assert.DoesNotContain("1234", prompt.ErrorMessage + prompt.Title, StringComparison.Ordinal);

		// a server that refuses the proof it has just issued: no prompt by itself (it would ask in a loop); asked for, it opens
		_silo.ProofWanted = "another-proof";
		await Refused();
		Assert.Equal(1, Prompts);
		_now += SiloPinGate.Settle + TimeSpan.FromSeconds(1);
		await Refused();
		_gate.OverVideo(false);
		Assert.Equal(1, Prompts);
		_ = _gate.AskNowAsync(Key);
		Assert.Equal(2, Prompts);
	}

	/// <summary>
	/// After the PIN the page stays: nothing navigates and no shell opens. A page that showed only the words loads as its Try again
	/// does; one that shows content under a warning (a saved copy) is refreshed behind it, never through a loading state, so what it
	/// shows and where it is scrolled are not taken away. A page's Enter PIN is the same prompt.
	/// </summary>
	[Fact]
	public async Task ThePagesThatSaidIt_HaveEnterPin_AndLoadAgainInPlaceOnceThePinIsEntered()
	{
		var reads = 0;
		async Task<bool> ReadAsync()
		{
			reads++;
			try
			{
				(await _sessions.GetAsync(Key, Read)).Dispose();
				return true;
			}
			catch (SiloException)
			{
				return false;
			}
		}

		Task? reloading = null;
		_gate.Renewed += (_, _) => reloading = LoadState.ReloadPinLockedAsync();
		LoadState.EnterPin = async () => await _gate.AskNowAsync() != SiloPinAnswer.NotShown;
		try
		{
			// a page with nothing to show but the words; Home with its saved copy under a warning; a page that failed for another reason
			var page = new LoadState("this page");
			await page.RunAsync(async () => await ReadAsync() ? LoadOutcome.Loaded : LoadMessages.CouldNotLoad("this page"));
			var home = new LoadState("Home");
			await home.RunAsync(async () => await ReadAsync() ? LoadOutcome.Loaded : LoadOutcome.Partly("Some of Home couldn't be loaded", LoadMessages.CheckServer()));
			var other = new LoadState("a page");
			var otherLoads = 0;
			await other.RunAsync(() =>
			{
				otherLoads++;
				return Task.FromResult(LoadOutcome.Failed("Couldn't load a page", "Nixie couldn't show this page."));
			});

			// (the words round: the page has the button, so its words are the one sentence; so are a warning's over a saved copy)
			Assert.Equal((LoadStatus.Failed, true, "Enter PIN", "Kid needs its PIN."), (page.Status, page.PinNeeded, page.RetryText, page.Message));
			Assert.Equal((LoadStatus.Loaded, true, true, "Enter PIN", "Kid needs its PIN."), (home.Status, home.HasProblem, home.PinNeeded, home.RetryText, home.Message));
			Assert.Equal((false, "Try again"), (other.PinNeeded, other.RetryText));
			Assert.Equal(1, Prompts); // the one that opened by itself
			_prompts[0].SetResult(SiloPinAnswer.Declined);

			// the page's Enter PIN: the prompt, and Not now leaves the page as it is (no reload, no loading state)
			List<LoadStatus> pageWas = [], homeWas = [];
			page.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LoadState.Status)) { pageWas.Add(page.Status); } };
			home.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LoadState.Status)) { homeWas.Add(home.Status); } };
			var press = page.RetryCommand.ExecuteAsync(null);
			Assert.Equal(2, Prompts);
			_prompts[1].SetResult(SiloPinAnswer.Declined);
			await press;
			Assert.Equal((2, 0, LoadStatus.Failed, true), (reads, pageWas.Count, page.Status, page.PinNeeded));

			// Enter PIN again, and the PIN: both pages load again by themselves, Home behind what it shows; the other page is left alone
			press = home.RetryCommand.ExecuteAsync(null);
			Assert.Equal(3, Prompts);
			var prompt = new SiloPinPromptViewModel(_sessions, _asked[2]) { Pin = "1234" };
			Assert.True(await prompt.ConfirmAsync());
			_prompts[2].SetResult(SiloPinAnswer.Renewed);
			await press;
			Assert.NotNull(reloading);
			await reloading!;

			Assert.Equal((LoadStatus.Loaded, false, false, "Try again", ""), (page.Status, page.PinNeeded, page.HasProblem, page.RetryText, page.Message));
			Assert.Equal((LoadStatus.Loaded, false, false), (home.Status, home.PinNeeded, home.HasProblem));
			Assert.Empty(homeWas); // never Loading, never emptied: what Home showed stayed while it loaded again
			Assert.Equal([LoadStatus.Loading, LoadStatus.Loaded], pageWas);
			Assert.Equal((4, 1), (reads, otherLoads)); // one read each, once
			Assert.Equal(0, await LoadState.ReloadPinLockedAsync()); // and nothing is left to load again
		}
		finally
		{
			LoadState.EnterPin = null;
		}
	}

	[Fact]
	public async Task AnotherProfileOrASignOutWhileItIsOpen_ClosesIt_AndItsPinGoesNowhere()
	{
		await Refused();
		var prompt = new SiloPinPromptViewModel(_sessions, _asked[0]);
		Assert.False(_closed[0].IsCancellationRequested);

		// Who's watching meanwhile: the account's primary profile
		var mainKey = await _sessions.SwitchProfileAsync(Key, SiloIds.ProfileUser("acct-1", "p-main"), new SiloProfile("p-main", "Main", HasPin: false, IsPrimary: true), null);

		Assert.True(_closed[0].IsCancellationRequested);
		Assert.Null(_sessions.ProofRefusalOf(Key));

		// a PIN typed into the prompt as it closes is checked for its own profile, and its proof is not given to the one in use now
		prompt.Pin = "1234";
		Assert.False(await prompt.ConfirmAsync());
		Assert.Equal(SiloPinWords.NotInUse, prompt.ErrorMessage);
		Assert.Null(_sessions.Peek()!.ProfileToken);
		Assert.Equal("p-main", _sessions.Peek()!.ProfileId);
		Assert.NotEqual(Key, mainKey);
	}
}
