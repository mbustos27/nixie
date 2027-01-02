using System.Globalization;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.26 (the owner: "reset watch history of a whole show or season by season for a rewatch"; Nixie TV 1.5.6 has the same): every
/// episode of a show or of one season unwatched, with no resume point, and an Undo for <see cref="UndoFor"/>.
/// <list type="bullet">
/// <item>It asks first. What each episode is at is read before, to the end: the Undo goes by it. When it can't be read, the question says that
/// there is no Undo; when that only shows after the yes, nothing is reset.</item>
/// <item>A lost answer isn't taken for a no: the episodes are read again, and the words go by what they are at.</item>
/// <item>The Undo puts back what the reset took and nothing else: an episode watched or begun since stays as it is. What is missing after a
/// failure is asked for again, never twice what is back.</item>
/// <item>An Undo that was pressed is finished: what it puts back is in a file from before the reset on (<see cref="StartOverNotes"/>), the app's
/// close waits for it a while (<see cref="CloseAsync"/>), and the profile's next sign-in goes on with the rest.</item>
/// <item>All of it is for the one signed in at the press (<see cref="IStartOverSession"/>). One request at a time; each show and season started
/// over has an Undo of its own.</item>
/// </list>
/// </summary>
public sealed class StartOver
{
	/// <summary>The app's (the title menu asks it; null in tests that give none).</summary>
	public static StartOver? App { get; set; }

	/// <summary>How long the Undo is there.</summary>
	public static readonly TimeSpan UndoFor = TimeSpan.FromSeconds(30);

	/// <summary>The most the question waits to know whether there can be an Undo.</summary>
	internal static readonly TimeSpan AskWithin = TimeSpan.FromSeconds(2);

	// looks at the episodes after a reset with no clear answer, and the time between them
	private const int Looks = 2;
	private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(2);

	// the same, for an Undo of a reset the server may still be at
	private const int SettleLooks = 10;
	private static readonly TimeSpan SettleAgain = TimeSpan.FromSeconds(3);

	// tries in a row of an Undo that brought nothing back
	private const int Stalls = 4;

	private readonly IJellyfinClient _client;
	private readonly SeriesEpisodes? _episodes;
	private readonly ILogger? _logger;
	private readonly TimeProvider _time;
	private readonly StartOverNotes? _notes;

	// the resets whose Undo is there, the newest last. Immutable: the player's mark is told from another thread
	private System.Collections.Immutable.ImmutableList<Open> _opens = [];
	private bool _working;

	// the reset or the Undo being sent (not the question before one)
	private Task _sending = Task.CompletedTask;

	public StartOver(IJellyfinClient client, SeriesEpisodes episodes, StartOverNotes notes, HomeCache homeCache, ILogger<StartOver> logger)
		: this(client, episodes, TimeProvider.System, logger, notes)
	{
		homeCache.SigningIn += (url, user) => _ = FinishSoonAsync(HomeCache.FileKey(url, user));
		ItemUserData.MarkedByHand += OnMarkedByHand;
	}

	internal void OnMarkedByHand(BaseItemDto dto, IReadOnlyList<Guid>? episodes)
	{
		if (_client.UserId != Guid.Empty)
		{
			TakeOut(Profile, dto, episodes, reset: false);
			TakeOutOfOpen(Profile, dto, episodes, reset: false);
		}
	}

	// an Undo that is still to be finished is older than this reset or mark: it leaves those episodes alone. Null: nothing is left of it. What
	// Next up had before goes with a reset: it is at that one's episode now
	private static StartOverNote? Without(StartOverNote note, BaseItemDto dto, IReadOnlyList<Guid>? episodes, bool reset)
	{
		bool Named(EpisodeWatch x) => episodes is not null ? episodes.Contains(x.Id) : dto.Type switch
		{
			BaseItemDto_Type.Series => note.Show == dto.Id,
			BaseItemDto_Type.Season => note.Item == dto.Id || (note.Show == dto.SeriesId && x.SeasonNumber == dto.IndexNumber),
			_ => x.Id == dto.Id,
		};
		var before = note.Before.Where(x => !Named(x)).ToList();
		var show = dto.Type == BaseItemDto_Type.Series ? dto.Id : dto.SeriesId;
		var held = reset && note.Show is not null && note.Show == show ? null : note.Held;
		return before.Count == note.Before.Count && ReferenceEquals(held, note.Held) ? note : before.Any(x => x.Started) ? note with { Before = before, Held = held } : null;
	}

