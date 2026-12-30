using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Services;

/// <summary>
/// 1.24 (Watch together): whether Silo has a title for this profile now. <see cref="SiloClient.GetItemsByIds"/> answers from the library index, and a read
/// of an item answers null both for one Silo doesn't have and for one that couldn't be read.
/// </summary>
public interface ISiloTitleCheck
{
	/// <summary>True: Silo has it. False: it doesn't (404: gone, or not shown to this profile). Null: that couldn't be read now. Never throws, but for a cancel.</summary>
	Task<bool?> IsThereAsync(Guid id, CancellationToken cancellationToken = default);
}

public static class SiloTitleCheckOf
{
	/// <summary>The client's check on a native Silo sign-in; null on a Jellyfin server, whose own reads by id ask it.</summary>
	public static ISiloTitleCheck? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) as ISiloTitleCheck;
}
