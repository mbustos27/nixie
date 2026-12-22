namespace FluentFin.Core.Services;

public sealed partial class SiloSessions
{
	/// <summary>
	/// Nixie 1.11 (silo, S7): a ticket for one handshake of Silo's events socket, as <paramref name="key"/>'s session and profile
	/// (<see cref="SiloApi.EventsTicketAsync"/>), refreshed as <see cref="GetAsync"/> is (before it when the token is about to run out, and
	/// once after a <c>401</c>). Throws <see cref="SiloException"/>: <c>no_session</c> once the session is over.
	/// </summary>
	public async Task<SiloEventsTicket> EventsTicketAsync(string key, CancellationToken cancellationToken = default)
	{
		var session = SessionOf(key);
		if (session.AccessExpires - Now() < RefreshAhead && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		var api = CreateApi(session.SiloUrl, BudgetFor(key));
		try
		{
			return await api.EventsTicketAsync(session.AccessToken, session.ProfileId, session.ProfileToken, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException locked) when (NoteProofRefusal(key, session, locked))
		{
			throw; // (never entered) 1.22 (the review of S1, Minor 1): the ticket is asked as the profile, and its refusal for the proof went unnoted
		}
		catch (SiloException refused) when (refused.Failure == SiloFailure.Refused && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
			var again = session;
			return await NotingAsync(key, again, () => api.EventsTicketAsync(again.AccessToken, again.ProfileId, again.ProfileToken, cancellationToken)).ConfigureAwait(false);
		}
	}
}