	private IReadOnlyList<StartOverNote> TakeOut(string profile, BaseItemDto dto, IReadOnlyList<Guid>? episodes, bool reset) =>
		_notes?.TakeOut(profile, x => Without(x, dto, episodes, reset)) ?? [];

	private void TakeOutOfOpen(string profile, BaseItemDto dto, IReadOnlyList<Guid>? episodes, bool reset)
	{
		foreach (var open in _opens.Where(x => x.Profile == profile && x.Note.Pressed).ToList())
		{
			if (Without(open.Note, dto, episodes, reset) is { } left)
			{
				open.Note = left;
			}
			else
			{
				open.Note = open.Note with { Before = [] };
				open.Over = true;
			}
		}
	}

	internal StartOver(IJellyfinClient client, SeriesEpisodes? episodes, TimeProvider time, ILogger? logger = null, StartOverNotes? notes = null)
	{
		_notes = notes;
		_client = client;
		_episodes = episodes;
		_time = time;
		_logger = logger;
	}

	// a reset whose Undo is there
	private sealed class Open(BaseItemDto item, Guid id, string profile, IStartOverSession on, StartOverNote note)
	{
		public BaseItemDto Item { get; } = item;
		public Guid Id { get; } = id;

		/// <summary>Whose it is (<see cref="HomeCache.FileKey"/>).</summary>
		public string Profile { get; } = profile;
		public IStartOverSession On { get; set; } = on;
		public StartOverNote Note { get; set; } = note;
		public IReadOnlyList<EpisodeWatch> Before => Note.Before;

		/// <summary>The server may still be at the reset.</summary>
		public bool Unsettled { get; set; }

		/// <summary>The episodes an Undo that broke off has asked for already.</summary>
		public HashSet<Guid> Tried { get; } = [.. note.Tried];

		public DateTimeOffset Until { get; set; }

		/// <summary>How many notices offered it: only the last one comes back.</summary>
		public int Offered { get; set; }

		/// <summary>Undone, or started over once more.</summary>
		public bool Over { get; set; }
	}

	private string Profile => HomeCache.FileKey(_client.BaseUrl ?? "", _client.UserId);

	// the one it is for is signed in, in the client the app uses now
	private bool IsHere(IStartOverSession on) => on.IsOpen && ReferenceEquals(ServerOf(_client), on.Server);

	// the same one, signed in once more since: it goes on as that one
	private bool IsHere(Open open)
	{
		if (IsHere(open.On))
		{
			return true;
		}

		if (open.Profile != Profile || ServerOf(_client)?.OpenStartOver() is not { } again)
		{
			return false;
		}

		open.On = again;
		return true;
	}

	private static IStartOverServer? ServerOf(IJellyfinClient client) => (client is ServerClient router ? router.Active : client) as IStartOverServer;

	// ---- the menu

	/// <summary>The entry of a show's page menu or a season's menu, or null: nothing of it is watched or part way, or it isn't one of the two.</summary>
	public ItemMenuEntry? EntryFor(BaseItemDto? dto)
	{
		if (dto is not { Id: { } id, Type: BaseItemDto_Type.Series or BaseItemDto_Type.Season } || ServerOf(_client) is null)
		{
			return null;
		}

		if (UndoIsOpen(id))
		{
			return new(ItemMenuCommand.UndoStartOver, StartOverWords.UndoText, StartOverWords.UndoDetail(dto, OpenOf(id)!.On.BringsDatesBack));
		}

		return (_episodes?.Started(id) ?? SaysStarted(dto)) ? new(ItemMenuCommand.StartOver, StartOverWords.Text(dto), StartOverWords.Clears(dto, specials: false)) : null;
	}

	private Open? OpenOf(Guid id) => _opens.LastOrDefault(x => x.Id == id && !x.Over);

	internal bool UndoIsOpen(Guid id) => OpenOf(id) is { } open && _time.GetUtcNow() < open.Until && IsHere(open);

