using System.Globalization;
using System.Text.RegularExpressions;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.11, 1.23.10's known issues on a library, over the real <see cref="SiloClient"/> and the test-only Silo of
/// <see cref="Libraries12310Tests"/>:
/// <list type="bullet">
/// <item>a pause the server asked for says so while it is waited out, and beside a read it stopped (it looked like a load that is stuck);</item>
/// <item>leaving during a waited pause asks nothing more;</item>
/// <item>a page that is several requests to Silo comes through a server that asks for a pause before they are all in.</item>
/// </list>
/// </summary>
public sealed partial class Libraries12310Tests
{
	// a wait of over 10 s (a pause Silo asked for) is held until the test lets it go; shorter ones pass at once, as in the other tests
	private (Task Entered, TaskCompletionSource Gate) HoldLongWaits()
	{
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_budget.Delay = async (wait, cancellationToken) =>
		{
			if (wait > TimeSpan.FromSeconds(10))
			{
				entered.TrySetResult();
				await gate.Task.WaitAsync(cancellationToken);
			}

			lock (_waited)
			{
				_waited.Add(wait);
			}

			Interlocked.Add(ref _now, (long)wait.TotalMilliseconds + 1);
		};
		return (entered.Task, gate);
	}

	private static async Task<string> TextBecomes(UiThread ui, Func<string> read, Func<string, bool> so)
	{
		var text = "";
		for (var i = 0; i < 500; i++)
		{
			text = await ui.Invoke(read);
			if (so(text))
			{
				break;
			}

			await Task.Delay(10);
		}

		return text;
	}

	// a wait that ends after midnight names the day: these tests must pass at 11:50 PM too
	private static string Time => @"\d{1,2}:\d\d\s?[AP]M( tomorrow)?";

	[Theory]
	[InlineData(30, false)] // up to a minute: "a moment"
	[InlineData(90, true)] // longer: until when, by this PC's clock
	public async Task WhileAPauseSiloAskedForIsWaitedOut_TheCountSaysNixieIsWaiting_AndGoesOnAfter(int seconds, bool untilWhen)
	{
		var (entered, gate) = HoldLongWaits();
		_refuses = asked => asked == 5 ? new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(seconds), code: "rate_limited") : null;
		var (ui, vm) = await OpenBig();
		using var _ = ui;
		await entered.WaitAsync(TimeSpan.FromSeconds(30));

		// what the person sees while the pause runs: who asked, until when, and how far the library came; never a bare "Loading…"
		var wait = untilWhen ? $"{Regex.Escape(Server)} asked {AppIdentity.Name} to wait until {Time}" : $"{Regex.Escape(Server)} asked {AppIdentity.Name} to wait a moment";
		var text = await TextBecomes(ui, () => vm.LibraryCountText, x => x.Contains("asked", StringComparison.Ordinal));
		Assert.Matches($"^{wait} · [0-9,]+ of 6,000 movies so far$", text);
		var (more, stopped, offered, spoken, editorial, count) = await ui.Invoke(() => (vm.IsLoadingMore, vm.LoadStopped, vm.CanLoadRest, vm.CountText, vm.EditorialSummary(), vm.Items.Count));
		Assert.Equal((true, false, false), (more, stopped, offered));
		Assert.Equal(text, spoken); // the count the other themes say
		Assert.Matches($"^{wait} · {count:N0} of 6,000 films so far$", editorial);
		Assert.DoesNotContain("Loading", text + editorial, StringComparison.Ordinal);
		Assert.DoesNotContain("your server", text, StringComparison.OrdinalIgnoreCase);

		// with a filter on, the count of the titles shown says it too
		await ui.Invoke(() => vm.Filter.Unwatched = true);
		Assert.Matches($"^{wait} · [0-9,]+ of [0-9,]+ movies so far$", await ui.Invoke(() => vm.CountText));
		await ui.Invoke(() => vm.Filter.Unwatched = false);

