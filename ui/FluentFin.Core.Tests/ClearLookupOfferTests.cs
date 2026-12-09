using System.Text.Json.Nodes;
using FluentFin.Core.Hints;
using FluentFin.Core.Mpv;
using FluentFin.Core.Tests.Outside;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (clear): the online intro lookup offered in the player, on the skip question's card, on an episode with no skip times
/// once it is five minutes in: what it says (what is sent, from when), its answers (Look up turns it on; Not now and Escape keep it off
/// and it isn't asked again; its time running out asks again in a later player), and where it is never made (skip times, a film, the
/// lookup on, a harness run).
/// </summary>
public sealed class ClearLookupOfferTests
{
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private const string Next = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee2";
	private DateTimeOffset _now = new(2026, 12, 9, 13, 0, 0, TimeSpan.Zero);
	private readonly List<bool> _answers = [];
	private bool _lookupOn;
	private readonly MpvControlsViewModel _vm;

	public ClearLookupOfferTests()
	{
		_vm = new((_, _) => Task.CompletedTask, () => _now)
		{
			LookupOfferWanted = () => !_lookupOn && _answers.Count == 0,
			LookupOfferAnswered = yes =>
			{
				_answers.Add(yes);
				_lookupOn |= yes;
			},
		};
	}

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private void Playing(string item = Item, string type = "Episode")
	{
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""{"itemId": "{{item}}", "name": "Pilot", "type": "{{type}}", "runTimeTicks": {{Ticks(2400)}}}""")));
		_vm.OnState(new BridgeState { State = Bridge.States.Playing, ItemId = item, DurationTicks = Ticks(2400) });
		At(5);
	}

	private void At(double seconds) => _vm.OnPosition(new BridgePosition(Ticks(seconds), Ticks(2400)));

	private void Segments(string item = Item) =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Segments, JsonNode.Parse($$"""
			{"itemId": "{{item}}", "segments": [{"type": "Outro", "startTicks": {{Ticks(2300)}}, "endTicks": {{Ticks(2400)}}, "action": "ask", "source": "server"}], "current": null}
			""")));

	[Fact]
	public void AnEpisodeWithNoSkipTimes_OffersTheLookup_FiveMinutesIn_SayingWhatIsSent()
	{
		Playing();
		At(299);
		Assert.False(_vm.IsSuggestionVisible);

		At(301);
		Assert.True(_vm.IsSuggestionVisible);
		Assert.True(_vm.IsLookupOffer);
		Assert.Equal("Look up intro times online?", _vm.SuggestionQuestionText);
		Assert.Equal("This episode has no intro times from the server or its file.", _vm.SuggestionDetail);
		Assert.True(_vm.HasSuggestionNote);
		Assert.StartsWith("From the next episode, Nixie sends the show's public ID, season, episode and length to TheIntroDB", _vm.SuggestionNote, StringComparison.Ordinal);
		Assert.Equal("Look up", _vm.SuggestionYesText);
		Assert.False(_vm.IsNeverOffered);   // asked once: no "Never for this show"
		Assert.Contains(MpvControlsViewModel.LookupNote, _vm.SuggestionName, StringComparison.Ordinal);   // Narrator hears what is sent
		// review of 1.13 clear (Minor 5): every service it asks, by name and host, and the address any web request shows
		Assert.Contains("(for anime: to AniSkip, and the show's ID to arm.haglund.dev to find its anime ID)", _vm.SuggestionNote, StringComparison.Ordinal);
		Assert.Contains("like any web request they see this PC's internet address", _vm.SuggestionNote, StringComparison.Ordinal);
		Assert.Empty(_answers);   // nothing on until the viewer says so
	}

	[Fact]
	public async Task LookUp_TurnsItOn_Once()
	{
		Playing();
		At(301);
		await _vm.AnswerSuggestion(SkipRuleWords.Yes);

		Assert.Equal([true], _answers);
		Assert.True(_lookupOn);
		Assert.False(_vm.IsSuggestionVisible);
		Assert.False(_vm.IsLookupOffer);

		// the next episode with none: not asked again
		Playing(Next);
		At(400);
		Assert.False(_vm.IsSuggestionVisible);
	}

	[Fact]
	public async Task NotNow_KeepsItOff_AndIsNotAskedAgain()
	{
		Playing();
		At(301);
		await _vm.AnswerSuggestion(SkipRuleWords.NotNow);

		Assert.Equal([false], _answers);
		Assert.False(_lookupOn);
		Assert.False(_vm.IsLookupOffer);
		Assert.Equal("Skip this every episode?", _vm.SuggestionQuestionText);   // the card's own words back
		Playing(Next);
		At(400);
		Assert.False(_vm.IsSuggestionVisible);
	}

	[Fact]
	public void ItsTimeRunningOut_KeepsItOff_AndKeepsNoAnswer()
	{
		Playing();
		At(301);
		_now += MpvControlsViewModel.SuggestionFor + TimeSpan.FromSeconds(1);
		_vm.Tick();

		Assert.False(_vm.IsSuggestionVisible);
		Assert.Empty(_answers);   // a later player may ask (the viewer may not have seen it)
		Assert.False(_lookupOn);
		Playing(Next);
		At(400);
		Assert.False(_vm.IsSuggestionVisible);   // but not this one again
	}

	[Fact]
	public void SkipTimes_AFilm_OrTheLookupOn_MakeNoOffer()
	{
		Playing();
		Segments();
		At(400);
		Assert.False(_vm.IsSuggestionVisible);   // the episode has skip times (credits): nothing to look up

		Playing(Next, type: "Movie");
		At(400);
		Assert.False(_vm.IsSuggestionVisible);   // a film: TheIntroDB is asked for episodes

		_lookupOn = true;
		Playing(Item);
		At(400);
		Assert.False(_vm.IsSuggestionVisible);
	}

	[Fact]
	public void ASkipQuestionUp_IsNotPushedAside()
	{
		Playing();
		_vm.OnSkipSuggestion(new BridgeSkipSuggestion("s1", Item, "series-1", "Shadows", "start", Ticks(40), Ticks(100)));
		At(400);
		Assert.Equal("Skip this every episode?", _vm.SuggestionQuestionText);
		Assert.False(_vm.IsLookupOffer);
	}

	[Fact]
	public void AHarnessRun_OrAnAnswerKept_MakesNoOffer()
	{
		var store = new MemoryStore();
		Assert.True(OnceHints.MayOffer(store, OnceHints.IntroLookupOffer));
		OnceHints.Seen(store, OnceHints.IntroLookupOffer);
		Assert.False(OnceHints.MayOffer(store, OnceHints.IntroLookupOffer));

		var harness = new MemoryStore();
		harness.SaveSetting(OnceHints.DoneKey, true);
		Assert.False(OnceHints.MayOffer(harness, OnceHints.IntroLookupOffer));
		Assert.False(OnceHints.MayOffer(harness, OnceHints.TrendingOffer));

		// the page asks with both: the switch off, and the offer not answered
		var page = ClearPaths.Text("FluentFin", "ViewModels", "VideoPlayerViewModel.Mpv.cs");
		Assert.Contains("LookupOfferWanted = () => !settings.LookUpIntrosOnline", page, StringComparison.Ordinal);
		Assert.Contains("Core.Hints.OnceHints.MayOffer(App.GetService<Core.Contracts.Services.ILocalSettingsService>(), Core.Hints.OnceHints.IntroLookupOffer)", page, StringComparison.Ordinal);
		// and the card's third line shows for it
		Assert.Contains("Visibility=\"{x:Bind VisibleIf(Controls.HasSuggestionNote), Mode=OneWay}\"", ClearPaths.Text("FluentFin", "Controls", "MpvPlayerControls.xaml"), StringComparison.Ordinal);
	}
}
