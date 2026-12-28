using System.Reactive.Linq;
using System.Reactive.Subjects;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Core.Journal;

/// <summary>An item the user rates from a page (an episode, season or series).</summary>
public sealed record RatedItem(Guid Id, RatedItemKind Kind, Guid? SeriesId, string? Name);

/// <summary>
/// The journal for the pages: the current user's entries and ratings, the settings, the writes to Jellyfin the journal owes,
/// and <see cref="Changed"/> when anything was written. Everything is for the journal of whoever is signed in now
/// (<see cref="IJournalSession"/>). Store calls are small and synchronous; the pages call them off the UI thread.
/// </summary>
public sealed class JournalService
{
	/// <summary>A queued write is dropped after this many failed attempts (an item deleted from the server would fail forever).</summary>
	public const int MaxAttempts = 20;

	private readonly Subject<JournalProfile> _changed = new();
	private readonly SemaphoreSlim _drain = new(1, 1);

	/// <summary>Nixie 1.12 (silo, B4): one sync of the ratings at a time (<see cref="JournalRatingsSync"/>).</summary>
	internal SemaphoreSlim RatingsSyncGate { get; } = new(1, 1);

	public JournalService(JournalStore store, IJournalServer server, IJournalSession session, ILogger<JournalService>? logger = null, TimeProvider? clock = null)
	{
		Store = store;
		Server = server;
		Session = session;
		Logger = (ILogger?)logger ?? NullLogger.Instance;
		Clock = clock ?? TimeProvider.System;
	}

	public JournalStore Store { get; }

	public IJournalServer Server { get; }

	public IJournalSession Session { get; }

	public TimeProvider Clock { get; }

	internal ILogger Logger { get; }

	/// <summary>The journal whose entries or ratings were written (from any thread).</summary>
	public IObservable<JournalProfile> Changed => _changed.AsObservable();

	public JournalProfile? CurrentProfile => Session.Current;

	public void NotifyChanged(JournalProfile profile)
	{
		try
		{
			_changed.OnNext(profile);
		}
		catch (Exception ex)
		{
			Logger.LogWarning(ex, "Journal: a page failed to take a change");
		}
	}

	public JournalSettings GetSettings() => Store.GetSettings();

	public void SaveSettings(JournalSettings settings) => Store.SaveSettings(settings);

	/// <summary>The current journal's entries, newest first (none when nobody is signed in).</summary>
	public IReadOnlyList<DiaryEntry> GetEntries() => CurrentProfile is { } profile ? Store.GetEntries(profile) : [];

	/// <summary>The current journal's ratings by item.</summary>
	public IReadOnlyDictionary<Guid, ItemRating> GetRatings() =>
		CurrentProfile is { } profile ? Store.GetRatings(profile).ToDictionary(x => x.ItemId) : new Dictionary<Guid, ItemRating>();

	public bool UpdateEntry(long id, DiaryEntryEdit edit)
	{
		if (CurrentProfile is not { } profile || !Store.UpdateEntry(profile, id, edit))
		{
			return false;
		}

		NotifyChanged(profile);
		return true;
	}

	/// <summary>Deletes a diary entry. Jellyfin's played state stays: deleting a diary line is not "unwatch".</summary>
	public bool DeleteEntry(long id)
	{
		if (CurrentProfile is not { } profile || !Store.DeleteEntry(profile, id))
		{
			return false;
		}

		NotifyChanged(profile);
		return true;
	}

	/// <summary>Nixie 1.19 (social): the Diary's Undo after a delete.</summary>
	public bool RestoreEntry(long id)
	{
		if (CurrentProfile is not { } profile || !Store.RestoreEntry(profile, id))
		{
			return false;
		}

		NotifyChanged(profile);
		return true;
	}

	/// <summary>The current user's rating of the item: 1-10, 0 when not rated.</summary>
	public int GetRating(Guid itemId) => CurrentProfile is { } profile ? Store.GetRating(profile, itemId)?.Value ?? 0 : 0;

