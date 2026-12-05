using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 review (Minor): the profile's ratings list, read once a local day and shared by the Journal and the library index. Two asking at
/// once make one read; a read that fails is kept for no one (the other reads itself); a read a change crossed, or one a profile switch cut
/// across, isn't kept; Nixie's own changes are laid over the kept list.
/// </summary>
public sealed class SiloRatingsDayTests
{
	private static readonly DateTimeOffset Morning = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

	private sealed class Time(DateTimeOffset now) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = now;

		public override DateTimeOffset GetUtcNow() => Now;

		public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
	}

	private static SiloRatingsList List(params (string Id, int Rating)[] items) =>
		new([.. items.Select(x => new SiloRatingEntry(x.Id, x.Rating, Morning))], Whole: true, Morning);

	[Fact]
	public async Task TwoAskingAtOnce_MakeOneRead()
	{
		var day = new SiloRatingsDay(new Time(Morning));
		var answer = new TaskCompletionSource<SiloRatingsList?>();
		var reads = 0;
		Task<SiloRatingsList?> Read(CancellationToken _)
		{
			Interlocked.Increment(ref reads);
			return answer.Task;
		}

		var journal = day.GetAsync("p", Read, fresh: false, null, CancellationToken.None);
		var index = day.GetAsync("p", Read, fresh: false, null, CancellationToken.None);
		answer.SetResult(List(("movie-tmdb-603", 8)));

		Assert.Same(await journal, await index);
		Assert.Equal(1, reads);
		Assert.Same(await journal, day.Today("p"));
		Assert.Null(day.Today("another profile"));
	}

	[Fact]
	public async Task AReadThatFails_IsKeptForNoOne_TheOneWaitingReadsItself()
	{
		var day = new SiloRatingsDay(new Time(Morning));
		var first = new TaskCompletionSource<SiloRatingsList?>();
		var reads = 0;
		var failing = day.GetAsync("p", _ => { reads++; return first.Task; }, fresh: false, null, CancellationToken.None);
		var waiting = day.GetAsync("p", _ => { reads++; return Task.FromResult<SiloRatingsList?>(List(("movie-tmdb-1", 4))); }, fresh: false, null, CancellationToken.None);

		first.SetResult(null); // a page couldn't be read

		Assert.Null(await failing);
		Assert.Equal(4, (await waiting)!.Items.Single().Rating);
		Assert.Equal(2, reads);
	}

	[Fact]
	public async Task AChangeWhileTheListIsRead_KeepsThatReadFromBeingKept_AndAChangeAfterIsLaidOver()
	{
		var time = new Time(Morning);
		var day = new SiloRatingsDay(time);
		var answer = new TaskCompletionSource<SiloRatingsList?>();
		var reading = day.GetAsync("p", _ => answer.Task, fresh: false, null, CancellationToken.None);

		day.Rated("p", "movie-tmdb-603", 3); // sent while the list was being read: the list may not hold it
		answer.SetResult(List(("movie-tmdb-603", 8)));
		await reading;

		Assert.Null(day.Today("p"));

		await day.GetAsync("p", _ => Task.FromResult<SiloRatingsList?>(List(("movie-tmdb-603", 3), ("movie-tmdb-604", 7))), fresh: false, null, CancellationToken.None);
		time.Now += TimeSpan.FromMinutes(1);
		day.Rated("p", "movie-tmdb-604", 0);
		day.Rated("p", "movie-tmdb-27205", 10);

		Assert.Equal([("movie-tmdb-27205", 10), ("movie-tmdb-603", 3)], day.Today("p")!.Items.Select(x => (x.ContentId, x.Rating)));
		Assert.Equal(time.Now, day.Today("p")!.Items[0].RatedAt);
	}

	[Fact]
	public async Task AReadAProfileSwitchCutAcross_IsNotKept_AndTheNextLocalDayReadsAgain()
	{
		var time = new Time(Morning);
		var day = new SiloRatingsDay(time);

		await day.GetAsync("p", _ => Task.FromResult<SiloRatingsList?>(List(("movie-tmdb-1", 5))), fresh: false, () => false, CancellationToken.None);
		Assert.Null(day.Today("p"));

		await day.GetAsync("p", _ => Task.FromResult<SiloRatingsList?>(List(("movie-tmdb-1", 5))), fresh: false, () => true, CancellationToken.None);
		Assert.NotNull(day.Today("p"));

		time.Now += TimeSpan.FromDays(1);
		Assert.Null(day.Today("p"));
		var reads = 0;
		await day.GetAsync("p", _ => { reads++; return Task.FromResult<SiloRatingsList?>(List(("movie-tmdb-1", 6))); }, fresh: false, null, CancellationToken.None);
		Assert.Equal(1, reads);
	}
}
