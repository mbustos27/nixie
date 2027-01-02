using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FluentFin.Core.ViewModels;

/// <summary>fluentfin-mpv: where a page's data is (docs/research/ux-review.md §3.11).</summary>
public enum LoadStatus
{
	/// <summary>Nothing asked for yet.</summary>
	Idle,

	Loading,

	/// <summary>Loaded and there is something to show (<see cref="LoadState.HasProblem"/>: not all of it).</summary>
	Loaded,

	/// <summary>Loaded, and the server has nothing to show here.</summary>
	Empty,

	/// <summary>Nothing could be loaded.</summary>
	Failed,
}

/// <summary>How a load ended, with the words the page shows for it.</summary>
public readonly record struct LoadOutcome(LoadStatus Status, string Title = "", string Message = "")
{
	public static LoadOutcome Loaded { get; } = new(LoadStatus.Loaded);

	/// <summary>Something is shown, but part of the page could not be loaded.</summary>
	public static LoadOutcome Partly(string title, string message) => new(LoadStatus.Loaded, title, message);

	public static LoadOutcome Empty(string title, string message) => new(LoadStatus.Empty, title, message);

	public static LoadOutcome Failed(string title, string message) => new(LoadStatus.Failed, title, message);

	/// <summary>
	/// 1.5.1 fixes (BH-150-M2): the server no longer takes this sign-in (<see cref="SignInState.Ended"/>): the page asks for a new
	/// sign-in, in place of what it had (a failure, an empty page) or above what it shows (Home from its cache).
	/// </summary>
	public bool SignInNeeded { get; init; }

	/// <summary>
	/// Nixie 1.22: a read of this load was refused because Silo asks for the profile's PIN again, and the page says so (a failure, or a
	/// warning over what it shows): its button is Enter PIN, and the page loads again by itself once the PIN is entered.
	/// </summary>
	public bool PinNeeded { get; init; }

	/// <summary>1.5.1 fixes (BH-150-M2): <paramref name="outcome"/> once the sign-in has ended: the same place on the page, the sign-in's words.</summary>
	public static LoadOutcome SignedOut(LoadOutcome outcome) => outcome.Status switch
	{
		LoadStatus.Loaded => new(LoadStatus.Loaded, SignInState.Title(), SignInState.Message()) { SignInNeeded = true },
		_ => new(LoadStatus.Failed, SignInState.Title(), SignInState.Message()) { SignInNeeded = true },
	};
}

/// <summary>
/// fluentfin-mpv: the loading, empty and error state of a page or a part of one, with a Retry that runs the same load again.
/// Never blank, never stuck: a load that throws ends <see cref="LoadStatus.Failed"/>, and a load overtaken by a newer one
/// (a Retry, another navigation) is not shown at all.
/// </summary>
public sealed partial class LoadState : ObservableObject
{
	private readonly string _what;
	private Func<Task<LoadOutcome>>? _load;
	private int _run;

