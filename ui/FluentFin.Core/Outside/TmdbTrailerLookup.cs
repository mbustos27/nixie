using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Outside;

/// <summary>1.10: how a trailer lookup on TMDb ended.</summary>
public enum TrailerLookupOutcome
{
	/// <summary>TMDb has a YouTube trailer or teaser for the title (<see cref="TrailerLookupResult.Video"/>).</summary>
	Found,

	/// <summary>TMDb answered, with nothing that fits in the languages looked in (<see cref="TrailerLookupResult.Searched"/>).</summary>
	NoneFound,

	/// <summary>TMDb doesn't have the title (its own 404, status_code 34).</summary>
	NotOnTmdb,

	/// <summary>Not asked: "Look up trailers on TMDb" is off in Settings (or was turned off while TMDb was asked, and is still off).</summary>
	Off,

	/// <summary>Not asked: this copy of Nixie has no TMDb key (a dev build), and the user entered none.</summary>
	NoKey,

	/// <summary>TMDb couldn't be asked or refused (<see cref="TrailerLookupResult.Problem"/> says why, in Nixie's words).</summary>
	Failed,
}

/// <summary>
/// 1.10: a trailer lookup's result: what happened, the video when found, the languages looked in when none was (for honest
/// words: "none in English"), Nixie's words for a failure.
/// </summary>
public sealed record TrailerLookupResult(TrailerLookupOutcome Outcome, TmdbVideo? Video = null, string? Problem = null, IReadOnlyList<string>? Searched = null)
{
	public static TrailerLookupResult Off { get; } = new(TrailerLookupOutcome.Off);

	public static TrailerLookupResult NoKey { get; } = new(TrailerLookupOutcome.NoKey);

	public static TrailerLookupResult NotOnTmdb { get; } = new(TrailerLookupOutcome.NotOnTmdb);

	public static TrailerLookupResult NoneFound(IReadOnlyList<string> searched) => new(TrailerLookupOutcome.NoneFound, Searched: searched);

	public static TrailerLookupResult Found(TmdbVideo video) => new(TrailerLookupOutcome.Found, video);

	public static TrailerLookupResult Failed(string problem) => new(TrailerLookupOutcome.Failed, null, problem);

	/// <summary>"in English", "in German or English", "in German, English or Japanese": the languages looked in, by name.</summary>
	public string SearchedWords
	{
		get
		{
			var names = (Searched ?? ["en"]).Where(x => x != TmdbTrailers.NoLanguage).Distinct().Select(TmdbTrailers.LanguageName).ToList();
			return names.Count <= 1 ? $"in {names.FirstOrDefault() ?? "English"}" : $"in {string.Join(", ", names.Take(names.Count - 1))} or {names[^1]}";
		}
	}

	/// <summary>The log's words for it (never the video's id): "found a Trailer (official, en)", "none found in English", "failed".</summary>
	public string Describe() => Outcome switch
	{
		TrailerLookupOutcome.Found when Video is { } v => $"found a {v.Type} ({(v.Official ? "official" : "not marked official")}, {(v.Language.Length > 0 ? v.Language : "no language")})",
		TrailerLookupOutcome.NoneFound => "none found " + SearchedWords,
		TrailerLookupOutcome.NotOnTmdb => "TMDb doesn't have the title",
		TrailerLookupOutcome.Off => "off",
		TrailerLookupOutcome.NoKey => "no TMDb key",
		_ => "failed: " + Problem,
	};
}

