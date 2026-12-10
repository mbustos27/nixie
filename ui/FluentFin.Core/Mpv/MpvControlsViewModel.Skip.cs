using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.Mpv;

/// <summary>
/// 1.6 skip: skip rules in FluentFin's player controls: the "Skip this every episode?" toast for a <c>skip_suggestion</c>
/// (Yes, Not now, Never for this show; Escape is Not now), and the "Skip a part every episode" sheet (Shift+S, or the bar's
/// skip-parts button), pre-filled from the viewer's last forward seek (docs/BRIDGE.md §4, §5).
/// </summary>
public sealed partial class MpvControlsViewModel
{
	/// <summary>The toast goes by itself after this long, as a Not now (so the same skip can ask again later).</summary>
	public static readonly TimeSpan SuggestionFor = TimeSpan.FromSeconds(45);

	/// <summary>A forward jump this long (seconds) is one the sheet offers to mark: the shortest bumper, the longest ad block.</summary>
	public const double MarkJumpMin = 5, MarkJumpMax = SkipRuleWords.MaxSeconds;

	private BridgeSkipSuggestion? _suggestion;
	private DateTimeOffset _suggestionUntil;
	private (double From, double To)? _lastJump;
	private long? _jumpFrom;

	/// <summary>The item before this one: a question about it still shows (an end skip is asked as its episode ends).</summary>
	private string? _previousItemId;

	/// <summary>
	/// Sends a command and says whether the backend took it (true) or not; the page's. Without it, <see cref="SaveSkipRule"/>
	/// and the toast's answers go through the plain send and count as taken.
	/// </summary>
	public Func<string, JsonObject?, Task<bool>>? Request { get; set; }

	/// <summary>Settings' "When a show has a skip rule": the sheet's default ("ask": a Skip button; "always").</summary>
	public string SkipRuleAction { get; set; } = SkipRuleWords.Ask;

	/// <summary>The sheet's state; the view shows it in a flyout when <see cref="SkipSheetRequested"/> is raised.</summary>
	public SkipRuleSheet SkipSheet { get; } = new();

	/// <summary>Shift+S or the bar's button: the view opens the sheet.</summary>
	public event EventHandler? SkipSheetRequested;

	/// <summary>Skip rules are per show: the button and Shift+S work on episodes only (a film says so).</summary>
	public bool CanMarkSkipPart => _isEpisode;

	/// <summary>"Skip this every episode?" shows (bottom right, with the prompts), also while the bars are hidden.</summary>
	[ObservableProperty]
	public partial bool IsSuggestionVisible { get; set; }

	/// <summary>The toast's second line: where the part is in this episode ("0:41–1:43 in every episode of Shadows").</summary>
	[ObservableProperty]
	public partial string SuggestionDetail { get; set; } = "";

	/// <summary>The toast's name for Narrator: the question and the detail (1.10 silo: and the offer's third line).</summary>
	public string SuggestionName => IsSiloOffer || IsLookupOffer ? $"{SuggestionQuestionText} {SuggestionDetail}. {SuggestionNote}" : $"{SuggestionQuestionText} {SuggestionDetail}"; // 1.13 (clear): the lookup's too

	public const string SuggestionQuestion = "Skip this every episode?";

	partial void OnIsSuggestionVisibleChanged(bool value) => OnPropertyChanged(nameof(AnythingVisible));

	partial void OnSuggestionDetailChanged(string value) => OnPropertyChanged(nameof(SuggestionName));

	// ---- 1.10 silo (B3): the offer to save the skip back to Silo, after a Yes ----

