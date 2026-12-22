namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22: when a card's picture that didn't come is asked for again: twice, while its card shows.</summary>
public static class PictureRetry
{
	private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

	/// <summary>Up to this much is added to each wait, by chance: a screen of cards that failed together doesn't ask again together.</summary>
	public static readonly TimeSpan Spread = TimeSpan.FromSeconds(4);

	/// <param name="tries">How often it was asked for again already.</param>
	/// <param name="asked">The wait the server still asks for (a 429's Retry-After); null for none.</param>
	/// <param name="draw">A number from 0 to 1, drawn for this wait.</param>
	/// <returns>The wait; null when it isn't asked for any more.</returns>
	public static TimeSpan? Wait(int tries, TimeSpan? asked, double draw) =>
		tries < 0 || tries >= Waits.Length ? null : (asked is { } wait && wait > Waits[tries] ? wait : Waits[tries]) + (Spread * draw);
}
