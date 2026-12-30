using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12 (silo, B8): "Hide show from Continue watching and Next up" on an episode's card, on a Silo server. Silo's home dismissal
/// (<see cref="IHomeDismissals"/>: <c>PUT home/dismissals/{surface}/{id}</c>) drops the whole show from both rows until an episode of it is
/// watched again, so every card of the show leaves both rows at once; the notice says so, with an Undo (<c>DELETE</c>, which shows it again).
/// A server that doesn't take it gets the cards back and a notice saying why. A Jellyfin server has no dismissals: no entry, nothing sent.
/// Remove from Continue watching stays what it was (the resume point cleared).
/// </summary>
public partial class HomeViewModel : IHomeHideRow
{
	bool IHomeHideRow.IsShown => _shown;

	/// <summary>An episode's card on one of the two rows, while Home is on screen, on a server that keeps Home's hides (Silo).</summary>
	public bool CanHideShow(BaseItemDto? dto) =>
		_shown && dto is { Type: BaseItemDto_Type.Episode, Id: { } id, SeriesId: not null } && HomeDismissals.Of(JellyfinClient) is not null
			&& (ContinueItems.Any(x => x.Id == id) || NextUpItems.Any(x => x.Id == id));

	/// <summary>
	/// Every card of the show out of both rows at once, and Silo asked to hide it (the surface of the row the card is on). The notice says
	/// what was hidden and until when, with an Undo.
	/// </summary>
	public async Task HideShow(BaseItemDto dto)
	{
		if (!CanHideShow(dto) || HomeDismissals.Of(JellyfinClient) is not { } dismissals)
		{
			return;
		}

		var id = dto.Id!.Value;
		var inContinue = ContinueItems.FirstOrDefault(x => x.Id == id);
		var card = inContinue ?? NextUpItems.FirstOrDefault(x => x.Id == id);
		// 1.12.3: a next episode in Silo's Continue Watching row (no resume point) is hidden as Next up's, as Silo's own page does
		var surface = inContinue is not null && ContinueWatchingRules.IsUnderWay(inContinue.Dto) ? HomeSurface.ContinueWatching : HomeSurface.NextUp;
		var hide = new ShowHide(dto, card, surface, dto.SeriesId!.Value, HomeHides.ShowName(dto),
			JellyfinClient.UserId, JellyfinClient.BaseUrl ?? "");
		TakeOut(hide);
		// 1.13 (clear): its kind can be off (NoticeKinds); 1.14.1 (BH-1141-m1): off, it is silent, its Undo still Ctrl+Z's
		Notice = new HomeNotice(HomeHides.HiddenText(hide.Show), null, hide) { Silent = !SaysRemovals };

		var trace = AnswerTrace.Begin(); // a request never sent gets its own words (NotDone)
		hide.Done = dismissals.DismissAsync(dto, hide.Surface);
		var ok = await hide.Done;
		_continueChanges++; // an answer asked for while the server took it is older than the rows
		_nextUpChanges++;
		if (ok)
		{
			// 1.12 (the 1.12 bug hunt, BH-112-M2 (b)): noted on this PC, so the show's page can show it again once the Undo is gone
			HiddenShows.App?.Hid(hide.Server, hide.User, hide.Series, id, hide.Surface, hide.Show);
			await SaveShownAs(hide.Server, hide.User);
			return;
		}

		if (!hide.Settled)
		{
			hide.Settled = true;
			PutBack(hide);
			var what = $"Couldn't hide {hide.Show}";
			SayFailed(LoadMessages.ActionFailed(what, NotDone(what, trace, SaysSilosWords)), hide);
			Returned(hide.Card); // 1.12 (m2)
		}
	}

	/// <summary>
	/// Nixie 1.12 (the 1.12 bug hunt, m2): a card back on its row without the page's Undo (a hide or a removal the server didn't take, put
	/// back when it said so, maybe seconds later): the page gives it the keyboard when the keyboard is on the rows, as an Undo does, not on the
	/// card that took its place.
	/// </summary>
	public event EventHandler<BaseItemViewModel>? CardReturned;

	private void Returned(BaseItemViewModel? card)
	{
		if (card is not null && _shown)
		{
			CardReturned?.Invoke(this, card);
		}
	}

	/// <summary>Undo on the notice: the show's cards back where they were at once, and Silo asked to show it again (the dismissal's DELETE).</summary>
	private async Task UndoHide(ShowHide hide)
	{
		hide.Settled = true;
		Notice = null;
		// the hide is the user's own, undone as whoever is signed in now only if it's them, on that server (as a removal's Undo)
		if (hide.User != JellyfinClient.UserId || hide.Server != (JellyfinClient.BaseUrl ?? ""))
		{
			return;
		}

		PutBack(hide);
		if (!await hide.Done)
		{
			return; // the server never took the hide: nothing to undo there
		}

		var trace = AnswerTrace.Begin();
		var ok = HomeDismissals.Of(JellyfinClient) is { } dismissals && await dismissals.UndismissAsync(hide.Dto, hide.Surface);
		_continueChanges++;
		_nextUpChanges++;
		if (!ok)
		{
			TakeOut(hide);
			var what = $"Couldn't put {hide.Show} back";
			SayFailed(LoadMessages.ActionFailed(what, NotDone(what, trace, SaysSilosWords)), hide);
		}
		else
		{
			HiddenShows.App?.Forget(hide.Server, hide.User, hide.Series); // 1.12 (BH-112-M2 (b)): shown again
		}

		await SaveShownAs(hide.Server, hide.User);
	}

