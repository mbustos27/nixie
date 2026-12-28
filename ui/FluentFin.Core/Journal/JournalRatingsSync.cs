using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Journal;

/// <summary>Nixie 1.12 (silo, B4): what a sync of the ratings did: taken from the server, removed here (cleared there), and sent up.</summary>
public sealed record JournalRatingsResult(bool Completed, int Taken, int Removed, int Sent, string? Error)
{
	public override string ToString() => Completed
		? $"ratings: {Taken} taken from the server, {Removed} cleared there, {Sent} sent"
		: $"ratings: not synced ({Error})";
}

/// <summary>
/// Nixie 1.12 (silo, B4): the Journal's ratings of films and shows synced with a server that keeps them (a native Silo sign-in), at each
/// Journal sync (the start of a session and the Diary's Sync) and after a play's report once the server answers again. Silo's list is read
/// first, and is the truth for them:
/// <list type="bullet">
/// <item>what this journal still owes the server goes next: one older than Silo's rating of the title (set in Silo's own app since) gives way
/// to it (the review's 2); one tried <see cref="JournalService.MaxAttempts"/> times is kept here and not tried again until it changes, the
/// window told once (the review's 3); the rest are sent, the value this journal holds then;</item>
/// <item>each of Silo's ratings is taken (its score and when it was set);</item>
/// <item>a rating of a film or show Silo no longer has was cleared there (in Silo's own app): it goes here too. Not on the first sync of a
/// journal (<see cref="JournalStore.GetRatingsSyncedAt"/> is null): what only this PC has then (rated before 1.12, when Silo's ratings
/// weren't sent) is sent up, and where both have one, the newer wins. Nor when Silo's list was longer than is read at once;</item>
/// <item>a title rated here since the list began to be read, or whose save is under way, is left as it is here (the review's 1): its own save
/// sends it;</item>
/// <item>a season's or an episode's rating stays on this PC (Silo keeps none).</item>
/// </list>
/// One at a time. It stops, writing nothing more, as soon as Nixie is signed in as someone else. A Jellyfin server keeps no ratings: nothing
/// is asked.
/// <para>
/// 1.12 review (Minor): a sync of its own (<c>daily</c>: the sign-in's, the one after a play's report) reads Silo's list at most once a local
/// day, and shares that read with the library index (<see cref="IServerRatings.ReadRatingsAsync(bool, CancellationToken)"/>). Once synced
/// today, it uses the day's list kept in this run, else sends only what this PC owes. The Diary's Sync reads the list again.
/// </para>
/// </summary>
public static class JournalRatingsSync
{
	public const string RunningError = "a sync of the ratings is already running";