	// by the item's own copy, when its episodes aren't known here
	private static bool SaysStarted(BaseItemDto dto) => dto.UserData is { } data && (data.Played == true || data.PlaybackPositionTicks is > 0 || data.PlayedPercentage is > 0
		|| (data.UnplayedItemCount is { } left && (dto.RecursiveItemCount ?? (dto.Type == BaseItemDto_Type.Season ? dto.ChildCount : null)) is { } all && left < all));

	// ---- the reset

	/// <summary>Start over was pressed: asks with <paramref name="confirm"/>, then resets. True when it was sent.</summary>
	public async Task<bool> PressAsync(BaseItemDto dto, Func<ConfirmPrompt, Task<bool>> confirm)
	{
		if (dto.Id is not { } id || dto.Type is not (BaseItemDto_Type.Series or BaseItemDto_Type.Season) || Waits())
		{
			return false;
		}

		_working = true; // the question too: a second press asks nothing
		try
		{
			if (ServerOf(_client)?.OpenStartOver() is not { } on)
			{
				ItemUserData.SayRefused(ItemUserData.RefusedText(StartOverWords.NotDone(dto), SignedOut()));
				return false;
			}

			var read = on.EpisodesAsync(id);
			await Task.WhenAny(read, Task.Delay(AskWithin, _time));
			var noUndo = read.IsFaulted || read.IsCanceled;
			_ = read.ContinueWith(x => _ = x.Exception, TaskScheduler.Default); // the question may be answered with no before it is in
			// a season's list can hold specials that air within it; the Specials' own holds nothing else
			var specials = read.IsCompletedSuccessfully
				? read.Result.Any(x => x.SeasonNumber == 0) && (dto.Type == BaseItemDto_Type.Series || read.Result.Any(x => x.SeasonNumber != 0))
				: dto.Type == BaseItemDto_Type.Series && _episodes?.HasSpecials(id) == true;
			if (!await confirm(StartOverWords.Question(dto, specials, noUndo, on.BringsDatesBack)))
			{
				return false;
			}

			return await SendingAsync(() => ResetAsync(dto, id, on, noUndo));
		}
		finally
		{
			_working = false;
		}
	}

	private static AnswerTrace SignedOut()
	{
		var trace = AnswerTrace.Begin();
		trace.Withhold(AnswerWithheld.SignedOut);
		return trace;
	}

	private bool Waits()
	{
		if (_working)
		{
			ItemUserData.Say(StartOverWords.Wait);
		}

		return _working;
	}

	private async Task<bool> SendingAsync(Func<Task<bool>> send)
	{
		var sending = send();
		_sending = sending;
		return await sending;
	}

	/// <summary>
	/// The app closes: a reset or an Undo being sent has until <paramref name="most"/>. What of an Undo isn't back by then is in its note, and the
	/// profile's next sign-in goes on with it.
	/// </summary>
	public async Task CloseAsync(TimeSpan most)
	{
		if (!_sending.IsCompleted)
		{
			_logger?.LogInformation("[start over] the close waits for what is being sent");
		}

		await Task.WhenAny(_sending, Task.Delay(most));
		foreach (var open in _opens.Where(x => !x.Note.Pressed))
		{
			_notes?.Remove(open.Profile, open.Id); // nobody pressed its Undo, and nobody can any more
		}
	}