	/// <summary>
	/// Sets (1-10) or clears (0) the current user's rating. Sent to Jellyfin as well only when that setting is on (it defaults
	/// off, decision 5); a clear is not sent (what the server does with one is not verified). False when nobody is signed in.
	/// Nixie 1.12 (silo, B4): on a server that keeps ratings (<see cref="ServerRatings"/>: a native Silo sign-in), a film's or a show's is
	/// the server's: every change is sent, a clear too, whatever the setting, one save of a title at a time; one the server doesn't take is
	/// owed and sent at the ratings' sync (<see cref="JournalRatingsSync"/>), and the window says so. A season's or an episode's stays on this
	/// PC (Silo keeps none).
	/// </summary>
	public async Task<bool> SetRatingAsync(RatedItem item, int value, CancellationToken cancellationToken = default)
	{
		if (CurrentProfile is not { } profile)
		{
			return false;
		}

		value = StarRating.Normalize(value);
		// 1.23.9 (the shipped-feature review's 1): on a server that keeps ratings, a film's or a show's is owed from the moment it is
		// made, written with it. Until then a send still under way when Nixie closed left nothing on disk, and the next day's sync took the
		// rating as cleared on Silo (or took Silo's older score back). The send below clears it once Silo takes it
		var ratings = ServerRatingsOf.Keeps(item.Kind) ? ServerRatings : null;
		Store.SetRating(profile, item.Id, item.Kind, value, item.SeriesId, item.Name, owed: ratings is not null);
		NotifyChanged(profile);
		if (ratings is not null)
		{
			// the review's 6: in turn with a save of the title under way (the value held when it goes); the window told once if not taken, in
			// words that follow what Silo answered (the 1.12 bug hunt's q2)
			var trace = AnswerTrace.Begin();
			await SaveRatingInTurnAsync(profile, ratings, item.Id, cancellationToken, refused: () => RatingNotSentText(item.Name, trace)).ConfigureAwait(false);
		}
		else if (ServerRatingsOf.Keeps(item.Kind) && Store.GetRatingsSyncedAt(profile) is not null)
		{
			// 1.12 (silo, B4): this journal's ratings are a server's that keeps them, but the sign-in in use doesn't now (its session not
			// begun): owed, so the next sync doesn't take it as cleared there
			Store.OweRating(profile, item.Id);
		}
		else if (value > 0 && ServerRatings is null && Store.GetSettings().MirrorRatingToJellyfin) // 1.12 (silo, B4): never on Silo (a season or an episode is a 404)
		{
			await AskAsync(() => Server.SetRatingAsync(item.Id, value, cancellationToken), false, cancellationToken).ConfigureAwait(false);
		}

		return true;
	}

	// ---- Nixie 1.12 (silo, B4): ratings a server keeps

	/// <summary>The server's own ratings when the sign-in in use keeps them (a native Silo session), else null (a Jellyfin server).</summary>
	public IServerRatings? ServerRatings => ServerRatingsOf.Of(Server);

	/// <summary>
	/// The review's 5: whether the sign-in in use is Silo's (its own API, its session begun or not; or a kept native session): the Journal's
	/// words name Silo then, never Jellyfin.
	/// </summary>
	public bool OnSilo => SessionInfo.Kind == ServerSessionKind.Silo || ServerRatings is not null;

	/// <summary>The review's 5: the server's name in the Journal's words: "Silo" on a Silo sign-in, else "Jellyfin" (as before).</summary>
	public string ServerName => OnSilo ? "Silo" : "Jellyfin";

	/// <summary>
	/// The server has these ratings of films and shows now (each id and score, 0 for a clear), from any thread: Made by Nixie lays them over
	/// its index at once (<see cref="SmartCollections.RatedTitles"/>). Raised for a change sent now, one owed and sent later, and what a
	/// sync brought from the server.
	/// </summary>
	public event Action<JournalProfile, IReadOnlyList<(Guid Id, int Rating)>>? RatingsOnServer;

	internal void RaiseRatingsOnServer(JournalProfile profile, IReadOnlyList<(Guid Id, int Rating)> ratings)
	{
		if (ratings.Count == 0)
		{
			return;
		}

		try
		{
			RatingsOnServer?.Invoke(profile, ratings);
		}
		catch (Exception ex)
		{
			Logger.LogWarning(ex, "Journal: a listener failed to take a rating");
		}
	}

