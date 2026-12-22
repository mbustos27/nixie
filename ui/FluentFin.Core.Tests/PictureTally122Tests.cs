using FluentFin.Core.Services;
using static FluentFin.Core.Services.PictureTally;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.22: a page's blank cards are counted in the log when it is left: counts and the page's kind, never a title.</summary>
public sealed class PictureTally122Tests
{
	[Fact]
	public void APageLeft_SaysHowManyCardsHadNoPicture_AndNamesNone()
	{
		var log = new CoreListLogger<PictureTally122Tests>();
		Shows("HomePage", log);
		Note("A quiet film", Picture.Coming);
		Note("A quiet film", Picture.Drawn);
		Note("A quiet film", Picture.Coming); // scrolled away and back
		Note("A loud film", Picture.Coming);
		Note("A loud film", Picture.Failed);
		Note("A late film", Picture.Failed);
		Note("A late film", Picture.DrawnLater);
		Note("A new film", Picture.None);
		Note("A slow film", Picture.Coming);
		Note("", Picture.None); // a picture that is no card
		Note(null, Picture.None);

		Shows("LibraryPage", log);

		var line = Assert.Single(log.Entries.Select(e => e.Message), x => x.Contains("[pictures]", StringComparison.Ordinal));
		Assert.Contains("HomePage: of 5 cards, 1 with no picture, 1 whose picture didn't come, 1 that came when asked again, 1 still coming", line, StringComparison.Ordinal);
		Assert.DoesNotContain("film", line, StringComparison.OrdinalIgnoreCase);

		Note("A quiet film", Picture.Drawn);
		Shows("HomePage", log);
		Assert.Single(log.Entries.Select(e => e.Message), x => x.Contains("[pictures]", StringComparison.Ordinal)); // every picture there: nothing to say
	}

	/// <summary>A screen of cards that failed together asks again over some seconds, never before the wait the server asked for; twice in all.</summary>
	[Fact]
	public void ACardsNextTry_IsSpread_AndKeepsTheServersWait()
	{
		static double Of(int tries, double? asked, double draw) => PictureRetry.Wait(tries, asked is { } s ? TimeSpan.FromSeconds(s) : null, draw)!.Value.TotalSeconds;
		Assert.Equal((5, 7, 9), (Of(0, null, 0), Of(0, null, 0.5), Of(0, null, 1)));
		Assert.Equal((30, 34), (Of(1, null, 0), Of(1, null, 1)));
		Assert.Equal((20, 24), (Of(0, 20, 0), Of(0, 20, 1)));
		Assert.Equal((30, 60), (Of(1, 20, 0), Of(1, 60, 0)));
		Assert.Null(PictureRetry.Wait(2, null, 0));
	}
}