	private async Task<bool> ResetAsync(BaseItemDto dto, Guid id, IStartOverSession on, bool noUndo)
	{
		var began = _time.GetTimestamp();
		var profile = Profile;
		var show = dto.Type == BaseItemDto_Type.Series ? id : dto.SeriesId;
		var trace = AnswerTrace.Begin();
		IReadOnlyList<EpisodeWatch>? before = null;
		try
		{
			before = await on.EpisodesAsync(id); // once more: the question may have been there for a while
		}
		catch (Exception ex) when (ex is not OtherSignInException)
		{
			if (!noUndo)
			{
				return NotMade(ex);
			}
		}
		catch (OtherSignInException)
		{
			return false; // nothing was sent, and the notices are somebody else's now
		}

		UpNextBefore? held = null;
		if (before is not null && show is { } series)
		{
			held = await QuietlyAsync(() => on.HoldAsync(series, before)); // noted before it is sent: no row shows the old episode meanwhile
		}

		var note = before is null ? null : new StartOverNote(id, dto.Type == BaseItemDto_Type.Season, show, Pressed: false, _time.GetUtcNow().ToUnixTimeMilliseconds(), before, [], held);
		var ids = before?.Select(x => x.Id).ToList();
		var older = TakeOut(profile, dto, ids, reset: true);
		if (note is not null)
		{
			_notes?.Set(profile, note);
		}

		trace = AnswerTrace.Begin();
		var (result, error) = await SendAsync(on, id, before);
		if (result == Result.Unchanged)
		{
			_notes?.Remove(profile, id);
			foreach (var was in older)
			{
				_notes?.Set(profile, was);
			}

			await EndHoldAsync(on, held, undone: false);
			return NotMade(error!);
		}

		TakeOutOfOpen(profile, dto, ids, reset: true);
		foreach (var once in _opens.Where(x => x.Id == id))
		{
			once.Over = true;
		}

		_opens = _opens.RemoveAll(x => x.Over);
		var open = note is null ? null : new Open(dto, id, profile, on, note) { Unsettled = result is Result.Partly or Result.Unknown };
		if (open is not null)
		{
			_opens = _opens.Add(open);
			KeepOpen(open);
		}

		_logger?.LogInformation("[start over] {Kind}: {Result}, {Started} of {All} episodes were watched or part way, {Ms} ms", dto.Type, result, before?.Count(x => x.Started), before?.Count,
			(long)_time.GetElapsedTime(began).TotalMilliseconds);
		if (!IsHere(on))
		{
			return true; // somebody else is signed in: their pages and notices hear nothing of it
		}

		await TellAsync(dto, id, show, StartOverStep.Done, whole: result is Result.Done or Result.DoneNotCleared, before);
		if (open is null)
		{
			ItemUserData.Say(StartOverWords.Done(dto, result, undo: null));
		}
		else
		{
			Offer(open, left => StartOverWords.Done(dto, result, left));
		}

		return true;

		bool NotMade(Exception why)
		{
			foreach (var earlier in _opens)
			{
				earlier.Until += _time.GetElapsedTime(began); // their time stood still
			}

			_logger?.LogWarning("[start over] {Kind}: not made ({Error})", dto.Type, ItemUserData.LogSays(why));
			if (IsHere(on))
			{
				ItemUserData.SayRefused(ItemUserData.RefusedText(StartOverWords.NotDone(dto), trace));
			}

			return false;
		}
	}

	/// <summary>What became of a reset.</summary>
	internal enum Result
	{
		Done,

		/// <summary>Every episode is unwatched; some resume points may still be there.</summary>
		DoneNotCleared,

		Partly,

		/// <summary>No clear answer, and the episodes can't be read, or are as they were (it may still come).</summary>
		Unknown,

		/// <summary>The server refused it.</summary>
		Unchanged,
	}

	private async Task<(Result Result, Exception? Error)> SendAsync(IStartOverSession on, Guid id, IReadOnlyList<EpisodeWatch>? before)
	{
		try
		{
			await SendOnceMoreAsync(() => on.UnmarkAsync(id));
		}
		catch (Exception ex)
		{
			return StartOverFailure.IsRefusal(ex) ? (Result.Unchanged, ex) : await AfterUnclearAsync(on, id, before, ex);
		}

		// a server can keep the resume points
		if (before?.Any(x => x.PositionTicks > 0) == false)
		{
			return (Result.Done, null);
		}

		try
		{
			foreach (var some in (await on.EpisodesAsync(id)).Where(x => x.PositionTicks > 0).Chunk(AtOnce))
			{
				await Task.WhenAll(some.Select(x => SendOnceMoreAsync(() => on.ClearPositionAsync(x.Id))));
			}

			return (Result.Done, null);
		}
		catch (Exception)
		{
			return (Result.DoneNotCleared, null);
		}
	}

	/// <summary>The requests of one reset or Undo on their way at once, at most.</summary>
	internal const int AtOnce = 6;

	// a request a busy server didn't take (429) is asked again after the pause it names
	private async Task SendOnceMoreAsync(Func<Task> send)
	{
		for (var tries = 1; ; tries++)
		{
			try
			{
				await send();
				return;
			}
			catch (Exception ex) when (StartOverFailure.IsBusy(ex) && tries < 3 && StartOverFailure.PauseFor(ex) is not null)
			{
				await Task.Delay(StartOverFailure.PauseFor(ex)!.Value, _time);
			}
		}
	}

