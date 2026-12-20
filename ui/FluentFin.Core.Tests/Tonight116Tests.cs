using FluentFin.Core.Contracts.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Moq;

namespace FluentFin.Core.Tests;

public class Tonight116Tests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 15, 20, 0, 0, TimeSpan.Zero);

	private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

	private static IndexEntry Title(int n, IndexKind kind, params string[] genres) => new()
	{
		Id = Id(n), Name = $"T{n}", Kind = kind, PrimaryTag = "p", Genres = genres, Rating = 6 + (n % 30 / 10.0), Year = 2000 + (n % 20),
	};

	// 40 films and 40 shows not watched, and three shows with history: 1 replayed, 2 watched a little, 3 long ago
	private static IndexSnapshot Index(Func<IndexEntry, IndexEntry>? change = null)
	{
		var entries = Enumerable.Range(1, 3).Select(n => Title(n, IndexKind.Series, "Crime", "Drama"))
			.Concat(Enumerable.Range(10, 40).Select(n => Title(n, IndexKind.Series, n % 2 == 0 ? ["Crime", "Drama"] : ["Comedy"])))
			.Concat(Enumerable.Range(100, 40).Select(n => Title(n, IndexKind.Movie, n % 2 == 0 ? ["Action"] : ["Comedy"])))
			.Select(x => change?.Invoke(x) ?? x).ToList();
		var plays = new Dictionary<Guid, SeriesPlays>
		{
			[Id(1)] = new(20, Now.AddDays(-3), 12),
			[Id(2)] = new(25, Now.AddDays(-400)),
			[Id(3)] = new(4, Now.AddDays(-2)),
		};
		return new IndexSnapshot([], entries, plays, false, Now);
	}

	private static List<Guid> Shown(Tonight made) => [.. made.Rows.SelectMany(x => x.Titles).Select(x => x.Id)];

	[Fact]
	public void TheAnchor_IsTheShowGoneBackTo_AndItsRowSaysSo()
	{
		var made = Tonight.Make(Index(), Now);

		Assert.Equal(Id(1), made.Anchor!.Id);
		Assert.Equal("You keep going back to T1. Try these.", made.Rows[0].Title);
		Assert.Equal(Tonight.RowsMost, made.Rows.Count);
	}

	private static IndexSnapshot NoReplays() =>
		Index() with { SeriesPlays = Index().SeriesPlays.ToDictionary(x => x.Key, x => x.Value with { Replays = 0 }) };

	[Fact]
	public void Silo_NoPlayCounts_NoReplays_NoKeepGoingBackClaim()
	{
		// shows with many episodes watched once: nothing in the data says "again"
		var made = Tonight.Make(NoReplays(), Now);

		Assert.Null(made.Anchor);
		Assert.DoesNotContain(made.Rows, x => x.Key == "rewatch" || x.Title.Contains("keep going back"));
		Assert.NotEmpty(made.Picks);
		Assert.All(made.Picks, x => Assert.DoesNotContain("keep going back", x.Reason));
	}

	[Fact]
	public void AFilmWatchedTwice_StillMakesTheAnchor_WhenNoShowReplayed()
	{
		var made = Tonight.Make(NoReplays() with { Entries = [.. NoReplays().Entries.Select(x => x.Id == Id(100) ? x with { Played = true, PlayCount = 2, LastPlayed = Now.AddDays(-1) } : x)] }, Now);

		Assert.Equal(Id(100), made.Anchor!.Id);
	}

	[Fact]
	public void EmptyLibrary_AndAllWatched_MakeNothing()
	{
		Assert.Empty(Tonight.Make(new IndexSnapshot([], [], new Dictionary<Guid, SeriesPlays>(), false, Now), Now).Picks);
		var watched = Index(x => x with { Played = true, PlayCount = 1 });
		var made = Tonight.Make(watched, Now);

		Assert.Empty(made.Picks);
		Assert.Empty(made.Rows);
	}

	[Fact]
	public void OnlyUnwatched_EachTitleOnce()
	{
		var made = Tonight.Make(Index(), Now);
		var ids = Shown(made);

		Assert.Equal(ids.Count, ids.Distinct().Count());
		Assert.DoesNotContain(made.Picks[0].Title.Id, ids);
		foreach (var watched in new[] { Id(1), Id(2), Id(3) })
		{
			Assert.DoesNotContain(watched, ids);
			Assert.DoesNotContain(made.Picks, x => x.Title.Id == watched);
		}

		Assert.All(made.Picks, x => Assert.DoesNotContain(x.Title.Id, ids));
		Assert.All(made.Picks, x => Assert.NotEqual("", x.Reason));
	}

	[Fact]
	public void TheSameAllDay_AnotherChoiceTheNextDay()
	{
		var today = Tonight.Make(Index(), Now);
		var later = Tonight.Make(Index(), Now.AddHours(2));
		var days = Enumerable.Range(1, 5).Select(d => Tonight.Make(Index(), Now.AddDays(d))).ToList();

		Assert.Equal(Shown(today), Shown(later));
		Assert.Equal(today.Picks[0].Title.Id, later.Picks[0].Title.Id);
		Assert.Contains(days, x => x.Picks[0].Title.Id != today.Picks[0].Title.Id);
		Assert.Contains(days, x => !Shown(x).SequenceEqual(Shown(today)));
	}

	[Fact]
	public void AFinishedTitle_DropsOut()
	{
		var before = Tonight.Make(Index(), Now);
		var gone = before.Rows.SelectMany(x => x.Titles).First(x => x.Kind == IndexKind.Movie).Id;
		var picked = before.Picks[0].Title.Id;

		var after = Tonight.Make(Index(x => x.Id == gone || x.Id == picked ? x with { Played = true, PlayCount = 1 } : x), Now);

		Assert.DoesNotContain(gone, Shown(after));
		Assert.DoesNotContain(after.Picks, x => x.Title.Id == picked || x.Title.Id == gone);
	}

	[Fact]
	public async Task Another_MovesOnThroughTheDaysPicks()
	{
		var client = new Mock<IJellyfinClient>();
		var vm = new CollectionsViewModel(client.Object, null!, null!, null!);
		var made = Tonight.Make(Index(), Now);
		vm.ShowTonight(made);
		var first = vm.Pick!.Dto.Id;

		await vm.Another();
		var second = vm.Pick!.Dto.Id;
		await vm.Another();

		Assert.Equal(made.Picks[0].Title.Id, first);
		Assert.Equal(made.Picks[1].Title.Id, second);
		Assert.Equal(made.Picks[2].Title.Id, vm.Pick!.Dto.Id);
	}

	[Fact]
	public void TheFirstRead_KeepsThePicksSpace_UntilThePickComes_NeverLetGoInBetween()
	{
		var vm = new CollectionsViewModel(new Mock<IJellyfinClient>().Object, null!, null!, null!);
		var seen = new List<bool>();
		vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CollectionsViewModel.ShowsPickSpace)) { seen.Add(vm.ShowsPickSpace); } };

		vm.PickPending = true;
		Assert.True(vm.ShowsPickSpace);
		Assert.False(vm.HasPick);

		vm.ShowTonight(Tonight.Make(Index(), Now));

		Assert.True(vm.HasPick);
		Assert.False(vm.PickPending);
		Assert.True(vm.ShowsPickSpace);
		Assert.DoesNotContain(false, seen);
	}

	[Fact]
	public void TheFirstRead_WithNoPick_LetsTheSpaceGoWhenItEnds()
	{
		var vm = new CollectionsViewModel(new Mock<IJellyfinClient>().Object, null!, null!, null!);
		vm.PickPending = true;

		vm.ShowTonight(Tonight.None);

		Assert.False(vm.HasPick);
		Assert.False(vm.PickPending);
		Assert.False(vm.ShowsPickSpace);
	}
}
