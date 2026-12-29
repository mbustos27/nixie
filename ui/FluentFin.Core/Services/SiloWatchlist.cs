using System.Collections.Concurrent;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.12 (Silo extras, B6): a server that keeps the profile's watchlist (Silo's <c>/watchlist</c> and <c>/watchlist/titles</c>). Only a
/// native Silo sign-in has one (<see cref="Watchlists.Of"/>); a Jellyfin server never does, and nothing of it shows there.
/// </summary>
public interface IWatchlist
{
	/// <summary>Whether the title is on the watchlist, as far as this sign-in knows (its cards' <c>user_state</c>, the list, the writes); null when not known.</summary>
	bool? OnWatchlist(Guid? itemId);

	/// <summary>Where the title is on the watchlist, newest larger; null when not on it or not read in order yet.</summary>
	long? AddedOrder(Guid itemId);

	/// <summary>The library's titles on the watchlist, newest entry first (Silo leaves out a show watched to the end); null when it can't be read.</summary>
	Task<IReadOnlyList<BaseItemDto>?> ReadAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// The 1.12 review (Minor): the newest <paramref name="count"/> titles at least (Home's row), only the pages they need; whether that is the whole
	/// list. Null when it can't be read.
	/// </summary>
	Task<WatchlistPart?> ReadNewestAsync(int count, CancellationToken cancellationToken = default);

	/// <summary>The titles on the watchlist the library doesn't have (kept by TMDb id), newest first; null when they can't be read.</summary>
	Task<IReadOnlyList<WatchlistTitle>?> ReadTitlesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Whether this server keeps titles the library doesn't have on the watchlist, whether adding one also requests it (Silo's request
	/// status), and whether the profile has age limits; null when that can't be read (nothing is offered then). Kept a while;
	/// <paramref name="fresh"/> reads it again (right before an add of such a title, so it never requests one unsaid).
	/// </summary>
	Task<WatchlistTitleRules?> TitleRulesAsync(bool fresh = false, CancellationToken cancellationToken = default);

	/// <summary>Puts a film or show of the library on the watchlist, or takes it off; true when Silo took it.</summary>
	Task<bool> SetAsync(BaseItemDto item, bool onWatchlist, CancellationToken cancellationToken = default);

	/// <summary>
	/// Puts a title on the watchlist by its TMDb id (one the library may not have: Silo keeps it, and moves it to the library's watchlist when
	/// the library gets it), or takes it off; the answer, or null when Silo didn't take it.
	/// </summary>
	Task<WatchlistTitleAnswer?> SetTitleAsync(ListedKind kind, long tmdbId, bool onWatchlist, CancellationToken cancellationToken = default);
}

/// <summary>The 1.12 review (Minor): the newest titles of the watchlist read (newest first), and whether they are the whole list.</summary>
public sealed record WatchlistPart(IReadOnlyList<BaseItemDto> Items, bool Whole)
{
	/// <summary>
	/// Nixie 1.23.9 (the shipped-feature review's 9): the read ended early (a page after the first failed, or the list changed while it
	/// was read): fewer titles than were asked for. Shown, never kept as the list (<see cref="SiloClient.WatchlistKept"/>).
	/// </summary>
	public bool Cut { get; init; }
}

/// <summary>Nixie 1.12 (B6): a watchlist entry for a title the library doesn't have (Silo's <c>WatchlistTitle</c>). No picture: Nixie shows none from TMDb.</summary>
public sealed record WatchlistTitle(ListedKind Kind, long TmdbId, string Title, int? Year, DateTimeOffset AddedAt)
{
	/// <summary>Silo's word for the title's TMDb id: <c>active</c>, or <c>needs_review</c>/<c>removed</c> when TMDb deleted it (an unknown one reads as active).</summary>
	public string Status { get; init; } = "active";

	/// <summary>The profile is told when the title comes (it requested or follows it).</summary>
	public bool Following { get; init; }

	/// <summary>The profile's own request for it, as far as taking it off the watchlist changes it.</summary>
	public WatchlistRequest Request { get; init; }
}

/// <summary>
/// Nixie 1.12 (B6, the review's Major 1): the profile's own request for a title the library doesn't have, as far as the watchlist changes it
/// (Silo's <c>RequestMediaState</c>). Silo's <c>deleteWatchlistTitle</c> withdraws "the request the watchlist made for it while nothing has been
/// sent": a pending one goes with the entry, one sent on stays. So removing such a title says which, and an add that requested it is undone only
/// while its request is pending (an Undo of a removal would request it again: none is offered).
/// </summary>
public enum WatchlistRequest
{
	/// <summary>None of the profile's own (none at all, or another profile's it follows): taking the title off changes no request.</summary>
	None,

