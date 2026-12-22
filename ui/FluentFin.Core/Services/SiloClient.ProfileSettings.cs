using System.Text.Json;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Services;

/// <summary>
/// What a save on the Silo profile came to: the settings Silo took, those it didn't, and what is in force now. <paramref name="Kept"/> false:
/// this PC's file couldn't be written, so its own older choice of a setting Silo took still wins here.
/// </summary>
public sealed record SiloSettingsSaved(SiloProfileValues Taken, SiloProfileValues Refused, SiloResolvedSettings Now, bool Kept)
{
	public bool All => Refused == SiloProfileValues.None && Kept;
}

/// <summary>
/// Nixie 1.16 (Silo, your way): the signed-in Silo profile's own playback settings, read from Silo and saved there, so they follow the profile
/// to its other apps; with a choice for this PC only on top (<see cref="SiloProfileSettings.Resolve"/>). Settings &gt; Playback shows and changes
/// them (1.21), and the players follow what is in force (<see cref="SessionInfo.CurrentUser"/>'s configuration, <see cref="SiloTrackChoice"/>).
/// </summary>
public interface ISiloProfileSettings
{
	/// <summary>The settings in force: Silo's as it answers now, or the copy last read when it doesn't. Null with no native sign-in, or when the profile changed meanwhile.</summary>
	Task<SiloResolvedSettings?> ReadProfileSettingsAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Saves what <paramref name="change"/> says on the Silo profile (null leaves a setting alone, "" is no language), and drops this PC's own
	/// choice of each setting Silo took. Null with no native sign-in, or when the profile changed meanwhile.
	/// </summary>
	Task<SiloSettingsSaved?> SaveProfileSettingsAsync(SiloProfileValues change, CancellationToken cancellationToken = default);

	/// <summary>
	/// Makes <paramref name="values"/> all that this PC keeps over the profile's (a null follows Silo again). Nothing is sent. False when it
	/// couldn't be kept. Written off the caller's thread (another window can hold the file's lock for seconds), for the profile signed in at the call.
	/// </summary>
	Task<bool> KeepOnThisPcAsync(SiloProfileValues values);

	/// <summary>
	/// The settings in force from what this PC keeps, with nothing asked of Silo. <paramref name="copyIsFresh"/>: the copy is what Silo just
	/// answered, so its values are said to be Silo's. Null with no native sign-in.
	/// </summary>
	SiloResolvedSettings? KeptProfileSettings(bool copyIsFresh);
}

/// <summary>Nixie 1.21: the profile settings of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloProfileSettingsOf
{
	public static ISiloProfileSettings? Client(Contracts.Services.IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloProfileSettings own => own,
		_ => null,
	};
}

public sealed partial class SiloClient : ISiloProfileSettings
{
	private SiloProfileSettingsStore? _profileSettings;

	private SiloProfileSettingsStore? ProfileSettings => _preferencesFolder is null ? null : _profileSettings ??= new SiloProfileSettingsStore(_preferencesFolder);

	public async Task<SiloResolvedSettings?> ReadProfileSettingsAsync(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || ProfileSettings is not { } store)
		{
			return null;
		}

		var key = SessionKey;
		var silo = await ReadEffectiveAsync(session, cancellationToken).ConfigureAwait(false);
		if (key != SessionKey)
		{
			return null; // another profile now: these aren't its settings
		}

		if (silo is not null)
		{
			store.Change(key, kept => kept with { Copy = silo }); // only a read that answered replaces the copy
		}

