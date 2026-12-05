using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.10 (silo, B2): "Not interested", on a Silo server only. Nixie has no hide of its own for titles, so the title menu offers Silo's:
/// a film or show marked there is left out of Silo's recommendation rows and of every Made by Nixie collection (<see cref="NotInterestedTitles"/>)
/// at once, and the marks made in Silo's own apps are read with the recommendations (<see cref="SiloRecs.NotInterested"/>): both ways.
/// Offered only with a native session that acts as the Jellyfin user's own profile (the review's Major 3, <see cref="SiloSessions.ActsAs"/>),
/// for a film or show Silo's catalog knows (a content id), and while the profile may mark (Silo's capability). Library browsing, search, the
/// title's page and playback are unchanged, as on Silo. Every copy of a title shares its mark.
/// </summary>
public sealed class SiloNotInterested(SiloSessions sessions, LibraryIndex index, ILogger<SiloNotInterested>? logger = null)
{
	/// <summary>The app's (the title menu reads it; null in tests that give none).</summary>
	public static SiloNotInterested? App { get; set; }

	/// <summary>The review's Minor 9: a pause Silo asked for longer than this isn't waited for: "Silo is busy" at once.</summary>
	public static readonly TimeSpan BusyLongest = TimeSpan.FromSeconds(5);

	/// <summary>The review's Minor 9: how long a mark is waited for, its pause and Silo's answer, before "Silo is busy".</summary>
	public static readonly TimeSpan WriteLongest = TimeSpan.FromSeconds(15);

	/// <summary>How long a mark is waited for here (<see cref="WriteLongest"/>; tests shorten it).</summary>
	internal TimeSpan WriteWait { get; init; } = WriteLongest;

	/// <summary>The signed-in Jellyfin user's name (Silo's layer: <c>account#profile</c>, or the account's); tests give their own.</summary>
	internal Func<string?> JellyfinUserName { get; init; } = () => SessionInfo.CurrentUser?.Name;

	/// <summary>
	/// Whether the title menu offers Not interested for <paramref name="itemId"/>, and its state: null when it isn't offered (a server that
	/// isn't Silo, no native session, one of another profile, not a film or show the native catalog knows, the profile may not mark, or not
	/// read yet); else whether the title (any of its copies) is marked.
	/// </summary>
	public bool? StateOf(Guid? itemId, BaseItemDto_Type? type)
	{
		if (itemId is not { } id || type is not (BaseItemDto_Type.Movie or BaseItemDto_Type.Series) || index.Current is not { } current || ContentIdOf(current, id) is null)
		{
			return null;
		}

		return NotInterestedTitles.Of(current).Contains(id);
	}

	// the title's content id, when Not interested may be offered for it: the session the user's own profile's (the review's Major 3)
	private string? ContentIdOf(IndexSnapshot current, Guid id) =>
		sessions.ActsAs(index.Account, JellyfinUserName()) == true && current is { Silo: { Recs.MayMarkNotInterested: true } silo }
			&& silo.Facts.TryGetValue(id, out var facts) && facts.ContentId.Length > 0
			? facts.ContentId
			: null;

	/// <summary>
	/// Marks <paramref name="item"/> Not interested on Silo (<c>PUT /api/v2/not-interested/{id}</c>), or clears the mark (<c>DELETE</c>), then
	/// leaves it out of Made by Nixie (or lets it back) at once, every copy of it. A mark Silo didn't take changes nothing here and says why in
	/// the window's notice ("Silo is busy" for a pause longer than <see cref="BusyLongest"/>, or no answer within <see cref="WriteLongest"/>); a
	/// mark that worked offers an Undo there. True when Silo took it.
	/// </summary>
	public async Task<bool> SetAsync(BaseItemDto item, bool notInterested, CancellationToken cancellationToken = default)
	{
		var what = notInterested ? $"Couldn't mark {ItemLabels.ActionTarget(item)} Not interested" : $"Couldn't show {ItemLabels.ActionTarget(item)} in suggestions again";
		if (item.Id is not { } id || index.Current is not { } current || ContentIdOf(current, id) is not { } contentId)
		{
			ItemUserData.SayRefused($"{what}: Silo's suggestions aren't read for this profile yet. Try again in a moment.");
			return false;
		}

		var key = index.Account;
		if (sessions.Budget(key).Left > BusyLongest)
		{
			ItemUserData.SayRefused(BusyText(what));
			return false;
		}

		using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		bounded.CancelAfter(WriteWait);
		try
		{
			await sessions.WriteAsync(key, notInterested ? HttpMethod.Put : HttpMethod.Delete, $"/api/v2/not-interested/{Uri.EscapeDataString(contentId)}", bounded.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			logger?.LogInformation("Silo didn't answer a Not interested mark within {Seconds} s", WriteWait.TotalSeconds);
			ItemUserData.SayRefused(BusyText(what));
			return false;
		}
		catch (SiloException ex)
		{
			logger?.LogInformation("Silo didn't take a Not interested mark ({Status} {Failure} {Code})", ex.Status, ex.Failure, ex.Code ?? "");
			ItemUserData.SayRefused(ex.Failure switch
			{
				SiloFailure.Refused => $"{what}: the Silo sign-in ended. Sign in to Silo again in Settings, under Servers and accounts.",
				SiloFailure.Busy => BusyText(what),
				SiloFailure.Other when ex.Status >= 500 => ItemUserData.RefusedText(what, ServerError()),
				SiloFailure.Other => $"{what}: Silo didn't take it for this title.",
				_ => ItemUserData.RefusedText(what, null),
			});
			return false;
		}

		// every copy of the title shares the mark (the review's nit), laid over the index until Silo's own list is read again (Major 1)
		await index.MarkNotInterested(NotInterestedTitles.CopiesOf(current, id), notInterested).ConfigureAwait(false);
		logger?.LogInformation("Silo took a Not interested {Change}", notInterested ? "mark" : "clear");
		if (notInterested)
		{
			ItemUserData.OfferUndo(new UndoOffer($"{ItemLabels.ActionTarget(item)} won't be suggested.", () => SetAsync(item, false))
				.SignedInAs(Services.Watchlists.App)); // 1.12 (m4): undone only as the profile that marked it
		}

		return true;
	}

	/// <summary>The review's Minor 9: "Couldn't mark Heat Not interested: Silo is busy just now. Try again in a minute."</summary>
	public static string BusyText(string what) => $"{what}: Silo is busy just now. Try again in a minute.";

	// a trace of an answer that was the server's own error (the words that name the server's side)
	private static AnswerTrace ServerError()
	{
		var trace = new AnswerTrace();
		trace.Answered(System.Net.HttpStatusCode.InternalServerError, null);
		return trace;
	}
}