/// <summary>
/// 1.10 trailer (B11, the owner's decision of 2026-11-29): Nixie's own trailer lookup on TMDb, for a film or show the server
/// gives no trailer for. Privacy, decided: TMDb is asked only when the user presses Trailer: nothing on a page draw, no
/// prefetch. A press sends the title's TMDb id, its kind and the languages looked for (<see cref="TmdbTrailers"/>: one request,
/// a second only for the title's original language), with Nixie's TMDb key (the user's own token only when this copy has no
/// key or TMDb refused it) only as <c>Authorization: Bearer</c>, never in an address and never in a log. It goes through the
/// outside layer's rules (<see cref="OutsideSource"/>: Nixie's User-Agent, a timeout, one request at a time, a pause on 429
/// that honours Retry-After, the harness's fake in a harness run) on a source of its own, with a press's shorter timeout and
/// a 30-second pause after a run of failures (never the lists' 15 minutes).
/// <para>
/// Each title's answer is kept in memory for <see cref="KeepFor"/> (never on disk): a second press plays at once and asks
/// nothing. A failure isn't kept. Turning the switch off (<see cref="SetOn"/>) forgets every answer and stops a request on
/// its way: its answer is neither kept nor shown.
/// </para>
/// </summary>
public sealed class TmdbTrailerLookup
{
	/// <summary>TMDb's API as TMDb trending asks it, with a press's timeout: the user is waiting.</summary>
	public static OutsideSourceInfo Info { get; } = OutsideSources.TmdbTrending with { Timeout = TimeSpan.FromSeconds(10) };

	/// <summary>How long a title's answer is kept (in memory, while Nixie runs).</summary>
	public static TimeSpan KeepFor { get; } = TimeSpan.FromHours(24);

	/// <summary>The pause after a run of failed presses: short, as a person asked each (the lists pause 15 minutes).</summary>
	public static TimeSpan ErrorPause { get; } = TimeSpan.FromSeconds(30);

	/// <summary>The most answers kept; past it the oldest goes.</summary>
	public const int MostKept = 500;

	private readonly OutsideSource _source;
	private readonly ILocalSettingsService _settings;
	private readonly TmdbToken? _token;
	private readonly string? _appToken;
	private readonly Func<TmdbLanguage> _language;
	private readonly Func<DateTimeOffset> _clock;
	private readonly object _lock = new();
	private readonly Dictionary<string, (TrailerLookupResult Result, DateTimeOffset At)> _kept = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Task<TrailerLookupResult>> _asking = new(StringComparer.Ordinal);
	private CancellationTokenSource _off = new();
	private int _generation;
	private volatile bool _appTokenRefused;

	/// <param name="source">The source the requests go through (<see cref="Create"/>'s, a test's).</param>
	/// <param name="appToken">Nixie's own TMDb token, built into a release (<see cref="TmdbAppToken"/>): sent first.</param>
	/// <param name="language">The app's language (<see cref="TmdbTrailers.Language"/>), read at each press.</param>
	public TmdbTrailerLookup(OutsideSource source, ILocalSettingsService settings, TmdbToken? token, string? appToken, Func<TmdbLanguage>? language = null,
		Func<DateTimeOffset>? clock = null)
	{
		_source = source;
		_settings = settings;
		_token = token;
		_appToken = string.IsNullOrWhiteSpace(appToken) || TmdbLists.TokenProblem(appToken) is not null ? null : appToken.Trim();
		_language = language ?? (() => TmdbTrailers.Language(CultureInfo.CurrentUICulture));
		_clock = clock ?? (() => DateTimeOffset.UtcNow);
	}

	/// <summary>The source the app's lookup asks through: its own, on the run's routing, TMDb's own 404 an answer, a 30 s pause.</summary>
	public static OutsideSource CreateSource(HttpClient http, OutsideRouting routing, string version, Func<DateTimeOffset>? clock = null, OutsideSourceInfo? info = null) =>
		new(info ?? Info, http, routing, version, clock) { IsAnswer = TmdbTrailers.SaysNotFound, ErrorPause = ErrorPause };

	/// <summary>The app's lookup: a source of its own on the run's routing (the harness's fake in a harness run).</summary>
	public static TmdbTrailerLookup Create(OutsideRouting routing, string version, ILocalSettingsService settings, TmdbToken? token, string? appToken, Func<TmdbLanguage>? language = null) =>
		new(CreateSource(OutsideHub.CreateHttpClient(), routing, version), settings, token, appToken, language);

