using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.15.1: the pictures of cards <see cref="SiloClient.GetItemsByIds"/> left without an address (it reads 12 inline, as a page waits
/// for them): read behind the row, through the same Home session (its hour's budget, its pauses and back-off), so the row can draw them.
/// </summary>
public interface ISiloCardPictures
{
	/// <summary>
	/// Reads the pictures of the cards that have a poster tag whose address isn't known now, <see cref="SiloIndexReads.CardDetailsPerAsk"/> at
	/// a time until all are read or the hour's cap or a long pause stops them. The ids whose page was read; empty when none was
	/// (a failure is logged by its counts, never a name).
	/// </summary>
	Task<IReadOnlyList<Guid>> ReadPicturesAsync(IReadOnlyList<BaseItemDto> cards, CancellationToken cancellationToken = default);

	/// <summary>
	/// 1.21.1: whether a card has a poster tag, but no address is known now, none is saved on this PC, and Silo may still have it (a title it
	/// answered without a picture, or no longer has, doesn't lack one).
	/// </summary>
	bool LacksPicture(BaseItemDto card);

	/// <summary>
	/// 1.21.1: <see cref="LacksPicture"/> without the look at this PC's saved pictures (a file each): from memory only, so a page's thread
	/// can ask it of every card.
	/// </summary>
	bool NoAddress(BaseItemDto card);
}

public static class SiloCardPicturesOf
{
	/// <summary>The client's reader on a native Silo sign-in; null on a Jellyfin server (its pictures are never unknown).</summary>
	public static ISiloCardPictures? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloCardPictures own => own, // tests' own
		_ => null,
	};
}
