using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.18: Drive-in's chapter bulbs and Editorial's paused chapter column (layout and rule, with the edge data).</summary>
public sealed class ChapterBulbsTests
{
	private static long S(double s) => TimeSpan.FromSeconds(s).Ticks;

	private static IReadOnlyList<PlayerChapter> Chapters(params double[] starts) =>
		PlayerChapters.From(starts.Select((s, i) => new ChapterInfo { Name = $"C{i + 1}", StartPositionTicks = S(s) }), 0);

	[Fact]
	public void Bulbs_SitAtTheirFraction_LitOnceThePositionPassedThem()
	{
		var bulbs = ChapterBulbs.Layout(Chapters(0, 600, 1800), S(3600), S(700), 1000);

		Assert.Equal(2, bulbs.Count); // the one at 0:00 is the bar's own start
		Assert.Equal(600d / 3600, bulbs[0].Fraction, 6);
		Assert.True(bulbs[0].Lit);
		Assert.False(bulbs[1].Lit);
		Assert.Equal("C3", bulbs[1].Name);
	}

	[Fact]
	public void AChapterAtTheEnd_OrPastIt_OrNoDurationOrWidth_DrawsNothing()
	{
		Assert.Empty(ChapterBulbs.Layout(Chapters(3600, 4000), S(3600), 0, 1000));
		Assert.Empty(ChapterBulbs.Layout(Chapters(100), 0, 0, 1000));
		Assert.Empty(ChapterBulbs.Layout(Chapters(100), S(3600), 0, 0));
		Assert.Empty(ChapterBulbs.Layout(Chapters(100), S(3600), 0, double.NaN));
		Assert.Empty(ChapterBulbs.Layout([], S(3600), 0, 1000));
	}

	[Fact]
	public void TwoChaptersAFewPixelsApart_AreOneBulb_TheFirstKept()
	{
		// 1000 px over 3600 s: 2.5 s is 0.7 px
		var bulbs = ChapterBulbs.Layout(Chapters(600, 602.5, 1200), S(3600), 0, 1000);

		Assert.Equal(["C1", "C3"], bulbs.Select(b => b.Name));
	}

	[Fact]
	public void TenThousandChapters_GiveAtMostTheCap_AndFinishAtOnce()
	{
		var starts = Enumerable.Range(1, 10_000).Select(i => i * 0.5).ToArray();
		var watch = System.Diagnostics.Stopwatch.StartNew();

		var bulbs = ChapterBulbs.Layout(Chapters(starts), S(5000), S(10), 1500);

		Assert.InRange(bulbs.Count, 1, ChapterBulbs.MostBulbs);
		Assert.True(watch.ElapsedMilliseconds < 2000);
		Assert.All(bulbs.Zip(bulbs.Skip(1)), p => Assert.True((p.Second.Fraction - p.First.Fraction) * 1500 >= ChapterBulbs.MinGap - 1e-6));
	}

	[Fact]
	public void OneChapter_AndAnUnorderedList_Work()
	{
		Assert.Single(ChapterBulbs.Layout(Chapters(900), S(3600), 0, 800));
		var shuffled = ChapterBulbs.Layout(Chapters(1800, 600), S(3600), 0, 1000);
		Assert.True(shuffled[0].Fraction < shuffled[1].Fraction);
	}

	[Theory]
	[InlineData(true, true, 3, 1200, true)]
	[InlineData(false, true, 3, 1200, false)] // playing: no column
	[InlineData(true, false, 3, 1200, false)] // bars down
	[InlineData(true, true, 0, 1200, false)] // no chapters: nothing to show, no empty column
	[InlineData(true, true, 3, 700, false)] // a narrow window keeps the video
	public void TheColumn_ShowsOnlyPausedWithBarsAndChapters(bool paused, bool bars, int count, double width, bool shows) =>
		Assert.Equal(shows, ChapterBulbs.ColumnShows(paused, bars, count, width));

	[Theory]
	[InlineData(1392, 1104)]
	[InlineData(720, 432)]
	[InlineData(300, 160)] // a short window: the list scrolls, it never collapses
	[InlineData(0, 160)]
	public void TheColumn_StaysClearOfTheBars_AndScrollsPastThat(double player, double expected) =>
		Assert.Equal(expected, ChapterBulbs.ColumnMaxHeight(player));

	[Fact]
	public void TheCurrentIndex_IsMinusOneBeforeTheFirst()
	{
		var chapters = Chapters(60, 600);
		Assert.Equal(-1, ChapterBulbs.CurrentIndex(chapters, S(10)));
		Assert.Equal(0, ChapterBulbs.CurrentIndex(chapters, S(60)));
		Assert.Equal(1, ChapterBulbs.CurrentIndex(chapters, S(9999)));
		Assert.Equal(-1, ChapterBulbs.CurrentIndex([], S(5)));
	}

	[Fact]
	public void ColumnKey_SeesANewName_OnTheSameStart()
	{
		var a = PlayerChapters.From([new ChapterInfo { Name = "Opening", StartPositionTicks = 100 }], 0);
		var b = PlayerChapters.From([new ChapterInfo { Name = "Intro", StartPositionTicks = 100 }], 0);

		Assert.NotEqual(ChapterBulbs.ColumnKey(a), ChapterBulbs.ColumnKey(b));
		Assert.Equal(ChapterBulbs.ColumnKey(a), ChapterBulbs.ColumnKey(PlayerChapters.From([new ChapterInfo { Name = "Opening", StartPositionTicks = 100 }], 50)));
	}
}
