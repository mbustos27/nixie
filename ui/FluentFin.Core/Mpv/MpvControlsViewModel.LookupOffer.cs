using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.13 (clear; nothing hidden in Settings): the online intro lookup offered where it helps: an episode with no skip times from
/// the server or its file, once it is <see cref="LookupOfferAfter"/> in (its intro has come and gone), on the skip question's card
/// ("Look up intro times online?", Look up, Not now). The card's third line says what would be sent, and from when: the backend reads
/// the switch as each episode starts (set_skip_options), so the next one. Asked once ever (the page keeps the answer); a Yes turns
/// Settings' "Look up intros online" on; Not now or Escape leaves it off and it isn't asked again; its time running out leaves it off,
/// asked again in a later player (the viewer may not have seen it).
/// </summary>
public sealed partial class MpvControlsViewModel
{
	/// <summary>How far into an episode with no skip times the offer waits.</summary>
	public static readonly TimeSpan LookupOfferAfter = TimeSpan.FromMinutes(5);

	public const string LookupQuestion = "Look up intro times online?";

	public const string LookupDetail = "This episode has no intro times from the server or its file.";

	public const string LookupNote =
		"From the next episode, Nixie sends the show's public ID, season, episode and length to TheIntroDB (for anime: to AniSkip, and the show's ID to "
		+ "arm.haglund.dev to find its anime ID). Nothing else, but like any web request they see this PC's internet address. Settings > Playback has it too.";

	public const string LookupYesText = "Look up";

	/// <summary>The page's: whether the offer may be made (the lookup off, never asked, not a harness run). Null: never offered.</summary>
	public Func<bool>? LookupOfferWanted { get; set; }

	/// <summary>The page's: the viewer's answer, kept (true: Look up, the switch on; false: Not now or Escape). Not called when its time runs out.</summary>
	public Action<bool>? LookupOfferAnswered { get; set; }

	// this item sent a segments event with something in it (the server's, the file's chapters, a learned or a rule's skip)
	private bool _itemHasSkips;
	private bool _lookupAsked;

	/// <summary>The card asks the lookup's question (no Never: it is asked once).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SuggestionQuestionText), nameof(SuggestionName), nameof(SuggestionYesText), nameof(SuggestionYesName), nameof(IsNeverOffered),
		nameof(SuggestionNote), nameof(HasSuggestionNote))]
	public partial bool IsLookupOffer { get; set; }

	/// <summary>The card's third line shows (Silo's offer, the lookup's).</summary>
	public bool HasSuggestionNote => IsSiloOffer || IsLookupOffer;

	partial void OnIsSiloOfferChanged(bool value) => OnPropertyChanged(nameof(HasSuggestionNote));

	/// <summary>From <see cref="OnSegments"/>: this item has skip times of some kind.</summary>
	private void NoteSkips(BridgeSegments segments)
	{
		if (segments.Offered is not null || segments.Segments is { Count: > 0 })
		{
			_itemHasSkips = true;
		}
	}

	/// <summary>From <see cref="OnItem"/>: another item starts with none seen.</summary>
	private void ResetLookupOffer() => _itemHasSkips = false;

	/// <summary>From <see cref="OnPosition"/>: an episode past <see cref="LookupOfferAfter"/> with no skip times, the card free: ask.</summary>
	private void MaybeOfferLookup(long positionTicks)
	{
		if (_lookupAsked || _itemHasSkips || !_isEpisode || IsSuggestionVisible || positionTicks < LookupOfferAfter.Ticks
			|| LookupOfferWanted is not { } wanted || !wanted())
		{
			return;
		}

		_lookupAsked = true; // once per player, whatever the page keeps
		_suggestion = null;
		_siloOffer = null;
		IsSiloOffer = false;
		IsLookupOffer = true;
		_suggestionUntil = _now() + SuggestionFor;
		SuggestionDetail = LookupDetail;
		IsSuggestionVisible = true;
	}

	/// <summary>The card's answer to the lookup's question: Yes turns it on; anything else leaves it off; the viewer's answer is kept.</summary>
	private void AnswerLookupOffer(string answer, bool byUser)
	{
		IsSuggestionVisible = false;
		IsLookupOffer = false;
		var yes = answer == SkipRuleWords.Yes;
		if (byUser)
		{
			LookupOfferAnswered?.Invoke(yes);
		}

		if (yes)
		{
			ShowToast("Intro times will be looked up online from the next episode");
		}
	}
}