	/// <param name="what">What is loaded, for the default failure text ("this movie", "Home").</param>
	public LoadState(string what = "this page")
	{
		_what = what;
		RetryCommand = new AsyncRelayCommand(RetryAsync, () => _load is not null && Status != LoadStatus.Loading);
	}

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsLoading), nameof(IsLoaded), nameof(IsEmpty), nameof(IsFailed), nameof(HasMessage), nameof(HasProblem), nameof(RetryText))]
	public partial LoadStatus Status { get; private set; }

	/// <summary>1.5.1 fixes (BH-150-M2): the page asks for a new sign-in; its button is Sign in again (<see cref="LoadOutcome.SignedOut"/>).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(RetryText))]
	public partial bool SignInNeeded { get; private set; }

	/// <summary>Nixie 1.22: the page says the profile needs its PIN again; its button is Enter PIN (<see cref="LoadOutcome.PinNeeded"/>).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(RetryText))]
	public partial bool PinNeeded { get; private set; }

	/// <summary>
	/// Nixie 1.22: opens the PIN prompt for the profile in use (the app sets it: <see cref="Services.SiloPinGate.AskNowAsync()"/>); true
	/// when a prompt was shown (the PIN entered: every page that needed it loads again by itself, <see cref="ReloadPinLockedAsync"/>;
	/// or closed: nothing to load), false when there was none to show, and the page's own load runs.
	/// </summary>
	public static Func<Task<bool>>? EnterPin { get; set; }

	// the states that say "needs its PIN" now, held weakly (a page left is let go)
	private static readonly List<WeakReference<LoadState>> s_pinLocked = [];

	/// <summary>
	/// Nixie 1.22: the profile's PIN was entered: every page that said it was needed loads again, in place: one that shows content
	/// (a warning over a saved copy) behind it, with no loading state and nothing taken away; one that showed only the words, as its
	/// Try again does. Nothing navigates and no shell opens. On the UI thread. How many it loaded again.
	/// </summary>
	public static async Task<int> ReloadPinLockedAsync()
	{
		List<LoadState> states = [];
		lock (s_pinLocked)
		{
			foreach (var weak in s_pinLocked)
			{
				if (weak.TryGetTarget(out var state) && state.PinNeeded && state._load is not null)
				{
					states.Add(state);
				}
			}

			s_pinLocked.Clear();
		}

		await Task.WhenAll(states.Select(state => state.Status == LoadStatus.Loaded ? state.RefreshBehindAsync(state._load!) : state.RunAsync(state._load!)));
		return states.Count;
	}

	/// <summary>What happened (empty while loading or loaded without a problem).</summary>
	[ObservableProperty]
	public partial string Title { get; private set; } = "";

	/// <summary>What to do about it.</summary>
	[ObservableProperty]
	public partial string Message { get; private set; } = "";

	public bool IsLoading => Status == LoadStatus.Loading;

	public bool IsLoaded => Status == LoadStatus.Loaded;

	public bool IsEmpty => Status == LoadStatus.Empty;

	public bool IsFailed => Status == LoadStatus.Failed;

	/// <summary>The page shows a message in place of its content: nothing could be loaded, or there is nothing.</summary>
	public bool HasMessage => Status is LoadStatus.Empty or LoadStatus.Failed;

	/// <summary>Loaded, but not all of it: the page shows its content with a warning above it.</summary>
	public bool HasProblem => Status == LoadStatus.Loaded && !string.IsNullOrEmpty(Title);

	/// <summary>The Retry button's text: an empty page is refreshed, a failed one tried again, an ended sign-in signed in again.</summary>
	public string RetryText => SignInNeeded ? SignInState.ButtonText : PinNeeded ? Services.SiloPinWords.EnterPinButton : Status == LoadStatus.Empty ? "Refresh" : "Try again";

	public IAsyncRelayCommand RetryCommand { get; }

	partial void OnStatusChanged(LoadStatus value) => RetryCommand.NotifyCanExecuteChanged();

	/// <summary>
	/// Runs <paramref name="load"/> and shows how it ended; Retry runs it again. A load that throws is a failure, in the words
	/// of what threw (<see cref="LoadMessages.Failed"/>). Only the newest run is shown: one that finishes after a newer run
	/// began changes nothing.
	/// </summary>
	public async Task RunAsync(Func<Task<LoadOutcome>> load)
	{
		_load = load;
		var run = ++_run;
		Set(new LoadOutcome(LoadStatus.Loading));

		LoadOutcome outcome;
		try
		{
			// 1.7.5: what the server answered to this load's requests (Services.AnswerTrace): a page that got null from the client
			// on a 5xx says the server's words (LoadMessages.CheckServer), not the connection's
			Services.AnswerTrace.Begin();
			outcome = await load();
		}
		// 1.7.3 (rule 11): the server's words only for the server's failures (an HTTP error, no answer in time: the HTTP client's
		// own timeout is a cancellation too, so it is let in here); anything else is Nixie's own (it said "Check that the
		// server is running" for every throw, 1.7.1's Collections page among them)
		catch (Exception ex) when (ex is not OperationCanceledException || LoadMessages.IsTimeout(ex))
		{
			outcome = LoadMessages.Failed(_what, ex);
		}
		catch (OperationCanceledException)
		{
			if (run == _run)
			{
				Set(new LoadOutcome(LoadStatus.Idle));
			}

			return;
		}

		if (run == _run)
		{
			// 1.5.1 fixes (BH-150-M2): the server refused the token (checked: SignInWatch) while this loaded, so what failed or came
			// back empty (or the cache Home showed) is not the server's answer: the page asks for a new sign-in
			var problem = outcome.Status is LoadStatus.Failed or LoadStatus.Empty || !string.IsNullOrEmpty(outcome.Title);
			Set(problem && SignInState.Ended ? LoadOutcome.SignedOut(outcome) : problem ? PinLocked(outcome) : outcome);
		}
	}

	// Nixie 1.22: a problem of a load whose read Silo refused for the profile's PIN (the load's own trace says so)
	// (the words: Enter PIN is this page's own button, so the way to the Account menu's is left out)
	private static LoadOutcome PinLocked(LoadOutcome outcome) =>
		Services.AnswerTrace.Current is { Withheld: Services.AnswerWithheld.ProfileLocked }
			? outcome with { PinNeeded = true, Message = outcome.Message == LoadMessages.ProfileLocked(button: false) ? LoadMessages.ProfileLocked(button: true) : outcome.Message }
			: outcome;

	/// <summary>
	/// Nixie 1.7.4: <paramref name="load"/> run behind what the page shows (Back showed a kept page, and something may have
	/// changed since): no loading state at any point. A load that ends Loaded is shown as RunAsync shows it (a part that failed
	/// says so above the content); one that fails or throws leaves the page as it is (rule 1 and 11: the copy shown
	/// stays); an empty answer is the server's and is shown. A newer run (a Retry, R's page) wins, as with
	/// <see cref="RunAsync"/>; Retry still runs the page's own load.
	/// </summary>
	/// <returns>Whether the load ended Loaded or Empty and is the newest (what it changed is shown).</returns>
	public Task<bool> RefreshBehindAsync(Func<Task<LoadOutcome>> load) => RefreshBehindAsync(_ => load());

	/// <summary>
	/// 1.8.1 (BH-175-q2): <see cref="RefreshBehindAsync(Func{Task{LoadOutcome}})"/> for a load that writes what came into the page
	/// before it ends: it is given <c>newest</c>, true while no newer run (a later Back's refresh, a Retry, R's page) has begun,
	/// and writes only while it is. An older refresh whose answers came last overwrote a newer one's (Back, Forward and Back
	/// while the server was slow): only its own <see cref="Set"/> was checked.
	/// </summary>
	public async Task<bool> RefreshBehindAsync(Func<Func<bool>, Task<LoadOutcome>> load)
	{
		var run = ++_run;
		bool Newest() => run == _run && !WindowLife.IsGone;
		LoadOutcome outcome;
		try
		{
			// Nixie 1.14.1 (BH-1141-M1): the same trace as a first load (RunAsync), so a refresh behind says the same words: Home's "Can't
			// reach" over its saved copy, the server's own words for its 5xx. With none, Back to Home offline said "Some of Home couldn't
			// be loaded" at best
			Services.AnswerTrace.Begin();
			outcome = await load(Newest);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || LoadMessages.IsTimeout(ex))
		{
			outcome = LoadMessages.Failed(_what, ex);
		}
		catch (OperationCanceledException)
		{
			return false;
		}

		// (a sign-in the server no longer takes: what came back is not its answer, and the page keeps its copy; the title bar asks
		// for the sign-in, as it does everywhere)
		var problem = outcome.Status == LoadStatus.Empty || !string.IsNullOrEmpty(outcome.Title);
		if (run != _run || outcome.Status is not (LoadStatus.Loaded or LoadStatus.Empty) || (problem && SignInState.Ended))
		{
			return false;
		}

		Set(problem ? PinLocked(outcome) : outcome);
		return true;
	}

	/// <summary>
	/// Nixie 1.23.12 (the 1.23.11 Home review, H4): what this said couldn't be loaded has been read since, by a read that is no load of
	/// the page: <paramref name="outcome"/> is shown in place of the failure or the warning. Nothing changes when neither shows.
	/// </summary>
	public void ReadSince(LoadOutcome outcome)
	{
		if (HasProblem || IsFailed)
		{
			Set(outcome);
		}
	}

	/// <summary>Forgets the shown state (the page was left): a load still running ends unseen.</summary>
	public void Reset()
	{
		_run++;
		Set(new LoadOutcome(LoadStatus.Idle));
	}

	private async Task RetryAsync()
	{
		// 1.5.1 fixes (BH-150-M2): Sign in again is the app's sign-in (SignInState.SignInAgain). Signed in again in place (a saved
		// sign-in), or by another page's button meanwhile, the page loads again; on the sign-in page, this page is gone.
		if (SignInNeeded && SignInState.Ended && SignInState.SignInAgain is { } signIn)
		{
			await signIn();
			if (SignInState.Ended)
			{
				return;
			}
		}

		// Nixie 1.22: Enter PIN is the PIN prompt. Shown, it is the whole of the press: the PIN entered loads every page that needed it
		// (ReloadPinLockedAsync), closed leaves the page as it is; with none to show (the PIN came another way) the page loads
		if (PinNeeded && EnterPin is { } enterPin && await enterPin())
		{
			return;
		}

		if (_load is { } load)
		{
			await RunAsync(load);
		}
	}

	private void Set(LoadOutcome outcome)
	{
		if (WindowLife.IsGone)
		{
			return; // 1.26.1: a page is told nothing once the window is gone
		}

		var (status, problem) = (Status, HasProblem);
		Title = outcome.Title;
		Message = outcome.Message;
		SignInNeeded = outcome.SignInNeeded;
		PinNeeded = outcome.PinNeeded;
		Status = outcome.Status;
		if (outcome.PinNeeded)
		{
			lock (s_pinLocked)
			{
				s_pinLocked.RemoveAll(weak => !weak.TryGetTarget(out var state) || ReferenceEquals(state, this));
				s_pinLocked.Add(new WeakReference<LoadState>(this));
			}
		}
		// Nixie 1.14.1 (BH-1141-M1): a warning that comes or goes with the status the same (a refresh behind never passes through
		// Loading: Loaded to Loaded with words, or back) is said too. Only Status said it: the warning bar (bound to HasProblem) kept
		// its old state, so Back to Home offline showed no "Can't reach", and Back once the server answered again left an empty bar
		if (Status == status && HasProblem != problem)
		{
			OnPropertyChanged(nameof(HasProblem));
		}
	}
}

