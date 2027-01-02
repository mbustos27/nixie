using System.Text.Json;

namespace FluentFin.Core.Services;

/// <summary>How a Silo play session ended (<see cref="SiloPlaySession.Ended"/>).</summary>
public enum SiloPlayEnd
{
	/// <summary>It goes on.</summary>
	None,

	/// <summary>Nixie stopped it (the stop's DELETE).</summary>
	Stopped,

	/// <summary>Silo ended it (a <c>404</c>: 45 s with no report, or a server restart). A viewer still watching gets a new start from where they were.</summary>
	Expired,

	/// <summary>An administrator ended it (<c>410 playback_session_ended</c>): leave playback; never start it again by itself.</summary>
	AdminEnded,

	/// <summary>It stayed paused too long (<c>410 playback_session_paused_timeout</c>, 30 min): leave playback; Play starts it again from the saved spot.</summary>
	PausedTimeout,

	/// <summary>Silo's installation changed (<c>409 installation_changed</c>): a new start, with capabilities read again.</summary>
	InstallationChanged,
}

/// <summary>
/// Nixie 1.11 (silo, S5): one play session on Silo (protocol v3): its ids, its current plan and the file's track map, the progress
/// <see cref="Sequence"/>, the one <see cref="StopId"/> every retry of its stop carries, the replan history (the loop guard), and where the
/// viewer was. Made by <see cref="SiloPlays"/>; never says a URL's signed reference or a token (<see cref="ToString"/>).
/// </summary>
public sealed class SiloPlaySession
{
	private readonly Lock _lock = new();
	private readonly List<string> _attempted = [];
	private long _sequence;

	internal SiloPlaySession(Guid itemId, string contentId, string attemptId, string installationId, SiloPlayer player, SiloClientOffer offer, long? bandwidthCapKbps,
		bool fixedFile, string sessionId, SiloPlaybackPlan plan, SiloTrackMap tracks, JsonElement watch, string quality)
	{
		ItemId = itemId;
		ContentId = contentId;
		AttemptId = attemptId;
		InstallationId = installationId;
		Player = player;
		Offer = offer;
		BandwidthCapKbps = bandwidthCapKbps;
		FixedFile = fixedFile;
		SessionId = sessionId;
		Watch = watch.Clone();
		Quality = quality;
		Load(plan, tracks);
	}

	public Guid ItemId { get; }

	/// <summary>The item's native id (<c>movie-tmdb-603</c>).</summary>
	public string ContentId { get; }

	/// <summary>The play attempt's id (<c>playback_attempt_id</c>): one per play the viewer started; replans keep it.</summary>
	public string AttemptId { get; }

	public string InstallationId { get; }

	public SiloPlayer Player { get; }

	/// <summary>Silo's session id: the play's <c>PlaySessionId</c>.</summary>
	public string SessionId { get; }

	/// <summary>The stop's id, made once (a canonical UUID): every retry of this session's stop sends it.</summary>
	public string StopId { get; } = Guid.NewGuid().ToString("D");

	/// <summary>What the player said it can do (replans send it again unchanged).</summary>
	internal SiloClientOffer Offer { get; set; }

	internal long? BandwidthCapKbps { get; set; }

	/// <summary>The viewer picked the version (<c>allow_alternate_versions: false</c> at the start).</summary>
	public bool FixedFile { get; }

	/// <summary>The item's <c>watch/{id}</c> answer (its files and their tracks), for a plan that moves to another version.</summary>
	internal JsonElement Watch { get; }

	/// <summary>The current plan (each replan's replaces it).</summary>
	public SiloPlaybackPlan Plan { get; private set; } = null!;

	/// <summary>The current plan's file's tracks.</summary>
	public SiloTrackMap Tracks { get; private set; } = null!;

	/// <summary>This client's id for the current plan's attempt (<c>plan_attempt_id</c>), made when the plan was loaded.</summary>
	public string PlanAttemptId { get; private set; } = "";

	/// <summary>The session's quality preference: <c>auto</c>, or a rung's label.</summary>
	public string Quality { get; internal set; }

	/// <summary>The tracks the current plan plays.</summary>
	public SiloSelectedTracks Selected { get; private set; } = new();

	/// <summary>Failure replans made so far (<c>attempt_count</c>, at most 8).</summary>
	internal int Failures { get; set; }

