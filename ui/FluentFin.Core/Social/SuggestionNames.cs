using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social;

/// <param name="Open">The profile has no age limit: every title by the name its friend gave it.</param>
/// <param name="Names">The server's names of the titles it shows the profile; null when that couldn't be told.</param>
public sealed record NameCheck(bool Open, IReadOnlyDictionary<PackTitle, string>? Names = null)
{
	/// <summary>The limits or the titles couldn't be read just now: another check may name them. (False with no names: the limit itself can't be read here.)</summary>
	public bool NoAnswer { get; init; }

	/// <summary>With <see cref="NoAnswer"/>: Silo's Jellyfin address never says the limit, and there is no session of Silo's own beside the sign-in to ask. Only signing in to Silo too changes that.</summary>
	public bool NeedsSilo { get; init; }

	/// <summary>With <see cref="NoAnswer"/>, for the log: the step that gave none, and the kind of error if there was one. Never a title, a name or an address.</summary>
	public string Step { get; init; } = "";

	internal static NameCheck Unanswered(string step, Exception? error = null) => new(false) { NoAnswer = true, Step = error is null ? step : $"{step}, {KindOf(error)}" };

	internal static string KindOf(Exception error) => error is SiloException silo ? $"{nameof(SiloException)} {silo.Failure}" : error.GetType().Name;
}

/// <summary>
/// Which of friends' suggested titles the signed-in profile may read the names of. A pack comes from another server and carries no rating, so
/// with an age limit only a title this server shows the profile is named, by the server's own name for it: found in the library index (read as
/// the profile), then held to the limits as they are now.
/// <list type="bullet">
/// <item>Silo: one read of the profile's limits a check, limited or not; the index must have been read under limits as strict.</item>
/// <item>Jellyfin: the user's policy says whether there is a limit (nothing asked without one); the server is asked for the titles found, 100 a request.</item>
/// <item>Silo through its Jellyfin address: the policy there has no field for the limit, so nothing is named unless Silo's own API (a kept native
/// session of the same profile) says there is none.</item>
/// </list>
/// </summary>
public sealed class SuggestionNames
{
	/// <summary>The policy's AuthenticationProviderId on Silo's Jellyfin address.</summary>
	private const string SiloProvider = "silo-local";