	private async Task<(Result Result, Exception? Error)> AfterUnclearAsync(IStartOverSession on, Guid id, IReadOnlyList<EpisodeWatch>? before, Exception error)
	{
		for (var look = 0; look < Looks; look++)
		{
			if (look > 0)
			{
				await Task.Delay(LookAgain, _time); // it may still be under way
			}

			Dictionary<Guid, EpisodeWatch> now;
			try
			{
				now = ById(await on.EpisodesAsync(id));
			}
			catch (Exception)
			{
				return (Result.Unknown, error);
			}

			if (now.Values.All(x => !x.Started))
			{
				return (Result.Done, null);
			}

			if (before is null)
			{
				return (Result.Unknown, error);
			}

			if (before.Any(x => x.Started && now.TryGetValue(x.Id, out var at) && !at.Started))
			{
				return (Result.Partly, error);
			}
		}

		return (Result.Unknown, error); // as it was, so far: only a refusal is a no
	}

	// ---- the Undo

	// the Undo is there for its time from now on; then its note goes, unless it was pressed
	private void KeepOpen(Open open)
	{
		open.Until = _time.GetUtcNow() + UndoFor;
		_ = ForgetAfterAsync(open);
	}

	private async Task ForgetAfterAsync(Open open)
	{
		await Task.Delay(UndoFor + TimeSpan.FromSeconds(5)); // the notice stays while the pointer is on it: a press then writes the note anew
		if (!open.Over && !open.Note.Pressed && _time.GetUtcNow() >= open.Until)
		{
			_notes?.Remove(open.Profile, open.Id);
		}
	}

	private TimeSpan Left(Open open) => open.Over ? TimeSpan.Zero : open.Until - _time.GetUtcNow();

	// said: with the time left
	private void Offer(Open open, Func<TimeSpan, string> said)
	{
		var nth = ++open.Offered;
		ItemUserData.OfferUndo(new UndoOffer(said(UndoFor), () => UndoAsync(open))
		{
			AfterUndo = _ => null, ShowFor = UndoFor,
			Return = () => open.Offered == nth && Left(open) is var left && left >= TimeSpan.FromSeconds(1) ? (said(left), left) : null,
		}.SignedInAs(_client));
	}

	/// <summary>Undo in the menu.</summary>
	public Task UndoPressAsync(BaseItemDto dto) => dto.Id is { } id && OpenOf(id) is { } open ? UndoAsync(open) : Task.CompletedTask;

	private async Task<bool> UndoAsync(Open open)
	{
		// one at a time, and each once (a notice pressed twice, or the menu after the notice)
		if (Waits() || open.Over)
		{
			return false;
		}

		if (!IsHere(open))
		{
			if (_client.UserId == Guid.Empty || open.Profile == Profile)
			{
				Press(open);
				ItemUserData.Say(StartOverWords.UndoSignedOut);
			}

			return false;
		}

		_working = true;
		try
		{
			return await SendingAsync(() => PutBackAndTellAsync(open, later: false));
		}
		finally
		{
			_working = false;
		}
	}

	private void Press(Open open)
	{
		open.Note = open.Note with { Pressed = true, Tried = [.. open.Tried] };
		if (open.Before.Count > 0) // else marked by hand meanwhile, all of it
		{
			_notes?.Set(open.Profile, open.Note);
		}
	}