/// <summary>fluentfin-mpv: the words of the loading and error states, in one place so every page says it the same way.</summary>
public static class LoadMessages
{
	/// <summary>The server FluentFin is signed in to, as the user knows it: its saved name, else its address.</summary>
	public static string ServerName()
	{
		if (!string.IsNullOrWhiteSpace(SessionInfo.ServerName))
		{
			return SessionInfo.ServerName;
		}

		return Uri.TryCreate(SessionInfo.BaseUrl, UriKind.Absolute, out var url) && !string.IsNullOrEmpty(url.Host)
			? url.IsDefaultPort ? url.Host : $"{url.Host}:{url.Port}"
			: "the server";
	}

	/// <summary>
	/// What to do when the server did not give the app what it asked for. 1.1.4 (states): the app's own name (it said
	/// "FluentFin"), and the button's words ("Try again" below it). 1.7.2 (the owner: "always remember im not a jellyfin
	/// server admin"): what the user can do on this PC, never a step on the server (it said "Check that the server is running").
	/// </summary>
	/// <remarks>
	/// 1.7.5 (stream B's review of 1.7.3): in a load whose server answered with an error of its own (a 5xx, and every request got
	/// an answer: <see cref="Services.AnswerTrace.ServersFault"/>), the server's words (<see cref="ServerHadAProblem"/>): the client
	/// answers null for a 5xx, so the page's "couldn't load" said the connection's.
	/// </remarks>
	/// <param name="button">Whether a Try again button is below the words; a notice has none.</param>
	public static string CheckServer(bool button = true) => Services.AnswerTrace.Current switch
	{
		{ Withheld: { } why } => NotAsked(why), // 1.11 (silo, S4): never asked, so not "couldn't get it"
		{ ServersFault: true } => ServerHadAProblem(button),
		_ => $"{AppIdentity.Name} couldn't get it from {ServerName()} just now. Check this PC's connection, then {(button ? "select Try again" : "try again")}.",
	};