	/// <summary>The profile's own, not sent on yet (<c>state</c> pending): taking the title off the watchlist withdraws it.</summary>
	Pending,

	/// <summary>The profile's own, sent on already (approved, processing, or a state Nixie doesn't know): it stays.</summary>
	Sent,

	/// <summary>
	/// 1.23.10: the profile's own, pending when the page came, and not readable since (Silo refused the list of titles at a removal):
	/// whether taking the title off withdraws it is not known. The page says so, and the next press removes the title.
	/// </summary>
	Unread,
}

/// <summary>
/// Nixie 1.12 (B6): what this server allows for titles the library doesn't have (Silo's <c>FeatureStatus</c>, <c>GET /requests/status</c>).
/// </summary>
/// <param name="Kept">
/// It keeps them on the watchlist (<c>watchlist_titles_supported</c>). False while requests are off on the server (its <c>/watchlist/titles</c>
/// answer 409 capability_disabled), or the profile may not request (403): nothing by TMDb id is offered then.
/// </param>
/// <param name="AlsoRequests">Adding one also requests it for this profile, or follows its request (<c>watchlist_requests</c>): the button says so.</param>
/// <param name="Limited">
/// The profile has age limits, or they can't be read (the review's Major 3): Discover's titles the library doesn't have carry no rating Nixie
/// can hold against them, so none is offered (a PG profile was offered R films to add and request).
/// </param>
public sealed record WatchlistTitleRules(bool Kept, bool AlsoRequests, bool Limited = false)
{
	/// <summary>Discover's titles the library doesn't have may be offered to this profile.</summary>
	public bool Offered => Kept && !Limited;
}

/// <summary>Nixie 1.12 (B6): what Silo answered to a title put on the watchlist by its TMDb id.</summary>
/// <param name="InLibrary">The library has it: the entry went to the library's watchlist, under this title (its Guid); null when it doesn't.</param>
public sealed record WatchlistTitleAnswer(ListedKind Kind, long TmdbId, Guid? InLibrary)
{
	/// <summary>The profile will be told when it comes (it requested or follows it).</summary>
	public bool Following { get; init; }

	/// <summary>The profile's own request for it after an add (none after a removal: Silo answers nothing then).</summary>
	public WatchlistRequest Request { get; init; }
}

/// <summary>
/// Nixie 1.12 (B6): what one native sign-in knows of its watchlist, by title: on or off, and each title's place in the list (newest larger).
/// It lives with the catalog's session (<see cref="SiloCatalogContext.Watchlist"/>), so a sign-out takes it, and another sign-in starts empty.
/// Fed by every catalog card the mappers read (<c>user_state.in_watchlist</c>), the list's own read, the writes and the live updates. A change
/// that alters what a card shows raises <see cref="Watchlists.Changed"/>. Thread-safe.
/// </summary>
public sealed class SiloWatchlistMarks
{
	/// <summary>The most titles whose mark is kept (past it the oldest marks go: the next card read brings each again).</summary>
	public const int Most = 300_000;

	private readonly ConcurrentDictionary<Guid, bool> _on = new();
	private readonly ConcurrentDictionary<Guid, long> _order = new();
	private long _newest;

	/// <summary>On, off, or null: not known.</summary>
	public bool? Of(Guid id) => _on.TryGetValue(id, out var on) ? on : null;

	/// <summary>Its place on the list (newest larger); null when it isn't on it, or its place isn't known.</summary>
	public long? OrderOf(Guid id) => Of(id) == true && _order.TryGetValue(id, out var order) ? order : null;

	/// <summary>How many titles are known to be on it.</summary>
	public int Count => _on.Count(x => x.Value);

	/// <summary>A card's <c>user_state</c> said so (a read, or a live update).</summary>
	public void Seen(Guid id, bool on) => Note([(id, on)]);

	/// <summary>A write Silo took: on now (the newest), or off.</summary>
	public void Wrote(Guid id, bool on)
	{
		if (on)
		{
			_order[id] = Interlocked.Increment(ref _newest);
		}
		else
		{
			_order.TryRemove(id, out _);
		}

		Note([(id, on)]);
	}

