using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.22: a PIN profile's proof Silo refused, as the words and the prompt need it: whose session (<paramref name="Key"/>), which
/// profile, its name for the words (null: none kept), and a number that is this refusal's alone (one per profile and proof), so "asked
/// once for this refusal" is known without holding the proof. Never the PIN, never the proof.
/// </summary>
public sealed record SiloProofRefusal(long Number, string Key, string ProfileId, string? ProfileName);

/// <summary>
/// Nixie 1.22 (on 1.21.1's S1): what follows a proof Silo refused (403 <c>profile_verification_required</c>): it is told once
/// (<see cref="ProofRefusalNoted"/>), the PIN's new proof takes the refused one's place with nothing else changed
/// (<see cref="RenewProofAsync"/>: the same session, the same profile, the same key, so no page is left), and that is told too
/// (<see cref="ProofRenewed"/>: the pages load again, a place owed is sent). The proof goes only where it came from: the session it was
/// issued for, kept as that session is kept.
/// </summary>
public sealed partial class SiloSessions
{
	/// <summary>
	/// Silo refused the proof in use for the first time (once per profile and proof, however many requests it refused). From any thread;
	/// a listener that throws is logged, never the request's problem.
	/// </summary>
	public event EventHandler<SiloProofRefusal>? ProofRefusalNoted;

	/// <summary>The session of that key has a new proof in place of one Silo refused. From any thread.</summary>
	public event EventHandler<string>? ProofRenewed;

	/// <summary>The refusal in force for <paramref name="key"/>'s session (its profile and proof are still the ones in use); null when none.</summary>
	public SiloProofRefusal? ProofRefusalOf(string? key)
	{
		if (key is null)
		{
			return null;
		}

		lock (_lock)
		{
			return _current is { } c && c.Key == key && _proofRefused.TryGetValue(key, out var refused) && refused.InForce
				&& refused.Profile == c.Session.ProfileId && refused.Proof == c.Session.ProfileToken
				? new SiloProofRefusal(refused.Number, key, c.Session.ProfileId, c.Session.ProfileName ?? c.Session.PrimaryName)
				: null;
		}
	}

	/// <summary>The refusal in force for the session in use, whichever it is (a page's Enter PIN has no key at hand); null when none.</summary>
	public SiloProofRefusal? ProofRefusalNow()
	{
		string? key;
		lock (_lock)
		{
			key = _current?.Key;
		}

		return ProofRefusalOf(key);
	}

	/// <summary>
	/// The PIN was entered for the profile in use: <paramref name="profileToken"/> (verify-pin's) is its proof from now on. The same
	/// session, profile and key: nothing is signed in again and no shell opens. One at a time with the refreshes, saved with the session
	/// when it is kept. False when that profile is no longer the one in use for <paramref name="key"/> (signed out, another profile
	/// meanwhile): the proof is dropped, never given to another profile or session.
	/// </summary>
	public async Task<bool> RenewProofAsync(string key, string profileId, string profileToken, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrEmpty(profileToken);
		await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			Current renewed;
			lock (_lock)
			{
				if (_current is not { } c || c.Key != key || c.Session.ProfileId != profileId)
				{
					return false;
				}

				renewed = c with { Session = c.Session with { ProfileToken = profileToken } };
				_current = renewed;
			}

			if (renewed.Remembered && SavedUserOf(null, renewed.JellyfinUrl, renewed.UserName) is { } saved)
			{
				Write(saved.Server, saved.User, renewed.Session);
			}
		}
		finally
		{
			_refreshing.Release();
		}

		_logger.LogInformation("[silo] the profile's PIN was entered again: its new proof is in use (the same session and profile)");
		TellProofRenewed(key);
		return true;
	}

	private void TellProofRefused(string key)
	{
		if (ProofRefusalNoted is not { } told || ProofRefusalOf(key) is not { } refusal)
		{
			return; // nobody listens, or the refused proof is no longer the one in use (a late answer after a switch or a sign-out)
		}

		try
		{
			told(this, refusal);
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] a listener to the refused proof failed ({Error})", ex.GetType().Name);
		}
	}

	/// <summary>
	/// Nixie 1.22 (the review of the PIN prompt): sends again the stops a refused proof kept from Silo (the Silo client's plays), and
	/// answers with the play sessions whose stop Silo took. One sender owns a held place: the stop and <see cref="RecentPlays"/>' owed
	/// place went to Silo together, and a title finished could be written to its history twice.
	/// </summary>
	public Func<Task<IReadOnlyCollection<string>>>? ResendHeldStops { get; set; }

	/// <summary>The last renewal's stops sent again: the play sessions Silo took (never faults).</summary>
	public Task<IReadOnlyCollection<string>> HeldStopsResent { get; private set; } = Task.FromResult<IReadOnlyCollection<string>>([]);

	private async Task<IReadOnlyCollection<string>> ResendHeldStopsAsync(Func<Task<IReadOnlyCollection<string>>> resend)
	{
		try
		{
			return await resend().ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] the held stops couldn't be sent again ({Error})", ex.GetType().Name);
			return [];
		}
	}

	internal void TellProofRenewed(string key) // (internal: a test tells it without a session of its own)
	{
		if (ResendHeldStops is { } resend)
		{
			HeldStopsResent = ResendHeldStopsAsync(resend); // begun before anyone is told: a listener waits for it
		}

		try
		{
			ProofRenewed?.Invoke(this, key);
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] a listener to the new proof failed ({Error})", ex.GetType().Name);
		}
	}
}
