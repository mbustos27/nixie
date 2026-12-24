using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.3: a profile whose next episodes are in Silo's Continue Watching row (its Next Up mode "combined": no Next Up row listed).
/// Home's Next up is those cards (it was always empty: Drive-in's sign said "Nothing up next", Classic had no Next up row), Continue
/// watching keeps the titles under way, and a hide or a removal tells Silo what it was told before the cards moved. The same five cards as
/// the separate mode's tests, in one section, newest activity first.
/// </summary>
public sealed partial class SiloHomeHideTests
{
	[Fact]
	public async Task Combined_HomeShowsTheRowsNextEpisodesAsNextUp_OneCardAShow_InEveryThemesList()
	{
		_combined = true;
		var home = await Home();

		Assert.Equal(["The Twilight Zone", "Heat"], Names(home.ContinueItems));
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems)); // The Twilight Zone once on Home: it's under way
		Assert.True(home.HasNextUpItems); // Classic's Next up row shows
		// Drive-in: the sign's list (it said "Nothing up next" over an empty one)
		Assert.Equal(2, home.DriveInUpNextCount);
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.DriveInUpNext()));
		// Cinematic's and Editorial's one Up next: Continue watching, then Next up, no title twice
		Assert.Equal(["The Twilight Zone", "Heat", "Severance", "Breaking Bad"], Names(home.UpNext.Items));
		Assert.True(home.UpNext.IsNextUp(home.NextUpItems[0]));
		Assert.False(home.UpNext.IsNextUp(home.ContinueItems[0]));
		// See all: the row's cards, and nothing more to read (Silo's row is read whole)
		var all = home.NextUpSeeAllRequest();
		Assert.Equal(["Severance", "Breaking Bad"], Names(all.Items));
		Assert.Null(all.Rest);
		Assert.Equal(4, home.UpNextSeeAllRequest().Items.Count);

		// a next episode has no resume point: no Remove from Continue watching on its menu, and the hide is offered
		var next = home.NextUpItems[0].Dto;
		Assert.Null(ContinueWatchingRows.RowOf(next));
		Assert.True(home.CanHideShow(next));
		Assert.NotNull(ContinueWatchingRows.RowOf(home.ContinueItems[0].Dto)); // the episode under way keeps its Remove
	}

	[Fact]
	public async Task Combined_HidingANextEpisode_NamesNextUpsRowAndTheShow_AndTheUndoTheSame()
	{
		_combined = true;
		var home = await Home();
		var card = home.NextUpItems[0];

		await home.HideShow(card.Dto);

		Assert.Equal(["Breaking Bad"], Names(home.NextUpItems));
		Assert.Equal(["The Twilight Zone", "Heat"], Names(home.ContinueItems));
		Assert.Equal([$"PUT /api/v2/home/dismissals/next_up/{Severance}"], Writes); // as Silo's own page hides a next episode of that row
		Assert.Equal("""{"series_id":"series-tvdb-371980"}""", _silo.Sent.Last().Body);
		Assert.Same(card, home.Notice!.Card);

		// Home asked again later: Silo keeps the show hidden
		_clock.Advance(TimeSpan.FromHours(1));
		var again = await Home();
		Assert.Equal(["Breaking Bad"], Names(again.NextUpItems));

		await home.UndoRemoval();

		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems)); // back at its place
		Assert.Equal($"DELETE /api/v2/home/dismissals/next_up/{Severance}", Writes.Last());
	}

	[Fact]
	public async Task Combined_HidingTheEpisodeUnderWay_NamesContinueWatchingsRow_AndItsNextEpisodeDoesntComeUp()
	{
		_combined = true;
		var home = await Home();

		await home.HideShow(Of(home.ContinueItems, "The Twilight Zone"));

		Assert.Equal(["Heat"], Names(home.ContinueItems));
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems)); // the whole show is hidden: its next episode stays out
		Assert.Equal([$"PUT /api/v2/home/dismissals/continue_watching/{Zone}"], Writes);
		Assert.Equal("""{"progress_updated_at":"2026-12-02T07:30:51.000Z"}""", _silo.Sent.Last().Body);
	}

	[Fact]
	public async Task Combined_RemovingTheEpisodeUnderWay_BringsItsShowsNextEpisodeUp_AtSilosPlace_AndUndoTakesItBack()
	{
		_combined = true;
		var home = await Home();

		await home.RemoveFromContinueWatching(Of(home.ContinueItems, "The Twilight Zone"));

		Assert.Equal(["Heat"], Names(home.ContinueItems));
		// the show is in Continue watching no longer: the next episode Silo's row holds of it shows, where Silo has it
		Assert.Equal(["Severance", "The Twilight Zone", "Breaking Bad"], Names(home.NextUpItems));
		Assert.Equal([$"DELETE /api/v2/progress/{Zone}/position"], Writes); // the resume point only: no dismissal

		await home.UndoRemoval();

		Assert.Equal(["The Twilight Zone", "Heat"], Names(home.ContinueItems));
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems)); // the show once on Home again
	}

	[Fact]
	public async Task Combined_ARowOfTitlesUnderWayOnly_LeavesNextUpEmpty()
	{
		_combined = true;
		_dropped.UnionWith(["series-tvdb-371980", "series-tvdb-81189"]); // Silo holds no next episode but the one of the show under way
		var home = await Home();

		Assert.Equal(["The Twilight Zone", "Heat"], Names(home.ContinueItems));
		Assert.Empty(home.NextUpItems); // the show under way is on Home once
		Assert.False(home.HasNextUpItems);
		Assert.Equal(0, home.DriveInUpNextCount); // Drive-in's sign may say "Nothing up next"
		Assert.False(home.IsNextUpLoading);
	}
}