	/// <summary>
	/// The list read in order (newest first): each title on it is on, in that order. With <paramref name="whole"/> (no page left), a title known
	/// to be on it that the list didn't name loses its place (it sorts after the list) but keeps its mark: Silo's list leaves out a show watched
	/// to the end that is still on the watchlist, and a card's own <c>user_state</c> says when one was taken off.
	/// </summary>
	public void Read(IReadOnlyList<Guid> newestFirst, bool whole)
	{
		var changes = new List<(Guid, bool)>();
		if (whole)
		{
			var listed = new HashSet<Guid>(newestFirst);
			foreach (var id in _order.Keys.Where(x => !listed.Contains(x)).ToList())
			{
				_order.TryRemove(id, out _);
			}
		}

		var top = Interlocked.Add(ref _newest, newestFirst.Count + 1);
		for (var i = 0; i < newestFirst.Count; i++)
		{
			_order[newestFirst[i]] = top - i - 1;
			changes.Add((newestFirst[i], true));
		}

		Note(changes);
	}

	private void Note(IReadOnlyList<(Guid Id, bool On)> marks)
	{
		if (_on.Count >= Most)
		{
			_on.Clear();
			_order.Clear();
		}

		var changed = new List<Guid>();
		foreach (var (id, on) in marks)
		{
			var before = Of(id);
			_on[id] = on;
			// a card's mark changes only when a title turns on, or turns off from on: a first "not on it" changes nothing shown
			if (before != on && (on || before == true))
			{
				changed.Add(id);
			}
		}

		if (changed.Count > 0)
		{
			Watchlists.Raise(changed);
		}
	}
}

/// <summary>
/// Nixie 1.12 (Silo extras, B6): the watchlist of the sign-in in use, for the pages and the cards: the app's router (<see cref="App"/>) asked for
/// the client in use (<see cref="Of"/>). On a Jellyfin sign-in there is none, and every answer here is "none": no mark, no menu entry, no row.
/// </summary>
public static class Watchlists
{
	private static readonly Subject<IReadOnlyCollection<Guid>> s_changed = new();

	/// <summary>The app's client (the router); null in tests that give none.</summary>
	public static IJellyfinClient? App { get; set; }

	/// <summary>The watchlist of the client in use, through the app's router; null for a Jellyfin server or before a native Silo sign-in.</summary>
	public static IWatchlist? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HasWatchlist ? silo : null, // a native session only
		IWatchlist own => own, // tests' own
		_ => null,
	};

	/// <summary>The app's watchlist now (<see cref="App"/>); null on Jellyfin.</summary>
	public static IWatchlist? Current => Of(App);

	/// <summary>Whether a card shows "On your watchlist": only when known to be on it.</summary>
	public static bool Marked(Guid? itemId) => itemId is not null && Current?.OnWatchlist(itemId) == true;

	/// <summary>
	/// The title menu's state for a film or show: null when not offered (a Jellyfin server, no native sign-in, another kind, no id); else whether
	/// it is on the watchlist (an unknown one is offered as not on it: Silo's add is the same whatever it was).
	/// </summary>
	public static bool? MenuState(BaseItemDto? dto) =>
		dto is { Id: { } id, Type: BaseItemDto_Type.Movie or BaseItemDto_Type.Series } && Current is { } list ? list.OnWatchlist(id) == true : null;

	/// <summary>The titles whose mark changed (on any thread): cards, rows and filters follow. Observe on the UI's thread.</summary>
	public static IObservable<IReadOnlyCollection<Guid>> Changed => s_changed.AsObservable();

	/// <summary>
	/// The 1.12 review (Minor): R: the list kept in memory (<see cref="SiloClient.WatchlistKept"/>) is read again at its next ask. The marks stay.
	/// </summary>
	public static void MarkStale()
	{
		if (Current is SiloClient silo)
		{
			silo.ForgetWatchlist();
		}
	}

	/// <summary>A live update said so (Silo's events socket): noted on the sign-in in use.</summary>
	public static void Heard(Guid itemId, bool on)
	{
		if (Current is SiloClient silo)
		{
			silo.WatchlistHeard(itemId, on);
		}
	}

	private static long s_version;

	/// <summary>
	/// How many changes the marks have raised in this run of the app. A page that wasn't listening when one came (Home, while another page
	/// showed) reads its row again when this differs from what it showed (the B6 harness run: a title added from the library's menu missed Home's row
	/// while Home's saved page was fresh).
	/// </summary>
	public static long Version => Interlocked.Read(ref s_version);

	internal static void Raise(IReadOnlyCollection<Guid> changed)
	{
		Interlocked.Increment(ref s_version);
		try
		{
			s_changed.OnNext(changed);
		}
		catch (Exception)
		{
			// a page that couldn't take the change shows the mark at its next read
		}
	}
}