	/// <summary>
	/// Nixie 1.23.9 (the shipped-feature review's 3): why a list of this load couldn't be read, where the server's own no is told apart
	/// from the connection: it answered that it is busy (a 429 or 503), or refused the request (a 4xx), and every request got an answer.
	/// Else <see cref="CheckServer"/> (never asked, its own error, or no answer: this PC's connection).
	/// </summary>
	public static string WhyNotRead(bool button = true)
	{
		var name = ServerName();
		var server = name == "the server" ? "The server" : name;
		return Services.AnswerTrace.Current switch
		{
			{ Withheld: not null } => CheckServer(button),
			// 1.23.12 (the review's M-2): busy first: a load's reads can be answered both ways (one title gone, the rest told to wait), and waiting helps
			{ Busy: true } => $"{server} is busy just now. {(button ? "Select Try again" : "Try again")} in a minute.",
			{ Refused: true } => $"{server} refused the request. {(button ? "Select Try again" : "Try again")}; if it keeps happening, its owner may need to know.",
			_ => CheckServer(button),
		};
	}

	/// <summary>
	/// Nixie 1.11 (silo, S4: the review's Minor 2): a request that was never sent (<see cref="Services.AnswerTrace.Withheld"/>), in this
	/// PC's words (rule 11): what Nixie didn't do and what the user can do here; nothing about the server not answering, which it wasn't asked.
	/// </summary>
	public static string NotAsked(Services.AnswerWithheld why) => why switch
	{
		Services.AnswerWithheld.Paused => $"{(ServerName() is var name && name == "the server" ? "The server" : name)} asked {AppIdentity.Name} to wait a moment before asking again. Try again in a minute.",
		Services.AnswerWithheld.SignedOut => $"{AppIdentity.Name} isn't signed in to {ServerName()} any more. Sign in again, then try again.",
		// 1.21.1 (S1): every page said "couldn't load", and nothing said what would help
		Services.AnswerWithheld.ProfileLocked => ProfileLocked(button: false),
		_ => $"{AppIdentity.Name} couldn't find this title on {ServerName()}. Go back, open it again, then try again.",
	};

