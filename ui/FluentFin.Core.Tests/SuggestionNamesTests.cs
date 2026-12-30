using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.Social;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>A friend's suggested titles are named only as far as the profile's age limit goes: the Friends page, its notice, its note.</summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SuggestionNamesTests : IDisposable
{
	private const string Hidden = "Some suggestions are hidden.";
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
	private static readonly PackTitle Fine = new(PackTitle.Movie, "Fine film", 2001, Tmdb: "1"), Over = new(PackTitle.Movie, "Over the limit", 2002, Tmdb: "2"),
		Unrated = new(PackTitle.Movie, "Unrated film", 2003, Tmdb: "3"), Elsewhere = new(PackTitle.Movie, "Not on the server", 2004, Tmdb: "4");

	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-suggestnames-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly HomeCache _home;
	private readonly SocialStore _store;
	private readonly List<LibraryIndex> _made = [];
	private readonly List<BaseItemDto> _films = [Film(1), Film(2), Film(3)]; // what the index was read with
	private readonly HashSet<Guid> _shown = [Film(1).Id!.Value]; // what the server shows the profile now: neither the one over its limit nor the unrated one
	private Guid _userId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000001220");
	private UserDto? _user = new() { Policy = new UserPolicy { MaxParentalRating = 10 } };
	private SiloProfileLimits? _limits;
	private int _asked, _limitsRead, _pages;
	private Func<CancellationToken, Task<SiloProfileLimits?>>? _limitsAnswer;
	private bool _answers = true;
	private TaskCompletionSource? _slow;

	public SuggestionNamesTests()
	{
		CollectionNames.RememberBoxSets([]);
		_home = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		_store = new SocialStore(Path.Combine(_folder, "social.json"), b => b, b => b);
		_client.SetupGet(x => x.BaseUrl).Returns("http://server.test");
		_client.SetupGet(x => x.UserId).Returns(() => _userId);
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies }]);
		_client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).ReturnsAsync("3:newest");
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto _, int start, int limit, bool total, CancellationToken _) => { Interlocked.Increment(ref _pages); return new BaseItemDtoQueryResult { Items = [.. _films.Skip(start).Take(limit)], TotalRecordCount = total ? _films.Count : null }; });
		_client.Setup(x => x.GetLibraryPeoplePage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).Returns(async (IReadOnlyList<Guid> ids, CancellationToken _) =>
		{
			Interlocked.Increment(ref _asked);
			if (_slow is { } slow)
			{
				await slow.Task;
			}

			return _answers ? _films.Where(f => ids.Contains(f.Id!.Value) && _shown.Contains(f.Id!.Value)).ToList() : null;
		});
	}

	public void Dispose()
	{
		_made.ForEach(i => i.Dispose());
		_home.Dispose();
		CollectionNames.ForgetBoxSets();
		TestFolder.Delete(_folder);
	}

	private static BaseItemDto Film(int i) => new()
	{
		Id = Guid.Parse($"{i:D8}-1220-0000-0000-000000000000"),
		Name = $"Server film {i}",
		SortName = $"server film {i}",
		Type = BaseItemDto_Type.Movie,
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = $"{i}" } },
	};

	private async Task<SuggestionNames> Names(bool silo = false, bool index = true)
	{
		var library = new LibraryIndex(_client.Object, _home, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), TimeProvider.System)
		{
			ProfileLimits = _ =>
			{
				Interlocked.Increment(ref _limitsRead);
				return _limitsAnswer?.Invoke(default) ?? Task.FromResult(_limits);
			},
			NativeSignIn = () => silo,
			PeopleWanted = () => false,
			LimitsWait = TimeSpan.FromMilliseconds(300),
		};
		_made.Add(library);
		_home.SignedIn("http://server.test", _userId, "srv", "qa");
		await library.LimitsChecked(HomeCache.FileKey("http://server.test", _userId));
		if (index)
		{
			await library.GetAsync();
			await library.Settled.WaitAsync(TimeSpan.FromSeconds(20));
		}

		return new SuggestionNames(_client.Object, library, _home, () => _user);
	}

	private void Got(string note, params PackTitle[] titles) => _store.Deliver("sam", "Sam", SuggestionPack.Create(titles, note, Now), Now);

	private FriendsViewModel Page(SuggestionNames names)
	{
		var page = new FriendsViewModel(_store, names: names);
		page.Load();
		return page;
	}

	private static async Task Until(Func<bool> done)
	{
		// 1.23.6: a deadline of 30 s, over as soon as it holds (it gave up after 200 naps, about 5 s, and a loaded full run took longer)
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !done() && waited.Elapsed < TimeSpan.FromSeconds(30);)
		{
			await Task.Delay(25);
		}

		Assert.True(done());
	}

	private static string All(FriendsViewModel page) => string.Join("|", page.Suggestions.Select(s => $"{s.FullName} {string.Join(",", s.Titles.Select(t => t.Name))} {s.Note}")) + page.Notice + page.SuggestionsEmpty;

	/// <summary>
	/// 1.23, minor 4: the check of a friend's title was on its way when the limits changed. The names were forgotten and asked for again, and the
	/// old answer, which arrived after that, named the title under limits that no longer held.
	/// </summary>
	[Fact]
	public async Task A_name_check_on_its_way_when_the_limits_change_does_not_name_what_a_friend_watches()
	{
		var before = SessionInfo.CurrentUser;
		try
		{
			_user = SessionInfo.CurrentUser = new() { Id = _userId, Policy = new UserPolicy { MaxParentalRating = 10 } };
			using var world = new StatusWorld();
			var (sam, bob) = await world.Friends();
			Assert.Null(await sam.Status.ShareAsync(bob.Me, Social.Sync.ShareLevel.Watching));
			sam.Status.Playing(Fine.Tmdb, false, () => Task.FromResult<Social.Sync.WatchedTitle?>(new Social.Sync.WatchedTitle(Fine)));
			await Until(() => bob.Status.Of(sam.Me).Presence.What?.Title.Name == Fine.Name);

			var names = await Names();
			var held = _slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
			var page = bob.Page(names);
			await Until(() => _asked == 1); // the check is on its way, under the limits as they were
			var row = page.Friends.Single();
			Assert.Equal("Watching", row.Line);

			_slow = null;
			_shown.Clear(); // stricter limits: the server no longer shows this profile the film
			SessionInfo.SetPolicy(_userId, new UserPolicy { MaxParentalRating = 1 });
			await Until(() => _asked == 2); // asked again, and answered: not shown
			await Task.Delay(150);
			Assert.Equal("Watching", row.Line);

			_shown.Add(Film(1).Id!.Value); // what the first check found: the film was shown then
			held.SetResult();
			await Task.Delay(400);
			Assert.Equal(("Watching", null, 2), (page.Friends.Single().Line, page.Friends.Single().Watching, _asked));
			page.Leave();
		}
		finally
		{
			SessionInfo.CurrentUser = before;
		}
	}

	/// <summary>1.23 (friend status): the title a friend watches is named under the same rule as one they suggest.</summary>
	[Fact]
	public async Task What_a_friend_is_watching_is_named_only_as_far_as_the_age_limit_goes()
	{
		using var world = new StatusWorld();
		var (sam, bob) = await world.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, Social.Sync.ShareLevel.Watching));
		void Plays(PackTitle title) => sam.Status.Playing(title.Tmdb, false, () => Task.FromResult<Social.Sync.WatchedTitle?>(new Social.Sync.WatchedTitle(title)));
		Plays(Over);
		await Until(() => bob.Status.Of(sam.Me).Presence.What?.Title.Name == Over.Name); // Bob's Nixie has the name

		// 1.23.6: the page is made on a window thread of the test's own, as the app makes it. A friend's status comes on a socket's thread; with no
		// window thread it reloaded the rows there while Load reloaded them here (an index out of range, 5 of 10 runs of this class)
		using var screen = new TestScreen();
		var names = await Names();
		var page = screen.On(() => bob.Page(names));
		await Task.Delay(400);
		var row = screen.On(() => page.Friends.Single());
		Assert.Equal(("Watching", Social.FriendStatusKind.Watching, null), (row.Line, row.Kind, row.Watching)); // and doesn't show it, nor offer to find it
		Assert.DoesNotContain(Over.Name, row.FullName);

		Plays(Fine);
		await Until(() => row.Line == "Watching Server film 1"); // by the server's own name for it
		Assert.Equal("Server film 1", row.Watching?.Name);
		Plays(Elsewhere);
		await Until(() => row.Line == "Watching");

		_user = new() { Policy = new UserPolicy() }; // no limit: by the name the friend's Nixie gave it
		names = await Names();
		var open = screen.On(() => bob.Page(names));
		await Until(() => screen.On(() => open.Friends.SingleOrDefault()?.Line) == "Watching Not on the server");
		Assert.Null(screen.Thrown); // nothing a status event did to the pages threw
		screen.On(() =>
		{
			page.Leave();
			open.Leave();
			return true;
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task With_an_age_limit_only_what_the_server_shows_is_named_and_by_its_own_name(bool silo)
	{
		_limits = new("PG", null, false);
		if (silo)
		{
			_films.RemoveAll(f => !_shown.Contains(f.Id!.Value)); // Silo's index is read under the limit
		}

		var names = await Names(silo);
		_limitsAnswer = async _ =>
		{
			await Task.Delay(100);
			return _limits;
		};
		var before = _limitsRead;
		Got("Over the limit is the best one", Fine, Over, Unrated, Elsewhere);
		Got("Only this", Over);
		Got("A nice one", Fine);
		var page = Page(names);
		Assert.Empty(page.Suggestions); // not answered yet
		Assert.False(page.SomeHidden);
		Assert.Equal((true, "Loading suggestions."), (page.ShowsSuggestionsEmpty, page.SuggestionsEmpty));
		Assert.Equal(Hidden, page.SomeHiddenText);

		await Until(() => page.Suggestions.Count == 3);
		Assert.Equal(["", "Server film 1 (2001)", "Server film 1 (2001)"], page.Suggestions.Select(s => s.TitlesText).Order());
		Assert.All(page.Suggestions, s => Assert.False(s.HasNote)); // a note can name any film, beside a title that may be named too
		Assert.True(page.SomeHidden);
		Assert.All(new[] { Over, Unrated, Elsewhere }, t => Assert.DoesNotContain(t.Name, All(page)));

		var hidden = page.Suggestions.Single(s => s.IsHidden);
		Assert.Equal("From Sam. 1 title, hidden", hidden.FullName);
		page.DismissCommand.Execute(hidden.PackId); // it can go too; and the page read again asks nothing more
		Assert.Equal(2, page.Suggestions.Count);
		Assert.All(new[] { Over, Unrated, Elsewhere }, t => Assert.DoesNotContain(t.Name, All(page)));
		Assert.Equal(silo ? (0, 1) : (1, 0), (_asked, _limitsRead - before));
		page.Leave();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Without_a_limit_all_is_named_and_only_silo_is_asked_for_its_limits(bool silo)
	{
		_user = new() { Policy = new UserPolicy() };
		_limits = SiloProfileLimits.None;
		var names = await Names(silo, index: false);
		var before = _limitsRead;
		_client.Invocations.Clear();
		Got("Both", Over, Elsewhere);
		var page = Page(names);
		Assert.False(page.SomeHidden);
		await Until(() => page.Suggestions.Count == 1);
		Assert.Equal("From Sam: Both. Over the limit (2002), Not on the server (2004)", page.Suggestions.Single().ToString());
		Assert.False(page.SomeHidden);
		await Task.Delay(100);
		Assert.Equal((0, before + (silo ? 1 : 0)), (_asked, _limitsRead));
		Assert.DoesNotContain(_client.Invocations, i => i.Method.Name.StartsWith("Get", StringComparison.Ordinal));
		page.Leave();
	}

	[Fact]
	public async Task A_silo_profile_without_a_limit_names_all_offline_too()
	{
		_limits = SiloProfileLimits.None;
		await Names(silo: true);
		_made[0].Dispose();
		_limits = null; // the next start, offline
		var names = await Names(silo: true, index: false);
		Got("", Over);
		var page = Page(names);
		await Until(() => page.Suggestions.Count == 1);
		Assert.False(page.SomeHidden);
		page.Leave();
	}

	[Fact]
	public async Task A_silo_limit_lowered_since_the_index_was_read_names_nothing_until_it_is_read_again()
	{
		_limits = new("R", null, false);
		var names = await Names(silo: true);
		Got("", Fine, Over);
		_limits = new("PG", null, false);
		_films.RemoveAll(f => !_shown.Contains(f.Id!.Value));
		Assert.Null((await names.CheckAsync([Fine, Over])).Names); // and the titles are read again

		using var screen = new TestScreen(); // 1.23.6: the page on a window thread of the test's own (the names' answer reloaded its rows from another thread, beside Load)
		var page = screen.On(() => Page(names));
		await Until(() => screen.On(() => page.Suggestions is [{ IsHidden: false }]));
		Assert.Equal("Server film 1 (2001)", screen.On(() => page.Suggestions[0].TitlesText));
		Assert.True(page.SomeHidden);
		Assert.Null(screen.Thrown);
		screen.On(page.Leave);
	}

	[Fact]
	public async Task The_notice_names_a_title_only_when_the_profile_may_read_it()
	{
		var names = await Names();
		await using var inbox = new FluentFin.Core.Social.Inbox.FriendInbox(new FriendInboxAppTests.Memory(), _store, new FluentFin.Core.Social.Inbox.FileInboxStore(Path.Combine(_folder, "inbox.json"), b => b, b => b), () => null) { Names = names };
		var said = new List<string>();
		inbox.Said += (text, _) => said.Add(text);
		await inbox.SaySuggestedAsync("Sam", [Fine]);
		await inbox.SaySuggestedAsync("Sam", [Over]);
		await inbox.SaySuggestedAsync("Sam", [Fine, Over]);
		_answers = false;
		await inbox.SaySuggestedAsync("Sam", [Fine]);
		_user = new() { Policy = new UserPolicy() };
		await inbox.SaySuggestedAsync("Sam", [Over]);
		Assert.Equal(["Sam suggests Server film 1.", "Sam suggests a title.", "Sam suggests 2 titles.", "Sam suggests a title.", "Sam suggests Over the limit."], said);
	}

	[Fact]
	public async Task A_check_that_fails_names_nothing_and_the_next_visit_asks_again()
	{
		var names = await Names();
		Got("", Fine);
		_answers = false;
		using var screen = new TestScreen(); // 1.23.6: the pages on a window thread of the test's own (the names' answer reloaded their rows from another thread)
		var page = screen.On(() => Page(names));
		await Until(() => screen.On(() => page.SomeHidden));
		Assert.True(screen.On(() => page.Suggestions.Single().IsHidden));
		screen.On(page.Leave);

		_answers = true;
		var again = screen.On(() => Page(names));
		await Until(() => screen.On(() => again.Suggestions is [{ IsHidden: false }]));
		Assert.False(again.SomeHidden);
		Assert.Null(screen.Thrown);
		screen.On(again.Leave);
	}

	/// <summary>
	/// 1.25.1: with the library read already, nothing asked again after a check that told nothing: the titles stayed hidden until the page was left
	/// and opened again. It is asked again after a while, longer each time; hidden meanwhile, and not once the page is left.
	/// </summary>
	[Fact]
	public async Task A_check_that_told_nothing_is_made_again_while_the_page_is_open()
	{
		var names = await Names();
		Got("", Fine);
		using var world = new StatusWorld();
		var (sam, bob) = await world.Friends();
		Assert.Null(await sam.Status.Adds(bob.Me, Fine));
		_answers = false;
		using var screen = new TestScreen();
		var page = screen.On(() =>
		{
			var made = new FriendsViewModel(_store, inbox: sam.Inbox, names: names, presence: sam.Status) { NamesRetry = TimeSpan.FromMilliseconds(100) };
			made.Load();
			return made;
		});
		await Until(() => screen.On(() => page.SomeHidden && page.Lists.Single().SomeHidden));
		var asked = Volatile.Read(ref _asked);
		await Until(() => Volatile.Read(ref _asked) >= asked + 2); // by itself
		Assert.True(screen.On(() => page.Suggestions.Single().IsHidden && page.Lists.Single() is { SomeHidden: true, Shown.Count: 0 }));

		_answers = true;
		await Until(() => screen.On(() => page.Suggestions is [{ IsHidden: false }] && page.Lists.Single().Shown.Count == 1));
		Assert.False(screen.On(() => page.SomeHidden || page.Lists.Single().SomeHidden));
		await Task.Delay(200);
		asked = Volatile.Read(ref _asked);
		await Task.Delay(700);
		Assert.Equal(asked, Volatile.Read(ref _asked)); // answered: not asked any more
		screen.On(() => { page.Leave(); return true; });

		_answers = false;
		var left = screen.On(() =>
		{
			var made = new FriendsViewModel(_store, names: names) { NamesRetry = TimeSpan.FromMilliseconds(100) };
			made.Load();
			return made;
		});
		await Until(() => screen.On(() => left.SomeHidden));
		screen.On(() => { left.Leave(); return true; });
		asked = Volatile.Read(ref _asked);
		await Task.Delay(700);
		Assert.InRange(Volatile.Read(ref _asked) - asked, 0, 1); // one may have been on its way
		Assert.Null(screen.Thrown);
	}

	/// <summary>A check that got no answer was kept as "may not be named" for the whole visit. It hides the titles, and is made again once the library is read.</summary>
	[Fact]
	public async Task A_lists_titles_that_couldnt_be_checked_are_hidden_and_asked_for_again_once_the_library_is_read()
	{
		using var window = new UiThread();
		await window.Run(async () =>
		{
			using var world = new StatusWorld();
			var (sam, bob) = await world.Friends();
			Assert.Null(await sam.Status.Adds(bob.Me, Fine));
			Assert.Null(await sam.Status.Adds(bob.Me, Over));
			var page = sam.Page(await Names(index: false)); // the library isn't read yet: nothing can be told
			await FriendInboxLiveTests.Until(() => page.Lists.Single().SomeHidden);
			Assert.Equal((0, 2, 0), (page.Lists.Single().Shown.Count, page.Lists.Single().Count, _asked));

			await _made.Single().GetAsync();
			await FriendInboxLiveTests.Until(() => page.Lists.Single().Shown.Count == 1);
			Assert.Equal(("Server film 1", true, 1), (page.Lists.Single().Shown.Single().Title.Name, page.Lists.Single().SomeHidden, _asked)); // the one over the limit stays hidden
			page.Leave();
		});
	}

	/// <summary>1.24 (our list): the same rule, asked for all of a list in one question. What may not be named isn't shown, and the page says that some are hidden.</summary>
	[Fact]
	public async Task A_lists_titles_are_named_only_as_far_as_the_age_limit_goes()
	{
		using var window = new UiThread(); // the page follows the friends' sockets on its window's thread, as in the app
		await window.Run(async () =>
		{
			using var world = new StatusWorld();
			var (sam, bob) = await world.Friends();
			var page = sam.Page(await Names());
			foreach (var title in new[] { Fine, Over, Elsewhere })
			{
				Assert.Null(await bob.Status.Adds(sam.Me, title));
			}

			await FriendInboxLiveTests.Until(() => page.Lists.Single() is { IsInvited: true, Count: 3 });
			Assert.Equal(("Bob wants to keep a list with you, with 3 titles on it. You would both see it and change it.", 0), (page.Lists.Single().Line, page.Lists.Single().Shown.Count));
			Assert.Equal(0, _asked); // nothing to name before the yes

			await page.AcceptListCommand.ExecuteAsync(page.Lists.Single());
			await FriendInboxLiveTests.Until(() => page.Lists.Single() is { SomeHidden: true, Shown.Count: 1 });
			var shown = page.Lists.Single().Shown.Single();
			Assert.Equal(("Server film 1", "Added by Bob", 1), (shown.Title.Name, shown.AddedBy, _asked)); // by the server's own name for it
			page.Leave();
		});
	}

	[Fact]
	public async Task Another_profile_clears_the_names_and_an_answer_on_its_way_shows_nothing()
	{
		var names = await Names();
		Got("", Fine);
		var page = Page(names);
		await Until(() => page.Suggestions.Count == 1);

		_slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
		Got("", Fine, Over);
		page.DismissCommand.Execute("none"); // read again: the new titles are asked about
		await Until(() => _asked == 2);
		_userId = Guid.NewGuid();
		_home.SignedIn("http://server.test", _userId, "srv", "kid");
		Assert.Empty(page.Suggestions);

		_slow.SetResult();
		await Task.Delay(150);
		Assert.Empty(page.Suggestions);
		Assert.Equal(2, _asked);
		page.Leave();
	}

	private int Pages => Volatile.Read(ref _pages);

	[Fact]
	public async Task Friends_open_during_a_limited_profiles_first_read_reads_the_library_once()
	{
		_limits = new("PG", null, false);
		_films.RemoveAll(f => !_shown.Contains(f.Id!.Value));
		var names = await Names(silo: true, index: false);
		Got("", Fine);
		var page = Page(names);
		await Until(() => page.SomeHidden); // no titles to go by yet
		await _made[0].GetAsync();
		await Until(() => page.Suggestions is [{ IsHidden: false }]);
		await Task.Delay(300);
		await _made[0].Settled.WaitAsync(TimeSpan.FromSeconds(20));
		Assert.Equal(1, Pages);
		page.Leave();
	}

	[Fact]
	public async Task The_titles_are_read_again_once_a_sign_in_for_the_same_limits()
	{
		_limits = SiloProfileLimits.None;
		var names = await Names(silo: true);
		var asked = 0;
		_limitsAnswer = _ => Task.FromResult<SiloProfileLimits?>(Interlocked.Increment(ref asked) <= 2 ? new("PG", null, false) : SiloProfileLimits.None); // a Silo that says none each time the titles are read
		for (var i = 0; i < 4; i++)
		{
			asked = 0;
			Assert.Null((await names.CheckAsync([Fine])).Names);
			await Task.Delay(300);
			await _made[0].Settled.WaitAsync(TimeSpan.FromSeconds(20));
		}

		Assert.Equal(2, Pages);
	}

	[Fact]
	public async Task A_slow_silo_without_a_limit_never_says_hidden_and_a_late_limit_takes_the_names_away()
	{
		_limits = SiloProfileLimits.None;
		var names = await Names(silo: true);
		var late = new TaskCompletionSource<SiloProfileLimits?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_limitsAnswer = _ => late.Task;
		Got("", Over);
		var page = Page(names);
		var saidHidden = page.SomeHidden;
		page.PropertyChanged += (_, _) => saidHidden |= page.SomeHidden;
		await Until(() => page.Suggestions.Count == 1); // after LimitsWait, as last known
		Assert.Equal("Over the limit (2002)", page.Suggestions[0].TitlesText);
		Assert.False(saidHidden);

		_films.RemoveAll(f => !_shown.Contains(f.Id!.Value));
		late.SetResult(new("PG", null, false));
		await Until(() => page.Suggestions is [{ IsHidden: true }]);
		page.Leave();
	}

	[Fact]
	public async Task A_silo_limit_added_while_signed_in_counts_from_the_next_visit()
	{
		_limits = SiloProfileLimits.None;
		var names = await Names(silo: true);
		Got("", Over);
		using var screen = new TestScreen(); // 1.23.6: the pages on a window thread of the test's own (the names' answer reloaded their rows from another thread)
		var page = screen.On(() => Page(names));
		await Until(() => screen.On(() => page.Suggestions is [{ IsHidden: false }]));
		screen.On(page.Leave);

		_limits = new("PG", null, false);
		_films.RemoveAll(f => !_shown.Contains(f.Id!.Value));
		var next = screen.On(() =>
		{
			var made = Page(names);
			Assert.Empty(made.Suggestions); // looked at before the answer's turn on this thread (once in ten runs the answer had come and been shown by here)
			return made;
		});
		await Until(() => screen.On(() => next.Suggestions is [{ IsHidden: true }]));
		Assert.Null(screen.Thrown);
		screen.On(next.Leave);
	}

	[Fact]
	public async Task A_jellyfin_limit_added_while_friends_is_open_takes_the_names_away()
	{
		var before = SessionInfo.CurrentUser;
		try
		{
			_user = SessionInfo.CurrentUser = new() { Id = _userId, Policy = new UserPolicy() };
			var names = await Names();
			Got("", Over);
			var page = Page(names);
			Assert.False(page.Suggestions.Single().IsHidden);

			using var home = new HomeCache(Path.Combine(_folder, "Other"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
			var client = new JellyfinClient(new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), null!, null!, null!, home) { UserId = _userId };
			client.OnUserUpdated(new UserUpdatedMessage { Data = new UserDto { Id = Guid.NewGuid(), Policy = new UserPolicy { MaxParentalRating = 1 } } }); // somebody else's
			Assert.False(page.Suggestions.Single().IsHidden);
			client.OnUserUpdated(new UserUpdatedMessage { Data = new UserDto { Id = _userId, Policy = new UserPolicy { MaxParentalRating = 10 } } });
			await Until(() => page.Suggestions is [{ IsHidden: true }]);
			page.Leave();
		}
		finally
		{
			SessionInfo.CurrentUser = before;
		}
	}

	[Theory]
	[InlineData(null, false)]
	[InlineData("PG", false)]
	[InlineData("", true)]
	public async Task Through_silos_jellyfin_address_nothing_is_named_unless_silo_says_there_is_no_limit(string? ceiling, bool named)
	{
		_user = new() { Name = "sam#kid", Policy = new UserPolicy { AuthenticationProviderId = "silo-local" } }; // the policy has no field for the limit
		var made = await Names();
		var names = new SuggestionNames(_client.Object, _made[0], _home, () => _user) { LayerLimits = (_, _, _) => Task.FromResult(ceiling is null ? null : new SiloProfileLimits(ceiling, null, false)) };
		Assert.False(made.IsOpen);
		Got("", Over);
		var page = Page(names);
		await Until(() => page.Suggestions.Count == 1);
		Assert.Equal((!named, named ? "Over the limit (2002)" : ""), (page.Suggestions[0].IsHidden, page.Suggestions[0].TitlesText));
		Assert.Equal(0, _asked);
		page.Leave();
	}

	private FluentFin.Core.Social.Inbox.FriendInbox Inbox(SuggestionNames names, List<string> said)
	{
		var inbox = new FluentFin.Core.Social.Inbox.FriendInbox(new FriendInboxAppTests.Memory(), _store, new FluentFin.Core.Social.Inbox.FileInboxStore(Path.Combine(_folder, "inbox.json"), b => b, b => b), () => null) { Names = names };
		inbox.Said += (text, _) => said.Add(text);
		return inbox;
	}

	[Fact]
	public async Task A_notice_after_a_silo_limit_was_added_names_nothing_with_friends_closed()
	{
		_limits = SiloProfileLimits.None;
		var names = await Names(silo: true);
		List<string> said = [];
		await using var inbox = Inbox(names, said);
		await inbox.SaySuggestedAsync("Sam", [Over]);
		_limits = new("PG", null, false);
		_films.RemoveAll(f => !_shown.Contains(f.Id!.Value));
		await inbox.SaySuggestedAsync("Sam", [Over]);
		Assert.Equal(["Sam suggests Over the limit.", "Sam suggests a title."], said);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task A_burst_of_notices_shares_one_request(bool silo)
	{
		_limits = SiloProfileLimits.None;
		var names = await Names(silo);
		List<string> said = [];
		await using var inbox = Inbox(names, said);
		var before = _limitsRead;
		await Task.WhenAll(Enumerable.Range(0, 8).Select(i => inbox.SaySuggestedAsync($"Sam {i}", [i % 2 == 0 ? Fine : Over])));
		Assert.Equal(silo ? (0, before + 1) : (1, before), (_asked, _limitsRead));
		Assert.Equal(8, said.Count);
		Assert.Equal(silo ? 0 : 4, said.Count(s => s.EndsWith("suggests a title.", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task A_notice_waits_3_seconds_for_a_slow_silo_then_goes_by_the_last_known_no_limit()
	{
		_limits = SiloProfileLimits.None;
		var names = await Names(silo: true);
		_limitsAnswer = _ => new TaskCompletionSource<SiloProfileLimits?>().Task;
		List<string> said = [];
		await using var inbox = Inbox(names, said);
		var notice = inbox.SaySuggestedAsync("Sam", [Over]);
		await Task.Delay(500);
		Assert.Empty(said);
		await notice.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(["Sam suggests Over the limit."], said);
	}

	/// <summary>
	/// 1.23 (friend status): for showing a name, a Silo profile last known to have no limit still has none when the limits don't answer, and
	/// "last known" may be what the saved index was read under in an earlier run. For sending a title to a friend that is too little: a limit
	/// added since would not stop it. There, no answer means no title, unless the limits answered in this run.
	/// </summary>
	[Fact]
	public async Task A_title_goes_to_a_friend_only_on_an_answer_from_this_run_that_the_profile_has_no_limit()
	{
		_limits = SiloProfileLimits.None;
		await Names(silo: true); // an earlier run: the index is read and saved under "no limit"
		_made[^1].Dispose();

		_limitsAnswer = _ => Task.FromResult<SiloProfileLimits?>(null); // this run: the limits don't answer
		var names = await Names(silo: true, index: false);
		Assert.True((await names.CheckAsync([Fine])).Open); // names on this PC: as last known
		Assert.Null(await names.MaySendTitlesAsync()); // a title to a friend: not known, so none

		_limitsAnswer = null; // they answer: no limit
		Assert.True(await names.MaySendTitlesAsync());
		_limitsAnswer = _ => Task.FromResult<SiloProfileLimits?>(null); // and no longer: as last known in this run
		Assert.True(await names.MaySendTitlesAsync());

		_limitsAnswer = null;
		_limits = new("PG", null, false); // a limit is set
		Assert.False(await names.MaySendTitlesAsync());
		_limitsAnswer = _ => Task.FromResult<SiloProfileLimits?>(null);
		Assert.NotEqual(true, await names.MaySendTitlesAsync()); // no answer after that: never "no limit"
	}

	/// <summary>A Jellyfin user: the policy answers, with no request.</summary>
	[Fact]
	public async Task A_jellyfin_users_policy_says_whether_a_title_may_go_to_a_friend()
	{
		var names = await Names();
		Assert.Equal((false, false), (names.IsOpen, await names.MaySendTitlesAsync())); // a rating limit in the policy
		_user = new() { Policy = new UserPolicy() };
		Assert.Equal((true, true), (names.IsOpen, await names.MaySendTitlesAsync()));
		_user = new(); // no policy read: not known
		Assert.Null(await names.MaySendTitlesAsync());
		_user = null;
		Assert.Null(await names.MaySendTitlesAsync());
	}

	[Fact]
	public async Task Nobody_signed_in_is_shown_no_name()
	{
		var names = await Names();
		_user = null;
		Assert.False(names.IsOpen);
		Assert.Null((await names.CheckAsync([Fine])).Names);
		Assert.Equal(0, _asked);
	}
}