/// <summary>Nixie 1.12 (B6): the words of the watchlist, in one place (on a Silo sign-in only, so they never say "Jellyfin").</summary>
public static class WatchlistWords
{
	/// <summary>Home's row.</summary>
	public const string RowTitle = "Your watchlist";

	/// <summary>The card's mark, as Narrator hears it in the card's name.</summary>
	public const string Mark = "on your watchlist";

	/// <summary>The mark's tooltip.</summary>
	public const string MarkTip = "On your watchlist";

	/// <summary>The title menu's entries.</summary>
	public const string Add = "Add to watchlist";

	public const string Remove = "Remove from watchlist";

	/// <summary>The library's filter and its chip.</summary>
	public const string Filter = "On your watchlist";

	/// <summary>The library's sort.</summary>
	public const string Sort = "Added to watchlist";

	/// <summary>"Added Heat to your watchlist." / "Removed Heat from your watchlist."</summary>
	public static string Done(string name, bool on) => on ? $"Added {name} to your watchlist." : $"Removed {name} from your watchlist.";

	/// <summary>"Couldn't add Heat to your watchlist" / "Couldn't remove Heat from your watchlist".</summary>
	public static string NotTaken(string name, bool on) => on ? $"Couldn't add {name} to your watchlist" : $"Couldn't remove {name} from your watchlist";

	/// <summary>A title the library doesn't have yet, added (and requested, when the server does so): what happens next.</summary>
	public static string OutsideAdded(string name, bool requested = false) =>
		$"Added {name} to your watchlist{(requested ? " and requested it" : "")}. It shows on Home when it's on this server.";

	/// <summary>A trending collection's titles the library doesn't have: the section's heading.</summary>
	public const string OutsideHeading = "Not on this server";

	/// <summary>The line under it.</summary>
	public const string OutsideWhy = "Add one to your watchlist: it shows in Your watchlist on Home once it's on this server.";

	/// <summary>The line under it on a server where adding one also requests it.</summary>
	public const string OutsideWhyRequests = "On this server, adding one to your watchlist also requests it. It shows in Your watchlist on Home once it's here.";

	/// <summary>An outside title's button there.</summary>
	public const string AddAndRequest = "Add and request";

	/// <summary>An Undo that went back (the window's notice).</summary>
	public const string Undone = "Undone.";

	/// <summary>
	/// The review's Major 1, before: an outside title's button name while it's on the watchlist, with what taking it off does to its request
	/// ("Remove Heat from your watchlist and withdraw its request").
	/// </summary>
	public static string RemoveName(string name, WatchlistRequest request) => request switch
	{
		WatchlistRequest.Pending => $"Remove {name} from your watchlist and withdraw its request",
		WatchlistRequest.Sent => $"Remove {name} from your watchlist (its request was sent already and stays)",
		WatchlistRequest.Unread => $"Remove {name} from your watchlist (its request may stay)",
		_ => $"Remove {name} from your watchlist",
	};

	/// <summary>The line under an outside title on the watchlist, with a request of the profile's own; "" with none.</summary>
	public static string RequestNote(WatchlistRequest request) => request switch
	{
		WatchlistRequest.Pending => "Requested. Removing it from your watchlist withdraws the request.",
		WatchlistRequest.Sent => "Request sent. It stays if you remove this from your watchlist.",
		WatchlistRequest.Unread => "Requested. Nixie couldn't check the request just now, so it may stay if you remove this from your watchlist.",
		_ => "",
	};

	/// <summary>The review's Major 1, after: an outside title taken off, and what became of its request (no Undo).</summary>
	public static string OutsideRemoved(string name, WatchlistRequest request) => request switch
	{
		WatchlistRequest.Pending => $"Removed {name} from your watchlist and withdrew its request.",
		WatchlistRequest.Sent => $"Removed {name} from your watchlist. Its request was sent already, so it stays.",
		_ => $"Removed {name} from your watchlist.",
	};