	public static async Task<JournalRatingsResult?> RunAsync(JournalService journal, JournalProfile profile, ILogger? logger, CancellationToken cancellationToken = default,
		bool daily = false)
	{
		if (journal.ServerRatings is not { } ratings)
		{
			return null;
		}

		if (!await journal.RatingsSyncGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
		{
			return new JournalRatingsResult(false, 0, 0, 0, RunningError);
		}

		try
		{
			return await RunOnceAsync(journal, ratings, profile, logger, daily, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			journal.RatingsSyncGate.Release();
		}
	}

	private static async Task<JournalRatingsResult> RunOnceAsync(JournalService journal, IServerRatings ratings, JournalProfile profile, ILogger? logger, bool daily,
		CancellationToken cancellationToken)
	{
		var store = journal.Store;
		var startedAt = journal.Clock.GetUtcNow();
		if (journal.Session.Current != profile)
		{
			return new JournalRatingsResult(false, 0, 0, 0, JournalSync.SwitchedError);
		}

		// this journal's ratings as the list begins to be read: one changed here after it is left as it is (the review's 1)
		var asRead = store.GetRatings(profile).Where(x => ServerRatingsOf.Keeps(x.Kind)).ToDictionary(x => x.ItemId);
		// 1.12 review (Minor): synced today already (a sync of its own): the day's list kept in this run, with no request; none kept, only what
		// this PC owes goes. Else the day's list, shared with the index (read now when neither has); the Diary's Sync reads it again
		var syncedToday = daily && store.GetRatingsSyncedAt(profile) is { } synced && SameLocalDay(journal.Clock, synced, startedAt);
		var read = syncedToday
			? ratings.ReadToday()
			: await journal.AskAsync(() => ratings.ReadRatingsAsync(fresh: !daily, cancellationToken), null, cancellationToken).ConfigureAwait(false);
		var listKnown = read is not null;
		read ??= syncedToday ? new ServerRatings([], Whole: false) : null;
		if (journal.Session.Current != profile)
		{
			return new JournalRatingsResult(false, 0, 0, 0, JournalSync.SwitchedError);
		}

		if (read is null)
		{
			logger?.LogInformation("Journal: Silo's ratings couldn't be read: they're synced at the next sync");
			return new JournalRatingsResult(false, 0, 0, 0, "Silo did not answer");
		}

		var theirs = new Dictionary<Guid, ServerRating>();
		foreach (var rating in read.Items)
		{
			if (!theirs.TryGetValue(rating.ItemId, out var had) || rating.RatedAt > had.RatedAt)
			{
				theirs[rating.ItemId] = rating;
			}
		}

		// what this journal owes, against Silo's list (the review's 2 and 3)
		var changed = new List<(Guid Id, int Rating)>();
		var sentIds = new HashSet<Guid>();
		var gaveWay = 0;
		foreach (var owed in store.GetPendingActions(profile).Where(x => x.Action == PendingJournalAction.Rating))
		{
			if (journal.Session.Current != profile)
			{
				return new JournalRatingsResult(false, 0, 0, sentIds.Count, JournalSync.SwitchedError);
			}

			if (theirs.TryGetValue(owed.ItemId, out var newer) && newer.RatedAt > owed.At)
			{
				store.CompletePendingAction(owed.Id); // set on Silo after this change was made here: Silo's wins (taken below)
				gaveWay++;
				continue;
			}

			if (owed.Attempts >= JournalService.MaxAttempts || journal.SavingRating(profile, owed.ItemId))
			{
				continue; // kept here, not tried again until it changes; or its own save is under way
			}

			if (await journal.SaveRatingInTurnAsync(profile, ratings, owed.ItemId, cancellationToken, owed: owed.Id, raise: false).ConfigureAwait(false))
			{
				sentIds.Add(owed.ItemId);
				changed.Add((owed.ItemId, store.GetRating(profile, owed.ItemId)?.Value ?? 0));
			}
			else if (owed.Attempts + 1 >= JournalService.MaxAttempts && store.GetPendingActions(profile).Any(x => x.Id == owed.Id))
			{
				// the last try: kept on this PC, not sent again until it changes; said once
				logger?.LogWarning("Journal: Silo didn't take the rating of {ItemId} after {Attempts} tries: kept on this PC, not sent again until it changes", owed.ItemId, JournalService.MaxAttempts);
				ItemUserData.SayRefused(JournalService.RatingNotTakenText(store.GetRating(profile, owed.ItemId)?.Name));
			}
		}

		if (journal.Session.Current != profile)
		{
			return new JournalRatingsResult(false, 0, 0, sentIds.Count, JournalSync.SwitchedError);
		}

		if (!listKnown)
		{
			// 1.12 review (Minor): Silo's list was read today, and isn't kept in this run: only what this PC owed went (nothing taken or cleared)
			journal.RaiseRatingsOnServer(profile, changed);
			var owedOnly = new JournalRatingsResult(true, 0, 0, sentIds.Count, null);
			logger?.LogInformation("Journal: {Result} (Silo's list was read today: only what this PC owed was sent)", owedOnly);
			return owedOnly;
		}

		var first = store.GetRatingsSyncedAt(profile) is null;
		var stillOwed = store.OwedRatings(profile);
		bool Here(Guid id) => stillOwed.Contains(id) || sentIds.Contains(id) || journal.SavingRating(profile, id); // this PC's goes up, or just went
		var take = new List<ServerRating>();
		var send = new List<ItemRating>();
		foreach (var rating in theirs.Values)
		{
			if (Here(rating.ItemId))
			{
				continue;
			}

			if (!asRead.TryGetValue(rating.ItemId, out var here))
			{
				take.Add(rating);
			}
			else if (here.Value != rating.Rating)
			{
				// the first sync: the newer of the two; after it every change here was sent or is owed (from the moment it is made, 1.23.9:
				// skipped above), so Silo's is the later one
				if (first && here.UpdatedAt > rating.RatedAt)
				{
					send.Add(here);
				}
				else
				{
					take.Add(rating);
				}
			}
		}

		var onlyHere = asRead.Values.Where(x => !theirs.ContainsKey(x.ItemId) && !Here(x.ItemId)).ToList();
		List<Guid> remove = first || !read.Whole ? [] : [.. onlyHere.Select(x => x.ItemId)];
		if (first)
		{
			send.AddRange(onlyHere);
		}

		var (taken, removed) = store.ApplyServerRatings(profile, take, remove, asRead);
		changed.AddRange([.. taken.Select(x => (x.ItemId, x.Rating)), .. removed.Select(x => (x, 0))]);
		var sent = sentIds.Count;
		foreach (var rating in send)
		{
			if (journal.Session.Current != profile)
			{
				break;
			}

			if (await journal.SaveRatingInTurnAsync(profile, ratings, rating.ItemId, cancellationToken, raise: false).ConfigureAwait(false))
			{
				sent++;
				changed.Add((rating.ItemId, store.GetRating(profile, rating.ItemId)?.Value ?? 0));
			}
		}

		if (journal.Session.Current != profile)
		{
			return new JournalRatingsResult(false, taken.Count, removed.Count, sent, JournalSync.SwitchedError);
		}

		store.SetRatingsSyncedAt(profile, startedAt);
		if (taken.Count > 0 || removed.Count > 0)
		{
			journal.NotifyChanged(profile);
		}

		journal.RaiseRatingsOnServer(profile, changed);
		var result = new JournalRatingsResult(true, taken.Count, removed.Count, sent, null);
		logger?.LogInformation("Journal: {Result} ({Kept} on Silo{Part}{GaveWay})", result, theirs.Count, read.Whole ? "" : ", more than is read at once",
			gaveWay > 0 ? $", {gaveWay} owed gave way to a newer one on Silo" : "");
		return result;
	}

	// 1.12 review (Minor): whether two moments fall on one local day (the Journal's clock's zone)
	private static bool SameLocalDay(TimeProvider clock, DateTimeOffset a, DateTimeOffset b) =>
		TimeZoneInfo.ConvertTime(a, clock.LocalTimeZone).Date == TimeZoneInfo.ConvertTime(b, clock.LocalTimeZone).Date;
}