	/// <summary>
	/// 1.21.1 (S1): Silo asked for the profile's PIN again: what to do on this PC. 1.22 (the review's Minor 2): the Account menu's
	/// Enter PIN, which every Silo sign-in has while the PIN is asked for (it said "choose Switch profile", which a "Sign in to Silo
	/// too" session beside a Jellyfin sign-in doesn't have). The words round: "Kid needs its PIN." where the words have an Enter PIN
	/// button of their own (a page: <see cref="LoadState.PinNeeded"/>), and the way to the Account menu's where they have none. The
	/// profile's name is the one the refused read noted in this load's trace.
	/// </summary>
	public static string ProfileLocked(bool button)
	{
		var who = Services.AnswerTrace.Current?.WithheldProfile;
		return button ? Services.SiloPinWords.Page(who) : Services.SiloPinWords.PageNoButton(who);
	}

	/// <summary>
	/// A page that couldn't be read. Nixie 1.23.10 (the Libraries review's Major 1): in 1.23.9's words for Collections
	/// (<see cref="WhyNotRead"/>), so a server that refused the request or answered that it is busy is said to have, on every page; these
	/// said "Check this PC's connection" for both. With <paramref name="mayBeGone"/> (a library, a playlist), a server that answered it
	/// hasn't it says so.
	/// </summary>
	public static LoadOutcome CouldNotLoad(string what, bool mayBeGone = false)
	{
		// (1.23.11: by the answer to the page's own request where it marked one, AnswerTrace.Own)
		if (!mayBeGone || Services.AnswerTrace.Current is not { OwnGone: true, Withheld: null })
		{
			return LoadOutcome.Failed($"Couldn't load {what}", WhyNotRead());
		}

		// (a Silo profile with limits: Silo hides what is above them, as CouldNotLoadTitle says)
		var name = ServerName();
		return LoadOutcome.Failed($"Couldn't load {what}", Services.SiloTitleAllowances.LimitedNow()
			? Services.SiloTitleAllowances.LockedText
			: $"{(name == "the server" ? "The server" : name)} doesn't have it any more. Go back to pick another.");
	}