	/// <summary>The source the requests go through (tests: its pause, its last answer).</summary>
	public OutsideSource Source => _source;

	/// <summary>Whether "Look up trailers on TMDb" is on (Settings &gt; Playback; on by default).</summary>
	public bool IsOn => _settings.ReadSetting(SettingKeys.LookUpTmdbTrailers);

	/// <summary>
	/// Whether a press would ask TMDb at all: the switch on, and a key to send (Nixie's, unless refused this run, or a token the
	/// user kept). Reads only local settings (no decrypting): the Trailer button shows for a TMDb-only title only then.
	/// </summary>
	public bool Offered => IsOn && ((_appToken is not null && !_appTokenRefused) || _token?.IsKept == true);

	/// <summary>Turns the lookup on or off; off forgets every answer kept and stops a request on its way.</summary>
	public void SetOn(bool on)
	{
		if (IsOn == on)
		{
			return;
		}

		_settings.SaveSetting(SettingKeys.LookUpTmdbTrailers, on);
		if (!on)
		{
			Forget();
		}

		Note($"[trailer] Look up trailers on TMDb turned {(on ? "on" : "off")}");
		Changed?.Invoke();
	}

	/// <summary>Whether this build carries Nixie's own TMDb token (a release does; a dev build may not).</summary>
	public bool HasAppToken => _appToken is not null;

	/// <summary>Whether the user entered their own TMDb token (Settings, under Trending from TMDb): sent only when Nixie's can't be.</summary>
	public bool HasUserToken => _token?.HasToken == true;

	/// <summary>TMDb refused Nixie's own key (401 or 403) this run: it isn't sent again until Nixie starts again.</summary>
	public bool AppTokenRefused => _appTokenRefused;

	/// <summary>The switch changed.</summary>
	public event Action? Changed;

	/// <summary>
	/// The log's lines ("[trailer] …"): never a TMDb id, a video id, a key or a token. The source's own lines (which name the
	/// request's path, so the id) are never passed on.
	/// </summary>
	public event Action<string>? Noted;

	// the token a request carries: Nixie's own first (unless TMDb refused it this run), else the user's; only ever in the header
	private (string Token, bool App)? TokenToSend() =>
		_appToken is { } app && !_appTokenRefused ? (app, true) : _token?.Read() is { } user ? (user, false) : null;

