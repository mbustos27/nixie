using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>An item's user data changed (or a change failed and this is what it still is): every surface showing it updates.</summary>
/// <param name="partial">One episode of an Undo that puts many back: its card or row updates; a page waits for the end
/// (<paramref name="mixed"/>) to refresh once.</param>
/// <param name="mixed">A series or season whose episodes were put back one by one (an Undo): not all the same, so nothing
/// marks them all; pages show it as the server has it.</param>
/// <param name="toldAgain">1.23.12: a change told before, told again to a page Back shows (<see cref="ItemUserData.PublishAgain"/>).</param>
/// <param name="startOver">1.26: a show or season that started over, or was put back after it (<see cref="Services.StartOver"/>).</param>
public sealed class ItemUserDataChangedEventArgs(Guid itemId, UserItemDataDto userData, bool failed, bool partial = false, bool mixed = false, bool toldAgain = false,
	Services.StartOverStep startOver = Services.StartOverStep.None) : EventArgs
{
	public Services.StartOverStep StartOver { get; } = startOver;
	public bool ToldAgain { get; } = toldAgain;

	public bool Partial { get; } = partial;

	public bool Mixed { get; } = mixed;

	public Guid ItemId { get; } = itemId;

	/// <summary>The item's user data as the server has it (after a failure: as it was).</summary>
	public UserItemDataDto UserData { get; } = userData;

	/// <summary>The request failed: a toggle that flipped on the click springs back.</summary>
	public bool Failed { get; } = failed;
}

/// <summary>
/// 1.2.0 (1.1.3 UX audit, interaction item 3): the one way the app marks an item watched or a favourite, from a
/// card's toggles, the item page's, an episode row's and the More menu's. The server's answer (the item's user data after the
/// change) replaces the item's copy, so the next click goes the other way and a menu built afterwards says the right thing;
/// then <see cref="Changed"/> tells every card, hero and row showing that item, which show it as the server has it. When the
/// request fails the item keeps its old state and <see cref="Changed"/> still fires with it, so a toggle that flipped on the
/// click springs back. Before, each surface sent "the opposite of the copy it was given", a copy nothing updated: a second
/// click sent the first click's request again.
/// </summary>
public static class ItemUserData
{
	/// <summary>Raised on the thread that asked (the UI thread in the app), after the item's copy is updated.</summary>
	public static event EventHandler<ItemUserDataChangedEventArgs>? Changed;

	// 1.26.1: the one place it is raised: never once the window is gone
	private static void Tell(ItemUserDataChangedEventArgs e)
	{
		if (!WindowLife.IsGone)
		{
			Changed?.Invoke(null, e);
		}
	}

	/// <summary>
	/// 1.2.0 (Nixie button review, I4 and I24): marking a whole series or season (un)watched is one click, and offers an Undo
	/// that puts each of its episodes back as it was (watched or not, its resume point). Shown by the window (UndoToast).
	/// </summary>
	public static event EventHandler<UndoOffer>? UndoOffered;

	/// <summary>
	/// 1.7.5 (the 1.6.1 streams): a Watched or Favourite toggle the server didn't take springs back; this says why, in the
	/// window's notice (UndoToast, no Undo): the sign-in ended, the server had a problem, or the connection
	/// (<see cref="RefusedText"/>; 1.12.2: or the server refused it, or is busy). Raised on the thread that asked.
	/// </summary>
	public static event EventHandler<string>? Refused;

	/// <summary>
	/// 1.7.5: why a toggle sprang back, after what it couldn't do (<paramref name="what"/>: "Couldn't mark Lost, S1 E4 as
	/// watched"): an ended sign-in (Sign in again), the server's own error (a 5xx: <paramref name="trace"/>), else the connection.
	/// 1.12.2 (KNOWN-ISSUES, 1.12's "Words"): on Jellyfin and on Silo alike, a server that answered no (a 4xx: "refused it") or that it is
	/// busy (a 429 or 503: "is busy just now") says so, in 1.12's words; the connection's words only when a request got no answer (or
	/// nothing is known of one). A sign-in's 401 is the ended sign-in's words; a 408 the connection's.
	/// </summary>
	public static string RefusedText(string what, Services.AnswerTrace? trace)
	{
		var server = ViewModels.LoadMessages.ServerName();
		return ViewModels.LoadMessages.ActionFailed(what, trace switch
		{
			{ Withheld: { } why } => $"{what}: {ViewModels.LoadMessages.NotAsked(why)}", // 1.11 (silo, S4): never sent
			{ Refused: true } => $"{what}: {server} refused it.",
			{ Busy: true } => BusyText(what),
			{ ServersFault: true } => $"{what}: {server} had a problem answering just now. Try again; if it keeps happening, its owner may need to know.",
			_ => $"{what}: {AppIdentity.Name} couldn't reach {server} just now. Check this PC's connection, then try again.",
		});
	}

