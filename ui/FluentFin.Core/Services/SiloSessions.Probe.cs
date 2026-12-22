namespace FluentFin.Core.Services;

public sealed partial class SiloSessions
{
	/// <summary>
	/// Nixie 1.22 (silo routes): Silo's speed test read with <paramref name="key"/>'s session (<see cref="SiloApi.ProbeAsync"/>), refreshed as
	/// every read is: before it when the access token is about to run out, and once after a <c>401</c> (which carried no bytes), then asked
	/// again once. The token never leaves this class and <see cref="SiloApi"/>. Outside the account's budget (a <c>/playback</c> route).
	/// Throws <see cref="SiloException"/>: <c>no_session</c> when there is none.
	/// </summary>
	public async Task<SiloProbeRead> ProbeAsync(string key, long size, bool mediaPath, Action<int> came, Func<bool>? enough = null, CancellationToken cancellationToken = default)
	{
		var session = SessionOf(key);
		if (session.RefreshDue(Now()))
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
		}

		var api = CreateApi(session.SiloUrl, null);
		try
		{
			return await api.ProbeAsync(size, mediaPath, session.AccessToken, came, enough, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException refused) when (refused.Failure == SiloFailure.Refused && session.RefreshToken is { Length: > 0 })
		{
			session = await RefreshAsync(key, session, cancellationToken).ConfigureAwait(false);
			return await api.ProbeAsync(size, mediaPath, session.AccessToken, came, enough, cancellationToken).ConfigureAwait(false);
		}
	}
}
