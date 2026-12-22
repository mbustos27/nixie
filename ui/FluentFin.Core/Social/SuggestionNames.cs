using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social;

/// <param name="Open">The profile has no age limit: every title by the name its friend gave it.</param>
/// <param name="Names">The server's names of the titles it shows the profile; null when that couldn't be told.</param>
public sealed record NameCheck(bool Open, IReadOnlyDictionary<PackTitle, string>? Names = null);

/// <summary>
/// Which of friends' suggested titles the signed-in profile may read the names of. A pack comes from another server and carries no rating, so
/// with an age limit only a title this server shows the profile is named, by the server's own name for it: found in the library index (read as
/// the profile), then held to the limits as they are now. On Silo that is one read of the profile's limits, and the index must have been read
/// under limits as strict; on Jellyfin the server is asked for the titles found, 100 a request. Without a limit nothing is asked.
/// </summary>
public sealed class SuggestionNames
{
	private static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);

	private readonly IJellyfinClient _client;
	private readonly LibraryIndex _index;
	private readonly Func<UserDto?> _user;

	/// <param name="user">Who is signed in, with their policy; null on the sign-in screen.</param>
	public SuggestionNames(IJellyfinClient client, LibraryIndex index, HomeCache cache, Func<UserDto?> user)
	{
		(_client, _index, _user) = (client, index, user);
		cache.SigningIn += (_, _) => ProfileChanged?.Invoke();
		index.Changed += (_, snapshot) =>
		{
			if (snapshot.Reading is null)
			{
				TitlesRead?.Invoke();
			}
		};
	}

	/// <summary>Another user or profile signs in: what was named is the last one's. The client isn't ready to be asked yet.</summary>
	public event Action? ProfileChanged;

	/// <summary>The library index is in: a check that failed for want of it can be made again.</summary>
	public event Action? TitlesRead;

	/// <summary>The user or profile an answer is for.</summary>
	public string Who => $"{_client.BaseUrl}|{_client.UserId}";

	/// <summary>The profile is known to have no age limit. Asks nothing.</summary>
	public bool IsOpen => _user() is { } user && (_index.HasProfileLimits ? _index.LimitsLastRead is { Any: false } : !Limits(user));

	// Jellyfin's parental control; a user whose policy isn't known counts as limited
	private static bool Limits(UserDto user) => user.Policy is not { } policy || policy.MaxParentalRating is not null
		|| policy.BlockUnratedItems is { Count: > 0 } || policy.BlockedTags is { Count: > 0 } || policy.AllowedTags is { Count: > 0 };

	/// <summary>Never throws.</summary>
	public async Task<NameCheck> CheckAsync(IReadOnlyCollection<PackTitle> titles, CancellationToken cancellationToken = default)
	{
		if (IsOpen)
		{
			return new(true);
		}

		var who = Who;
		using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		bound.CancelAfter(Longest);
		try
		{
			var check = _user() is not null ? await LookAsync(titles, bound.Token).WaitAsync(bound.Token).ConfigureAwait(false) : new(false);
			return who == Who && _user() is not null ? check : new(false);
		}
		catch (Exception)
		{
			return new(false); // the server didn't answer, or not in time: asked again at the next visit
		}
	}

	private async Task<NameCheck> LookAsync(IReadOnlyCollection<PackTitle> titles, CancellationToken cancellationToken)
	{
		var native = _index.HasProfileLimits;
		if (native)
		{
			var limits = await _index.LimitsForNamesAsync(cancellationToken).ConfigureAwait(false);
			if (limits is not { } now)
			{
				return new(false);
			}

			if (!now.Limits.Any)
			{
				return new(true);
			}

			if (!now.IndexKeepsThem)
			{
				return new(false);
			}
		}

		if (await _index.SavedAsync().ConfigureAwait(false) is not { } snapshot)
		{
			return new(false);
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
			return new(false);
		}

		var shown = items.Where(i => i.Id is not null).Select(i => i.Id!.Value).ToHashSet();
		return new(false, found.Where(x => shown.Contains(x.Value.Id)).ToDictionary(x => x.Key, x => x.Value.Name));
	}
}