	/// <summary>
	/// 1.10 silo (B3): the card asks the offer's question ("Save this skip to Silo for season 2?", Save to Silo, Not now) instead of
	/// <see cref="SuggestionQuestion"/>: the viewer said Yes, the server is Silo, this profile may write Silo's markers, and Silo has no
	/// say on that part for the episode. A third line says it applies for everyone on this server. Always asked, never done by itself;
	/// Escape, Not now and the card's time running out leave Silo as it is.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SuggestionQuestionText), nameof(SuggestionName), nameof(SuggestionYesText), nameof(SuggestionYesName), nameof(IsNeverOffered),
		nameof(SuggestionNote))]
	public partial bool IsSiloOffer { get; set; }

	/// <summary>The card's first line: <see cref="SuggestionQuestion"/>, or the offer's question.</summary>
	public string SuggestionQuestionText => IsLookupOffer ? LookupQuestion : IsSiloOffer && _siloOffer is { } offer ? offer.Question : SuggestionQuestion;

	/// <summary>The card's third line, the offer's only: who the save changes Silo for. Empty otherwise.</summary>
	public string SuggestionNote => IsLookupOffer ? LookupNote : IsSiloOffer ? Services.SiloSkipOffer.ForEveryone : "";

	/// <summary>The card's first button: Yes, or Save to Silo.</summary>
	public string SuggestionYesText => IsLookupOffer ? LookupYesText : IsSiloOffer ? "Save to Silo" : "Yes";

	/// <summary>The first button's name for Narrator.</summary>
	public string SuggestionYesName => IsLookupOffer ? "Look up intro times online, from the next episode" : IsSiloOffer && _siloOffer is { } offer
		? $"Save to Silo: {offer.Question.TrimEnd('?')}, for everyone on this server"
		: "Yes, skip it every episode";

	/// <summary>"Never for this show" is the question's only (the offer has Save to Silo and Not now).</summary>
	public bool IsNeverOffered => !IsSiloOffer && !IsLookupOffer;

	/// <summary>
	/// The page's: the offer to save this suggestion's skip to Silo, or null for none (not Silo, a profile that may not write, Silo
	/// already has its say on that part). Asked after a Yes the backend took; at most <see cref="SiloOfferWithin"/>.
	/// </summary>
	public Func<BridgeSkipSuggestion, Task<Services.SiloSkipOffer?>>? SiloOfferFor { get; set; }

	/// <summary>The page's: saves the offer to Silo (in the background); the toast's words when it is done.</summary>
	public Func<Services.SiloSkipOffer, Task<string>>? SaveToSilo { get; set; }

	/// <summary>How long the Yes waits for whether the offer can be made (a slow Silo makes none).</summary>
	public static readonly TimeSpan SiloOfferWithin = TimeSpan.FromSeconds(5);

	/// <summary>
	/// The review's Major 5: Save to Silo sits where Yes was, so it takes no press this soon after the offer shows (a double click on
	/// Yes, or Enter held, would otherwise save to Silo with no look at the question).
	/// </summary>
	public static readonly TimeSpan SiloSaveArmsAfter = TimeSpan.FromMilliseconds(600);

	private Services.SiloSkipOffer? _siloOffer;
	private DateTimeOffset _siloOfferShown;

	/// <summary>The save running now (tests wait for it).</summary>
	internal Task SiloSaving { get; private set; } = Task.CompletedTask;

	private async Task OfferSilo(BridgeSkipSuggestion answered)
	{
		if (SiloOfferFor is not { } offerFor)
		{
			return;
		}

		Services.SiloSkipOffer? offer;
		try
		{
			offer = await offerFor(answered).WaitAsync(SiloOfferWithin);
		}
		catch (Exception)
		{
			return;
		}

		// a new question in the meantime keeps the card
		if (offer is null || _suggestion is not null || IsSuggestionVisible)
		{
			return;
		}

		_siloOffer = offer;
		_siloOfferShown = _now();
		IsSiloOffer = true;
		OnPropertyChanged(nameof(SuggestionQuestionText));
		OnPropertyChanged(nameof(SuggestionYesName));
		_suggestionUntil = _now() + SuggestionFor;
		SuggestionDetail = offer.Detail;
		IsSuggestionVisible = true;
	}

	/// <summary>
	/// The offer's answer: Save to Silo (yes) saves it in the background and says how it went, unless pressed within
	/// <see cref="SiloSaveArmsAfter"/> of the card showing (ignored: the card stays); anything else leaves Silo as it is.
	/// </summary>
	private void AnswerSiloOffer(Services.SiloSkipOffer offer, string answer)
	{
		if (answer == SkipRuleWords.Yes && _now() - _siloOfferShown < SiloSaveArmsAfter)
		{
			return;
		}

		_siloOffer = null;
		IsSuggestionVisible = false;
		IsSiloOffer = false;
		if (answer != SkipRuleWords.Yes || SaveToSilo is not { } save)
		{
			return;
		}

		ShowToast("Saving this skip to Silo…");
		SiloSaving = SaveAndSay(save, offer);
	}

	private async Task SaveAndSay(Func<Services.SiloSkipOffer, Task<string>> save, Services.SiloSkipOffer offer)
	{
		string words;
		try
		{
			words = await save(offer);
		}
		catch (Exception)
		{
			words = "Couldn't save to Silo just now. It's still skipped on this PC.";
		}

		ShowToast(words);
	}

	/// <summary>
	/// The <c>skip_suggestion</c> event: the toast shows, for the item playing or the one just before it. A skip of the promos
	/// after an episode is asked as that episode ends, and the question can arrive (or still be up) once the next one plays
	/// (review, Major 2: it was dropped for naming the item before).
	/// </summary>
	public void OnSkipSuggestion(BridgeSkipSuggestion suggestion)
	{
		if (!IsThisItem(suggestion.ItemId) && !SameId(suggestion.ItemId, _previousItemId))
		{
			return;
		}

		if (_suggestion is { } shown && shown.Id != suggestion.Id)
		{
			// a second question in the same episode takes the toast's place: the first is answered Not now, so the backend
			// can ask it again later rather than keep it as asked forever
			_ = SendChecked(Bridge.Commands.AnswerSkipSuggestion, BridgeSkipCommands.Answer(shown.Id, SkipRuleWords.NotNow));
		}

		// 1.10 silo (B3): an offer still up goes (Silo left as it is): the new question takes the card
		_siloOffer = null;
		IsSiloOffer = false;
		IsLookupOffer = false; // 1.13 (clear): the lookup's question too (asked again in a later player)
		_suggestion = suggestion;
		_suggestionUntil = _now() + SuggestionFor;
		var show = string.IsNullOrWhiteSpace(suggestion.SeriesName) ? "this show" : suggestion.SeriesName.Trim();
		SuggestionDetail = $"{SkipRuleText.Span(suggestion.StartTicks, suggestion.EndTicks)} in every episode of {show}";
		IsSuggestionVisible = true;
	}

	/// <summary>
	/// The toast's Yes, Not now or Never for this show. Never throws. <paramref name="byUser"/> false (its time ran out, its item
	/// ended): the bars stay as they are.
	/// </summary>
	public async Task AnswerSuggestion(string answer, bool byUser = true)
	{
		if (byUser)
		{
			NotifyActivity();
		}

		// 1.13 (clear): the card asks the lookup's question: its answer
		if (IsLookupOffer)
		{
			AnswerLookupOffer(answer, byUser);
			return;
		}

		// 1.10 silo (B3): the card asks the offer: its answer
		if (_siloOffer is { } offer)
		{
			AnswerSiloOffer(offer, answer);
			return;
		}

		if (_suggestion is not { } suggestion)
		{
			return;
		}

		_suggestion = null;
		IsSuggestionVisible = false;
		var taken = await SendChecked(Bridge.Commands.AnswerSkipSuggestion, BridgeSkipCommands.Answer(suggestion.Id, answer));
		if (answer == SkipRuleWords.Yes)
		{
			ShowToast(taken ? "Skipping it in every episode" : "Couldn't save that. Try Shift+S.");
			if (taken && byUser)
			{
				await OfferSilo(suggestion); // 1.10 silo (B3): and, where it may, the offer to save it to Silo too
			}
		}
		else if (answer == SkipRuleWords.Never && taken)
		{
			ShowToast("Won't ask about this show again");
		}
	}

	/// <summary>Escape (<paramref name="byUser"/>) or the toast's time running out: Not now. False when no toast shows.</summary>
	private bool DismissSuggestion(bool byUser = true)
	{
		if (!IsSuggestionVisible)
		{
			return false;
		}

		_ = AnswerSuggestion(SkipRuleWords.NotNow, byUser);
		return true;
	}

	/// <summary>From <see cref="Tick"/>: the toast's time.</summary>
	private void TickSuggestion(DateTimeOffset now)
	{
		if (IsSuggestionVisible && now >= _suggestionUntil)
		{
			DismissSuggestion(byUser: false);
		}
	}

	/// <summary>
	/// A new item: the last one's seek goes. Its question stays until answered or its time runs out: it is about the show,
	/// and an end skip's question comes just as its episode ends (review, Major 2). The backend keeps it open through this one
	/// item.
	/// </summary>
	private void ResetSkipRulesForItem(string? previousItemId)
	{
		_lastJump = null;
		_jumpFrom = null;
		_previousItemId = previousItemId;
	}

	private static bool SameId(string? a, string? b) =>
		a is not null && b is not null && string.Equals(a.Replace("-", ""), b.Replace("-", ""), StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// From <see cref="OnPosition"/> (about every 0.5 s): a forward jump between two reports of this item is one the sheet can
	/// offer. The first report of an item is no jump (a resume lands there).
	/// </summary>
	private void NoteJump(long toTicks)
	{
		if (_jumpFrom is long fromTicks)
		{
			var jump = TimeSpan.FromTicks(toTicks - fromTicks).TotalSeconds;
			if (jump is >= MarkJumpMin and <= MarkJumpMax)
			{
				_lastJump = (TimeSpan.FromTicks(fromTicks).TotalSeconds, TimeSpan.FromTicks(toTicks).TotalSeconds);
			}
		}

		_jumpFrom = toTicks;
	}

	/// <summary>Shift+S or the bar's button: fills the sheet and asks the view to open it; on a film, says why not.</summary>
	public void OpenSkipSheet()
	{
		NotifyActivity();
		if (!CanMarkSkipPart)
		{
			ShowToast("Skip parts work on episodes of a show");
			return;
		}

		SkipSheet.Prefill(_lastJump, TimeSpan.FromTicks(PositionTicks).TotalSeconds, TimeSpan.FromTicks(DurationTicks).TotalSeconds, SkipRuleAction);
		SkipSheetRequested?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>The sheet's Save: true when the backend took the rule (the sheet closes); false keeps it open with the reason.</summary>
	public async Task<bool> SaveSkipRule()
	{
		NotifyActivity();
		if (SkipSheet.Build() is not { } args)
		{
			return false;
		}

		if (!await SendChecked(Bridge.Commands.AddSkipRule, args))
		{
			SkipSheet.Error = "Couldn't save the rule. Try again in a moment.";
			return false;
		}

		ShowToast("Skipping it in every episode");
		return true;
	}

	private async Task<bool> SendChecked(string command, JsonObject args)
	{
		try
		{
			if (Request is { } request)
			{
				return await request(command, args);
			}

			await _send(command, args);
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}
}