	/// <summary>
	/// The review's Minor 2: the rows saved as Home's saved page only while the sign-in the hide or removal was done as is still the one in place.
	/// A profile switched (or another sign-in) while the server took its time: the rows here are that sign-in's no longer, and saving them would
	/// make them the new profile's Home.
	/// </summary>
	private Task SaveShownAs(string server, Guid user) =>
		(JellyfinClient.BaseUrl ?? "") == server && JellyfinClient.UserId == user ? SaveShown(byHand: true) : Task.CompletedTask;

	/// <summary>
	/// The review's Minor 3: a hide or removal that failed says so; when the notice is another one's, still waiting on its Undo (hide A, hide
	/// B, then A refused), that Undo stays: the failure's words come first, then the other one's own words, with its Undo. 1.14.1
	/// (BH-1141-m1): a silent one's too (its kind off): its Undo is said with the failure, not lost under it.
	/// </summary>
	private void SayFailed(string message, object mine)
	{
		if (Notice is { } shown && !ReferenceEquals(shown.Hide, mine) && !ReferenceEquals(shown.Removal, mine) && UndoText(shown) is { } waiting)
		{
			Notice = new HomeNotice($"{(message.EndsWith('.') ? message : message + ".")} {waiting}", shown.Removal, shown.Hide);
			return;
		}

		Notice = new HomeNotice(message, null);
	}

	// the words of a notice's own hide or removal while its Undo still works (said again after another one's failure); null: none
	private static string? UndoText(HomeNotice notice) => notice switch
	{
		{ Hide: { Settled: false } hide } => HomeHides.HiddenText(hide.Show),
		{ Hide: null, Removal: { Settled: false } removal } => RemovedText(removal.Dto),
		_ => null,
	};

	// the notice after a removal from Continue watching
	private static string RemovedText(BaseItemDto dto) => $"Removed {ContinueWatchingRules.NameOf(dto)} from Continue watching";

	// every card and record of the show out of both rows (each noted with where it was), and the player's plays of it that the server hasn't
	// reported yet (they would put a card back); an answer asked for before this still has them
	private void TakeOut(ShowHide hide)
	{
		bool Of(BaseItemDto? x) => x?.SeriesId == hide.Series;

		_takenOut.Add(hide.Series); // 1.25.1 (N-1)
		_heroPlayed = _heroPlayed is { } played && played.Slide.Key == hide.Series ? null : _heroPlayed;

		foreach (var play in _plays.Keys.Where(x => Of(RecordOf(x))).ToList())
		{
			_plays.Remove(play);
		}

		Note(hide.ContinueCards, ContinueItems, x => Of(x.Dto));
		Note(hide.NextUpCards, NextUpItems, x => Of(x.Dto));
		Note(hide.ContinueRecords, _continueAnswer, Of);
		Note(hide.NextUpRecords, _nextUpAnswer, Of);

		_continueChanges++;
		_nextUpChanges++;
		foreach (var (_, item) in hide.ContinueCards)
		{
			ContinueItems.Remove(item);
		}

		foreach (var (_, item) in hide.NextUpCards)
		{
			NextUpItems.Remove(item);
		}

		_continueAnswer = [.. _continueAnswer.Where(x => !Of(x))];
		_nextUpAnswer = [.. _nextUpAnswer.Where(x => !Of(x))];
		ShowNextUp();
	}

	private static void Note<T>(List<(int Index, T Item)> taken, IReadOnlyList<T> from, Func<T, bool> of)
	{
		taken.Clear();
		for (var i = 0; i < from.Count; i++)
		{
			if (of(from[i]))
			{
				taken.Add((i, from[i]));
			}
		}
	}

	// the show's cards and records back where each was (in order, so each lands at its place); one that's back already stays where it is
	private void PutBack(ShowHide hide)
	{
		_takenOut.Remove(hide.Series);
		_continueChanges++;
		_nextUpChanges++;
		foreach (var (index, item) in hide.ContinueCards)
		{
			if (!ContinueItems.Contains(item))
			{
				ContinueItems.Insert(Math.Min(index, ContinueItems.Count), item);
			}
		}

		_continueAnswer = Restored(_continueAnswer, hide.ContinueRecords);
		_nextUpAnswer = Restored(_nextUpAnswer, hide.NextUpRecords);
		foreach (var (index, item) in hide.NextUpCards)
		{
			if (!NextUpItems.Contains(item))
			{
				NextUpItems.Insert(Math.Min(index, NextUpItems.Count), item);
			}
		}

		ShowNextUp(); // the cards just put back stay (the same records in the same order), else the row is made again from the answer
	}

	private static IReadOnlyList<BaseItemDto> Restored(IReadOnlyList<BaseItemDto> answer, List<(int Index, BaseItemDto Dto)> taken)
	{
		var list = answer.ToList();
		foreach (var (index, dto) in taken)
		{
			if (!list.Any(x => x.Id == dto.Id))
			{
				list.Insert(Math.Min(index, list.Count), dto);
			}
		}

		return list;
	}
}