	/// <summary>
	/// Looks up <paramref name="title"/>'s trailer: <see cref="TrailerLookupOutcome.Off"/> or <see cref="TrailerLookupOutcome.NoKey"/>
	/// without a request; an answer kept from earlier at once (a completed task); else TMDb is asked (a second press for the same
	/// title while it is on its way gets the same one). Never throws for TMDb's or the network's failures.
	/// </summary>
	public Task<TrailerLookupResult> FindAsync(TmdbTitle title, CancellationToken cancellation = default)
	{
		if (!IsOn)
		{
			Note($"[trailer] TMDb not asked for a {title.Noun}'s trailer: Look up trailers on TMDb is off");
			return Task.FromResult(TrailerLookupResult.Off);
		}

		if (TokenToSend() is null)
		{
			Note($"[trailer] TMDb not asked for a {title.Noun}'s trailer: no TMDb key{(_appTokenRefused ? " (TMDb refused Nixie's this run)" : "")}");
			return Task.FromResult(TrailerLookupResult.NoKey);
		}

		var language = _language();
		var key = title.Path + "/" + language;
		TaskCompletionSource<TrailerLookupResult> pending;
		int generation;
		CancellationToken off;
		lock (_lock)
		{
			if (_kept.TryGetValue(key, out var kept))
			{
				if (_clock() - kept.At < KeepFor)
				{
					Note($"[trailer] TMDb's answer for this {title.Noun} kept from earlier: {kept.Result.Describe()}");
					return Task.FromResult(kept.Result);
				}

				_kept.Remove(key);
			}

			if (_asking.TryGetValue(key, out var asking))
			{
				Note($"[trailer] TMDb is already being asked about this {title.Noun}");
				return asking;
			}

			pending = new TaskCompletionSource<TrailerLookupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
			_asking[key] = pending.Task;
			generation = _generation;
			off = _off.Token;
		}

		_ = RunAsync(pending, title, language, key, generation, off, cancellation);
		return pending.Task;
	}

	private async Task RunAsync(TaskCompletionSource<TrailerLookupResult> pending, TmdbTitle title, TmdbLanguage language, string key, int generation,
		CancellationToken off, CancellationToken cancellation)
	{
		TrailerLookupResult result;
		try
		{
			result = await AskAsync(title, language, off, cancellation).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			// nothing of TMDb's or the network's gets here (the source answers them); anything else is said plainly
			Note($"[trailer] the TMDb lookup failed: {ex.GetType().Name}");
			result = TrailerLookupResult.Failed(Words.Failed);
		}

		lock (_lock)
		{
			_asking.Remove(key);
			if (generation != _generation)
			{
				// turned off while TMDb was asked: its answer is neither kept nor shown. Still off: it says so; turned on again
				// meanwhile: it says what happened (never that the switch is off)
				result = IsOn ? TrailerLookupResult.Failed(Words.Stopped) : TrailerLookupResult.Off;
			}
			else if (result.Outcome is TrailerLookupOutcome.Found or TrailerLookupOutcome.NoneFound or TrailerLookupOutcome.NotOnTmdb)
			{
				if (_kept.Count >= MostKept)
				{
					_kept.Remove(_kept.MinBy(x => x.Value.At).Key);
				}

				_kept[key] = (result, _clock());
			}
		}

		pending.TrySetResult(result);
	}

	private async Task<TrailerLookupResult> AskAsync(TmdbTitle title, TmdbLanguage language, CancellationToken off, CancellationToken cancellation)
	{
		var clock = Stopwatch.StartNew();
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(off, cancellation);
		var first = await GetAsync(new Uri(TmdbLists.ApiBase + TmdbTrailers.DetailsPathAndQuery(title, language)), title, linked.Token, off).ConfigureAwait(false);
		var result = first.Result;
		string? original = null;
		if (result is null && first.Videos is { } videos)
		{
			result = Pick(videos, language, out original);
			if (result is null && original is { } other)
			{
				// nothing in the app's language or English: the title's original language, a second request
				var second = await GetAsync(new Uri(TmdbLists.ApiBase + TmdbTrailers.VideosPathAndQuery(title, other)), title, linked.Token, off).ConfigureAwait(false);
				result = second.Result ?? (second.Videos is { } more && TmdbTrailers.PickIn(more.Videos, other) is { } video ? TrailerLookupResult.Found(video) : null);
			}

			// last, a video with no language; else none, in the languages looked in
			result ??= TmdbTrailers.PickNoLanguage(videos) is { } bare
				? TrailerLookupResult.Found(bare)
				: TrailerLookupResult.NoneFound([.. TmdbTrailers.FirstLanguages(language).Where(x => x != TmdbTrailers.NoLanguage), .. original is null ? Array.Empty<string>() : [original]]);
		}

		result ??= TrailerLookupResult.Failed(Words.Failed);
		Note($"[trailer] TMDb asked for a {title.Noun}'s trailer ({language}): {clock.ElapsedMilliseconds} ms, {result.Describe()}");
		return result;
	}

	// the first answer's pick (the app's language, then English), and the original language worth a second request
	private static TrailerLookupResult? Pick(TmdbVideos first, TmdbLanguage language, out string? original)
	{
		original = TmdbTrailers.OriginalToAsk(first, language);
		if (TmdbTrailers.PickFirst(first, language) is { } video)
		{
			original = null;
			return TrailerLookupResult.Found(video);
		}

		return null;
	}

	/// <summary>One request: its videos, or the result it ends the press with (a refusal, TMDb not having the title, a stop).</summary>
	private async Task<(TrailerLookupResult? Result, TmdbVideos? Videos)> GetAsync(Uri url, TmdbTitle title, CancellationToken cancellation, CancellationToken off)
	{
		for (var attempt = 0; ; attempt++)
		{
			if (TokenToSend() is not { } token)
			{
				return (TrailerLookupResult.Failed(Words.AppKeyRefused), null);
			}

			OutsideResult answer;
			try
			{
				answer = await _source.GetAsync(url, TmdbLists.Headers(token.Token).ToDictionary(h => h.Key, h => h.Value), cancellation).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				Note($"[trailer] TMDb's lookup for a {title.Noun} stopped{(off.IsCancellationRequested ? ": Look up trailers on TMDb was turned off" : "")}");
				return (off.IsCancellationRequested ? TrailerLookupResult.Off : TrailerLookupResult.Failed(Words.Failed), null);
			}

			Note($"[trailer] TMDb answered a {title.Noun}'s request: {answer.Outcome}{(answer.Status is { } s ? " " + s.ToString(CultureInfo.InvariantCulture) : "")}");
			if (answer.Ok)
			{
				try
				{
					return (null, TmdbTrailers.Read(answer.Text));
				}
				catch (ListUnreadable)
				{
					_source.Unreadable(url, answer);
					return (TrailerLookupResult.Failed(Words.Unreadable), null);
				}
			}

			if (TmdbTrailers.SaysNotFound(answer))
			{
				return (TrailerLookupResult.NotOnTmdb, null);
			}

			if (answer.Outcome == OutsideOutcome.Refused && answer.Status is 401 or 403)
			{
				if (!token.App)
				{
					return (TrailerLookupResult.Failed(Words.UserTokenRefused), null);
				}

				// Nixie's own key refused (revoked): not sent again this run (no retry loop); the user's own token, if they kept
				// one, once in its place
				_appTokenRefused = true;
				if (attempt == 0 && _token?.HasToken == true)
				{
					Note("[trailer] TMDb refused Nixie's key: asked again with the user's own token");
					continue;
				}

				return (TrailerLookupResult.Failed(Words.AppKeyRefused), null);
			}

			return (TrailerLookupResult.Failed(Words.For(answer, _clock())), null);
		}
	}

	/// <summary>Forgets every answer kept and stops a request on its way (the switch turned off).</summary>
	public void Forget()
	{
		lock (_lock)
		{
			_generation++;
			_kept.Clear();
			var off = _off;
			_off = new CancellationTokenSource();
			off.Cancel();
		}
	}

	/// <summary>How many answers are kept (tests).</summary>
	internal int KeptCount
	{
		get
		{
			lock (_lock)
			{
				return _kept.Count;
			}
		}
	}

	private void Note(string line) => Noted?.Invoke(line);

	/// <summary>Nixie's own words for a lookup that failed: what it couldn't do, and what the user can do on this PC.</summary>
	public static class Words
	{
		public const string Failed = "Nixie couldn't reach TMDb. Check this PC's internet connection, then try again.";

		public const string Unreadable = "TMDb sent an answer Nixie couldn't read. Try again later.";

		public const string AppKeyRefused = "TMDb refused Nixie's key. You can enter your own TMDb token in Settings, under Trending from TMDb.";

		public const string UserTokenRefused = "TMDb didn't accept your TMDb token. Check it in Settings, under Trending from TMDb.";

		/// <summary>The switch went off and on again while TMDb was asked: the press's answer was dropped.</summary>
		public const string Stopped = "Nixie stopped asking TMDb when Look up trailers on TMDb was turned off. Press Trailer again.";

		public static string TimedOut => $"TMDb didn't answer within {Info.Timeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} seconds. Try again in a moment.";

		/// <summary>The words for an answer that wasn't videos, TMDb's own 404, a 401 or a 403.</summary>
		public static string For(OutsideResult answer, DateTimeOffset now) => answer.Outcome switch
		{
			OutsideOutcome.TimedOut => TimedOut,
			OutsideOutcome.RateLimited => $"TMDb asked Nixie to slow down. Try again {When(answer.PausedUntil, now)}.",
			OutsideOutcome.Paused => $"Nixie is waiting before it asks TMDb again. Try again {When(answer.PausedUntil, now)}.",
			OutsideOutcome.Blocked => answer.Message ?? Failed,
			OutsideOutcome.Refused when answer.Status is >= 500 => "TMDb is having trouble right now. Try again later.",
			OutsideOutcome.Refused when answer.Status is { } status => $"TMDb couldn't give its trailers (error {status.ToString(CultureInfo.InvariantCulture)}). Try again later.",
			_ => Failed,
		};

		/// <summary>"in a few seconds", "in a minute", "in 5 minutes", "in about an hour", "in about 3 hours", "later".</summary>
		public static string When(DateTimeOffset? until, DateTimeOffset now)
		{
			if (until is not { } at)
			{
				return "later";
			}

			var wait = at - now;
			return wait <= TimeSpan.FromSeconds(45) ? "in a few seconds"
				: wait <= TimeSpan.FromMinutes(1) ? "in a minute"
				: wait < TimeSpan.FromHours(1) ? $"in {Math.Ceiling(wait.TotalMinutes).ToString("0", CultureInfo.InvariantCulture)} minutes"
				: wait < TimeSpan.FromHours(2) ? "in about an hour"
				: $"in about {Math.Round(wait.TotalHours).ToString("0", CultureInfo.InvariantCulture)} hours";
		}
	}
}

/// <summary>
/// 1.10 trailer (B11): Settings &gt; Playback, "Look up trailers on TMDb": its switch (the toggle's Narrator name too), a
/// one-line description and its "What is sent" card, as "Look up intros online" has.
/// </summary>
public sealed partial class TrailerLookupSettingsViewModel(TmdbTrailerLookup lookup) : ObservableObject
{
	/// <summary>The card's header and the toggle's Narrator name.</summary>
	public const string Name = "Look up trailers on TMDb";

	/// <summary>The "What is sent" card's Narrator name.</summary>
	public const string WhatIsSentName = "What is sent to TMDb for trailers";

	public string Header => Name;

	/// <summary>
	/// The one-line description: what it does and when; "On by default." only while it is on; a build without Nixie's key says
	/// how to use it anyway.
	/// </summary>
	public string Description =>
		"When the server gives no trailer for a film or show, Nixie asks TMDb for one when you press Trailer."
		+ (lookup.HasAppToken || lookup.HasUserToken
			? lookup.IsOn ? " On by default." : ""
			: " This copy of Nixie has no TMDb key of its own: enter your own TMDb token under Trending from TMDb to use it.");

	/// <summary>The "What is sent" card: what leaves the PC, when, and what never does.</summary>
	public string WhatIsSent =>
		"Sent, only when you press Trailer on a film or show the server gives no trailer for: the title's TMDb ID, whether it's a film or a show, "
		+ "and the languages Nixie looks for (Windows' display language, English, the title's original language), with Nixie's name and version "
		+ "and Nixie's TMDb key (your own token only if this copy of Nixie has no key or TMDb refused it), only in the request's Authorization "
		+ "header. Not sent: the server you use, your account, or anything else from your libraries. Nixie keeps TMDb's answer in memory for up to "
		+ "a day and forgets it when it closes. The trailer then plays from YouTube, as the server's own do.";

	public OutsideLink Link { get; } = new("TMDb", OutsideCredits.TmdbUri);

	/// <summary>The link's Narrator name.</summary>
	public string LinkName => "TMDb, opens in your browser";

	public bool IsOn
	{
		get => lookup.IsOn;
		set
		{
			if (value != lookup.IsOn)
			{
				lookup.SetOn(value);
				OnPropertyChanged();
				OnPropertyChanged(nameof(Description));
			}
		}
	}
}