	/// <summary>How this session ended; <see cref="SiloPlayEnd.None"/> while it goes on.</summary>
	public SiloPlayEnd Ended { get; private set; }

	/// <summary>The last position the player gave (the item's, in seconds), and whether it was paused then.</summary>
	public double? LastPosition { get; private set; }

	public bool LastPaused { get; private set; }

	/// <summary>When the last position was given (the heartbeat moves a playing one on from it).</summary>
	internal DateTimeOffset LastReportAt { get; private set; }

	/// <summary>The last sample Silo took.</summary>
	public SiloAcceptedSample? Accepted { get; private set; }

	/// <summary>The stop in progress (a second stop waits for it rather than sending its own).</summary>
	internal Task<SiloPlaybackMutation?>? StopTask { get; set; }

	internal CancellationTokenSource Alive { get; } = new();

	private int _heartbeat;

	/// <summary>True the first time only: a session has one heartbeat.</summary>
	internal bool TryBeginHeartbeat() => Interlocked.Exchange(ref _heartbeat, 1) == 0;

	private int _announced;

	/// <summary>1.11 (S10): true the first time only: a session's end is told once (<see cref="ISiloPlayback.Stopped"/>).</summary>
	internal bool TryAnnounceEnd() => Interlocked.Exchange(ref _announced, 1) == 0;

	/// <summary>The last sequence used.</summary>
	public long Sequence => Interlocked.Read(ref _sequence);

	/// <summary>The next sequence (one more than the last; never reused).</summary>
	internal long NextSequence() => Interlocked.Increment(ref _sequence);

	/// <summary>Silo took a later sample than this session's last (a <c>stale_sample</c>): the next goes above it.</summary>
	internal void SequenceAtLeast(long taken)
	{
		long seen;
		while ((seen = Interlocked.Read(ref _sequence)) < taken && Interlocked.CompareExchange(ref _sequence, taken, seen) != seen)
		{
		}
	}

	internal void Load(SiloPlaybackPlan plan, SiloTrackMap tracks)
	{
		lock (_lock)
		{
			Plan = plan;
			Tracks = tracks;
			PlanAttemptId = "nixie-pa-" + Guid.NewGuid().ToString("N");
			Selected = plan.SelectedTracks ?? new SiloSelectedTracks();
			Credentials = null; // a new plan's stream carries its own
			_refreshedFor = null;
			RestreamFor = null; // 1.11.1: a new plan's link is its own
		}
	}

	/// <summary>
	/// 1.11.1: when (this PC's clock) the current plan was loaded (<see cref="SiloPlays"/> notes it at the start and every replan); null
	/// before. A link is never made new in its plan's first half (<see cref="CredentialsDue"/>).
	/// </summary>
	internal DateTimeOffset? PlanSince { get; private set; }

	internal void LoadedAt(DateTimeOffset at)
	{
		lock (_lock)
		{
			PlanSince = at;
		}
	}

	/// <summary>
	/// 1.11.1: the expiry of the plan's link a restart at the spot was asked for (<c>header_refresh: "none"</c>: only a new plan has a new
	/// link; <see cref="SiloPlays.StreamRefreshed"/>); null when none is owed. The replan that answers it checks the new plan's link runs out
	/// later than this, else a new session takes over.
	/// </summary>
	internal DateTimeOffset? RestreamFor { get; private set; }

	internal void OweRestream(DateTimeOffset? expires)
	{
		lock (_lock)
		{
			RestreamFor = expires;
		}
	}

	/// <summary>
	/// 1.11.1 (the review's Minor 5): a restart for a link that runs out gave this session a link that runs out no later than the old one (a new
	/// session's too): no more restarts for it, so none repeats; the play stops when its link runs out.
	/// </summary>
	internal bool RestreamGivenUp { get; private set; }

	internal void GiveUpRestream()
	{
		lock (_lock)
		{
			RestreamGivenUp = true;
		}
	}

	/// <summary>The current plan failed: its key joins the ones not to be planned again (16 at most, the newest kept).</summary>
	internal IReadOnlyList<string> Attempted(bool addCurrent)
	{
		lock (_lock)
		{
			if (addCurrent && Plan.PlanAttemptKey.Length > 0 && !_attempted.Contains(Plan.PlanAttemptKey, StringComparer.Ordinal))
			{
				_attempted.Add(Plan.PlanAttemptKey);
				if (_attempted.Count > 16)
				{
					_attempted.RemoveAt(0);
				}
			}

			return [.. _attempted];
		}
	}