	/// <summary>
	/// 1.12 bug hunt (M1): a Silo action's refusal (the watchlist's add, removal and Undo): Silo refused it (a 4xx: "refused it"), or is busy (a
	/// 429 or 503: "is busy just now"); else its own error, or no answer: the connection. 1.12.2: the toggles' words are the same on every server
	/// (<see cref="RefusedText"/>), so this is that.
	/// </summary>
	public static string SiloRefusedText(string what, Services.AnswerTrace trace) => RefusedText(what, trace);

	/// <summary>1.12 bug hunt (M1, m1): "Couldn't add Heat to your watchlist: Silo is busy just now. Try again in a minute."</summary>
	public static string BusyText(string what) => $"{what}: {ViewModels.LoadMessages.ServerName()} is busy just now. Try again in a minute.";

	/// <summary>1.10 (silo, B2): another action's refusal in the window's notice (Silo's Not interested), as a toggle's is.</summary>
	internal static void SayRefused(string text) => Refused?.Invoke(null, text);

	/// <summary>1.10 (silo, B2): another action's Undo in the window's notice (Silo's Not interested).</summary>
	internal static void OfferUndo(UndoOffer offer) => UndoOffered?.Invoke(null, offer);

	/// <summary>1.12 (B6): what an action did, in the window's notice with no Undo (shown as a refusal is: <see cref="Refused"/>).</summary>
	public static void Say(string text) => Refused?.Invoke(null, text);

	/// <summary>Nixie 1.26: what an action is at while it takes its time, in the window's notice until <see cref="ItemUserDataWork.Done"/>.</summary>
	public static event EventHandler<ItemUserDataWork>? Working;

	internal static void SayWhile(string text, Task done) => Working?.Invoke(null, new(text, done));

	/// <summary>
	/// Nixie 1.26: a watched mark, a resume point reset, or the Undo of one, made by hand and taken by the server: on what, and the episodes it was for
	/// (null: all of it, or itself).
	/// </summary>
	internal static event Action<BaseItemDto, IReadOnlyList<Guid>?>? MarkedByHand;

	internal static void SayMarked(BaseItemDto dto, IReadOnlyList<Guid>? episodes = null) => MarkedByHand?.Invoke(dto, episodes);

	/// <summary>1.7.5: "Couldn't mark Lost, S1 E4 as watched", "Couldn't add Heat to your favorites".</summary>
	internal static string PlayedNotTaken(BaseItemDto dto, bool played) => $"Couldn't mark {ItemLabels.ActionTarget(dto)} as {(played ? "watched" : "unwatched")}";

	internal static string FavoriteNotTaken(BaseItemDto dto, bool favorite) => favorite
		? $"Couldn't add {ItemLabels.ActionTarget(dto)} to your favorites"
		: $"Couldn't remove {ItemLabels.ActionTarget(dto)} from your favorites";

	/// <summary>
	/// sg-cw: the server changed an item's user data without one of these toggles (the mpv player's backend reported a play
	/// of it, docs/BRIDGE.md §6): <paramref name="userData"/> is what the server has now, and every surface showing the item
	/// updates (cards, rows, the series and season pages' Play and "Up next"). Raised on the calling thread (the UI thread).
	/// </summary>
	public static void Publish(Guid itemId, UserItemDataDto userData) =>
		Tell(new ItemUserDataChangedEventArgs(itemId, userData, failed: false));

	/// <summary>Nixie 1.26: a show or season started over, or was put back; <paramref name="mixed"/>: its episodes aren't all alike.</summary>
	internal static void PublishStartOver(Guid itemId, UserItemDataDto userData, Services.StartOverStep step, bool mixed) =>
		Tell(new ItemUserDataChangedEventArgs(itemId, userData, failed: false, mixed: mixed, startOver: step));

	/// <summary>
	/// Nixie 1.23.12 (the 1.23.11 Home review, H5): a change told while a kept page was away, told again to its cards when Back shows it.
	/// Nothing changed now, so what counts changes (<see cref="Services.HomeCache"/>) leaves it out: Home's refresh behind Back was saved
	/// as out of date by it, and the next visit read every row once more.
	/// </summary>
	public static void PublishAgain(Guid itemId, UserItemDataDto userData) =>
		Tell(new ItemUserDataChangedEventArgs(itemId, userData, failed: false, toldAgain: true));

