using FluentFin.Core.Contracts.Services;
using Microsoft.Kiota.Abstractions;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.26: an episode and what it is at, as Start over reads it and its Undo puts it back.</summary>
/// <param name="PlayCount">And <paramref name="LastPlayed"/>: put back where the server takes them (<see cref="IStartOverSession.BringsDatesBack"/>).</param>
public sealed record EpisodeWatch(Guid Id, int? SeasonNumber, bool Played, long PositionTicks, int? PlayCount = null, DateTimeOffset? LastPlayed = null, bool? Favorite = null)
{
	/// <summary>Watched, or stopped part way.</summary>
	public bool Started => Played || PositionTicks > 0;

	/// <summary>The same mark and resume point; a mark put back can have another date and count.</summary>
	public bool IsAt(EpisodeWatch other) => Played == other.Played && SamePosition(other);

	/// <summary>Within a second: a server keeps less of it than it was sent.</summary>
	public bool SamePosition(EpisodeWatch other) =>
		PositionTicks > 0 == other.PositionTicks > 0 && Math.Abs(PositionTicks - other.PositionTicks) < TimeSpan.TicksPerSecond;
}

/// <summary>
/// Nixie 1.26: a server whose shows and seasons can start over (<see cref="StartOver"/>). Not part of <see cref="IJellyfinClient"/>: only the
/// two clients have it, each with its own requests.
/// </summary>
public interface IStartOverServer
{
	/// <summary>The server as the user signed in now and no other; null when nobody is.</summary>
	IStartOverSession? OpenStartOver();
}

/// <summary>
/// The requests of one Start over and its Undo, for one person: once somebody else is signed in every call throws
/// <see cref="OtherSignInException"/> and sends nothing. A request the server refuses or doesn't answer throws (<see cref="StartOverFailure"/>).
/// </summary>
public interface IStartOverSession
{
	/// <summary>The client it is of.</summary>
	IStartOverServer Server { get; }

	/// <summary>An episode put back has its play date and count again. Silo takes neither.</summary>
	bool BringsDatesBack { get; }

	/// <summary>Whether the one it is for is still signed in.</summary>
	bool IsOpen { get; }

	/// <summary>Every episode of the show or season, in order; a list that can't be read to its end throws (what isn't known would be lost).</summary>
	Task<IReadOnlyList<EpisodeWatch>> EpisodesAsync(Guid item);

	/// <summary>The show or season, all of it, unwatched: one request.</summary>
	Task UnmarkAsync(Guid item);

	Task ClearPositionAsync(Guid episode);

	/// <summary>The episodes back as <paramref name="back"/> has them; <paramref name="now"/>: what they are at.</summary>
	Task RestoreAsync(IReadOnlyList<EpisodeWatch> back, IReadOnlyDictionary<Guid, EpisodeWatch> now);

	/// <summary>
	/// Silo: what Next up has for the show from here on (<see cref="UpNextHold"/>: its first of <paramref name="episodes"/>). What it had is given
	/// back, for <see cref="EndHoldAsync"/>; null: nothing was noted.
	/// </summary>
	Task<UpNextBefore?> HoldAsync(Guid show, IReadOnlyList<EpisodeWatch> episodes) => Task.FromResult<UpNextBefore?>(null);

	/// <summary>The reset wasn't made, or is undone: Next up has what it had before.</summary>
	Task EndHoldAsync(UpNextBefore before, bool undone) => Task.CompletedTask;
}

/// <summary>Somebody else is signed in now, or nobody: what this was for isn't theirs, and nothing was sent.</summary>
public sealed class OtherSignInException() : InvalidOperationException("The sign-in this is for is over");

/// <summary>Nixie 1.26: what a request that failed says, for Start over and its Undo (Nixie TV's UnclearFailure.kt).</summary>
internal static class StartOverFailure
{
	/// <summary>The longest pause a busy server asks for that is waited out.</summary>
	internal static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(15);

	private static readonly TimeSpan Busy = TimeSpan.FromSeconds(5);
	private static readonly TimeSpan Lost = TimeSpan.FromSeconds(1);

	private static int StatusOf(Exception error) => error switch
	{
		SiloException silo => silo.Status,
		ApiException api => api.ResponseStatusCode,
		HttpRequestException { StatusCode: { } code } => (int)code,
		_ => 0,
	};

	/// <summary>
	/// The server's clear no, or a request never sent. Anything else (a lost answer, a time out, the server's own error) leaves it open whether it
	/// was done.
	/// </summary>
	internal static bool IsRefusal(Exception error) =>
		error is OtherSignInException or SiloException { Code: "no_session" or "not_named" or "paused" } || StatusOf(error) is >= 400 and < 500 and not 408;

	/// <summary>The sign-in is over: nothing more is taken until the next.</summary>
	internal static bool IsSignedOut(Exception error) => error is OtherSignInException or SiloException { Code: "no_session" } || StatusOf(error) == 401;

	/// <summary>The server is too busy and didn't take it (429).</summary>
	internal static bool IsBusy(Exception error) => StatusOf(error) == 429;

	/// <summary>How long to wait before asking again; null: that won't help, or is longer than <see cref="LongestPause"/>.</summary>
	internal static TimeSpan? PauseFor(Exception error)
	{
		TimeSpan? pause = error switch
		{
			SiloException { Failure: SiloFailure.Busy } silo => silo.RetryAfter ?? Busy,
			_ when IsBusy(error) => AskedBy(error) ?? Busy,
			_ when IsRefusal(error) || error is StillResettingException => null,
			_ => Lost,
		};
		return pause <= LongestPause ? pause : null;
	}

	private static TimeSpan? AskedBy(Exception error) =>
		error is ApiException { ResponseHeaders: { } headers } && headers.FirstOrDefault(x => x.Key.Equals("Retry-After", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault() is { } text
			&& int.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds >= 0 ? TimeSpan.FromSeconds(seconds) : null;
}

/// <summary>The server was still at the reset after all the looks an Undo takes.</summary>
internal sealed class StillResettingException() : InvalidOperationException("The server is still at the reset");
