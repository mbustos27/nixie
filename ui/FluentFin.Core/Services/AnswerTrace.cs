using System.Net;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.7.5 (stream B's review of 1.7.3): what the server answered to the requests one piece of work made (a page's load,
/// a toggle), so the words for a failure can be the right side's. <c>JellyfinClient</c> answers null for most failures (it
/// logs and swallows them), so a page whose server answered 500 said "Check this PC's connection"; only a throw that reached
/// <see cref="ViewModels.LoadState.RunAsync"/> got the server's words. <see cref="AnswerWatch"/>, under every API request,
/// notes each answer in the trace of the work it belongs to (an <see cref="AsyncLocal{T}"/>: it follows the work's awaits,
/// and two pages loading at once each have their own).
/// </summary>
public sealed class AnswerTrace
{
	private static readonly AsyncLocal<AnswerTrace?> s_current = new();
	private int _serverErrors;
	private int _noAnswers;

	/// <summary>The trace of the work this runs in, or null (none was begun).</summary>
	public static AnswerTrace? Current => s_current.Value;

	/// <summary>
	/// Begins a trace for the calling async method and what it awaits (its caller's flow doesn't see it: an async method's
	/// changes to an <see cref="AsyncLocal{T}"/> end with it).
	/// </summary>
	public static AnswerTrace Begin() => s_current.Value = new AnswerTrace();

	/// <summary>The server answered with an error of its own (a 5xx).</summary>
	public bool SawServerError => Volatile.Read(ref _serverErrors) > 0;

	/// <summary>A request got no answer, no answer in time, or an answer that wasn't the server's (a captive portal's page).</summary>
	public bool SawNoAnswer => Volatile.Read(ref _noAnswers) > 0;

	/// <summary>
	/// The failure was the server's own: it answered with a 5xx, and every request got an answer from it (a connection
	/// that failed too says the connection's words, the first thing the user can try).
	/// </summary>
	public bool ServersFault => SawServerError && !SawNoAnswer;

	// 1.9 (the index's load on a server that isn't the user's)
	private int _notFound;

	/// <summary>
	/// Nixie 1.9: the server answered that it doesn't have what was asked (404, 410), and every request got an answer with no
	/// error of its own: a title removed since the library index was read (it reads every title at most once a day).
	/// </summary>
	public bool NotOnServer => Volatile.Read(ref _notFound) > 0 && !SawNoAnswer && !SawServerError;
	// end 1.9

	// ---- Nixie 1.23.11 (the release review's Minor 3) ----
	private static readonly AsyncLocal<bool> s_own = new();
	private int _ownAsked;
	private int _ownGone;
	private int _ownOther;

	/// <summary>
	/// Asks for the thing a page is about (its own item, or its own list), so "gone" is judged by that answer alone. A page asks for
	/// things beside its own at the same time (an episode's season, a season's series): one of those answering 404 made the page say
	/// the server "doesn't have it any more" while its own request was refused, or the server was busy.
	/// </summary>
	public static async Task<T> Own<T>(Func<Task<T>> ask)
	{
		if (Current is { } trace)
		{
			Interlocked.Increment(ref trace._ownAsked);
		}

		s_own.Value = true; // (this method's flow only: an async method's change ends with it)
		return await ask().ConfigureAwait(false);
	}

	/// <summary>
	/// Whether the server said it doesn't have what the work is about. With requests asked as the work's own (<see cref="Own{T}"/>):
	/// one of them was answered 404 or 410 by the server itself (not a page of HTML: a proxy answering for a server that is down), and
	/// none was refused, told to wait, unanswered or held back. With none asked that way: <see cref="NotOnServer"/>, as before.
	/// </summary>
	public bool OwnGone => Volatile.Read(ref _ownAsked) == 0
		? NotOnServer
		: Volatile.Read(ref _ownGone) > 0 && Volatile.Read(ref _ownOther) == 0;

	private void NoteOwn(bool gone)
	{
		if (s_own.Value)
		{
			Interlocked.Increment(ref gone ? ref _ownGone : ref _ownOther);
		}
	}
	// end 1.23.11

	internal void Answered(HttpStatusCode status, string? mediaType)
	{
		if ((int)status is < 200 or > 299 || IsPage(mediaType))
		{
			NoteOwn(status is HttpStatusCode.NotFound or HttpStatusCode.Gone && !IsPage(mediaType)); // 1.23.11
		}

		if (status is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
		{
			Interlocked.Increment(ref _busy); // 1.12 bug hunt (M1); a 503 still counts as the server's own error below
		}

		// (1.23.12: not a page of HTML, a proxy's for a server that is down: a refusal below, as its words were)
		if (status is HttpStatusCode.NotFound or HttpStatusCode.Gone && !IsPage(mediaType))
		{
			Interlocked.Increment(ref _notFound); // 1.9
		}
		else if (status == HttpStatusCode.NetworkAuthenticationRequired)
		{
			// 511: a captive portal (a hotel's or a café's Wi-Fi) wants its own sign-in first: the connection, not the server
			Interlocked.Increment(ref _noAnswers);
		}
		else if ((int)status is >= 500 and <= 599)
		{
			Interlocked.Increment(ref _serverErrors);
		}
		else if ((int)status is >= 200 and <= 299 && IsPage(mediaType))
		{
			// a captive portal or a proxy's sign-in page answering for the server: the connection, not the server
			Interlocked.Increment(ref _noAnswers);
		}
		else if ((int)status is >= 400 and <= 499 && status is not (HttpStatusCode.Unauthorized or HttpStatusCode.ProxyAuthenticationRequired
			or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests))
		{
			Interlocked.Increment(ref _refused); // 1.12 (silo, B8)
		}
	}

	// 1.12 (silo, B8: the review's Minor 5)
	private int _refused;

	/// <summary>
	/// Nixie 1.12: the server answered no (a 4xx: a 404 or 410 too; not a sign-in's 401, a timeout's 408 or a pause's 429), and every request
	/// got an answer with no error of its own: an action's words say it refused, never that it didn't answer.
	/// </summary>
	public bool Refused => (Volatile.Read(ref _refused) > 0 || Volatile.Read(ref _notFound) > 0) && !SawNoAnswer && !SawServerError;
	// end 1.12

	internal void NoAnswer()
	{
		NoteOwn(gone: false); // 1.23.11
		Interlocked.Increment(ref _noAnswers);
	}

	// 1.23.4 (the 1.23.3 review's m3)
	private int _read;

	/// <summary>
	/// Nixie 1.23.4: a request of this work was answered and its answer read (Silo's Home reads note it): the server can be reached, so words
	/// for a read that got no answer beside it are a part's ("Some of Home couldn't be loaded"), never "Can't reach the server".
	/// </summary>
	public bool SawAnswerRead => Volatile.Read(ref _read) > 0;

	internal void AnswerRead() => Interlocked.Increment(ref _read);
	// end 1.23.4

	// 1.11 (silo, S4: the review's Minor 2)
	private int _withheld; // an AnswerWithheld + 1; 0: none

	/// <summary>
	/// Nixie 1.11 (silo): a request this work needed was never sent, and why (the first reason): its words are this PC's
	/// (<see cref="ViewModels.LoadMessages.NotAsked"/>), never "the server didn't answer". Null when every request was sent.
	/// </summary>
	public AnswerWithheld? Withheld => Volatile.Read(ref _withheld) is > 0 and var n ? (AnswerWithheld)(n - 1) : null;

	internal void Withhold(AnswerWithheld why, string? profileName = null)
	{
		NoteOwn(gone: false); // 1.23.11
		if (Interlocked.CompareExchange(ref _withheld, (int)why + 1, 0) == 0 && profileName is not null)
		{
			Volatile.Write(ref _withheldProfile, profileName);
		}
	}

	private string? _withheldProfile;

	/// <summary>Nixie 1.22: the name of the profile whose PIN Silo asked for (<see cref="AnswerWithheld.ProfileLocked"/>), for the page's words; null: none kept.</summary>
	public string? WithheldProfile => Volatile.Read(ref _withheldProfile);
	// end 1.11

	// 1.12 (B6, the review's Minor 4)
	private int _declined;

	/// <summary>
	/// Nixie 1.12: the server declined what was asked on purpose, and how (the first 403 or 409, as its client saw it: Silo's watchlist titles
	/// with requests off on the server, or not for this profile); null when none. Its words are the refusal's, not the connection's.
	/// </summary>
	public int? Declined => Volatile.Read(ref _declined) is > 0 and var n ? n : null;

	internal void Decline(int status) => Interlocked.CompareExchange(ref _declined, status, 0);
	// end 1.12

	// 1.12 bug hunt (M1)
	private int _busy;

	/// <summary>
	/// Nixie 1.12: the server answered that it is busy (a 429, or a 503) and every request got an answer: a Silo action's words say so ("is busy
	/// just now"), never "check this PC's connection". 1.12.2: read on Jellyfin's paths too (<see cref="ItemUserData.RefusedText"/>, the
	/// same words on both servers).
	/// </summary>
	public bool Busy => Volatile.Read(ref _busy) > 0 && !SawNoAnswer;
	// end 1.12 bug hunt

	private static bool IsPage(string? mediaType) => mediaType is not null &&
		(mediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) || mediaType.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Nixie 1.7.5: the handler under every API request that writes its answer into the work's <see cref="AnswerTrace"/>.</summary>
public sealed class AnswerWatch : DelegatingHandler
{
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var trace = AnswerTrace.Current;
		var started = ServerRequestLog.Start(); // devlogs: each request, in a detailed log (0: none)
		HttpResponseMessage response;
		try
		{
			response = await base.SendAsync(request, cancellationToken);
		}
		catch (Exception ex)
		{
			ServerRequestLog.Failed(started, request.Method, request.RequestUri?.ToString(), ex);
			// no answer, or none in time (a page that stops its own load shows no words, so its cancellation counts too)
			trace?.NoAnswer();
			throw;
		}

		ServerRequestLog.Answered(started, request.Method, request.RequestUri?.ToString(), (int)response.StatusCode, response.Content?.Headers.ContentLength);

		RetryAfterHeader.Note(response); // 1.9.1 (silo): the wait a 429 or 503 asks for, which Kiota's retries consume
		await PlaybackRefusal.Look(request, response); // 1.9.1 (silo): a PlaybackInfo the server refuses with its reason named
		await SignInRefusal.Look(request, response); // 1.9.1 (leftovers): a sign-in refused for a temporary password
		trace?.Answered(response.StatusCode, response.Content?.Headers.ContentType?.MediaType);
		return response;
	}
}

/// <summary>Nixie 1.11 (silo, S4): why a request was never sent (<see cref="AnswerTrace.Withheld"/>).</summary>
public enum AnswerWithheld
{
	/// <summary>The server asked Nixie to wait (a 429 or 503's <c>Retry-After</c>) longer than a person waits.</summary>
	Paused,

	/// <summary>No sign-in to the server is in place any more.</summary>
	SignedOut,

	/// <summary>The title has no id Nixie can name to the server (not in its id map on this PC).</summary>
	NotKnown,

	/// <summary>
	/// 1.21.1 (S1): Silo asked for the profile's PIN again (403 <c>profile_verification_required</c>): nothing is read as this profile
	/// until its PIN is entered in Who's watching.
	/// </summary>
	ProfileLocked,
}