	/// <summary>
	/// "Couldn't send your rating of Heat to Silo just now. It's kept on this PC and goes to Silo once Silo answers." The 1.12 bug hunt's q2: when
	/// Silo did answer, it says what: it refused it (a 4xx), it's busy (a 429 or 503), or had a problem (a 5xx); the rating is sent again at
	/// the next sync (owed).
	/// </summary>
	public static string RatingNotSentText(string? name, AnswerTrace? trace = null)
	{
		var of = string.IsNullOrWhiteSpace(name) ? "" : " of " + name.Trim();
		return trace switch
		{
			{ Withheld: null, Refused: true } => $"Silo refused your rating{of}. It's kept on this PC and sent again at the next sync.",
			{ Withheld: null, Busy: true } => $"Silo is busy just now, so your rating{of} wasn't sent. It's kept on this PC and sent again at the next sync.",
			{ Withheld: null, ServersFault: true } => $"Silo had a problem with your rating{of} just now. It's kept on this PC and sent again at the next sync.",
			_ => $"Couldn't send your rating{of} to Silo just now. It's kept on this PC and goes to Silo once Silo answers.",
		};
	}

	/// <summary>
	/// The review's 3: "Silo didn't take your rating of Heat. It stays on this PC; change it to send it again." Said once, when the last of
	/// <see cref="MaxAttempts"/> tries isn't taken: the rating is kept here and not sent again until it changes.
	/// </summary>
	public static string RatingNotTakenText(string? name) =>
		$"Silo didn't take your rating{(string.IsNullOrWhiteSpace(name) ? "" : " of " + name.Trim())}. It stays on this PC; change it to send it again.";

	// the review's 6: one save of a title's rating to the server at a time (a journal's: another profile's never joins it). A change made
	// while one is under way goes when it ends, with the value this journal holds then, so two quick clicks can't arrive in the other order
	private readonly Dictionary<(JournalProfile Profile, Guid ItemId), RatingTurn> _ratingTurns = [];

	private sealed class RatingTurn
	{
		public bool Again;
		public Func<string>? Refused;
		public readonly TaskCompletionSource<bool> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	/// <summary>Whether a save of the title's rating to the server is under way (the ratings' sync leaves such a title as it is here).</summary>
	internal bool SavingRating(JournalProfile profile, Guid itemId)
	{
		lock (_ratingTurns)
		{
			return _ratingTurns.ContainsKey((profile, itemId));
		}
	}

	/// <summary>
	/// The rating this journal holds of <paramref name="itemId"/> to the server, in turn: a save of it under way takes this one on when it
	/// ends (this call waits for it). <paramref name="owed"/>: the owed write this is (its tries counted; a change made meanwhile is owed
	/// afresh). <paramref name="refused"/>: what the window says when the last save isn't taken (once). Nothing is sent once Nixie is signed in
	/// as someone else: it stays owed to this journal's server. True when the server took the last one sent.
	/// </summary>
	internal async Task<bool> SaveRatingInTurnAsync(JournalProfile profile, IServerRatings ratings, Guid itemId, CancellationToken cancellationToken, long? owed = null, bool raise = true, Func<string>? refused = null)
	{
		RatingTurn turn;
		bool joined;
		lock (_ratingTurns)
		{
			joined = _ratingTurns.TryGetValue((profile, itemId), out var running);
			turn = running ?? new RatingTurn();
			turn.Again |= joined;
			turn.Refused = refused ?? turn.Refused;
			_ratingTurns[(profile, itemId)] = turn;
		}

		if (joined)
		{
			return await turn.Done.Task.ConfigureAwait(false);
		}

		var sent = false;
		var say = false;
		try
		{
			for (var round = 0; ; round++)
			{
				if (Session.Current != profile)
				{
					if (owed is null || round > 0)
					{
						Store.OweRating(profile, itemId);
					}

					break;
				}

				var value = Store.GetRating(profile, itemId)?.Value ?? 0;
				sent = await SendRatingAsync(profile, ratings, itemId, value, cancellationToken, round == 0 ? owed : null, raise || round > 0).ConfigureAwait(false);
				lock (_ratingTurns)
				{
					if (!turn.Again)
					{
						_ratingTurns.Remove((profile, itemId));
						say = !sent && turn.Refused is not null;
						break;
					}

					turn.Again = false;
				}
			}
		}
		finally
		{
			lock (_ratingTurns)
			{
				if (_ratingTurns.TryGetValue((profile, itemId), out var still) && still == turn)
				{
					_ratingTurns.Remove((profile, itemId));
				}
			}

			turn.Done.TrySetResult(sent);
		}

		if (say)
		{
			ItemUserData.SayRefused(turn.Refused!());
		}

		return sent;
	}

