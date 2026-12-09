using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.13 (silo2, #1): Not interested on every film or show card of a native Silo sign-in, from the moment its cards are read. 1.10 (B2)
/// offered it only for the titles of the library index, once Silo's recommendations were read with it (once a local day, behind the first
/// screen), so a new sign-in's cards had none for minutes. Now the card's own mark (<c>user_state.not_interested</c>, noted by the catalog's
/// mapper) and its content id are enough, and whether the profile may mark is read once a sign-in (<c>/capabilities/not-interested</c>).
/// </summary>
public sealed partial class SiloClient
{
	private static readonly Subject<Guid> s_notInterestedChanged = new();

	/// <summary>A title's Not interested mark changed (a mark Silo took, a live update): Silo's rows on Home drop it, or may show it again.</summary>
	public static IObservable<Guid> NotInterestedChanged => s_notInterestedChanged.AsObservable();

	// whether the profile may mark, once a sign-in (its key)
	private (string Key, bool May)? _mayMarkNotInterested;

	/// <summary>
	/// The card's Not interested on a native sign-in: its content id and mark (null mark: no card said; offered as not marked, as Silo's PUT is
	/// the same either way). Null when not offered: no native session, not a title Silo's catalog knows, or the profile may not mark (or that
	/// isn't read yet: <see cref="KnowNotInterestedAsync"/>).
	/// </summary>
	internal (string ContentId, bool? Marked)? NotInterestedCard(Guid id)
	{
		if (HomeSession is not { } session || NotInterestedMarks is not { } marks || _mayMarkNotInterested is not { May: true } may || may.Key != HomeKey)
		{
			return null;
		}

		return session.NativeId(id, SiloIdKind.Item) is { } contentId && !contentId.StartsWith("episode-", StringComparison.Ordinal)
			? (contentId, marks.Of(id))
			: null;
	}

	/// <summary>Tests: the marks, where no catalog session keeps them (<see cref="HomeSessionForTests"/>).</summary>
	internal SiloNotInterestedMarks? NotInterestedMarksForTests { get; set; }

	/// <summary>The sign-in's Not interested marks: the catalog session's (a sign-out takes them); null before a native session.</summary>
	internal SiloNotInterestedMarks? NotInterestedMarks => NotInterestedMarksForTests ?? CatalogMap?.NotInterested;

	/// <summary>Reads once a sign-in whether the profile may mark titles Not interested (Home's first read asks it, behind its rows).</summary>
	public async Task KnowNotInterestedAsync(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || _mayMarkNotInterested is { } known && known.Key == HomeKey)
		{
			return;
		}

		var key = HomeKey;
		try
		{
			using var doc = await AskAsync(session, HttpMethod.Get, "/api/v2/capabilities/not-interested", null, repeatable: true, cancellationToken, optional: true);
			_mayMarkNotInterested = (key, HomeJson.Text(doc.RootElement, "state") == "available" && HomeJson.Flag(doc.RootElement, "allowed") != false);
		}
		catch (SiloException ex) when (ex.Status is 403 or 404 && !cancellationToken.IsCancellationRequested)
		{
			_mayMarkNotInterested = (key, false);
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("whether the profile may mark Not interested", ex); // asked again at the next Home read
		}
	}

	/// <summary>
	/// Marks the title Not interested on Silo (<c>PUT /not-interested/{id}</c>) or clears it (<c>DELETE</c>); natural_idempotent, so asked
	/// once more after a short pause. The card's mark follows at once, and Silo's rows hear of it. Throws <see cref="SiloException"/> for
	/// Silo's refusal, so the caller says why in its own words.
	/// </summary>
	internal async Task SetNotInterestedAsync(Guid id, string contentId, bool marked, CancellationToken cancellationToken)
	{
		if (HomeSession is not { } session)
		{
			throw new SiloException(SiloFailure.Refused, 0, code: "no_session");
		}

		using (await AskAsync(session, marked ? HttpMethod.Put : HttpMethod.Delete, $"/api/v2/not-interested/{HomeJson.E(contentId)}", null, repeatable: true, cancellationToken))
		{
		}

		NotInterestedHeard(id, marked);
	}

	/// <summary>A mark Silo took, or a live update: the card's mark, and Silo's rows.</summary>
	internal void NotInterestedHeard(Guid id, bool marked)
	{
		NotInterestedMarks?.Seen(id, marked);
		s_notInterestedChanged.OnNext(id);
	}
}