	/// <param name="later">It was cut off before, and goes on at a sign-in.</param>
	private async Task<bool> PutBackAndTellAsync(Open open, bool later)
	{
		var began = _time.GetTimestamp();
		Press(open);
		var work = new TaskCompletionSource();
		ItemUserData.SayWhile(later ? StartOverWords.Finishing : StartOverWords.PuttingBack, work.Task);
		try
		{
			var (skipped, signedOut) = await PutBackAsync(open);
			if (skipped is null)
			{
				KeepOpen(open);
			}
			else
			{
				open.Over = true;
				_opens = _opens.Remove(open);
				_notes?.Remove(open.Profile, open.Id);

				// a later reset of the same show still stands: Next up keeps that one's, and its Undo brings back what this one had
				if (open.Note.Held is not null && open.Note.Show is { } of && _opens.FirstOrDefault(x => x.Note.Show == of && x.Profile == open.Profile && x.Note.Made >= open.Note.Made) is { } after)
				{
					after.Note = after.Note with { Held = open.Note.Held };
				}
				else
				{
					await EndHoldAsync(open.On, open.Note.Held, undone: true);
				}
			}

			_logger?.LogInformation("[start over] {Kind}: its Undo{Later}, {Result}, {Ms} ms", open.Item.Type, later ? " (cut off before)" : "",
				skipped switch { null => "not all back", 0 => "all back", _ => "back, apart from some watched since" }, (long)_time.GetElapsedTime(began).TotalMilliseconds);
			if (skipped is null && (signedOut || !IsHere(open)))
			{
				if (_client.UserId == Guid.Empty || open.Profile == Profile)
				{
					ItemUserData.Say(StartOverWords.UndoSignedOut);
				}

				return false;
			}

			if (!IsHere(open))
			{
				return false;
			}

			await TellAsync(open.Item, open.Id, open.Note.Show, skipped is null ? StartOverStep.Done : StartOverStep.Undone, whole: false, open.Before);
			if (later)
			{
				HomeReads.SayLate(open.Profile); // Home was read, and is likely on screen, with half of it back
			}

			if (skipped is null)
			{
				if (!later)
				{
					Offer(open, StartOverWords.NotAllBack);
				}
				else
				{
					_opens = _opens.Remove(open); // at the next sign-in, or when it is pressed in the meantime
					ItemUserData.Say(StartOverWords.NotAllBackLater);
				}
			}
			else
			{
				ItemUserData.Say(StartOverWords.Undone(skipped.Value, open.On.BringsDatesBack));
			}

			return skipped is not null;
		}
		finally
		{
			work.TrySetResult();
		}
	}

	/// <summary>The wait after a sign-in, for its first page.</summary>
	internal static readonly TimeSpan FinishAfter = TimeSpan.FromSeconds(4);

	private async Task FinishSoonAsync(string profile)
	{
		if (_notes?.All(profile).Count > 0)
		{
			await Task.Delay(FinishAfter, _time);
			await FinishAsync(profile);
		}
	}

	/// <summary>The Undos of this profile that were pressed and cut off (the app closed, a crash, a sign-in that ended) are finished.</summary>
	internal async Task FinishAsync(string profile)
	{
		while (_working)
		{
			await Task.Delay(TimeSpan.FromMilliseconds(250));
		}

		if (profile != Profile)
		{
			return;
		}

		_working = true;
		try
		{
			foreach (var note in _notes!.Unfinished(profile, _time.GetUtcNow(), _opens.Where(x => x.Profile == profile && !x.Over).Select(x => x.Id)))
			{
				if (profile != Profile || ServerOf(_client)?.OpenStartOver() is not { } on)
				{
					return;
				}

				if (_notes.All(profile).FirstOrDefault(x => x.Item == note.Item && x.Pressed) is not { } still)
				{
					continue; // marked by hand meanwhile
				}

				var item = new BaseItemDto { Id = note.Item, Type = note.IsSeason ? BaseItemDto_Type.Season : BaseItemDto_Type.Series, SeriesId = note.IsSeason ? note.Show : null };
				_opens = _opens.RemoveAll(x => x.Id == note.Item);
				var open = new Open(item, note.Item, profile, on, still) { Unsettled = true };
				_opens = _opens.Add(open);
				await SendingAsync(() => PutBackAndTellAsync(open, later: true));
			}
		}
		finally
		{
			_working = false;
		}
	}