	// one rating to the server: owed when it isn't taken, no longer owed when it is. An owed one sent again (owed: its queued write) is
	// tried once more or done; only that write, so a newer change queued meanwhile stays owed. 1.23.9: a change made on a page is owed
	// already when it gets here (SetRatingAsync); OweRating replaces that write, so one not taken is still owed once
	internal async Task<bool> SendRatingAsync(JournalProfile profile, IServerRatings ratings, Guid itemId, int value, CancellationToken cancellationToken, long? owed = null, bool raise = true)
	{
		var sent = await AskAsync(() => ratings.SaveRatingAsync(itemId, value, cancellationToken), false, cancellationToken).ConfigureAwait(false);
		if (!sent)
		{
			if (owed is { } queued)
			{
				Store.FailPendingAction(queued, "rating not taken");
			}
			else
			{
				Store.OweRating(profile, itemId);
			}

			return false;
		}

		// 1.23.9 (the review round's 1): no longer owed only when the rating held now is the one just taken. It cleared whatever was owed
		// of the title, so a change made while this one was on its way lost its owed write, and was lost with a close before its own send
		// ended. The sync's send too (owed): by the value, not the owed row's id, which SQLite can give to the row that replaced it
		Store.RatingSent(profile, itemId, value);

		if (raise)
		{
			RaiseRatingsOnServer(profile, [(itemId, value)]);
		}

		return true;
	}
	// end 1.12 (silo, B4)

	/// <summary>
	/// A request to the server that, whatever happens, answers <paramref name="failed"/> instead of throwing (but for our own
	/// cancellation). <see cref="IJournalServer"/> promises not to throw; this holds the journal to that if it ever does.
	/// </summary>
	internal async Task<T> AskAsync<T>(Func<Task<T>> request, T failed, CancellationToken cancellationToken = default)
	{
		try
		{
			return await request().ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			Logger.LogWarning("Journal: a request to Jellyfin failed: {Error}", ex.GetType().Name);
			return failed;
		}
	}

	/// <summary>
	/// Sends the writes this journal still owes Jellyfin (a mark-played after a failed Stopped report), only while FluentFin is
	/// signed in as that journal's server and user. One at a time; never throws (but for cancellation).
	/// </summary>
	public async Task DrainPendingAsync(JournalProfile profile, CancellationToken cancellationToken = default)
	{
		if (!await _drain.WaitAsync(0, cancellationToken))
		{
			return;
		}

		try
		{
			foreach (var action in Store.GetPendingActions(profile))
			{
				if (Session.Current != profile)
				{
					return;
				}

				if (action.Action == PendingJournalAction.Rating)
				{
					// 1.12 (silo, B4; the review's 2 and 3): an owed rating goes at the ratings' sync, after Silo's list is read (one older than
					// Silo's gives way to it: JournalRatingsSync); never dropped here, whatever its tries
					continue;
				}

				if (action.Action != PendingJournalAction.MarkPlayed || action.Attempts >= MaxAttempts)
				{
					Logger.LogWarning("Journal: dropping the queued {Action} of {ItemId} after {Attempts} attempts", action.Action, action.ItemId, action.Attempts);
					Store.CompletePendingAction(action.Id);
					continue;
				}

				var data = await AskAsync(() => Server.GetUserDataAsync(action.ItemId, cancellationToken), null, cancellationToken).ConfigureAwait(false);
				if (Session.Current != profile)
				{
					// the answer may be another user's, and the next request would be sent as them
					return;
				}

				if (data is null)
				{
					Store.FailPendingAction(action.Id, "user data not readable");
					continue;
				}

				// the server has this play already (the report may have arrived after all)
				var done = data.Played && data.LastPlayedDate is { } last && last >= action.At - JournalSync.SamePlayWindow;
				if (!done && !await AskAsync(() => Server.MarkPlayedAsync(action.ItemId, action.At, cancellationToken), false, cancellationToken).ConfigureAwait(false))
				{
					Store.FailPendingAction(action.Id, "mark played refused");
					continue;
				}

				Store.CompletePendingAction(action.Id);
				if (action.EntryId is { } entryId)
				{
					Store.MarkOnServer(profile, entryId);
					NotifyChanged(profile);
				}
			}
		}
		catch (JournalUnavailableException ex)
		{
			Logger.LogWarning("Journal: {Message}", ex.Message);
		}
		finally
		{
			_drain.Release();
		}
	}
}