		// the pause over: the count goes on as a load's, and ends whole
		gate.SetResult();
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(60));
		Assert.Equal((false, false, Big, "6,000 movies"), await ui.Invoke(() => (vm.IsLoadingMore, vm.LoadStopped, vm.Items.Count, vm.LibraryCountText)));
		Assert.DoesNotContain("asked", await ui.Invoke(vm.EditorialSummary), StringComparison.Ordinal);
	}

	[Fact]
	public async Task AReadStoppedByAPauseStillRunning_SaysWhy_AndUntilWhen_BesideLoadTheRest_AndAPressThatWaitsSaysItWaits()
	{
		var pause = LibraryPageReader.AskedPauseMost * 2; // longer than a press waits: Load the rest stops again at once
		_refuses = asked => asked == 5 ? new SiloException(SiloFailure.Busy, 429, pause, code: "rate_limited") : null;
		var (ui, vm) = await OpenBig();
		using var _ = ui;
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(60));

		var wait = $"{Regex.Escape(Server)} asked {AppIdentity.Name} to wait until {Time}";
		var (text, editorial, offered, count) = await ui.Invoke(() => (vm.LibraryCountText, vm.EditorialSummary(), vm.CanLoadRest, vm.Items.Count));
		Assert.True(offered);
		Assert.Matches($"^{count:N0} of 6,000 movies · the rest didn't load · {wait}$", text);
		Assert.Matches($"^{count:N0} of 6,000 films · the rest didn't load · {wait}$", editorial);

		// pressed while the pause is longer than a press waits: it stops again at once, and the page still says why and until when
		await ui.Run(async () =>
		{
			vm.LoadRest();
			await vm.RestLoaded;
		}).WaitAsync(TimeSpan.FromSeconds(30));
		Assert.Matches($"^{count:N0} of 6,000 movies · the rest didn't load · {wait}$", await ui.Invoke(() => vm.LibraryCountText));
		Assert.True(await ui.Invoke(() => vm.CanLoadRest));

		// five minutes left: a press waits them out, and says so while it does
		Interlocked.Add(ref _now, (long)(pause - TimeSpan.FromMinutes(5)).TotalMilliseconds);
		var (entered, gate) = HoldLongWaits();
		await ui.Invoke(() =>
		{
			vm.LoadRest();
			return true;
		});
		await entered.WaitAsync(TimeSpan.FromSeconds(30));
		var waiting = await TextBecomes(ui, () => vm.LibraryCountText, x => x.EndsWith("so far", StringComparison.Ordinal));
		Assert.Matches($"^{wait} · {count:N0} of 6,000 movies so far$", waiting);
		Assert.False(await ui.Invoke(() => vm.CanLoadRest));

		gate.SetResult();
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(60));
		Assert.Equal((Big, "6,000 movies"), await ui.Invoke(() => (vm.Items.Count, vm.LibraryCountText)));
	}

	// the 1.23.10 review's Minor 7: no test left the page during a waited pause
	[Fact]
	public async Task LeavingTheLibraryDuringAWaitedPause_EndsTheWait_AndAsksNothingMore()
	{
		var (entered, gate) = HoldLongWaits();
		_refuses = asked => asked == 5 ? new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(90), code: "rate_limited") : null;
		var (ui, vm) = await OpenBig();
		using var _ = ui;
		await entered.WaitAsync(TimeSpan.FromSeconds(30));
		var asked = _pagesAsked;

		await ui.Run(vm.OnNavigatedFrom);
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(30)); // the wait ended with the page, not with the pause
		gate.SetResult(); // (the pause over, later: nobody reads on)
		await Task.Delay(300);

		Assert.Equal(asked, _pagesAsked);
		lock (_waited)
		{
			Assert.DoesNotContain(_waited, x => x > TimeSpan.FromSeconds(10)); // the 90 s were never waited out
		}
	}

	// the 1.23.10 review's Minor 6: a page of 1,000 titles is five requests to Silo. A server that asks for a pause after three was asked the
	// same three again after each pause, three times, and the read stopped; Load the rest did the same
	[Fact]
	public async Task APageThatIsSeveralRequests_OnAServerThatPausesBeforeTheyAreThrough_IsAskedSmaller_AndComes()
	{
		_fake.List = FakeSiloCatalog.Films(Big);
		var movies = await Movies();
		_pagesAsked = 0;
		var reader = new LibraryPageReader(_client, movies);
		Assert.NotNull(await reader.ReadFirstAsync());
		while (reader.Size < LibraryPageReader.MaxPageSize)
		{
			Assert.NotNull(await reader.ReadNextAsync()); // (fast pages grow to the largest)
		}

		var before = reader.Next;
		var since = 0;
		_refuses = _ =>
		{
			if (++since <= 3)
			{
				return null;
			}

			since = 0;
			return new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(30), code: "rate_limited");
		};

		var page = await reader.ReadNextAsync().WaitAsync(TimeSpan.FromSeconds(30));

		Assert.False(reader.HasFailed, "the page never came: asked whole again after every pause");
		Assert.Equal(LibraryPageReader.MaxPageSize / 2, page!.Count);
		Assert.Equal(before + page.Count, reader.Next);
		lock (_waited)
		{
			Assert.Equal(2, _waited.Count(x => x > TimeSpan.FromSeconds(10))); // whole, whole again, then half as large
		}
	}
}