	/// <summary>
	/// Nixie 1.9 (the index's load): a film's or a show's page whose title the server no longer has (it answered that it hasn't
	/// it, <see cref="Services.AnswerTrace.OwnGone"/>; 1.23.12: by the answer to the page's own request): the library index reads every title at most once a day, so a row of
	/// Collections can still hold a title removed since. Says so, with no step on the server (rule 11); else
	/// <see cref="CouldNotLoad"/>.
	/// </summary>
	public static LoadOutcome CouldNotLoadTitle(string what)
	{
		if (Services.AnswerTrace.Current is not { OwnGone: true })
		{
			return CouldNotLoad(what);
		}

		// 1.13 (silo2, #13): a Silo profile with limits: Silo hides what is above them, so the title may be there all the same
		if (Services.SiloTitleAllowances.LimitedNow())
		{
			return LoadOutcome.Failed($"Couldn't load {what}", Services.SiloTitleAllowances.LockedText);
		}

		var name = ServerName();
		return LoadOutcome.Failed($"Couldn't load {what}",
			$"{(name == "the server" ? "The server" : name)} doesn't have it any more. {AppIdentity.Name}'s collections drop it when they're next read in full, within a day; go back to pick another.");
	}

	/// <summary>
	/// 1.7.3 (rule 11): the server answered with an error of its own (5xx): the fault is on its side, so its owner is named,
	/// and what the user can do here comes first.
	/// </summary>
	/// <summary>
	/// Nixie 1.13 (clear, qol pass 2 #3: "Can't reach the server" over what is saved): Home's banner when no read of Continue watching or Up
	/// next got an answer, over the page saved on this PC (rule 11: what Nixie couldn't do, what the user can do here, the saved copy kept).
	/// </summary>
	public static LoadOutcome ShowingSaved() =>
		LoadOutcome.Partly($"Can't reach {ServerName()}", "Home shows what was saved on this PC. Check this PC's connection, then select Try again.");

	public static string ServerHadAProblem(bool button = true)
	{
		var name = ServerName();
		return $"{(name == "the server" ? "The server" : name)} had a problem answering just now. {(button ? "Select Try again" : "Try again in a moment")}; if it keeps happening, its owner may need to know.";
	}

	/// <summary>
	/// 1.7.3 (rule 11): the failure was Nixie's own (a bug, a file it couldn't read): no word about the server, which answered
	/// or was never asked; what the user can do on this PC.
	/// </summary>
	public static string CouldNotShow() =>
		$"{AppIdentity.Name} couldn't show this page. Select Try again; if it keeps happening, restart {AppIdentity.Name}, or use Report a problem in Settings.";

	/// <summary>
	/// 1.7.3 fix round (BH-173-q2): the server's own no (403): its account rules, which only its owner changes; never "check
	/// this PC's connection", which answered.
	/// </summary>
	public static string NotAllowed()
	{
		var name = ServerName();
		return $"{(name == "the server" ? "The server" : name)} doesn't let your account open this. Only the server's owner can change that.";
	}

