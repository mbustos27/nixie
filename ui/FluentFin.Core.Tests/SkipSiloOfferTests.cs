using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B3): "Save this skip to Silo for this series?" after a Yes to "Skip this every episode?", on a Silo server whose
/// profile may write markers. Always asked, never done by itself: only Save to Silo saves; Not now, Escape, the card's time and a new
/// question leave Silo as it is; no offer where the page has none to make, after another answer, or when the backend didn't take the
/// Yes. What the viewer sees is asserted: the card, its words, its buttons and Narrator's name.
/// </summary>
public sealed class SkipSiloOfferTests
{
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private DateTimeOffset _now = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
	private readonly List<string> _sent = [];
	private readonly List<SiloSkipOffer> _saved = [];
	private readonly List<BridgeSkipSuggestion> _asked = [];
	private readonly MpvControlsViewModel _vm;
	private bool _takes = true;
	private SiloSkipOffer? _offer = new("k", Guid.Parse("abababababababababababababababab"), "Shadows", SiloMarkers.Intro, "start", 3, 42,
		"0:03–0:42 as the intro of each episode", Guid.Parse("5ea50000-0000-0000-0000-000000000002"), 2);
	private string _words = "Saved to Silo for 12 episodes";

	public SkipSiloOfferTests()
	{
		_vm = new MpvControlsViewModel((command, _) =>
		{
			_sent.Add(command);
			return Task.CompletedTask;
		}, () => _now)
		{
			Request = (command, _) =>
			{
				_sent.Add(command);
				return Task.FromResult(_takes);
			},
			SiloOfferFor = suggestion =>
			{
				_asked.Add(suggestion);
				return Task.FromResult(_offer);
			},
			SaveToSilo = offer =>
			{
				_saved.Add(offer);
				return Task.FromResult(_words);
			},
		};
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""
			{"itemId": "{{Item}}", "name": "Pilot", "type": "Episode", "seriesName": "Shadows", "seasonNumber": 1, "episodeNumber": 1}
			""")));
		_vm.OnState(new BridgeState { State = Bridge.States.Playing, ItemId = Item, DurationTicks = TimeSpan.FromSeconds(1400).Ticks });
	}

	private void Suggest(string id = "c0123456789ab") =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.SkipSuggestion, JsonNode.Parse($$"""
			{"id": "{{id}}", "itemId": "{{Item}}", "seriesId": "abababababababababababababababab", "seriesName": "Shadows",
			 "anchor": "start", "startTicks": {{TimeSpan.FromSeconds(3).Ticks}}, "endTicks": {{TimeSpan.FromSeconds(42).Ticks}}}
			""")));

	private void Wait(double seconds)
	{
		_now += TimeSpan.FromSeconds(seconds);
		_vm.Tick();
	}

	[Fact]
	public async Task AfterAYes_TheCardAsksTheSiloQuestion_WithSaveAndNotNow()
	{
		Suggest();
		Assert.Equal(MpvControlsViewModel.SuggestionQuestion, _vm.SuggestionQuestionText);
		Assert.True(_vm.IsNeverOffered);

		await _vm.AnswerSuggestion(SkipRuleWords.Yes);

		Assert.True(_vm.IsSuggestionVisible);
		Assert.True(_vm.AnythingVisible);
		Assert.True(_vm.IsSiloOffer);
		Assert.Equal("Save this skip to Silo for season 2?", _vm.SuggestionQuestionText);
		Assert.Equal("0:03–0:42 as the intro of each episode", _vm.SuggestionDetail);
		Assert.Equal("It applies for everyone on this server.", _vm.SuggestionNote);
		Assert.Equal("Save to Silo", _vm.SuggestionYesText);
		Assert.Equal("Save to Silo: Save this skip to Silo for season 2, for everyone on this server", _vm.SuggestionYesName);
		Assert.False(_vm.IsNeverOffered, "the offer has no Never");
		Assert.Equal("Save this skip to Silo for season 2? 0:03–0:42 as the intro of each episode. It applies for everyone on this server.", _vm.SuggestionName);
		Assert.Equal("Skipping it in every episode", _vm.ToastText);
		Assert.Empty(_saved); // asked, never done by itself
		Assert.Single(_asked);
	}

	[Fact]
	public async Task SaveToSilo_Saves_AndSaysHowItWent()
	{
		Suggest();
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Wait(0.7); // a look at the question first (SiloSaveArmsAfter)

		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		await _vm.SiloSaving;

		Assert.Same(_offer, Assert.Single(_saved));
		Assert.False(_vm.IsSuggestionVisible);
		Assert.False(_vm.IsSiloOffer);
		Assert.Equal(MpvControlsViewModel.SuggestionQuestion, _vm.SuggestionQuestionText);
		Assert.True(_vm.ToastVisible);
		Assert.Equal("Saved to Silo for 12 episodes", _vm.ToastText);
		Assert.Equal("", _vm.SuggestionNote);
		// the answer to the first question went to the backend once; the offer's answer goes to Silo, not to the backend
		Assert.Single(_sent, x => x == Bridge.Commands.AnswerSkipSuggestion);
	}

	[Theory]
	[InlineData("not_now")]
	[InlineData("escape")]
	[InlineData("time")]
	public async Task NotNow_Escape_OrItsTime_LeaveSiloAsItIs(string how)
	{
		Suggest();
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Assert.True(_vm.IsSiloOffer);

		switch (how)
		{
			case "not_now":
				await _vm.AnswerSuggestion(SkipRuleWords.NotNow);
				break;
			case "escape":
				Assert.True(_vm.ClosePanels()); // Escape (the player's key routing: panels first, then the card)
				break;
			default:
				Wait(MpvControlsViewModel.SuggestionFor.TotalSeconds + 1);
				break;
		}

		await _vm.SiloSaving;
		Assert.False(_vm.IsSuggestionVisible);
		Assert.False(_vm.IsSiloOffer);
		Assert.Empty(_saved);
		Assert.Single(_sent, x => x == Bridge.Commands.AnswerSkipSuggestion);
	}

	[Theory]
	[InlineData("not_now")]
	[InlineData("never")]
	public async Task NoOffer_AfterAnyOtherAnswer(string answer)
	{
		Suggest();
		await _vm.AnswerSuggestion(answer);

		Assert.Empty(_asked);
		Assert.False(_vm.IsSuggestionVisible);
		Assert.False(_vm.IsSiloOffer);
	}

	[Fact]
	public async Task NoOffer_WhenThePageHasNone_OrTheBackendDidntTakeTheYes()
	{
		_offer = null; // not Silo, a profile that may not write, Silo already has the part
		Suggest();
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Assert.False(_vm.IsSuggestionVisible);
		Assert.False(_vm.IsSiloOffer);

		_offer = new SiloSkipOffer("k", Guid.NewGuid(), null, SiloMarkers.Intro, "start", 0, 30, "x", Guid.NewGuid());
		_takes = false;
		Suggest("c0123456789ac");
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Assert.False(_vm.IsSuggestionVisible);
		Assert.Single(_asked); // the first only: a Yes the backend refused isn't offered to Silo either
		Assert.Equal("Couldn't save that. Try Shift+S.", _vm.ToastText);
	}

	[Fact]
	public async Task ANewQuestion_TakesTheCard_AndTheOfferGoesUnsaved()
	{
		Suggest();
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Assert.True(_vm.IsSiloOffer);

		Suggest("c0123456789ac");

		Assert.True(_vm.IsSuggestionVisible);
		Assert.False(_vm.IsSiloOffer);
		Assert.Equal(MpvControlsViewModel.SuggestionQuestion, _vm.SuggestionQuestionText);
		Assert.True(_vm.IsNeverOffered);
		await _vm.AnswerSuggestion(SkipRuleWords.NotNow);
		Assert.Empty(_saved);
	}

	[Fact]
	public async Task ADoubleClickOnYes_NeverSavesToSilo_TheSecondPressIsIgnored()
	{
		// the review's Major 5: Save to Silo sits where Yes was
		Suggest();
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Wait(0.2);
		await _vm.AnswerSuggestion(SkipRuleWords.Yes); // the double click's second press
		await _vm.SiloSaving;

		Assert.Empty(_saved);
		Assert.True(_vm.IsSuggestionVisible, "the question stays to be read");
		Assert.True(_vm.IsSiloOffer);
		Wait(0.5);
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		await _vm.SiloSaving;
		Assert.Single(_saved);
	}

	[Fact]
	public async Task NotNow_IsTakenAtOnce_EvenRightAfterTheOfferShows()
	{
		Suggest();
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		await _vm.AnswerSuggestion(SkipRuleWords.NotNow);
		Assert.False(_vm.IsSuggestionVisible);
		Assert.Empty(_saved);
	}

	[Fact]
	public async Task ASaveThatThrows_SaysSoPlainly()
	{
		_vm.SaveToSilo = _ => throw new InvalidOperationException("boom");
		Suggest();
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Wait(0.7);
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);
		await _vm.SiloSaving;

		Assert.Equal("Couldn't save to Silo just now. It's still skipped on this PC.", _vm.ToastText);
	}

	[Fact]
	public async Task ASlowOfferCheck_MakesNoOffer()
	{
		var never = new TaskCompletionSource<SiloSkipOffer?>();
		_vm.SiloOfferFor = _ => never.Task;
		Suggest();
		var answered = _vm.AnswerSuggestion(SkipRuleWords.Yes);
		Assert.False(_vm.IsSuggestionVisible); // the card is gone at once, as before
		await answered.WaitAsync(MpvControlsViewModel.SiloOfferWithin + TimeSpan.FromSeconds(5));
		Assert.False(_vm.IsSiloOffer);
	}
}