/// <summary>
/// Nixie 1.23.11: the library page on any server (a mocked client).
/// <list type="bullet">
/// <item>1.23.10's known issue "a library read that stops on an error (not a pause) gets no Load the rest button": it does now.</item>
/// <item>The 1.23.10 review's Minor 3: a title marked watched reaches the strip's Unwatched name and tells Editorial's line.</item>
/// <item>The words of a pause (<see cref="LibraryBrowse.WaitWords"/>).</item>
/// </list>
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class LibraryRead12311Tests
{
	private const int Count = 1_500;

	private static readonly BaseItemDto Movies = new() { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	private readonly BaseItemDto[] _films = [.. Enumerable.Range(0, Count).Select(i => new BaseItemDto
	{
		Id = Guid.NewGuid(),
		Name = $"Film {i:D4}",
		Type = BaseItemDto_Type.Movie,
		UserData = new UserItemDataDto { Played = i % 2 == 0 },
	})];

	static LibraryRead12311Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	// a server whose pages from `from` on end as `fails` says (null: they come)
	private Mock<IJellyfinClient> Client(Func<int, Task<BaseItemDtoQueryResult?>?> fails)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, int, bool, CancellationToken>((_, start, limit, withTotal, _) =>
				fails(start) ?? Task.FromResult(LibraryPagesMock.Page(_films, start, limit, withTotal)));
		return client;
	}

	public enum Ends { ThrowsAtOnce, ThrowsLater, TimesOutByThrowing }

	[Theory]
	[InlineData(Ends.ThrowsAtOnce)]
	[InlineData(Ends.ThrowsLater)]
	[InlineData(Ends.TimesOutByThrowing)]
	public async Task ALibraryReadThatStopsOnAnError_SaysTheRestDidntLoad_OffersLoadTheRest_WhichReadsOnFromThere(Ends ends)
	{
		var broken = true;
		var askedBroken = 0;
		var client = Client(start =>
		{
			if (!broken || start < 300)
			{
				return null;
			}

			askedBroken++;
			return ends switch
			{
				Ends.ThrowsAtOnce => throw new InvalidOperationException("a page the client could not read"),
				Ends.ThrowsLater => Task.FromException<BaseItemDtoQueryResult?>(new System.Text.Json.JsonException("a page that is not what was asked")),
				_ => Task.FromException<BaseItemDtoQueryResult?>(new TaskCanceledException("the request's own limit")),
			};
		});
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object));
		await ui.Run(() => vm.OnNavigatedTo(Movies)).WaitAsync(TimeSpan.FromSeconds(30));
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(30));

		// stopped, said so, with the way on; the error was a failed try like any other (asked three times)
		var (stopped, more, offered, text, count) = await ui.Invoke(() => (vm.LoadStopped, vm.IsLoadingMore, vm.CanLoadRest, vm.LibraryCountText, vm.Items.Count));
		Assert.Equal(300, count);
		Assert.Equal((true, false, true, "300 of 1,500 movies · the rest didn't load"), (stopped, more, offered, text));
		Assert.Equal(LibraryPageReader.Tries, askedBroken);
		Assert.Equal(LoadStatus.Loaded, vm.State.Status); // the titles that came stay, with no failure over them

		// still broken: a press tries again, stops again, and the button is still there
		await ui.Run(async () =>
		{
			vm.LoadRest();
			await vm.RestLoaded;
		}).WaitAsync(TimeSpan.FromSeconds(30));
		Assert.Equal((true, true, 300), await ui.Invoke(() => (vm.LoadStopped, vm.CanLoadRest, vm.Items.Count)));

		// the server answers again: the press reads on from where it stopped, every title once
		broken = false;
		await ui.Run(async () =>
		{
			vm.LoadRest();
			await vm.RestLoaded;
		}).WaitAsync(TimeSpan.FromSeconds(30));
		var after = await ui.Invoke(() => (vm.LoadStopped, vm.IsLoadingMore, vm.CanLoadRest, vm.LibraryCountText, vm.Items.Count, vm.Items.Select(x => x.Id).Distinct().Count()));
		Assert.Equal((false, false, false, "1,500 movies", Count, Count), after);
	}

	// the read can also end outside a page's request (here: the wait for a pause the server asked for throws): the same way on
	[Fact]
	public async Task ALibraryReadThatEndsOnAnErrorOutsideAPage_OffersLoadTheRestToo()
	{
		var pausing = true;
		var client = Client(start => pausing && start >= 300 ? Task.FromResult<BaseItemDtoQueryResult?>(null) : null);
		client.SetupGet(x => x.PauseAsked).Returns(() => pausing ? TimeSpan.FromSeconds(30) : TimeSpan.Zero);
		client.Setup(x => x.WaitOutPause(It.IsAny<CancellationToken>())).Returns(() => pausing ? Task.FromException(new InvalidOperationException("the wait broke")) : Task.CompletedTask);
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object));
		await ui.Run(() => vm.OnNavigatedTo(Movies)).WaitAsync(TimeSpan.FromSeconds(30));
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(30));

		var (stopped, more, offered, text) = await ui.Invoke(() => (vm.LoadStopped, vm.IsLoadingMore, vm.CanLoadRest, vm.LibraryCountText));
		Assert.Equal((true, false, true), (stopped, more, offered));
		Assert.StartsWith("300 of 1,500 movies · the rest didn't load", text, StringComparison.Ordinal);
		Assert.DoesNotContain("so far", text, StringComparison.Ordinal); // not left saying it waits

		pausing = false;
		await ui.Run(async () =>
		{
			vm.LoadRest();
			await vm.RestLoaded;
		}).WaitAsync(TimeSpan.FromSeconds(30));
		Assert.Equal((false, false, "1,500 movies", Count), await ui.Invoke(() => (vm.LoadStopped, vm.CanLoadRest, vm.LibraryCountText, vm.Items.Count)));
	}

	// the release review's Minor 4: the reader is past a page before it is put in the grid. If putting it in throws, "Load the rest" would
	// go on after it and the library would end short of that page, its count reading whole
	[Fact]
	public async Task AReadThatStopsWhileAPageIsPutInTheGrid_OffersNoLoadTheRest_SoNoPageIsSkipped()
	{
		var client = Client(_ => null);
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object));
		var throws = true;
		await ui.Invoke(() =>
		{
			// a listener of the page's that breaks as the second page's titles are counted
			vm.PropertyChanged += (_, e) =>
			{
				if (throws && e.PropertyName == nameof(LibraryViewModel.LibraryCountText) && vm.IsLoadingMore && vm.Items.Count > 300)
				{
					throws = false;
					throw new InvalidOperationException("a listener that broke");
				}
			};
			return true;
		});
		await ui.Run(() => vm.OnNavigatedTo(Movies)).WaitAsync(TimeSpan.FromSeconds(30));
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(30));

		var (stopped, more, offered, text, count) = await ui.Invoke(() => (vm.LoadStopped, vm.IsLoadingMore, vm.CanLoadRest, vm.LibraryCountText, vm.Items.Count));
		Assert.False(throws, "the listener never broke: the test checks nothing");
		Assert.Equal((true, false), (stopped, more));
		Assert.False(offered, "Load the rest would read on after the page that was not put in whole");
		Assert.InRange(count, 1, Count - 1);
		Assert.EndsWith("the rest didn't load", text, StringComparison.Ordinal); // said short, never whole
	}

	// the release review's Minor 2: the time a stopped read was asked to wait until stayed on the page after it had passed
	[Fact]
	public async Task AStoppedReadsWaitWords_GoWhenThePauseIsOver_LeavingThePlainStoppedCount_WithLoadTheRest()
	{
		var (left, over300) = (TimeSpan.Zero, false);
		var client = Client(start =>
		{
			if (start < 300 || over300)
			{
				return null;
			}

			left = TimeSpan.FromMinutes(5); // the server asks for a pause as the page from 300 is asked
			return Task.FromResult<BaseItemDtoQueryResult?>(null);
		});
		client.SetupGet(x => x.PauseAsked).Returns(() => left);
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object));
		var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var waits = new List<TimeSpan>();
		vm.WaitEndDelay = (wait, cancellationToken) =>
		{
			lock (waits)
			{
				waits.Add(wait);
			}

			return over.Task.WaitAsync(cancellationToken);
		};
		await ui.Run(() => vm.OnNavigatedTo(Movies)).WaitAsync(TimeSpan.FromSeconds(30));
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(30));

		var text = await ui.Invoke(() => vm.LibraryCountText);
		Assert.Matches(@"^300 of 1,500 movies · the rest didn't load · .+ asked \w+ to wait until \d{1,2}:\d\d\s?[AP]M$", text);
		Assert.True(await ui.Invoke(() => vm.CanLoadRest));
		_ = await ui.Invoke(vm.EditorialSummary); // (read again and again by the page: the end is waited for once)
		_ = await ui.Invoke(vm.EditorialSummary);
		lock (waits)
		{
			Assert.Equal([left + TimeSpan.FromSeconds(1)], waits);
		}

		// the pause is over: nobody pressed anything, and the page no longer names a time that has passed
		(left, over300) = (TimeSpan.Zero, true);
		over.SetResult();
		for (var i = 0; i < 500 && text.Contains("asked", StringComparison.Ordinal); i++)
		{
			await Task.Delay(10);
			text = await ui.Invoke(() => vm.LibraryCountText);
		}

		Assert.Equal("300 of 1,500 movies · the rest didn't load", text);
		Assert.Equal("300 of 1,500 movies · the rest didn't load", await ui.Invoke(() => vm.CountText));
		Assert.DoesNotContain("asked", await ui.Invoke(vm.EditorialSummary), StringComparison.Ordinal);
		Assert.True(await ui.Invoke(() => vm.CanLoadRest));

		// and Load the rest reads on
		await ui.Run(async () =>
		{
			vm.LoadRest();
			await vm.RestLoaded;
		}).WaitAsync(TimeSpan.FromSeconds(30));
		Assert.Equal((false, "1,500 movies", Count), await ui.Invoke(() => (vm.CanLoadRest, vm.LibraryCountText, vm.Items.Count)));
	}

	// a guard: the first page's error is still the page's own failure, with Try again (not a library "part read" with no title in it)
	[Fact]
	public async Task TheFirstPagesError_IsStillThePagesFailure()
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ThrowsAsync(new InvalidOperationException("a page the client could not read"));
		var vm = new LibraryViewModel(client.Object);
		await vm.OnNavigatedTo(Movies);

		Assert.Equal(LoadStatus.Failed, vm.State.Status);
		Assert.False(vm.CanLoadRest);
	}

	// ---- the review's Minor 3 ----

	[Fact]
	public async Task ATitleMarkedWatchedElsewhere_ReachesTheStripsUnwatchedName_AndTellsEditorialsLine()
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupLibrary([.. _films.Take(20)]);
		var vm = new LibraryViewModel(client.Object);
		await vm.OnNavigatedTo(Movies);
		await vm.RestLoaded;
		string Unwatched() => vm.Presets.Single(x => x.Preset.Kind == LibraryPresetKind.Unwatched).Name;
		Assert.Equal((10, "Unwatched, 10 titles"), (vm.UnwatchedCount, Unwatched()));
		Assert.Contains("10 unwatched", vm.EditorialSummary(), StringComparison.Ordinal);
		var told = 0;
		vm.PropertyChanged += (_, e) => told += e.PropertyName == nameof(LibraryViewModel.EditorialUnwatched) ? 1 : 0;

		ItemUserData.Publish(_films[1].Id!.Value, new UserItemDataDto { Played = true }); // (its own page marked it; no card here heard)
		for (var i = 0; i < 500 && vm.UnwatchedCount != 9; i++)
		{
			await Task.Delay(10);
		}

		Assert.Equal((9, "Unwatched, 9 titles"), (vm.UnwatchedCount, Unwatched())); // what Narrator hears on the strip's button
		Assert.Equal(1, told); // Editorial's "… unwatched" line is made again
		Assert.Contains("9 unwatched", vm.EditorialSummary(), StringComparison.Ordinal);

		// a favorite changes no count: nothing is told, and nothing goes over the library for it
		ItemUserData.Publish(_films[1].Id!.Value, new UserItemDataDto { Played = true, IsFavorite = true });
		await Task.Delay(100);
		Assert.Equal((1, "Unwatched, 9 titles"), (told, Unwatched()));
	}

	// ---- the words of a pause ----

	[Fact]
	public void APausesWords_SayWhoAsked_AMomentUpToAMinute_ElseUntilWhenByThisPcsClock_NeverEarlierThanItEnds()
	{
		var us = CultureInfo.GetCultureInfo("en-US");
		var now = new DateTimeOffset(2026, 12, 28, 16, 34, 10, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 28, 16, 34, 10)));
		// (the system's short time may put a narrow no-break space before "PM")
		string Words(string server, TimeSpan left) => LibraryBrowse.WaitWords(server, left, now, us).Replace('\u202F', ' ');

		Assert.Equal($"Silo asked {AppIdentity.Name} to wait a moment", Words("Silo", TimeSpan.FromSeconds(1)));
		Assert.Equal($"Silo asked {AppIdentity.Name} to wait a moment", Words("Silo", TimeSpan.FromSeconds(60)));
		Assert.Equal($"Silo asked {AppIdentity.Name} to wait until 4:36 PM", Words("Silo", TimeSpan.FromSeconds(90))); // ends 4:35:40
		Assert.Equal($"Silo asked {AppIdentity.Name} to wait until 4:36 PM", Words("Silo", TimeSpan.FromSeconds(110))); // ends 4:36:00
		Assert.Equal($"Silo asked {AppIdentity.Name} to wait until 4:45 PM", Words("Silo", TimeSpan.FromMinutes(10))); // ends 4:44:10
		Assert.Equal($"The server asked {AppIdentity.Name} to wait a moment", Words("the server", TimeSpan.FromSeconds(5)));
		// a pause held into the next day says the day (the time alone read as today's)
		Assert.Equal($"Silo asked {AppIdentity.Name} to wait until 4:35 AM tomorrow", Words("Silo", TimeSpan.FromHours(12)));
		Assert.Equal($"Silo asked {AppIdentity.Name} to wait until 4:35 PM on Wednesday", Words("Silo", TimeSpan.FromHours(48)));

		Assert.Equal("Silo asked Nixie to wait until 4:36 PM · 1,200 of 25,842 movies so far",
			LibraryBrowse.WaitingText("Silo asked Nixie to wait until 4:36 PM", 1200, 25842, BaseItemDto_CollectionType.Movies));
		Assert.Equal("1,200 of 25,842 movies · the rest didn't load · Silo asked Nixie to wait until 4:36 PM",
			LibraryBrowse.StoppedText(1200, 25842, BaseItemDto_CollectionType.Movies, "Silo asked Nixie to wait until 4:36 PM"));
		Assert.Equal("1,200 of 25,842 movies · the rest didn't load", LibraryBrowse.StoppedText(1200, 25842, BaseItemDto_CollectionType.Movies));
	}
}