	/// <summary>
	/// Nixie 1.23.9 (the shipped-feature review's 7): a removal that would have withdrawn the request, not sent: the request went on since
	/// the page came, so it would stay. The button says so from now on, and a second press removes it. The review round's 5: it says what
	/// is so (nothing was removed) and what a second press does, never "again" for something that didn't happen; the button's own words
	/// are "On your watchlist" (<see cref="MarkTip"/>), so it is named by them.
	/// </summary>
	public static string SentSince(string name) =>
		$"{name} is still on your watchlist. Its request was sent already and stays if you remove {name}. Press “{MarkTip}” once more to remove it.";

	/// <summary>
	/// Nixie 1.23.10 (the Silo review's Minor 4): a removal that would have withdrawn the request, not sent: the request couldn't be read
	/// again, so what the removal does to it is not known. 1.23.9 sent nothing on every press, and the title couldn't be taken off the
	/// watchlist from its page while Silo refused the list. It says what is so and what a second press does, as <see cref="SentSince"/>;
	/// the second press removes the title and says only that (<see cref="OutsideRemoved"/>).
	/// </summary>
	public static string RequestUnread(string name) =>
		$"{name} is still on your watchlist. Nixie couldn't check its request just now, so the request may stay if you remove {name}. Press “{MarkTip}” once more to remove it.";

	/// <summary>An add that requested it, undone while the request was pending.</summary>
	public static string Withdrawn(string name) => $"Took {name} off your watchlist and withdrew its request.";

	/// <summary>An add's Undo too late: the request went on meanwhile.</summary>
	public static string AlreadySent(string name) => $"Couldn't undo: the request for {name} was sent already, so it stays on your watchlist.";

	/// <summary>An add's Undo that couldn't check the request ("Couldn't undo adding Heat").</summary>
	public static string NotUndone(string name) => $"Couldn't undo adding {name}";

	/// <summary>The review's Minor 4: a 409 (Silo's capability_disabled).</summary>
	public static string RequestsOff(string what) => $"{what}: this server isn't taking requests just now, so it doesn't keep titles it doesn't have.";

	/// <summary>The review's Minor 4: a 403.</summary>
	public static string NotForProfile(string what) => $"{what}: this server doesn't allow it for this profile.";

	/// <summary>The review's Minor 6: an add not sent, because what it does changed since the page came.</summary>
	public static string RulesChanged(string name, WatchlistTitleRules rules) =>
		!rules.Kept ? $"{name} wasn't added: this server isn't keeping titles it doesn't have just now."
		: rules.Limited ? $"{name} wasn't added: titles that aren't on this server aren't offered to a profile with age limits."
		: rules.AlsoRequests ? $"{name} wasn't added: on this server, adding it now also requests it. Press {AddAndRequest} to go on."
		: $"{name} wasn't added: on this server, adding it no longer requests it. Press {Add} to go on.";
}

/// <summary>
/// Nixie 1.12 (B6): the one way the app puts a title on the watchlist or takes it off (the title menu, the Discover page): what Silo didn't take
/// says why in the window's notice, as a toggle's refusal does (<see cref="ItemUserData.RefusedText"/>), and a 409 or 403 in the watchlist's
/// own words; what it took says so there, with an Undo that puts it back, but for a title by TMDb id whose request it would change unsaid (the
/// review's Major 1, <see cref="WatchlistRequest"/>). Cards, Home's row and the library's filter follow the marks (<see cref="Watchlists.Changed"/>).
/// </summary>
public static class WatchlistActions
{
	/// <returns>Whether Silo took it.</returns>
	public static Task<bool> SetAsync(IWatchlist? list, BaseItemDto item, bool onWatchlist) => SetAsync(list, item, onWatchlist, offerUndo: true);

	private static async Task<bool> SetAsync(IWatchlist? list, BaseItemDto item, bool onWatchlist, bool offerUndo)
	{
		var name = ItemLabels.ActionTarget(item);
		var trace = AnswerTrace.Begin();
		bool took;
		if (list is null)
		{
			trace.Withhold(AnswerWithheld.SignedOut); // the native sign-in ended since the menu opened
			took = false;
		}
		else
		{
			try
			{
				took = await list.SetAsync(item, onWatchlist);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				took = false; // the client logs its own failures
			}
		}

		if (!took)
		{
			ItemUserData.SayRefused(Refused(WatchlistWords.NotTaken(name, onWatchlist), trace));
			return false;
		}

		if (offerUndo)
		{
			// an Undo that didn't go back has said why already (its own words, not a whole season's)
			ItemUserData.OfferUndo(new UndoOffer(WatchlistWords.Done(name, onWatchlist), () => SetAsync(list, item, !onWatchlist, offerUndo: false))
			{
				AfterUndo = all => all ? WatchlistWords.Undone : null,
			}.SignedInAs(Watchlists.App)); // 1.12 (m4): undone only as the profile that did it
		}

		return true;
	}