	// until every episode is back: how many were left as they are (watched or begun since); null: not all are back
	private async Task<(int? Skipped, bool SignedOut)> PutBackAsync(Open open)
	{
		var least = int.MaxValue;
		var stalls = 0;
		while (true)
		{
			TimeSpan? pause = TimeSpan.Zero;
			try
			{
				var now = open.Unsettled ? await SettledAsync(open) : ById(await open.On.EpisodesAsync(open.Id));
				var back = Missing(open, now);
				if (back.Count < least)
				{
					(least, stalls) = (back.Count, 0);
				}

				var after = now;
				if (back.Count > 0)
				{
					open.Tried.UnionWith(back.Select(x => x.Id));
					Press(open);
					await open.On.RestoreAsync(back, now);
					after = ById(await open.On.EpisodesAsync(open.Id));
				}

				// one still missing, or cleared after all by a reset that was under way: asked for again
				open.Unsettled = open.Before.Any(x => x.Started && after.TryGetValue(x.Id, out var at) && (!at.Started || (x.Played && !at.Played && at.SamePosition(x))));
				if (!open.Unsettled)
				{
					var asked = back.Select(x => x.Id).ToHashSet();
					return (open.Before.Count(x => now.TryGetValue(x.Id, out var at) && !at.IsAt(x) && !asked.Contains(x.Id)), false);
				}
			}
			catch (Exception ex)
			{
				_logger?.LogInformation("[start over] the Undo broke off ({Error})", ItemUserData.LogSays(ex));
				if (StartOverFailure.IsSignedOut(ex))
				{
					return (null, true);
				}

				pause = StartOverFailure.PauseFor(ex);
			}

			if (pause is not { } wait || ++stalls >= Stalls)
			{
				return (null, false);
			}

			await Task.Delay(wait, _time);
		}
	}

	// what the reset took and is still as it left it (a resume point that stayed, or came back, too). One whose mark is back from a try before may still miss its resume point
	private static List<EpisodeWatch> Missing(Open open, Dictionary<Guid, EpisodeWatch> now) => [.. open.Before.Where(x =>
		x.Started && now.TryGetValue(x.Id, out var at) && !at.IsAt(x) && (at.PositionTicks == 0 || at.SamePosition(x)) && (!at.Played || (x.Played && open.Tried.Contains(x.Id))))];

	// the episodes once two looks have the same ones cleared
	private async Task<Dictionary<Guid, EpisodeWatch>> SettledAsync(Open open)
	{
		static HashSet<Guid> Started(Dictionary<Guid, EpisodeWatch> of) => [.. of.Values.Where(x => x.Started).Select(x => x.Id)];

		var was = ById(await open.On.EpisodesAsync(open.Id));
		for (var look = 0; look < SettleLooks; look++)
		{
			await Task.Delay(SettleAgain, _time);
			var now = ById(await open.On.EpisodesAsync(open.Id));
			if (Started(now).SetEquals(Started(was)))
			{
				return now;
			}

			was = now;
		}

		throw new StillResettingException();
	}

	private static Dictionary<Guid, EpisodeWatch> ById(IReadOnlyList<EpisodeWatch> episodes)
	{
		var all = new Dictionary<Guid, EpisodeWatch>();
		foreach (var episode in episodes)
		{
			all[episode.Id] = episode;
		}

		return all;
	}

	// ---- what the pages and Next up hear

	private static async Task EndHoldAsync(IStartOverSession on, UpNextBefore? held, bool undone)
	{
		if (held is not null)
		{
			await QuietlyAsync<object>(async () =>
			{
				await on.EndHoldAsync(held, undone);
				return null;
			});
		}
	}

	// Next up's note is not the reset: what fails there leaves Silo's own answer
	private static async Task<T?> QuietlyAsync<T>(Func<Task<T?>> ask) where T : class
	{
		try
		{
			return await ask();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return null;
		}
	}

	/// <summary>
	/// The pages hear it as a mark (<see cref="ItemUserData.Changed"/>), and ask the show's episodes again: what Play goes on with is the server's to
	/// say after a reset. <paramref name="whole"/>: every episode is unwatched; else each is as the server has it now.
	/// </summary>
	private async Task TellAsync(BaseItemDto dto, Guid id, Guid? show, StartOverStep step, bool whole, IReadOnlyList<EpisodeWatch>? before)
	{
		UserItemDataDto data;
		if (whole)
		{
			data = new UserItemDataDto
			{
				ItemId = id, Key = dto.UserData?.Key, IsFavorite = dto.UserData?.IsFavorite, Likes = dto.UserData?.Likes, Rating = dto.UserData?.Rating,
				Played = false, PlaybackPositionTicks = 0, PlayCount = 0, UnplayedItemCount = before?.Count ?? dto.RecursiveItemCount ?? dto.ChildCount,
			};
		}
		else
		{
			BaseItemDto? now = null;
			try
			{
				now = await _client.GetItem(id);
			}
			catch (Exception)
			{
				// its copy stands
			}

			data = now?.UserData ?? dto.UserData ?? new UserItemDataDto { ItemId = id };
		}

		dto.UserData = data;
		if (show is { } series)
		{
			_episodes?.Forget(series);
		}

		ItemUserData.PublishStartOver(id, data, step, mixed: !whole);
	}
}