		return Follow(SiloProfileSettings.Resolve(store.InForce(key), silo));
	}

	public SiloResolvedSettings? KeptProfileSettings(bool copyIsFresh) =>
		HomeSession is not null && ProfileSettings?.InForce(SessionKey) is { } kept ? SiloProfileSettings.Resolve(kept, copyIsFresh ? kept.Copy : null) : null;

	// the players read the session's copy (PlaybackPreferences): it follows every read and change
	private SiloResolvedSettings Follow(SiloResolvedSettings now)
	{
		if (SessionInfo.CurrentUser is { } user && user.Id == UserId)
		{
			user.Configuration = now.ToConfiguration();
		}

		return now;
	}

	/// <summary>How long after a sign-in the profile's settings are read (design rule 1: never beside the first screen's own reads).</summary>
	internal TimeSpan ProfileSettingsAfter { get; set; } = TimeSpan.FromSeconds(5);

	// what this PC keeps is in force from the sign-in on, and Silo's answer follows in the background: a change made in another Silo app
	// reaches the players without Settings being opened. Never throws
	private async Task BeginProfileSettingsAsync()
	{
		if (KeptProfileSettings(copyIsFresh: false) is not { } kept)
		{
			return;
		}

		Follow(kept);
		var key = SessionKey;
		await Task.Delay(ProfileSettingsAfter).ConfigureAwait(false);
		if (key != SessionKey)
		{
			return;
		}

		try
		{
			await ReadProfileSettingsAsync().ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			HomeFailed("the profile's settings", ex);
		}
	}

	public async Task<SiloSettingsSaved?> SaveProfileSettingsAsync(SiloProfileValues change, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(change);
		if (HomeSession is not { } session || ProfileSettings is not { } store || _sessions is not { } sessions)
		{
			return null;
		}

		var key = SessionKey;
		var taken = SiloProfileValues.None;
		var kept = true;
		foreach (var (part, writes) in SiloProfileSettings.WritesOf(change))
		{
			var done = 0;
			try
			{
				foreach (var write in writes ?? [])
				{
					if (!await WriteSettingAsync(sessions, session.Budget, key, write, cancellationToken).ConfigureAwait(false))
					{
						break;
					}

					done++;
				}
			}
			finally
			{
				// kept as each is taken: a save stopped later on (the page closed) leaves this PC saying what Silo has
				if (done > 0)
				{
					var whole = done == writes!.Count;
					taken = whole ? part.Over(taken) : taken;
					kept &= store.Change(key, was =>
					{
						// a value taken away gives way to one only Silo knows, and half of a setting isn't one: the copy no longer says either
						var copy = was.Copy ?? SiloProfileValues.None;
						return new SiloKeptSettings(whole ? was.ThisPc.Without(part) : was.ThisPc, whole && writes[0].Value is not null ? part.Over(copy) : copy.Without(part));
					});
				}
			}
		}

		var silo = await ReadEffectiveAsync(session, cancellationToken).ConfigureAwait(false);
		if (silo is not null)
		{
			store.Change(key, was => was with { Copy = silo });
		}

		return key != SessionKey ? null : new SiloSettingsSaved(taken, change.Without(taken), Follow(SiloProfileSettings.Resolve(store.InForce(key), silo)), kept);
	}

	public async Task<bool> KeepOnThisPcAsync(SiloProfileValues values)
	{
		ArgumentNullException.ThrowIfNull(values);
		if (HomeSession is null || ProfileSettings is not { } store)
		{
			return false;
		}

		var key = SessionKey;
		if (!await Task.Run(() => store.Change(key, kept => kept with { ThisPc = values })).ConfigureAwait(false))
		{
			return false;
		}

		if (key == SessionKey)
		{
			Follow(SiloProfileSettings.Resolve(store.InForce(key), null));
		}

		return true;
	}

	private async Task<SiloProfileValues?> ReadEffectiveAsync(ISiloHomeSession session, CancellationToken cancellationToken)
	{
		try
		{
			using var doc = await AskAsync(session, HttpMethod.Get, SiloProfileSettings.EffectivePath, null, repeatable: true, cancellationToken, optional: true).ConfigureAwait(false);
			return SiloProfileSettings.FromEffective(doc.RootElement);
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the profile's settings", ex);
			return null;
		}
	}

	// as the profile the save began as (its key), whoever is signed in by now. Silo's pauses as AskAsync has them: a short one is waited out and
	// the write (repeatable: it says the value, not a change) sent once more; a long one fails it at once
	private async Task<bool> WriteSettingAsync(SiloSessions sessions, SiloBudget budget, string key, SiloProfileSettings.Write write, CancellationToken cancellationToken)
	{
		try
		{
			for (var again = false; ; again = true)
			{
				if (budget.Left > HomeWaitMost)
				{
					throw new SiloException(SiloFailure.Busy, 429, budget.Left, code: "paused");
				}

				await budget.WaitAsync(cancellationToken).ConfigureAwait(false);
				try
				{
					using var _ = await sessions.SendAsync(key, write.Value is null ? HttpMethod.Delete : HttpMethod.Put, SiloProfileSettings.ValuePath(write.Key),
						write.Value is null ? null : new { value = write.Value }, cancellationToken).ConfigureAwait(false);
					return true;
				}
				catch (SiloException busy) when (busy.Failure == SiloFailure.Busy)
				{
					budget.HoldFor(busy.RetryAfter ?? TimeSpan.FromSeconds(1));
					if (again)
					{
						throw;
					}
				}
			}
		}
		catch (SiloException ex) when (write.Value is null && ex.Status == 404)
		{
			return true; // the profile had no value of its own: nothing to take away
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			if (ex is SiloException refused)
			{
				SiloUpgrade.Notice(refused);
			}

			HomeFailed("a profile setting's save", ex);
			return false;
		}
	}
}