	/// <summary>
	/// A title the library may not have, by its TMDb id (Discover's lists): onto the watchlist or off it. What Silo didn't take says why; an add
	/// says what happens next (<see cref="WatchlistWords.OutsideAdded"/>), a removal what happened to its request (<see cref="WatchlistWords.OutsideRemoved"/>).
	/// <list type="bullet">
	/// <item>An add whose page offered it as <paramref name="alsoRequests"/> reads the server's rules again first: changed since, nothing is sent,
	/// <paramref name="rulesChanged"/> gets the rules now and the notice says what an add does now.</item>
	/// <item>Undo: for an add that requested nothing, or put a title the library has on its watchlist; for one that requested it, only while the
	/// request is pending (read again when Undo is pressed), and it says the request was withdrawn. A removal has none (it would request it again).</item>
	/// </list>
	/// The answer, or null when nothing was taken.
	/// </summary>
	/// <param name="request">For a removal: the profile's own request for it as the page knows it (the notice says what became of it).</param>
	/// <param name="undone">Its Undo was taken: the title's state now (the page's button follows).</param>
	public static Task<WatchlistTitleAnswer?> SetTitleAsync(IWatchlist? list, ListedKind kind, long tmdbId, string title, bool onWatchlist,
		WatchlistRequest request = WatchlistRequest.None, bool? alsoRequests = null, Action<WatchlistTitleRules>? rulesChanged = null, Action<bool>? undone = null,
		Action<WatchlistRequest>? requestChanged = null) =>
		SetTitleAsync(list, kind, tmdbId, title, onWatchlist, request, alsoRequests, rulesChanged, undone, offerUndo: true, requestChanged);

