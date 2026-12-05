using System.Globalization;
using FluentFin.Core.Journal;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Core.Tests.Journal;

/// <summary>
/// Nixie 1.12 review (Minor): the Journal read Silo's ratings list at every sign-in (up to 25 pages) and the index read it too. A sync of the
/// Journal's own (the sign-in's, the one after a play's report) now reads it at most once a local day: once synced today it uses the day's list
/// kept in this run (<see cref="IServerRatings.ReadToday"/>), else sends only what this PC owes, so a local change still goes at once. The
/// Diary's Sync reads it again. (The list shared with the index: SiloRecsReadTests and SiloRatingsDayTests.)
/// </summary>
[Collection(CollectionNamesSerial.Name)] // ItemUserData.Refused is one static event
public sealed class JournalRatingsOnceADayTests : IDisposable
{
	private readonly TempJournal _journal = new();

	public JournalRatingsOnceADayTests()
	{
		_journal.Server.KeepsRatings = true;
		_journal.Server.RatingClock = () => _journal.Clock.GetUtcNow();
	}

	public void Dispose() => _journal.Dispose();

	private static readonly Guid Heat = Guid.Parse("11111111-0000-0000-0000-00000000c401");
	private static readonly Guid Ronin = Guid.Parse("11111111-0000-0000-0000-00000000c402");

	private static RatedItem Film(Guid id, string name) => new(id, RatedItemKind.Movie, null, name);

	private JournalProfile Alice => TempJournal.Alice;

	private int ListReads => _journal.Server.Calls.Count(x => x == "silo-ratings");

	private Task<JournalRatingsResult?> Daily() => JournalRatingsSync.RunAsync(_journal.Service, Alice, NullLogger.Instance, daily: true);

	[Fact]
	public async Task TheSignInsSync_ReadsTheListOnceALocalDay_TheDiarysSyncReadsItAgain()
	{
		_journal.Server.OnServer[Heat] = new ServerRating(Heat, RatedItemKind.Movie, 8, _journal.Clock.GetUtcNow());

		await _journal.NewSync().SyncAsync(daily: true); // the day's first sign-in
		Assert.Equal(1, ListReads);
		Assert.Equal(8, _journal.Store.GetRating(Alice, Heat)?.Value);

		_journal.Clock.Advance(TimeSpan.FromHours(3)); // a restart, a profile switched back: the same local day
		await _journal.NewSync().SyncAsync(daily: true);
		await Daily(); // after a play's report
		Assert.Equal(1, ListReads);

		await _journal.NewSync().SyncAsync(); // the Diary's Sync: read again
		Assert.Equal(2, ListReads);

		_journal.Clock.Advance(TimeSpan.FromDays(1)); // the next local day
		await _journal.NewSync().SyncAsync(daily: true);
		Assert.Equal(3, ListReads);
	}

	[Fact]
	public async Task SyncedToday_ARatingOwed_StillGoes_AndNothingIsTakenOrCleared()
	{
		_journal.Server.OnServer[Heat] = new ServerRating(Heat, RatedItemKind.Movie, 8, _journal.Clock.GetUtcNow());
		Assert.True((await Daily())!.Completed);
		Assert.Equal(1, ListReads);

		// a change Silo didn't take: owed
		_journal.Server.RefuseRatings = true;
		await _journal.Service.SetRatingAsync(Film(Ronin, "Ronin"), 6);
		Assert.Equal([Ronin], _journal.Store.OwedRatings(Alice));
		_journal.Server.RefuseRatings = false;
		_journal.Server.OnServer.TryRemove(Heat, out _); // cleared in Silo's own app meanwhile: seen tomorrow, not now

		_journal.Clock.Advance(TimeSpan.FromHours(1));
		var later = await Daily();

		Assert.True(later!.Completed);
		Assert.Equal(1, ListReads); // the list isn't read again today
		Assert.Equal(1, later.Sent);
		Assert.Empty(_journal.Store.OwedRatings(Alice));
		Assert.Equal(6, _journal.Server.OnServer[Ronin].Rating);
		Assert.Equal(8, _journal.Store.GetRating(Alice, Heat)?.Value); // not cleared from today's list
	}

	[Fact]
	public async Task ALocalChange_IsSentAtOnce_NotHeldForTheDaysRead()
	{
		await Daily();
		var reads = ListReads;

		Assert.True(await _journal.Service.SetRatingAsync(Film(Heat, "Heat"), 9));

		Assert.Equal(9, _journal.Server.OnServer[Heat].Rating);
		Assert.Equal(reads, ListReads);
	}

	// the 1.12 bug hunt's m3: the Diary's Sync said "Synced" when Silo's ratings list couldn't be read
	[Fact]
	public async Task TheDiarysSync_SaysTheRatingsWerentSynced_WhenSilosListCouldntBeRead()
	{
		var diary = new DiaryViewModel(_journal.Service, _journal.NewSync(), Moq.Mock.Of<FluentFin.Core.Services.INavigationServiceCore>(), NullLogger<DiaryViewModel>.Instance)
		{
			TimeZone = TimeZoneInfo.Utc,
			Culture = CultureInfo.GetCultureInfo("en-US"),
		};
		_journal.Server.RatingsUnread = true;

		await diary.SyncCommand.ExecuteAsync(null);

		Assert.StartsWith("Synced ", diary.StatusText, StringComparison.Ordinal); // the episodes' part did
		Assert.True(diary.HasError);
		Assert.Equal("Your ratings of films and shows weren't synced: Silo didn't answer just now. They're kept on this PC. Press Sync to try again.", diary.ErrorText);

		_journal.Server.RatingsUnread = false;
		await diary.SyncCommand.ExecuteAsync(null);
		Assert.False(diary.HasError);
		Assert.Null(diary.ErrorText);
	}

	[Fact]
	public async Task OnJellyfin_TheDiarysSync_SaysNothingOfRatings()
	{
		_journal.Server.KeepsRatings = false;
		_journal.Server.RatingsUnread = true;
		var result = await _journal.NewSync().SyncAsync();
		Assert.True(result.Completed);
		Assert.False(result.RatingsNotSynced);
	}

	[Fact]
	public async Task SyncedToday_TheDaysListKeptInThisRun_IsUsed_WithNoRequest()
	{
		await Daily();
		var reads = ListReads;
		_journal.Server.Today = new ServerRatings([new ServerRating(Ronin, RatedItemKind.Movie, 3, _journal.Clock.GetUtcNow())], Whole: true);

		_journal.Clock.Advance(TimeSpan.FromHours(1));
		await Daily();

		Assert.Equal(reads, ListReads);
		Assert.Equal(3, _journal.Store.GetRating(Alice, Ronin)?.Value); // taken from the day's list
	}
}