	/// <summary>
	/// 1.25.3: a mark the server took, refused, or gave no clear answer to (<paramref name="refused"/>; it may have taken it): which mark and the
	/// kind of item, never its name.
	/// </summary>
	internal static void LogMark(Microsoft.Extensions.Logging.ILogger logger, string mark, BaseItemDto dto, Exception? refused = null)
	{
		if (refused is null)
		{
			Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(logger, "[mark] {Mark}: taken ({Kind})", mark, dto.Type);
			return;
		}

		Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(logger, "[mark] {Mark}: {What} ({Kind}; {Error})", mark, StatusOf(refused) is >= 400 and < 500 ? "not taken" : "not confirmed",
			dto.Type, LogSays(refused));
	}

	private static int? StatusOf(Exception failed) => failed switch
	{
		Microsoft.Kiota.Abstractions.ApiException { ResponseStatusCode: > 0 and var code } => code,
		Services.SiloException { Status: > 0 and var code } => code,
		System.Net.Http.HttpRequestException { StatusCode: { } code } => (int)code,
		_ => null,
	};

	/// <summary>1.25.3: a failed request for the log: its status and kind. Its own text can hold the server's address.</summary>
	public static string LogSays(Exception failed)
	{
		ArgumentNullException.ThrowIfNull(failed);
		return $"{(StatusOf(failed) is { } code ? code.ToString(System.Globalization.CultureInfo.InvariantCulture) : "no answer")}, {failed.GetType().Name}";
	}

	/// <returns>Whether the server took it.</returns>
	public static Task<bool> SetPlayedAsync(IJellyfinClient client, BaseItemDto dto, bool played) =>
		dto is { Type: BaseItemDto_Type.Series or BaseItemDto_Type.Season, Id: { } id }
			? SetPlayedOfManyAsync(client, dto, id, played)
			: SetPlayedOfOneAsync(client, dto, played);

	private static async Task<bool> SetPlayedOfOneAsync(IJellyfinClient client, BaseItemDto dto, bool played)
	{
		var took = await SetAsync(dto, () => client.SetPlayed(dto, played), PlayedNotTaken(dto, played));
		if (took)
		{
			SayMarked(dto);
		}

		return took;
	}

	private static async Task<bool> SetPlayedOfManyAsync(IJellyfinClient client, BaseItemDto dto, Guid id, bool played)
	{
		// each episode as it is now: what an Undo puts back (no Undo when they cannot be read)
		IReadOnlyList<BaseItemDto>? before;
		try
		{
			before = dto.Type == BaseItemDto_Type.Series ? (await client.GetSeriesEpisodes(id))?.Items : (await client.GetItems(dto))?.Items;
		}
		catch (Exception)
		{
			before = null;
		}

		var took = await SetAsync(dto, () => client.SetPlayed(dto, played), PlayedNotTaken(dto, played));
		if (took)
		{
			SayMarked(dto, before?.Select(x => x.Id).OfType<Guid>().ToList());
		}

		if (!took || before is null)
		{
			return took;
		}

		// the episodes the mark changed: another watched state, or a resume point it cleared
		var changed = before
			.Where(e => e.Id is not null && ((e.UserData?.Played == true) != played || e.UserData?.PlaybackPositionTicks is > 0))
			.Select(e => new EpisodeState(e.Id!.Value, e.UserData?.Played == true, e.UserData?.PlaybackPositionTicks ?? 0, e.UserData?.IsFavorite))
			.ToList();
		if (changed.Count > 0)
		{
			UndoOffered?.Invoke(null, new UndoOffer(UndoOffer.Said(dto, played, changed.Count), () => UndoAsync(client, dto, id, changed, played)).SignedInAs(client)); // 1.12 (m4)
		}

		return took;
	}

	/// <summary>One episode as it was before a series or season was marked.</summary>
	/// <param name="Favorite">1.23.12: kept as it was where the server's answer doesn't say (Silo's: the episode's heart went out on what was open).</param>
	public sealed record EpisodeState(Guid Id, bool Played, long PositionTicks, bool? Favorite = null);

	private static async Task<bool> UndoAsync(IJellyfinClient client, BaseItemDto dto, Guid id, IReadOnlyList<EpisodeState> states, bool played)
	{
		SayMarked(dto, [.. states.Select(x => x.Id)]);
		var all = true;
		foreach (var state in states)
		{
			UserItemDataDto? answer;
			try
			{
				answer = await client.SetUserData(state.Id, state.Played, state.PositionTicks);
			}
			catch (Exception)
			{
				answer = null;
			}

			if (answer is null)
			{
				all = false;
				continue;
			}

			answer.IsFavorite ??= state.Favorite;

			Tell(new ItemUserDataChangedEventArgs(state.Id, answer, failed: false, partial: true));
		}

		if (played && all)
		{
			Services.HomeReads.UndoneHere(client, dto); // 1.26.1
		}

		// the series or season itself as the server has it now (some episodes watched, some not): its pages refresh once
		BaseItemDto? now;
		try
		{
			now = await client.GetItem(id);
		}
		catch (Exception)
		{
			now = null;
		}

		if (now?.UserData is { } data)
		{
			dto.UserData = data;
			Tell(new ItemUserDataChangedEventArgs(id, data, failed: false, mixed: true));
		}

		return all;
	}

