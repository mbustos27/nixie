using FluentFin.Core.Journal;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Core.Tests.Journal;

/// <summary>
/// Nixie 1.12 (silo, B4): the Journal's rating on a server that keeps ratings (a native Silo sign-in). A film's or a show's is the server's:
/// every change is sent (a clear too, whatever the mirror setting), one it doesn't take is owed and sent later, and the sync lays the
/// server's list over the journal's (the first sync sends what only this PC has, the newer of two winning; later ones take a rating cleared
/// there as cleared). A season's or an episode's stays on this PC. A Jellyfin server is as before.
/// </summary>
[Collection(CollectionNamesSerial.Name)] // ItemUserData.Refused is one static event
public sealed class JournalSiloRatingsTests : IDisposable
{
	private readonly TempJournal _journal = new();
	private readonly List<(JournalProfile Profile, IReadOnlyList<(Guid Id, int Rating)> Ratings)> _onServer = [];

	public JournalSiloRatingsTests()
	{
		_journal.Server.KeepsRatings = true;
		_journal.Server.RatingClock = () => _journal.Clock.GetUtcNow(); // Silo's times on this PC's timeline
		_journal.Service.RatingsOnServer += (profile, ratings) =>
		{
			lock (_onServer)
			{
				_onServer.Add((profile, ratings));
			}
		};
	}

	public void Dispose() => _journal.Dispose();

	private static readonly Guid Heat = Guid.Parse("11111111-0000-0000-0000-00000000b401");
	private static readonly Guid Ronin = Guid.Parse("11111111-0000-0000-0000-00000000b402");
	private static readonly Guid Arrival = Guid.Parse("11111111-0000-0000-0000-00000000b403");
	private static readonly Guid Sicario = Guid.Parse("11111111-0000-0000-0000-00000000b404");
	private static readonly Guid Show = Guid.Parse("22222222-0000-0000-0000-00000000b401");
	private static readonly Guid Episode = Guid.Parse("33333333-0000-0000-0000-00000000b401");

	private static RatedItem Film(Guid id, string name = "Heat") => new(id, RatedItemKind.Movie, null, name);

	private JournalProfile Alice => TempJournal.Alice;

	private int Local(Guid id) => _journal.Store.GetRating(Alice, id)?.Value ?? 0;

	private string[] SiloCalls => [.. _journal.Server.Calls.Where(x => x.StartsWith("silo-", StringComparison.Ordinal))];

	private Task<JournalRatingsResult?> Sync() => JournalRatingsSync.RunAsync(_journal.Service, Alice, NullLogger.Instance);

	// ---- a change

	[Fact]
	public async Task AFilmsRating_IsSentEveryTime_AClearToo_WhateverTheMirrorSetting()
	{
		Assert.False(_journal.Store.GetSettings().MirrorRatingToJellyfin);

		Assert.True(await _journal.Service.SetRatingAsync(Film(Heat), 7));
		Assert.True(await _journal.Service.SetRatingAsync(Film(Heat), 9));
		Assert.True(await _journal.Service.SetRatingAsync(Film(Heat), 0));

		Assert.Equal([$"silo-rating {Heat:N} 7", $"silo-rating {Heat:N} 9", $"silo-rating {Heat:N} 0"], _journal.Server.Calls);
		Assert.Empty(_journal.Server.OnServer);
		Assert.Empty(_journal.Store.OwedRatings(Alice));
		Assert.Equal(new[] { 7, 9, 0 }, _onServer.Select(x => Assert.Single(x.Ratings)).Select(x => x.Rating)); // Made by Nixie hears each
		Assert.All(_onServer, x => Assert.Equal(Alice, x.Profile));
	}

	[Fact]
	public async Task AShowsRating_IsSent_ASeasonsOrAnEpisodes_StaysOnThisPc_EvenWithTheMirrorOn()
	{
		_journal.Store.SaveSettings(_journal.Store.GetSettings() with { MirrorRatingToJellyfin = true });

		await _journal.Service.SetRatingAsync(new RatedItem(Show, RatedItemKind.Series, Show, "Severance"), 8);
		await _journal.Service.SetRatingAsync(new RatedItem(Episode, RatedItemKind.Episode, Show, "Good News About Hell"), 10);
		await _journal.Service.SetRatingAsync(new RatedItem(Guid.NewGuid(), RatedItemKind.Season, Show, "Season 1"), 6);

		Assert.Equal([$"silo-rating {Show:N} 8"], _journal.Server.Calls); // no Jellyfin mirror, no season or episode asked (Silo's 404)
		Assert.Equal(10, Local(Episode));
	}

