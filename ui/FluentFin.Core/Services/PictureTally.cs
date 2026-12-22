using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.22: how many of a page's cards were left without a picture, in the log when the page is left (counts only, never a title): blank
/// posters were reported and the log couldn't say on which page, or why. Called on the page's thread.
/// </summary>
public static class PictureTally
{
	public enum Picture
	{
		/// <summary>Asked for; not here yet.</summary>
		Coming,
		Drawn,
		/// <summary>Drawn once it was asked for again.</summary>
		DrawnLater,
		/// <summary>The server has none, or its address isn't known.</summary>
		None,
		/// <summary>It didn't come, asked for again too.</summary>
		Failed,
	}

	// a page's cards by what they say (a card is made again as the page scrolls: its last word counts); in memory only
	private static readonly Dictionary<string, Picture> Cards = new(StringComparer.Ordinal);
	private static string s_page = "";

	public static void Note(string? card, Picture picture)
	{
		if (string.IsNullOrEmpty(card) || (picture is Picture.Coming or Picture.None && Cards.GetValueOrDefault(card) is Picture.Drawn or Picture.DrawnLater))
		{
			return;
		}

		Cards[card] = picture == Picture.Drawn && Cards.GetValueOrDefault(card) == Picture.DrawnLater ? Picture.DrawnLater : picture;
	}

	/// <summary>Another page shows: the one left says its count, when a card of it had no picture, or got it late.</summary>
	public static void Shows(string page, ILogger? log)
	{
		int Of(Picture picture) => Cards.Values.Count(x => x == picture);
		var (none, failed, later) = (Of(Picture.None), Of(Picture.Failed), Of(Picture.DrawnLater));
		if (none + failed + later > 0)
		{
			log?.LogInformation("[pictures] {Page}: of {Cards} cards, {None} with no picture, {Failed} whose picture didn't come, {Later} that came when asked again, {Coming} still coming",
				s_page, Cards.Count, none, failed, later, Of(Picture.Coming));
		}

		Cards.Clear();
		s_page = page;
	}
}