	// 1.5 fixes
	/// <summary>
	/// 1.5 (the button review's L38): "Reset watch progress" offers an Undo, as Remove from Continue Watching and marking a
	/// series do: the Undo puts the resume point back where it was. Where it was is the server's, asked just before the reset
	/// (the review of 1.5, m6: the card's copy can be stale); no Undo when there was none, the server could not say, or it
	/// refused the reset. The Undo does nothing (false) when the item was played since the reset: a newer resume point or a
	/// newer last-played date is not overwritten with the old one.
	/// </summary>
	/// <returns>Whether the server took it.</returns>
	public static async Task<bool> ResetProgressAsync(IJellyfinClient client, BaseItemDto dto)
	{
		if (dto.Id is not { } id)
		{
			return false;
		}

		var trace = Services.AnswerTrace.Begin(); // 1.23.12: what the server answered, for the words of a refusal
		var before = await TryGetUserData(client, id);
		var ticks = before?.PlaybackPositionTicks ?? 0;
		var lastPlayed = before?.LastPlayedDate;
		bool took;
		try
		{
			took = await client.SetResumePosition(id, 0);
		}
		catch (Exception)
		{
			took = false;
		}

		if (!took)
		{
			SayRefused(RefusedText($"Couldn't reset the watch progress of {ItemLabels.ActionTarget(dto)}", trace)); // 1.23.12: it said nothing
			return false;
		}

		// BH-150-m1: the item as the reset left it replaces its copy and every surface hears it (as the toggles do), so its
		// cards and rows lose their progress bar and its menu stops offering Reset. It is also the baseline for "played since"
		// (in case the server dates the reset as a play).
		SayMarked(dto);
		var after = await TryGetUserData(client, id);
		Show(dto, id, after, 0);
		if (ticks > 0)
		{
			lastPlayed = after?.LastPlayedDate ?? lastPlayed;
			UndoOffered?.Invoke(null, new UndoOffer(UndoOffer.ResetSaid(dto), async () =>
			{
				var now = await TryGetUserData(client, id);
				if (now is null || PlayedSince(now, lastPlayed))
				{
					return false;
				}

				bool undone;
				try
				{
					undone = await client.SetResumePosition(id, ticks);
				}
				catch (Exception)
				{
					undone = false;
				}

				if (undone)
				{
					Show(dto, id, await TryGetUserData(client, id), ticks);   // BH-150-m1: the resume point is back on screen too
				}

				return undone;
			}).SignedInAs(client)); // 1.12 (m4): undone only as the one who reset it
		}

		return true;
	}

	/// <summary>
	/// BH-150-m1: <paramref name="dto"/>'s copy becomes <paramref name="server"/> (the server's answer), or, when the server
	/// could not say, its own copy at <paramref name="ticks"/>; then <see cref="Changed"/> tells every surface showing it.
	/// </summary>
	private static void Show(BaseItemDto dto, Guid id, UserItemDataDto? server, long ticks)
	{
		if (server is null)
		{
			server = dto.UserData ?? new UserItemDataDto();
			server.PlaybackPositionTicks = ticks;
			if (ticks == 0)
			{
				server.PlayedPercentage = null;
			}
		}

		dto.UserData = server;
		Tell(new ItemUserDataChangedEventArgs(id, server, failed: false));
	}

	/// <summary>The review of 1.5 (m6): the item was played after the reset: it has a resume point again, or a newer last play.</summary>
	public static bool PlayedSince(UserItemDataDto now, DateTimeOffset? lastPlayedAtReset) =>
		now.PlaybackPositionTicks is > 0 || (now.LastPlayedDate is { } at && (lastPlayedAtReset is not { } then || at > then));

	private static async Task<UserItemDataDto?> TryGetUserData(IJellyfinClient client, Guid id)
	{
		try
		{
			return (await client.GetItem(id))?.UserData;
		}
		catch (Exception)
		{
			return null;
		}
	}
	// END 1.5 fixes

