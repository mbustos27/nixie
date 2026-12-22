using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.21: the ids every server shares (TMDb, IMDb, TheTVDB), which "Suggest to a friend" needs. Jellyfin's cards don't carry them: asking
/// for them with every page was timed on a real Jellyfin with 25,736 films (2026-12-21): 100 films 8 to 11 ms longer, 1,000 films 75 to 130 ms
/// longer. So the menu offers it on a film or show whose ids weren't asked for, and they are read for that one title when it is chosen
/// (about 30 ms there).
/// </summary>
public static class SharedIds
{
	public const string CouldNotRead = "Nixie couldn't read this title from the server, so nothing was suggested. Try again in a moment.";

	/// <summary>Said when a video started while the title was read: no question comes up over it.</summary>
	public const string VideoStarted = "Nothing was suggested, because a video started first. Choose Suggest to a friend again after it.";

	/// <summary>How long the read may take before <see cref="CouldNotRead"/> is said.</summary>
	public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

	/// <summary>The title's ids weren't asked for (a card): null, where a title read whole has them, or an empty set.</summary>
	public static bool Unread(BaseItemDto? dto) => dto is { ProviderIds: null, Id: not null } && !string.IsNullOrWhiteSpace(dto.Name);

	/// <summary>Reads the ids into <paramref name="dto"/> when they weren't asked for; false when the server didn't give the title.</summary>
	public static async Task<bool> ReadAsync(BaseItemDto? dto, Func<Guid, Task<BaseItemDto?>> getItem, TimeSpan? wait = null)
	{
		if (!Unread(dto))
		{
			return true;
		}

		BaseItemDto? whole;
		try
		{
			whole = await getItem(dto!.Id!.Value).WaitAsync(wait ?? Wait);
		}
		catch (TimeoutException)
		{
			return false;
		}

		if (whole is null)
		{
			return false;
		}

		dto.ProviderIds = whole.ProviderIds ?? new BaseItemDto_ProviderIds(); // none: the menu stops offering it
		return true;
	}
}