	/// <summary>1.7.3: where a load's failure came from, which says whose words it gets (<see cref="Failed"/>).</summary>
	public enum Cause
	{
		/// <summary>
		/// The server didn't answer, didn't answer in time, or turned the sign-in or the pace down (401, 407, 408, 429):
		/// <see cref="CheckServer"/>.
		/// </summary>
		Server,

		/// <summary>
		/// The server answered with a 5xx error, its own fault: <see cref="ServerHadAProblem"/>. The re-review: a 404 or 410 too
		/// (an address it doesn't have).
		/// </summary>
		ServerFault,

		/// <summary>
		/// Anything else: Nixie's own failure, <see cref="CouldNotShow"/>. Fix round (BH-173-q2): a 4xx not below (a 400: a
		/// request Nixie made that the server couldn't take) too.
		/// </summary>
		Local,

		/// <summary>Fix round (BH-173-q2): 403, the account may not: <see cref="NotAllowed"/>.</summary>
		NotAllowed,
	}

	/// <summary>
	/// 1.7.3: whose failure <paramref name="ex"/> is, looking through what wraps it: an HTTP error (Jellyfin's API, Flurl,
	/// HttpClient, a socket) or a timeout is the server's (a 5xx its own fault); anything else is Nixie's.
	/// </summary>
	public static Cause CauseOf(Exception ex)
	{
		var seen = 0;
		var pending = new Stack<Exception>();
		pending.Push(ex);
		while (pending.Count > 0 && seen++ < 32)
		{
			var e = pending.Pop();
			int? status = e switch
			{
				Microsoft.Kiota.Abstractions.ApiException api => api.ResponseStatusCode,
				Flurl.Http.FlurlHttpTimeoutException => 0,
				Flurl.Http.FlurlHttpException flurl => flurl.StatusCode ?? 0,
				HttpRequestException http => (int?)http.StatusCode ?? 0,
				HttpIOException or System.Net.Sockets.SocketException or System.Net.WebSockets.WebSocketException or TimeoutException => 0,
				_ => null,
			};

			// 1.7.5 (stream B's review of 1.7.3): a captive portal or a proxy's page answering 200 with HTML for the server: Kiota
			// has no reader for text/html (an InvalidOperationException), or the page came labelled JSON (a JsonException while
			// the answer was read). The connection, not Nixie's own ("couldn't show this page… restart Nixie"); a JsonException
			// from reading a file of Nixie's own stays Nixie's
			status ??= IsAnAnswerThatWasntTheServers(e) ? 0 : null;

			if (status is { } code)
			{
				// fix round (BH-173-q2): a 403 or a 404 isn't the connection (every 4xx but 401 got its words). The re-review: a 404
				// is the server's (an address an older server doesn't have, a reverse proxy's path), never "removed": every page asks
				// for its own item through calls that answer null, so a 404 that reaches here is never the item's
				return code switch
				{
					511 => Cause.Server, // 1.7.5: a captive portal's "sign in to this network first": the connection
					>= 500 and <= 599 or 404 or 410 => Cause.ServerFault,
					403 => Cause.NotAllowed,
					401 or 407 or 408 or 429 => Cause.Server,
					>= 400 and <= 499 => Cause.Local,
					_ => Cause.Server,
				};
			}

			if (e is AggregateException aggregate)
			{
				foreach (var inner in aggregate.InnerExceptions.Reverse())
				{
					pending.Push(inner);
				}
			}
			else if (e.InnerException is { } inner)
			{
				pending.Push(inner);
			}
		}

		return Cause.Local;
	}

	/// <summary>
	/// 1.7.5: <paramref name="e"/> came from reading an answer that wasn't the server's JSON: Kiota's refusal of its content type
	/// (the JSON reader's "expected a application/json content type", or the registry's "Content type text/html does not have a
	/// factory registered to be parsed"), or a <see cref="System.Text.Json.JsonException"/> thrown while Kiota (or Flurl) read an
	/// answer, or in a load whose trace saw such a page (<see cref="Services.AnswerTrace.SawNoAnswer"/>).
	/// </summary>
	internal static bool IsAnAnswerThatWasntTheServers(Exception e) => e switch
	{
		InvalidOperationException when e.Message.Contains("does not have a factory registered to be parsed", StringComparison.Ordinal) => true,
		ArgumentException { ParamName: "contentType" } => ThrownReadingAnAnswer(e),
		System.Text.Json.JsonException => Services.AnswerTrace.Current is { SawNoAnswer: true } || ThrownReadingAnAnswer(e),
		_ => false,
	};