	/// <returns>Whether the server took it.</returns>
	public static Task<bool> SetFavoriteAsync(IJellyfinClient client, BaseItemDto dto, bool favorite) =>
		SetAsync(dto, () => client.SetIsFavorite(dto, favorite), FavoriteNotTaken(dto, favorite));

	private static async Task<bool> SetAsync(BaseItemDto dto, Func<Task<UserItemDataDto?>> send, string notTaken)
	{
		if (dto.Id is not { } id)
		{
			return false;
		}

		// 1.7.5: what the server answered to it, so a toggle that springs back can say why (Refused)
		var trace = Services.AnswerTrace.Begin();
		UserItemDataDto? answer;
		try
		{
			answer = await send();
		}
		catch (Exception)
		{
			// the client logs its own failures and answers null; anything else is a failure too
			answer = null;
		}

		if (answer is not null)
		{
			dto.UserData = answer;
		}

		Tell(new ItemUserDataChangedEventArgs(id, dto.UserData ?? new UserItemDataDto(), failed: answer is null));
		if (answer is null)
		{
			Refused?.Invoke(null, RefusedText(notTaken, trace));
		}

		return answer is not null;
	}
}

/// <summary>
/// 1.2.0: the Undo offered after a whole series or season was marked: <see cref="Message"/> says what happened, and
/// <see cref="Undo"/> puts each episode back (true when the server took all of it).
/// </summary>
public sealed record UndoOffer(string Message, Func<Task<bool>> Undo)
{
	/// <summary>
	/// What the window says once <see cref="Undo"/> is done (its result in): "Undone.", or a season's episodes not all put back; null says
	/// nothing more (1.12, B6: the watchlist's Undo says its own words, and one that didn't go back has said why already).
	/// </summary>
	public Func<bool, string?> AfterUndo { get; init; } = all => all ? "Undone." : "Some episodes could not be put back. Check your connection, then try again.";

	/// <summary>Nixie 1.26: how long the notice shows; null: the usual time. Start over's question says how long.</summary>
	public TimeSpan? ShowFor { get; init; }

	/// <summary>
	/// Nixie 1.26: an Undo that was promised for a time: what its notice says now, and the time left; null once it is over. Another notice doesn't take
	/// it away for good (<see cref="PromisedUndos"/>).
	/// </summary>
	public Func<(string Message, TimeSpan Left)?>? Return { get; init; }

	/// <summary>Nixie 1.26: shown even with these notices turned off, and without the button that does that: it was promised.</summary>
	public bool Always => Return is not null;

	// 1.12 (the 1.12 bug hunt, m4): whose Undo it is
	/// <summary>
	/// The server the action was done on (its client's <c>BaseUrl</c>); null: not tied to a sign-in. With <see cref="User"/>: an Undo pressed
	/// after a profile switch (or another sign-in) would run as whoever is signed in now, so it runs only as the one who did it
	/// (<see cref="UndoAs"/>), as Home's removal and hide do.
	/// </summary>
	public string? Server { get; init; }

	/// <summary>The user (a Silo profile's user) the action was done as.</summary>
	public Guid User { get; init; }

	/// <summary>The offer, tied to <paramref name="client"/>'s sign-in now (its server and user).</summary>
	public UndoOffer SignedInAs(IJellyfinClient? client) => this with { Server = client?.BaseUrl ?? "", User = client?.UserId ?? Guid.Empty };

	/// <summary>Whether <paramref name="client"/> is signed in as the one who did it (an offer tied to no sign-in: always).</summary>
	public bool IsFor(IJellyfinClient? client) =>
		Server is null || (string.Equals((client?.BaseUrl ?? "").TrimEnd('/'), Server.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) && (client?.UserId ?? Guid.Empty) == User);

	/// <summary>
	/// The Undo, as <paramref name="client"/>'s sign-in now: run only when it is the one who did it; else nothing is sent and the answer is null
	/// (the window closes its notice at a sign-in, so this is the guard for a press that came first).
	/// </summary>
	public async Task<bool?> UndoAs(IJellyfinClient? client) => IsFor(client) ? await Undo() : null;
	// end 1.12

	/// <summary>"Marked 8 episodes of Season 1 of Lost as watched."</summary>
	public static string Said(BaseItemDto dto, bool played, int episodes) =>
		$"Marked {episodes} {(episodes == 1 ? "episode" : "episodes")} of {ItemLabels.ActionTarget(dto)} as {(played ? "watched" : "unwatched")}.";

	/// <summary>1.5: "Reset the watch progress of Lost, S1 E4."</summary>
	public static string ResetSaid(BaseItemDto dto) => $"Reset the watch progress of {ItemLabels.ActionTarget(dto)}.";
}