/// <summary>Nixie 1.26: what a change of a show or season was (<see cref="ItemUserDataChangedEventArgs.StartOver"/>).</summary>
public enum StartOverStep
{
	/// <summary>A mark, a play: anything else.</summary>
	None,

	/// <summary>It started over (all of it, or some).</summary>
	Done,

	/// <summary>And was put back.</summary>
	Undone,
}

/// <summary>Nixie 1.26: Start over's words, as Nixie TV has them.</summary>
public static class StartOverWords
{
	public const string UndoText = "Undo start over";

	public const string Wait = "One moment: Start over is still being sent.";

	private static bool IsSeason(BaseItemDto dto) => dto.Type == BaseItemDto_Type.Season;

	public static string Text(BaseItemDto dto) => IsSeason(dto) ? "Start season over" : "Start over";

	public static string Clears(BaseItemDto dto, bool specials) => IsSeason(dto)
		? specials ? "Clears every watched mark and resume point of this season, its Specials included." : "Clears every watched mark and resume point of this season."
		: specials ? "Clears every watched mark and resume point of the show, Specials included." : "Clears every watched mark and resume point of the show.";

	public static string UndoDetail(BaseItemDto dto, bool dates) => !dates ? "Puts watched marks and resume points back, not play dates or counts."
		: IsSeason(dto) ? "Puts the season back as it was." : "Puts the show back as it was.";

	public const string PuttingBack = "Putting it back\u2026";

	public const string Finishing = "Finishing the Undo of Start over\u2026";

	public const string UndoSignedOut = "Your sign-in ended before everything was back. Nixie puts back the rest when you sign in again.";

	public const string NotAllBackLater = "An Undo of Start over isn't finished. Nixie goes on with it when it starts again.";

	private static string Seconds(TimeSpan of) => of.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) is var n && n == "1" ? "1 second" : $"{n} seconds";

	private static string UndoIsThere(TimeSpan left) => $"Undo is there for {Seconds(left)}.";

	public static ConfirmPrompt Question(BaseItemDto dto, bool specials, bool noUndo, bool dates)
	{
		var name = ItemLabels.ActionTarget(dto);
		var undo = noUndo ? "There is no Undo for this: what each episode is at couldn't be read. It can't be undone."
			: dates ? UndoIsThere(StartOver.UndoFor) : $"{UndoIsThere(StartOver.UndoFor)} It brings back watched marks and resume points, not play dates or counts.";
		return new(name.Length > 0 ? $"Start {name} over?" : $"{Text(dto)}?", $"{Clears(dto, specials)} {undo}", Text(dto));
	}

	internal static string Done(BaseItemDto dto, StartOver.Result result, TimeSpan? undo)
	{
		var said = result switch
		{
			StartOver.Result.DoneNotCleared => "Started over, but some resume points may still be there.",
			StartOver.Result.Partly => "Only part of it started over.",
			StartOver.Result.Unknown => "No clear answer from the server: it may have started over.",
			_ => undo is not null && IsSeason(dto) ? "Season started over." : "Started over.",
		};
		return undo is { } left ? $"{said} {UndoIsThere(left)}" : said;
	}

	/// <summary>"Couldn't start Season 2 of Lost over", before why.</summary>
	public static string NotDone(BaseItemDto dto) => ItemLabels.ActionTarget(dto) is { Length: > 0 } name ? $"Couldn't start {name} over" : "Couldn't start it over";

	internal static string NotAllBack(TimeSpan left) => $"Not everything is back yet. Press Undo again within {Seconds(left)}.";

	/// <param name="skipped">How many episodes stayed as they are.</param>
	public static string Undone(int skipped, bool dates) => (skipped, dates) switch
	{
		(0, true) => "Back as it was.",
		(_, true) => "Back as it was, apart from episodes played since.",
		(0, false) => "Watched marks and resume points are back. Play dates and counts aren't.",
		(_, false) => "Watched marks and resume points are back, apart from episodes played since. Play dates and counts aren't.",
	};
}