	private static bool ThrownReadingAnAnswer(Exception e)
	{
		try
		{
			return new System.Diagnostics.StackTrace(e, false).GetFrames().Any(frame =>
				frame.GetMethod()?.DeclaringType?.Assembly.GetName().Name is { } assembly &&
				(assembly.StartsWith("Microsoft.Kiota", StringComparison.Ordinal) || assembly.StartsWith("Flurl", StringComparison.Ordinal) ||
				 assembly.StartsWith("Jellyfin.Sdk", StringComparison.Ordinal)));
		}
		catch (Exception)
		{
			return false;
		}
	}

	/// <summary>
	/// 1.7.3: a cancellation that is a timeout (the HTTP client's own limit: a <see cref="TimeoutException"/> inside), not a
	/// page that stopped its load.
	/// </summary>
	public static bool IsTimeout(Exception ex)
	{
		for (var (e, depth) = (ex, 0); e is not null && depth < 32; (e, depth) = (e.InnerException, depth + 1))
		{
			if (e is TimeoutException)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>1.7.3 (rule 11): a load of <paramref name="what"/> that threw <paramref name="ex"/>, in its cause's words (<see cref="CauseOf"/>).</summary>
	public static LoadOutcome Failed(string what, Exception ex) => LoadOutcome.Failed($"Couldn't load {what}", CauseOf(ex) switch
	{
		Cause.Server => CheckServer(),
		Cause.ServerFault => ServerHadAProblem(),
		Cause.NotAllowed => NotAllowed(), // fix round (BH-173-q2)
		_ => CouldNotShow(),
	});

	/// <summary>
	/// 1.6.1 (BH-151-m2): what an action's failure says (a removal, a Save): <paramref name="otherwise"/>, unless the server no
	/// longer takes this sign-in (<see cref="SignInState.Ended"/>): then <paramref name="what"/> and the ended sign-in, not "check
	/// the server", which can't help.
	/// </summary>
	public static string ActionFailed(string what, string otherwise) =>
		SignInState.Ended ? $"{what}: your sign-in to {ServerName()} ended. Sign in again, then try again." : otherwise;

	/// <summary>
	/// Nixie 1.13 (clear, pass 2: "errors that name the cause"): what the server list says when the saved sign-in at the app's start
	/// threw <paramref name="ex"/>, or ran out of its <paramref name="limit"/> (<paramref name="timedOut"/>). It said "Couldn't sign in.
	/// Try again" whatever happened; now the cause when it is known (rule 11: what this PC can do; the server's owner only for the
	/// server's own fault).
	/// </summary>
	public static string StartSignInFailed(Exception ex, bool timedOut, string? name, TimeSpan limit)
	{
		var server = string.IsNullOrWhiteSpace(name) ? "the server" : name;
		var first = server == "the server" ? "The server" : server;
		if (timedOut || IsTimeout(ex) || ex is OperationCanceledException)
		{
			// (the coordinator, 2026-12-22: no seconds in the words; the limit stays in the code)
			return $"{first} didn't answer. Check this PC's connection, then try again.";
		}

		return CauseOf(ex) switch
		{
			Cause.Server => $"{AppIdentity.Name} couldn't reach {server} to sign in. Check this PC's connection, then try again.",
			Cause.ServerFault => $"{first} had a problem answering, so {AppIdentity.Name} couldn't sign in. Try again; if it keeps happening, its owner may need to know.",
			Cause.NotAllowed => $"{first} doesn't let your account in just now. Only the server's owner can change that.",
			_ => $"Couldn't sign in to {server}. Try again; if it keeps happening, the app's log has the details.",
		};
	}
}