	[Fact]
	public async Task OnAJellyfinServer_NothingChanges_TheMirrorAloneSends()
	{
		_journal.Server.KeepsRatings = false;
		_journal.Store.SaveSettings(_journal.Store.GetSettings() with { MirrorRatingToJellyfin = true });

		await _journal.Service.SetRatingAsync(new RatedItem(Show, RatedItemKind.Series, Show, "Severance"), 8);
		await _journal.Service.SetRatingAsync(new RatedItem(Show, RatedItemKind.Series, Show, "Severance"), 0);
		var sync = await Sync();

		Assert.Equal([$"rating {Show:N} 8"], _journal.Server.Calls); // as before: a clear isn't sent, no ratings list asked
		Assert.Null(sync);
		Assert.Null(_journal.Service.ServerRatings);
		Assert.Empty(_onServer);
		Assert.Null(JournalRatingViewModel.From(new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Heat, Type = Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Movie })); // no film rating
	}

	// the 1.12 bug hunt's q2: a rating Silo answered no to said "goes to Silo once Silo answers": the words follow what it answered
	[Theory]
	[InlineData(System.Net.HttpStatusCode.Forbidden, "Silo refused your rating of Heat. It's kept on this PC and sent again at the next sync.")]
	[InlineData(System.Net.HttpStatusCode.UnprocessableEntity, "Silo refused your rating of Heat. It's kept on this PC and sent again at the next sync.")]
	[InlineData(System.Net.HttpStatusCode.TooManyRequests, "Silo is busy just now, so your rating of Heat wasn't sent. It's kept on this PC and sent again at the next sync.")]
	[InlineData(System.Net.HttpStatusCode.InternalServerError, "Silo had a problem with your rating of Heat just now. It's kept on this PC and sent again at the next sync.")]
	[InlineData(null, "Couldn't send your rating of Heat to Silo just now. It's kept on this PC and goes to Silo once Silo answers.")]
	public async Task ARatingSiloDoesntTake_SaysWhatSiloAnswered(System.Net.HttpStatusCode? answered, string words)
	{
		var said = new List<string>();
		void Refused(object? s, string text) { lock (said) { said.Add(text); } }
		ItemUserData.Refused += Refused;
		try
		{
			_journal.Server.RefuseRatings = true;
			_journal.Server.RefusedWith = answered;

			await _journal.Service.SetRatingAsync(Film(Heat, "Heat"), 6);

			Assert.Equal([words], said);
			Assert.Equal([Heat], _journal.Store.OwedRatings(Alice));
		}
		finally
		{
			ItemUserData.Refused -= Refused;
		}
	}

	[Fact]
	public async Task ARatingSiloDoesntTake_IsKept_Owed_Said_AndTheNextSyncSendsTheLatestValueOnce()
	{
		var said = new List<string>();
		void Refused(object? s, string text) { lock (said) { said.Add(text); } }
		ItemUserData.Refused += Refused;
		try
		{
			_journal.Server.RefuseRatings = true;
			await _journal.Service.SetRatingAsync(Film(Heat, "Heat"), 6);
			await _journal.Service.SetRatingAsync(Film(Heat, "Heat"), 9); // a newer change while it's owed: one owed write

			Assert.Equal(9, Local(Heat)); // kept on this PC
			Assert.Equal([Heat], _journal.Store.OwedRatings(Alice));
			Assert.Equal(2, said.Count);
			Assert.Equal("Couldn't send your rating of Heat to Silo just now. It's kept on this PC and goes to Silo once Silo answers.", said[0]);
			Assert.DoesNotContain("Jellyfin", said[0], StringComparison.Ordinal);
			Assert.DoesNotContain("your server", said[0], StringComparison.OrdinalIgnoreCase);
			Assert.Empty(_onServer);

			_journal.Server.RefuseRatings = false;
			await _journal.Service.DrainPendingAsync(Alice); // the review's 2: a drain leaves it to the sync, which reads Silo's list first
			Assert.Equal(2, SiloCalls.Length);
			await Sync();

			Assert.Equal(9, _journal.Server.OnServer[Heat].Rating); // the latest value, once
			Assert.Equal(2, _journal.Server.Calls.Count(x => x == $"silo-rating {Heat:N} 9")); // refused once, then sent once
			Assert.Empty(_journal.Store.OwedRatings(Alice));
			Assert.Equal((Heat, 9), Assert.Single(Assert.Single(_onServer).Ratings));
		}
		finally
		{
			ItemUserData.Refused -= Refused;
		}
	}

	[Fact]
	public async Task AnOwedClear_GoesAsAClear()
	{
		_journal.Server.OnServer[Heat] = new ServerRating(Heat, RatedItemKind.Movie, 8, _journal.Clock.GetUtcNow().AddHours(-1));
		_journal.Server.RefuseRatings = true;
		await _journal.Service.SetRatingAsync(Film(Heat), 0);
		_journal.Server.RefuseRatings = false;

		await Sync();

		Assert.False(_journal.Server.OnServer.ContainsKey(Heat));
		Assert.Empty(_journal.Store.OwedRatings(Alice));
	}

	[Fact]
	public async Task RatedWhileTheSignInKeepsNoRatingsNow_IsOwed_OnlyForAJournalSyncedWithSiloBefore()
	{
		_journal.Server.KeepsRatings = false; // a Silo sign-in whose session hasn't begun: the router's Jellyfin side

		await _journal.Service.SetRatingAsync(Film(Heat), 7);
		Assert.Empty(_journal.Store.OwedRatings(Alice)); // never synced with Silo (a Jellyfin journal, so far): nothing owed

		_journal.Server.KeepsRatings = true;
		await Sync(); // the first: Heat, only here, goes up
		Assert.Equal(7, _journal.Server.OnServer[Heat].Rating);

		_journal.Server.KeepsRatings = false; // the next start, before its session begins
		await _journal.Service.SetRatingAsync(Film(Ronin, "Ronin"), 8);
		await _journal.Service.SetRatingAsync(Film(Heat), 0);
		await _journal.Service.DrainPendingAsync(Alice); // still no session: left untried

		Assert.Equal(new[] { Heat, Ronin }.Order(), _journal.Store.OwedRatings(Alice).Order());
		Assert.Equal(new[] { 0, 0 }, _journal.Store.GetPendingActions(Alice).Select(x => x.Attempts));
		var calls = SiloCalls.Length;

		_journal.Server.KeepsRatings = true; // the session began
		var result = await Sync();

		Assert.Equal(8, _journal.Server.OnServer[Ronin].Rating);
		Assert.False(_journal.Server.OnServer.ContainsKey(Heat)); // the clear went too
		Assert.Equal(8, Local(Ronin)); // not taken as cleared there
		Assert.Equal(new JournalRatingsResult(true, 0, 0, 2, null), result);
		Assert.Equal(3, SiloCalls.Length - calls); // one list, then two owed writes
		Assert.Equal("silo-ratings", SiloCalls[calls]); // the review's 2: the list first
	}

	// ---- the sync

	[Fact]
	public async Task TheFirstSync_TakesSilos_SendsWhatOnlyThisPcHas_TheNewerOfTwoWins_AndEpisodesStayHere()
	{
		var now = _journal.Clock.GetUtcNow();
		_journal.Server.KeepsRatings = false; // rated before 1.12: on this PC only
		await _journal.Service.SetRatingAsync(Film(Heat), 6); // older than Silo's 9
		_journal.Clock.Advance(TimeSpan.FromDays(2));
		await _journal.Service.SetRatingAsync(Film(Ronin, "Ronin"), 8); // newer than Silo's 3
		await _journal.Service.SetRatingAsync(Film(Arrival, "Arrival"), 4); // only here
		await _journal.Service.SetRatingAsync(new RatedItem(Episode, RatedItemKind.Episode, Show, "Pilot"), 10);
		_journal.Server.KeepsRatings = true;
		_journal.Server.OnServer[Heat] = new ServerRating(Heat, RatedItemKind.Movie, 9, now.AddDays(1));
		_journal.Server.OnServer[Ronin] = new ServerRating(Ronin, RatedItemKind.Movie, 3, now.AddDays(1));
		_journal.Server.OnServer[Show] = new ServerRating(Show, RatedItemKind.Series, 7, now); // only on Silo

		var result = await Sync();

		Assert.Equal(new JournalRatingsResult(true, 2, 0, 2, null), result);
		Assert.Equal(9, Local(Heat)); // Silo's, newer
		Assert.Equal(8, Local(Ronin)); // this PC's, newer: sent
		Assert.Equal(8, _journal.Server.OnServer[Ronin].Rating);
		Assert.Equal(4, _journal.Server.OnServer[Arrival].Rating); // only here: sent
		Assert.Equal(7, Local(Show));
		Assert.Equal(RatedItemKind.Series, _journal.Store.GetRating(Alice, Show)!.Kind);
		Assert.Equal(10, Local(Episode));
		Assert.DoesNotContain(SiloCalls, x => x.Contains(Episode.ToString("N"), StringComparison.Ordinal));
		Assert.NotNull(_journal.Store.GetRatingsSyncedAt(Alice));
		var told = Assert.Single(_onServer).Ratings.ToDictionary(x => x.Id, x => x.Rating);
		Assert.Equal(new Dictionary<Guid, int> { [Heat] = 9, [Show] = 7, [Ronin] = 8, [Arrival] = 4 }, told);
	}

	[Fact]
	public async Task ALaterSync_TakesARatingClearedOnSilo_AsCleared_ButNotOneOwed_NorFromAListReadInPart()
	{
		await _journal.Service.SetRatingAsync(Film(Heat), 8);
		await _journal.Service.SetRatingAsync(Film(Ronin, "Ronin"), 6);
		await Sync(); // the first: both on Silo now
		_journal.Server.OnServer.Clear(); // cleared in Silo's own app

		_journal.Server.RatingsInPart = true;
		var partial = await Sync();
		Assert.Equal(0, partial!.Removed); // a list read in part says nothing of what it hasn't
		Assert.Equal(8, Local(Heat));

		_journal.Server.RatingsInPart = false;
		_journal.Server.RefuseRatings = true;
		await _journal.Service.SetRatingAsync(Film(Ronin, "Ronin"), 7); // owed: Silo didn't take it
		var whole = await Sync();

		Assert.Equal(1, whole!.Removed);
		Assert.Equal(0, Local(Heat)); // cleared there: cleared here
		Assert.Equal(7, Local(Ronin)); // owed: this PC's still goes up
		Assert.Equal([Ronin], _journal.Store.OwedRatings(Alice));
		Assert.Contains((Heat, 0), _onServer.Last().Ratings);
	}

	// the review's 2: Silo's list is read first; an owed rating older than Silo's (set in Silo's own app since) gives way to it, never
	// sent over it; one newer than Silo's goes up
	[Fact]
	public async Task AnOwedRating_GivesWayToANewerOneOnSilo_AndIsSentOverAnOlderOne()
	{
		await Sync(); // the marker
		_journal.Clock.Advance(TimeSpan.FromHours(2));
		var owedAt = _journal.Clock.GetUtcNow();
		_journal.Server.RefuseRatings = true;
		await _journal.Service.SetRatingAsync(Film(Heat), 3);
		await _journal.Service.SetRatingAsync(Film(Ronin, "Ronin"), 4);
		_journal.Server.OnServer[Heat] = new ServerRating(Heat, RatedItemKind.Movie, 10, owedAt.AddHours(1)); // set on Silo after it
		_journal.Server.OnServer[Ronin] = new ServerRating(Ronin, RatedItemKind.Movie, 9, owedAt.AddHours(-1)); // set on Silo before it

		var whileRefused = await Sync();
		Assert.Equal(10, Local(Heat)); // Silo's newer one, even while Silo refuses writes
		Assert.Equal([Ronin], _journal.Store.OwedRatings(Alice));
		Assert.Equal(4, Local(Ronin)); // this PC's, newer: still owed
		Assert.Equal((1, 0), (whileRefused!.Taken, whileRefused.Sent));

		_journal.Server.RefuseRatings = false;
		var result = await Sync();

		Assert.Equal(10, _journal.Server.OnServer[Heat].Rating);
		Assert.Single(SiloCalls, x => x == $"silo-rating {Heat:N} 3"); // the one refused at the time; never sent over Silo's
		Assert.Equal(4, _journal.Server.OnServer[Ronin].Rating);
		Assert.Equal(4, Local(Ronin));
		Assert.Empty(_journal.Store.OwedRatings(Alice));
		Assert.Equal(new JournalRatingsResult(true, 0, 0, 1, null), result);
	}

	[Fact]
	public async Task AnOwedRating_IsntSent_WhileSilosListCantBeRead()
	{
		await Sync(); // the marker
		_journal.Server.RefuseRatings = true;
		await _journal.Service.SetRatingAsync(Film(Heat), 7);
		_journal.Server.RefuseRatings = false;
		_journal.Server.RatingsUnread = true;
		var calls = SiloCalls.Length;

		var result = await Sync();

		Assert.False(result!.Completed);
		Assert.Equal(["silo-ratings"], SiloCalls[calls..]); // the list asked, nothing sent without it
		Assert.Equal([Heat], _journal.Store.OwedRatings(Alice));
	}

	// ---- the review's 1: a rating made while the sync runs

	[Fact]
	public async Task ARatingChangedWhileTheListIsRead_IsNotOverwrittenBySilosOlderOne()
	{
		await _journal.Service.SetRatingAsync(Film(Heat), 6);
		await Sync(); // the marker; Silo has 6
		_journal.Clock.Advance(TimeSpan.FromMinutes(1));
		_journal.Server.OnServer[Ronin] = new ServerRating(Ronin, RatedItemKind.Movie, 5, _journal.Clock.GetUtcNow()); // rated in Silo's own app
		_journal.Server.WhileReading = () =>
		{
			_journal.Store.SetRating(Alice, Heat, RatedItemKind.Movie, 9, null, "Heat"); // the user's 9, its PUT not landed when Silo answers
			_journal.Store.SetRating(Alice, Ronin, RatedItemKind.Movie, 8, null, "Ronin");
		};

		var result = await Sync();

		Assert.Equal(9, Local(Heat));
		Assert.Equal(8, Local(Ronin)); // not Silo's 5: rated here meanwhile
		Assert.Equal((0, 0), (result!.Taken, result.Removed));
	}

	[Fact]
	public async Task ARatingMadeWhileTheListIsRead_IsNotRemovedAsClearedOnSilo()
	{
		await Sync(); // the marker
		_journal.Server.WhileReading = () => _journal.Store.SetRating(Alice, Ronin, RatedItemKind.Movie, 8, null, "Ronin");

		var result = await Sync();

		Assert.Equal(8, Local(Ronin));
		Assert.Equal(0, result!.Removed);
	}

	[Fact]
	public async Task ARatingWhoseSaveIsUnderWay_IsLeftAsItIsHere_WhenTheSyncRuns()
	{
		await _journal.Service.SetRatingAsync(Film(Heat), 6);
		await Sync(); // the marker; Silo has 6
		var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_journal.Server.WhileSaving = (_, _) =>
		{
			entered.TrySetResult();
			return held.Task;
		};

		var save = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), 9));
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		_journal.Server.WhileSaving = null;
		var result = await Sync(); // Silo still has 6: the PUT hasn't landed
		held.SetResult();
		await save.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(9, Local(Heat));
		Assert.Equal(9, _journal.Server.OnServer[Heat].Rating);
		Assert.Equal(0, result!.Taken);
	}

	// ---- 1.23.9 (the shipped-feature review's 1): Nixie closed before Silo answered

	// A send that never ends (the network dropped), then the process gone: a new service over the same store, on a later local day, whose
	// sync reads Silo's list. What was rated, changed or cleared here is still as the person left it, and goes to Silo once.
	[Theory]
	[InlineData(0, 7)] // a new rating: was removed here as "cleared on Silo"
	[InlineData(6, 9)] // a change: was turned back to Silo's older score
	[InlineData(6, 0)] // a clear: came back from Silo
	public async Task ARatingWhoseSendNeverEnded_BeforeNixieClosed_IsKept_AndSentOnceAtTheNextDaysSync(int before, int rated)
	{
		if (before > 0)
		{
			await _journal.Service.SetRatingAsync(Film(Heat), before);
		}

		await Sync(); // the marker: this journal's ratings have synced with Silo
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_journal.Server.WhileSaving = (_, _) =>
		{
			entered.TrySetResult();
			return never.Task;
		};

		_ = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), rated)); // never answered: Nixie closes with it under way
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(rated, Local(Heat)); // the star showed at once

		_journal.Server.WhileSaving = null;
		_journal.Clock.Advance(TimeSpan.FromDays(1));
		var reopened = new JournalService(_journal.Store, _journal.Server, _journal.Session, NullLogger<JournalService>.Instance, _journal.Clock);
		var calls = SiloCalls.Length;

		var result = await JournalRatingsSync.RunAsync(reopened, Alice, NullLogger.Instance, daily: true);

		Assert.True(result!.Completed);
		Assert.Equal(rated, Local(Heat)); // as the person left it
		Assert.Equal(rated, _journal.Server.OnServer.TryGetValue(Heat, out var onSilo) ? onSilo.Rating : 0);
		Assert.Equal(["silo-ratings", $"silo-rating {Heat:N} {rated}"], SiloCalls[calls..]); // sent once
		Assert.Empty(_journal.Store.OwedRatings(Alice));
		Assert.Equal((0, 0, 1), (result.Taken, result.Removed, result.Sent));
	}

	// 1.23.9 (the review round's 1): changed while its first send was under way. Silo taking the first cleared what was owed of the title,
	// the newer value's too, so a close during the second send lost it (turned back to the first at the next sync)
	[Theory]
	[InlineData(8, 3)] // changed
	[InlineData(8, 0)] // cleared
	public async Task ARatingChanged_WhileItsFirstSendIsUnderWay_IsStillOwed_WhenNixieClosesBeforeTheSecondEnds(int first, int second)
	{
		await Sync();
		var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var firstHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_journal.Server.WhileSaving = (_, rating) =>
		{
			if (rating == first)
			{
				firstEntered.TrySetResult();
				return firstHeld.Task;
			}

			secondEntered.TrySetResult();
			return never.Task;
		};

		_ = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), first));
		await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		_ = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), second)); // changed before Silo answered
		for (var i = 0; i < 200 && Local(Heat) != second; i++)
		{
			await Task.Delay(25);
		}

		Assert.Equal(second, Local(Heat));
		firstHeld.SetResult(); // Silo takes the first
		await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(10)); // the second is on its way, never answered: Nixie closes

		Assert.Equal([Heat], _journal.Store.OwedRatings(Alice)); // the newer value is still on disk as owed

		_journal.Server.WhileSaving = null;
		_journal.Clock.Advance(TimeSpan.FromDays(1));
		var reopened = new JournalService(_journal.Store, _journal.Server, _journal.Session, NullLogger<JournalService>.Instance, _journal.Clock);
		var calls = SiloCalls.Length;
		var result = await JournalRatingsSync.RunAsync(reopened, Alice, NullLogger.Instance, daily: true);

		Assert.True(result!.Completed);
		Assert.Equal(second, Local(Heat)); // as the person left it, not turned back to the first
		Assert.Equal(second, _journal.Server.OnServer.TryGetValue(Heat, out var onSilo) ? onSilo.Rating : 0);
		Assert.Equal(["silo-ratings", $"silo-rating {Heat:N} {second}"], SiloCalls[calls..]);
		Assert.Empty(_journal.Store.OwedRatings(Alice));
	}

	// the store's own rule: what is owed of a title goes only when the rating held now is the one the server took
	[Fact]
	public void WhatIsOwed_IsClearedOnlyWhenTheRatingHeldNow_IsTheOneSent()
	{
		_journal.Store.SetRating(Alice, Heat, RatedItemKind.Movie, 3, owed: true);
		_journal.Store.RatingSent(Alice, Heat, 8); // an older value's send ended
		Assert.Equal([Heat], _journal.Store.OwedRatings(Alice));
		_journal.Store.RatingSent(Alice, Heat, 3);
		Assert.Empty(_journal.Store.OwedRatings(Alice));

		_journal.Store.SetRating(Alice, Heat, RatedItemKind.Movie, 0, owed: true); // cleared: none is held
		_journal.Store.RatingSent(Alice, Heat, 3);
		Assert.Equal([Heat], _journal.Store.OwedRatings(Alice));
		_journal.Store.RatingSent(Alice, Heat, 0);
		Assert.Empty(_journal.Store.OwedRatings(Alice));
	}

	// the same change is one owed write whatever Silo answers: owed as it is made, still one once refused, none once taken
	[Fact]
	public async Task ARating_IsOwedFromTheMomentItIsMade_OnceOnly_AndNoLongerOnceSiloTakesIt()
	{
		var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_journal.Server.WhileSaving = (_, _) =>
		{
			entered.TrySetResult();
			return held.Task;
		};
		_journal.Server.RefuseRatings = true;

		var save = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), 7));
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal([Heat], _journal.Store.OwedRatings(Alice)); // on disk while the send is under way
		held.SetResult();
		await save.WaitAsync(TimeSpan.FromSeconds(10));

		var owed = Assert.Single(_journal.Store.GetPendingActions(Alice), x => x.Action == PendingJournalAction.Rating); // refused: one, not two
		Assert.Equal(0, owed.Attempts);

		_journal.Server.WhileSaving = null;
		_journal.Server.RefuseRatings = false;
		await _journal.Service.SetRatingAsync(Film(Heat), 8);
		Assert.Empty(_journal.Store.OwedRatings(Alice));
		Assert.Equal(8, _journal.Server.OnServer[Heat].Rating);
	}

	// a season's or an episode's rating stays on this PC, and a Jellyfin server keeps none: nothing is owed for either
	[Fact]
	public async Task NothingIsOwed_ForAnEpisodesRating_NorOnAJellyfinServer()
	{
		await _journal.Service.SetRatingAsync(new RatedItem(Episode, RatedItemKind.Episode, Show, "Pilot"), 10);
		Assert.Empty(_journal.Store.GetPendingActions(Alice));

		_journal.Server.KeepsRatings = false;
		await _journal.Service.SetRatingAsync(Film(Heat), 7);
		Assert.Empty(_journal.Store.GetPendingActions(Alice));
	}

	// ---- the review's 3: a rating Silo keeps refusing

	[Fact]
	public async Task ARatingSiloKeepsRefusing_IsKeptHere_TriedNoMore_SaidOnce_AndAChangeTriesAfresh()
	{
		var said = new List<string>();
		void Refused(object? s, string text) { lock (said) { said.Add(text); } }
		ItemUserData.Refused += Refused;
		try
		{
			await Sync(); // the marker
			_journal.Server.RefuseRatings = true;
			await _journal.Service.SetRatingAsync(Film(Heat, "Heat"), 8);
			said.Clear();

			for (var i = 0; i < JournalService.MaxAttempts + 3; i++)
			{
				await Sync();
			}

			Assert.Equal(8, Local(Heat)); // never deleted because Silo refused it
			Assert.Equal([Heat], _journal.Store.OwedRatings(Alice));
			Assert.Equal(1 + JournalService.MaxAttempts, SiloCalls.Count(x => x == $"silo-rating {Heat:N} 8")); // the change, then the tries: no more
			Assert.Equal(["Silo didn't take your rating of Heat. It stays on this PC; change it to send it again."], said);
			Assert.DoesNotContain("your server", said[0], StringComparison.OrdinalIgnoreCase);

			_journal.Server.RefuseRatings = false;
			await Sync();
			Assert.Equal([Heat], _journal.Store.OwedRatings(Alice)); // still not tried
			Assert.False(_journal.Server.OnServer.ContainsKey(Heat));
			Assert.Equal(8, Local(Heat));

			await _journal.Service.SetRatingAsync(Film(Heat, "Heat"), 7); // a real change: a fresh try
			Assert.Equal(7, _journal.Server.OnServer[Heat].Rating);
			Assert.Empty(_journal.Store.OwedRatings(Alice));
		}
		finally
		{
			ItemUserData.Refused -= Refused;
		}
	}

	// ---- the review's 6: two quick changes

	[Fact]
	public async Task TwoQuickChanges_AreSentOneAfterTheOther_TheLatestLast()
	{
		var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_journal.Server.WhileSaving = (_, rating) =>
		{
			if (rating != 6)
			{
				return Task.CompletedTask;
			}

			entered.TrySetResult();
			return held.Task;
		};

		var first = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), 6));
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		var second = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), 9));
		await Task.Delay(100);
		Assert.Equal([$"silo-rating {Heat:N} 6"], SiloCalls); // the second waits for the first
		held.SetResult();
		await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal([$"silo-rating {Heat:N} 6", $"silo-rating {Heat:N} 9"], SiloCalls);
		Assert.Equal(9, _journal.Server.OnServer[Heat].Rating);
		Assert.Equal(9, Local(Heat));
		Assert.Empty(_journal.Store.OwedRatings(Alice));
	}

	[Fact]
	public async Task AnotherProfilesChange_WhileASaveIsUnderWay_IsSentOnItsOwn()
	{
		var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_journal.Server.WhileSaving = (_, rating) =>
		{
			if (rating != 6)
			{
				return Task.CompletedTask;
			}

			entered.TrySetResult();
			return held.Task;
		};

		var alice = Task.Run(() => _journal.Service.SetRatingAsync(Film(Heat), 6));
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		_journal.Session.Current = TempJournal.Bob; // Switch user while Alice's save is under way

		await _journal.Service.SetRatingAsync(Film(Heat), 7).WaitAsync(TimeSpan.FromSeconds(10)); // Bob's own: not behind Alice's
		Assert.Contains($"silo-rating {Heat:N} 7", SiloCalls);
		Assert.Empty(_journal.Store.OwedRatings(TempJournal.Bob));
		Assert.Equal(7, _journal.Store.GetRating(TempJournal.Bob, Heat)?.Value);

		held.SetResult();
		await alice.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(6, Local(Heat)); // Alice's own, kept in her journal
	}

	[Fact]
	public async Task TheRatingPanel_SavesTwoQuickClicksInTheOrderMade()
	{
		var vm = new JournalRatingViewModel(_journal.Service, NullLogger<JournalRatingViewModel>.Instance);
		await vm.LoadAsync(new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Heat, Name = "Heat", Type = Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Movie });
		using var held = new ManualResetEventSlim();
		using var entered = new ManualResetEventSlim();
		var holdOne = 1;
		_journal.Session.WhileAsked = () =>
		{
			// the first click's save held before it writes anything: without the turn, the second's would be written and sent first
			if (Interlocked.Exchange(ref holdOne, 0) == 1)
			{
				entered.Set();
				held.Wait(TimeSpan.FromSeconds(10));
			}
		};

		vm.Value = 6;
		var first = vm.LastSave;
		Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
		vm.Value = 9;
		var second = vm.LastSave;
		await Task.Delay(100);
		held.Set();
		await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
		_journal.Session.WhileAsked = null;

		Assert.Equal(9, Local(Heat));
		Assert.Equal(9, _journal.Server.OnServer[Heat].Rating);
		Assert.Equal([$"silo-rating {Heat:N} 6", $"silo-rating {Heat:N} 9"], SiloCalls);
	}

	[Fact]
	public async Task ASyncThatCantReadTheList_ChangesNothing_AndKeepsTheFirstSyncFirst()
	{
		_journal.Server.KeepsRatings = false;
		await _journal.Service.SetRatingAsync(Film(Heat), 8);
		_journal.Server.KeepsRatings = true;
		_journal.Server.RatingsUnread = true;

		var result = await Sync();

		Assert.False(result!.Completed);
		Assert.Equal(8, Local(Heat));
		Assert.Null(_journal.Store.GetRatingsSyncedAt(Alice)); // the next sync is still the first: Heat goes up then, not cleared
		_journal.Server.RatingsUnread = false;
		await Sync();
		Assert.Equal(8, _journal.Server.OnServer[Heat].Rating);
	}

	[Fact]
	public async Task ASwitchOfSignIn_WhileTheListIsRead_WritesNothing()
	{
		_journal.Server.OnServer[Heat] = new ServerRating(Heat, RatedItemKind.Movie, 9, DateTimeOffset.UtcNow);
		_journal.Server.WhileReading = () => _journal.Session.Current = TempJournal.Bob;

		var result = await Sync();

		Assert.Equal(JournalSync.SwitchedError, result!.Error);
		Assert.Equal(0, Local(Heat));
		Assert.Null(_journal.Store.GetRatingsSyncedAt(Alice));
		Assert.Empty(_onServer);
	}

	[Fact]
	public async Task TheJournalsSync_SyncsTheRatings_OnlyWhereTheServerKeepsThem()
	{
		_journal.Server.OnServer[Heat] = new ServerRating(Heat, RatedItemKind.Movie, 9, DateTimeOffset.UtcNow);

		await _journal.NewSync().SyncAsync();
		Assert.Equal(9, Local(Heat));
		Assert.Contains("silo-ratings", _journal.Server.Calls);

		_journal.Server.KeepsRatings = false;
		var asked = _journal.Server.Calls.Count(x => x == "silo-ratings");
		await _journal.NewSync().SyncAsync();
		Assert.Equal(asked, _journal.Server.Calls.Count(x => x == "silo-ratings"));
	}

	[Fact]
	public async Task TheDiarysSettings_SayTheRatingsAreKeptOnSilo_InPlaceOfTheJellyfinSwitch()
	{
		var vm = new DiaryViewModel(_journal.Service, _journal.NewSync(), Moq.Mock.Of<Services.INavigationServiceCore>(), NullLogger<DiaryViewModel>.Instance);

		await vm.LoadAsync();
		Assert.Equal((true, false), (vm.RatingsOnServer, vm.OffersMirrorRating));

		_journal.Server.KeepsRatings = false; // a Jellyfin server
		await vm.LoadAsync();
		Assert.Equal((false, true), (vm.RatingsOnServer, vm.OffersMirrorRating));
	}

	[Fact]
	public void AFilm_IsRatedOnlyWhereTheServerKeepsRatings()
	{
		var film = new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Heat, Name = "Heat", Type = Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Movie };

		Assert.Equal(new RatedItem(Heat, RatedItemKind.Movie, null, "Heat"), JournalRatingViewModel.From(film, films: true));
		Assert.Null(JournalRatingViewModel.From(film, films: false));
		Assert.Null(JournalRatingViewModel.From(film));
	}

	[Fact]
	public async Task TheRatingPanel_OffersAFilm_OnSilo_AndNotOnJellyfin()
	{
		var vm = new JournalRatingViewModel(_journal.Service, NullLogger<JournalRatingViewModel>.Instance);
		var film = new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Sicario, Name = "Sicario", Type = Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Movie };

		await vm.LoadAsync(film);
		Assert.True(vm.IsAvailable);
		vm.Value = 9;
		await vm.LastSave!;
		Assert.Equal(9, _journal.Server.OnServer[Sicario].Rating);

		_journal.Server.KeepsRatings = false;
		await vm.LoadAsync(film);
		Assert.False(vm.IsAvailable);
	}
}