	private static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);

	private readonly IJellyfinClient _client;
	private readonly LibraryIndex _index;
	private readonly Func<UserDto?> _user;
	private (string Who, bool None)? _layer;

	/// <param name="user">Who is signed in, with their policy; null on the sign-in screen.</param>
	public SuggestionNames(IJellyfinClient client, LibraryIndex index, HomeCache cache, Func<UserDto?> user)
	{
		(_client, _index, _user) = (client, index, user);
		cache.SigningIn += (_, _) => ProfileChanged?.Invoke();
		SessionInfo.PolicyChanged += () => LimitsChanged?.Invoke();
		index.LateLimits += () => LimitsChanged?.Invoke();
		index.Changed += (_, snapshot) =>
		{
			if (snapshot.Reading is null)
			{
				TitlesRead?.Invoke();
			}
		};
	}

	/// <summary>The limits Silo's own API gives for the user signed in through its Jellyfin address; null when there is no native session of that profile. No answer throws.</summary>
	public Func<string, string?, CancellationToken, Task<SiloProfileLimits?>> LayerLimits { get; init; } = (_, _, _) => Task.FromResult<SiloProfileLimits?>(null);

	/// <summary><see cref="LayerLimits"/> of the kept native sessions.</summary>
	public static Func<string, string?, CancellationToken, Task<SiloProfileLimits?>> LimitsOf(SiloSessions sessions) => async (key, user, cancellationToken) =>
		sessions.ActsAs(key, user) == true && sessions.ProfileIdOf(key) is { } profile
			? (await sessions.ProfilesAsync(key, cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Id == profile)?.Limits ?? throw new SiloException(SiloFailure.Malformed) : null;

	/// <summary>Another user or profile signs in: what was named is the last one's. The client isn't ready to be asked yet.</summary>
	public event Action? ProfileChanged;

	/// <summary>The signed-in profile's limits may be others now: what is named is checked again.</summary>
	public event Action? LimitsChanged;

	/// <summary>The library index is in: a check that failed for want of it can be made again.</summary>
	public event Action? TitlesRead;

	/// <summary>The user or profile an answer is for.</summary>
	public string Who => $"{_client.BaseUrl}|{_client.UserId}";

	/// <summary>No age limit, and no need to ask: a Jellyfin user's policy says so.</summary>
	public bool IsOpen => _user() is { } user && !_index.HasProfileLimits && !IsLayer(user) && !Limits(user);

	// Jellyfin's parental control; a user whose policy isn't known counts as limited
	private static bool Limits(UserDto user) => user.Policy is not { } policy || policy.MaxParentalRating is not null
		|| policy.BlockUnratedItems is { Count: > 0 } || policy.BlockedTags is { Count: > 0 } || policy.AllowedTags is { Count: > 0 };

	private bool IsLayer(UserDto user) => user.Policy?.AuthenticationProviderId == SiloProvider || ServerKind.IsSilo(_client.BaseUrl);

	/// <summary>Never throws. A profile last known to have no limit still has none when the limits don't answer in time.</summary>
	/// <param name="longest">How long the answer may take; null: 15 s.</param>
	public async Task<NameCheck> CheckAsync(IReadOnlyCollection<PackTitle> titles, CancellationToken cancellationToken = default, TimeSpan? longest = null)
	{
		if (IsOpen)
		{
			return new(true);
		}

		var who = Who;
		using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		bound.CancelAfter(longest ?? Longest);
		var limitsWait = longest * 0.8 ?? _index.LimitsWait; // before the bound, for the last known answer to count
		try
		{
			var check = _user() is { } user ? await LookAsync(user, titles, limitsWait, bound.Token).WaitAsync(bound.Token).ConfigureAwait(false) : NameCheck.Unanswered("no user");
			return who == Who && _user() is not null ? check : NameCheck.Unanswered("another user");
		}
		catch (Exception ex)
		{
			return NameCheck.Unanswered("age limit or titles", ex); // the server didn't answer, or not in time: asked again at the next visit
		}
	}

	/// <summary>
	/// 1.23 (friend status): may the title that plays go out to a friend? True: the profile has no age limit. False: it has one. Null: that
	/// can't be told now, and no title goes. Never throws. Stricter than <see cref="CheckAsync"/>, which shows names on this PC: when the
	/// limits don't answer, "last known to have none" counts only from an answer in this run.
	/// </summary>
	public async Task<bool?> MaySendTitlesAsync(CancellationToken cancellationToken = default, TimeSpan? longest = null)
	{
		if (IsOpen)
		{
			return true;
		}

		var who = Who;
		using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		bound.CancelAfter(longest ?? Longest);
		var limitsWait = longest * 0.8 ?? _index.LimitsWait;
		try
		{
			if (_user() is not { } user)
			{
				return null;
			}

			bool? none;
			if (_index.HasProfileLimits)
			{
				none = await _index.LimitsForNamesAsync(limitsWait, bound.Token, readInThisRun: true).WaitAsync(bound.Token).ConfigureAwait(false) is { } now ? !now.Limits.Any : null;
			}
			else if (IsLayer(user))
			{
				(none, _) = await LayerNoneAsync(user, limitsWait, bound.Token).WaitAsync(bound.Token).ConfigureAwait(false);
			}
			else
			{
				none = user.Policy is null ? null : false; // a Jellyfin user whose policy sets a limit (IsOpen said so); with no policy, not known
			}

			return who == Who && _user() is not null ? none : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private async Task<NameCheck> LookAsync(UserDto user, IReadOnlyCollection<PackTitle> titles, TimeSpan limitsWait, CancellationToken cancellationToken)
	{
		var native = _index.HasProfileLimits;
		if (native)
		{
			if (await _index.LimitsForNamesAsync(limitsWait, cancellationToken).ConfigureAwait(false) is not { } now)
			{
				return NameCheck.Unanswered("age limit");
			}

			if (!now.Limits.Any)
			{
				return new(true);
			}

			if (!now.IndexKeepsThem)
			{
				return NameCheck.Unanswered("titles older than the age limit"); // the titles are read again under the limits as they are now
			}
		}
		else if (IsLayer(user))
		{
			var (none, error) = await LayerNoneAsync(user, limitsWait, cancellationToken).ConfigureAwait(false);
			return none is { } open ? new(open)
				: error is null or SiloException { Failure: SiloFailure.Refused } ? NameCheck.Unanswered("age limit, no Silo session", error) with { NeedsSilo = true }
				: NameCheck.Unanswered("age limit", error);
		}

		if (await _index.SavedAsync().ConfigureAwait(false) is not { } snapshot)
		{
			return NameCheck.Unanswered("saved titles");
		}

		var matcher = new OutsideMatcher(snapshot);
		var found = titles.Where(t => t.HasId).Distinct().Select(t => (Title: t, Entry: matcher.Match(t.ToRef()))).Where(x => x.Entry is not null).ToDictionary(x => x.Title, x => x.Entry!);
		if (native || found.Count == 0)
		{
			return new(false, found.ToDictionary(x => x.Key, x => x.Value.Name));
		}

		var items = await _client.GetItemsByIds([.. found.Values.Select(e => e.Id).Distinct()], cancellationToken).ConfigureAwait(false);
		if (items is null)
		{
			return NameCheck.Unanswered("titles shown");
		}

		var shown = items.Where(i => i.Id is not null).Select(i => i.Id!.Value).ToHashSet();
		return new(false, found.Where(x => shown.Contains(x.Value.Id)).ToDictionary(x => x.Key, x => x.Value.Name));
	}


	/// <summary>True: no limit. False: a limit. Null: not known, nor earlier in this run for this profile; with no error, there is no session to ask.</summary>
	private async Task<(bool? None, Exception? Error)> LayerNoneAsync(UserDto user, TimeSpan limitsWait, CancellationToken cancellationToken)
	{
		var who = Who;
		SiloProfileLimits? limits;
		Exception? error = null;
		try
		{
			limits = await LayerLimits(HomeCache.FileKey(_client.BaseUrl, _client.UserId), user.Name, cancellationToken).WaitAsync(limitsWait, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is SiloException or HttpRequestException or TimeoutException)
		{
			(limits, error) = (null, ex);
		}

		if (limits is null)
		{
			return (_layer is { } last && last.Who == who ? last.None : null, error); // no answer: as last known in this run
		}

		_layer = (who, !limits.Any);
		return (!limits.Any, null);
	}
}