	/// <summary>1.25.3: how long it was watched, and the places it gave Silo (<see cref="SiloShortPlay"/>).</summary>
	internal SiloWatched Watched { get; } = new();

	/// <summary>1.25.3: when the viewer's play began: a session started again after Silo ended the one before keeps that one's.</summary>
	internal DateTimeOffset Began { get; set; }

	/// <summary>1.25.3: stopped only to go on in a new session at the same spot: the play hasn't ended, so its place isn't asked about.</summary>
	internal bool MovesOn { get; set; }

	/// <summary>1.25.3: when the player was last heard of at the first stop: a stop sent again later is no later end.</summary>
	internal DateTimeOffset? PlayEnded { get; set; }

	internal void Report(double position, bool paused, DateTimeOffset at)
	{
		lock (_lock)
		{
			if (LastPosition is { } from && !LastPaused)
			{
				Watched.Played(from, Math.Max(0, position), at - LastReportAt);
			}

			LastPosition = Math.Max(0, position);
			LastPaused = paused;
			LastReportAt = at;
		}
	}

	internal void Took(SiloAcceptedSample? accepted)
	{
		if (accepted is not null)
		{
			Accepted = accepted;
			SequenceAtLeast(accepted.Sequence);
		}
	}

	internal void End(SiloPlayEnd how)
	{
		lock (_lock)
		{
			if (Ended == SiloPlayEnd.None)
			{
				Ended = how;
			}
		}

		if (how != SiloPlayEnd.None)
		{
			try
			{
				Alive.Cancel();
			}
			catch (ObjectDisposedException)
			{
			}
		}
	}

	/// <summary>
	/// Whether a seek to <paramref name="sourceSeconds"/> must go through Silo (a <c>seek_reanchor</c> replan) rather than the player: the plan
	/// can't seek anywhere, and the spot is outside its window (an open-ended window takes every seek back to Silo, v3 §5).
	/// </summary>
	public bool NeedsReanchor(double sourceSeconds)
	{
		var t = Plan.Timeline;
		if (t.CanSeekAnywhere)
		{
			return false;
		}

		return t.SeekWindowEndSeconds is not { } end || sourceSeconds < (t.SeekWindowStartSeconds ?? 0) || sourceSeconds > end;
	}

	/// <summary>How long before the stream's credentials expire they are made fresh.</summary>
	public static readonly TimeSpan CredentialsAhead = TimeSpan.FromSeconds(90);

	/// <summary>The stream's credentials made fresh since the plan (<c>header_refresh: "session"</c>); null for the plan's own.</summary>
	public SiloStreamCredentials? Credentials { get; private set; }

	private DateTimeOffset? _refreshedFor;

	/// <summary>When the stream's credentials run out: the fresh ones', else the plan's (<c>expires_at</c>); null when Silo didn't say.</summary>
	public DateTimeOffset? CredentialsExpire => Credentials?.ExpiresAt ?? Plan.ExpiresAt;

	/// <summary>
	/// Whether the stream's credentials are due a refresh at <paramref name="now"/>: 90 s before they run out, but (1.11.1) never in the first
	/// half of the plan's time (since <see cref="PlanSince"/>), so a link that lives only minutes isn't made new over and over.
	/// </summary>
	public bool CredentialsDue(DateTimeOffset now)
	{
		if (CredentialsExpire is not { } expires)
		{
			return false;
		}

		var due = expires - CredentialsAhead;
		if (PlanSince is { } since && expires > since && since + (expires - since) / 2 is var half && half > due)
		{
			due = half;
		}

		return now >= due;
	}

	/// <summary>True once per expiry: a refresh of credentials that run out at that moment begins (never two for one expiry).</summary>
	internal bool TryBeginRefresh(DateTimeOffset now)
	{
		lock (_lock)
		{
			if (!CredentialsDue(now) || _refreshedFor == CredentialsExpire || RestreamGivenUp)
			{
				return false;
			}

			_refreshedFor = CredentialsExpire;
			return true;
		}
	}

	internal void Refreshed(SiloStreamCredentials credentials)
	{
		lock (_lock)
		{
			Credentials = credentials;
		}
	}

	/// <summary>Never a URL, a header's value or a token.</summary>
	public override string ToString() => $"SiloPlaySession {{ {Plan.Delivery}, sequence {Sequence}, ended {Ended} }}";
}