	/// <param name="requestChanged">1.23.9: a removal found the request sent on since the page came (nothing sent): the page follows it.</param>
	private static async Task<WatchlistTitleAnswer?> SetTitleAsync(IWatchlist? list, ListedKind kind, long tmdbId, string title, bool onWatchlist,
		WatchlistRequest request, bool? alsoRequests, Action<WatchlistTitleRules>? rulesChanged, Action<bool>? undone, bool offerUndo, Action<WatchlistRequest>? requestChanged = null)
	{
		var trace = AnswerTrace.Begin();
		WatchlistTitleAnswer? answer = null;
		if (list is null)
		{
			trace.Withhold(AnswerWithheld.SignedOut);
		}
		else
		{
			try
			{
				if (onWatchlist && alsoRequests is { } offered)
				{
					// the review's Minor 6: what an add does is read again right before it (requests may have been turned on since the page came)
					var rules = await list.TitleRulesAsync(fresh: true);
					if (rules is null)
					{
						ItemUserData.SayRefused(Refused(WatchlistWords.NotTaken(title, true), trace));
						return null;
					}

					if (!rules.Offered || rules.AlsoRequests != offered)
					{
						rulesChanged?.Invoke(rules);
						ItemUserData.SayRefused(WatchlistWords.RulesChanged(title, rules));
						return null;
					}
				}

				if (!onWatchlist && offerUndo && request is WatchlistRequest.Pending or WatchlistRequest.Unread)
				{
					// 1.23.9 (the shipped-feature review's 7): the page believes its request pending, and says a removal withdraws it. It
					// may have been sent on since the page came: read again first, as an add's Undo does. Sent on: nothing is removed
					// (a removal has no Undo), the page follows, and the next press removes it knowing the request stays
					if (await list.ReadTitlesAsync() is not { } titles)
					{
						// 1.23.10 (the Silo review's Minor 4): not readable. The first press removes nothing and says the request may
						// stay; the next press removes the title, the person knowing that (it sent nothing on every press, and the
						// title couldn't be taken off from this page while Silo refused the list)
						// 1.23.11 (the 1.23.10 review's Minor 3): the two presses only where Silo answered and refused the list. With no
						// answer, nothing sent (the profile's PIN, a pause, no sign-in) or a busy Silo, the removal would fail the same way:
						// the press says why, as 1.23.9 did (the first press said only that the request couldn't be checked)
						if (trace.SawNoAnswer || trace.Withheld is not null || trace.Busy)
						{
							ItemUserData.SayRefused(Refused(WatchlistWords.NotTaken(title, false), trace));
							return null;
						}

						if (request == WatchlistRequest.Pending)
						{
							requestChanged?.Invoke(WatchlistRequest.Unread);
							ItemUserData.SayRefused(WatchlistWords.RequestUnread(title));
							return null;
						}
					}
					else
					{
						var now = titles.FirstOrDefault(x => x.Kind == kind && x.TmdbId == tmdbId)?.Request ?? WatchlistRequest.None;
						if (now == WatchlistRequest.Sent && request == WatchlistRequest.Pending)
						{
							requestChanged?.Invoke(now);
							ItemUserData.SayRefused(WatchlistWords.SentSince(title));
							return null;
						}

						request = now; // (after "may stay" was said, a request read as sent is removed with its own words: it stays)
					}
				}

				answer = await list.SetTitleAsync(kind, tmdbId, onWatchlist);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				answer = null;
			}
		}

		if (answer is null)
		{
			ItemUserData.SayRefused(Refused(WatchlistWords.NotTaken(title, onWatchlist), trace));
			return null;
		}

		if (!offerUndo)
		{
			return answer;
		}

		if (!onWatchlist)
		{
			ItemUserData.Say(WatchlistWords.OutsideRemoved(title, request)); // no Undo: it would request the title again
			return answer;
		}

		var said = answer.InLibrary is null ? WatchlistWords.OutsideAdded(title, answer.Following) : WatchlistWords.Done(title, true);
		if (answer.InLibrary is null && answer.Request == WatchlistRequest.Sent)
		{
			ItemUserData.Say(said); // its request went on at once: taking it off now wouldn't withdraw it
			return answer;
		}

		var withdraws = answer.InLibrary is null && answer.Request == WatchlistRequest.Pending;
		string? afterUndo = null;
		ItemUserData.OfferUndo(new UndoOffer(said, async () =>
		{
			var now = withdraws ? await RequestNowAsync(list!, kind, tmdbId, title) : WatchlistRequest.None;
			if (now is null)
			{
				return false; // sent on since, or not known: it said why, and nothing was sent
			}

			var back = await SetTitleAsync(list, kind, tmdbId, title, false, WatchlistRequest.None, null, null, null, offerUndo: false) is not null;
			if (back)
			{
				afterUndo = now == WatchlistRequest.Pending ? WatchlistWords.Withdrawn(title) : WatchlistWords.Undone;
				undone?.Invoke(false);
			}

			return back;
		})
		{
			AfterUndo = _ => afterUndo,
		}.SignedInAs(Watchlists.App)); // 1.12 (m4)
		return answer;
	}

	// an add's Undo that would withdraw its request: only while it is still pending (null when it isn't, or can't be read: said why)
	private static async Task<WatchlistRequest?> RequestNowAsync(IWatchlist list, ListedKind kind, long tmdbId, string title)
	{
		var trace = AnswerTrace.Begin();
		IReadOnlyList<WatchlistTitle>? titles = null;
		try
		{
			titles = await list.ReadTitlesAsync();
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			titles = null;
		}

		if (titles is null)
		{
			ItemUserData.SayRefused(Refused(WatchlistWords.NotUndone(title), trace));
			return null;
		}

		var now = titles.FirstOrDefault(x => x.Kind == kind && x.TmdbId == tmdbId)?.Request ?? WatchlistRequest.None; // gone from the list: no request to withdraw
		if (now == WatchlistRequest.Sent)
		{
			ItemUserData.SayRefused(WatchlistWords.AlreadySent(title));
			return null;
		}

		return now;
	}

	// the review's Minor 4: a 409 or 403 is Silo's refusal (requests off on the server, or not for this profile), never "check this PC's connection"
	private static string Refused(string what, AnswerTrace trace) => trace.Declined switch
	{
		409 => ViewModels.LoadMessages.ActionFailed(what, WatchlistWords.RequestsOff(what)),
		403 => ViewModels.LoadMessages.ActionFailed(what, WatchlistWords.NotForProfile(what)),
		_ => ItemUserData.SiloRefusedText(what, trace), // 1.12 bug hunt (M1): a refusal or a busy Silo in their own words
	};
}
