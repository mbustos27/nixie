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
	private int _asked, _limitsRead;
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
			.ReturnsAsync((BaseItemDto _, int start, int limit, bool total, CancellationToken _) => new BaseItemDtoQueryResult { Items = [.. _films.Skip(start).Take(limit)], TotalRecordCount = total ? _films.Count : null });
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
				return Task.FromResult(_limits);
			},
			NativeSignIn = () => silo,
			PeopleWanted = () => false,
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
		for (var i = 0; i < 200 && !done(); i++)
		{
			await Task.Delay(25);
		}

		Assert.True(done());
	}

	private static string All(FriendsViewModel page) => string.Join("|", page.Suggestions.Select(s => $"{s.FullName} {string.Join(",", s.Titles.Select(t => t.Name))} {s.Note}")) + page.Notice + page.SuggestionsEmpty;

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
		var before = _limitsRead;
		Got("Over the limit is the best one", Fine, Over, Unrated, Elsewhere);
		Got("Only this", Over);
		Got("A nice one", Fine);
		var page = Page(names);
		Assert.Empty(page.Suggestions); // not answered yet
		Assert.True(page.SomeHidden);
		Assert.False(page.ShowsSuggestionsEmpty);
		Assert.Equal(Hidden, page.SomeHiddenText);

		await Until(() => page.Suggestions.Count == 2);
		Assert.Equal(["Server film 1 (2001)", "Server film 1 (2001)"], page.Suggestions.Select(s => s.TitlesText));
		Assert.Equal(["", "A nice one"], page.Suggestions.Select(s => s.Note).Order()); // a note beside a hidden title can name it
		Assert.True(page.SomeHidden);
		Assert.All(new[] { Over, Unrated, Elsewhere }, t => Assert.DoesNotContain(t.Name, All(page)));

		page.DismissCommand.Execute("none"); // the page read again asks nothing more
		Assert.Equal(silo ? (0, 1) : (1, 0), (_asked, _limitsRead - before));
		page.Leave();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Without_a_limit_all_is_named_at_once_and_nothing_is_asked(bool silo)
	{
		_user = new() { Policy = new UserPolicy() };
		_limits = SiloProfileLimits.None;
		var names = await Names(silo, index: false);
		var before = _limitsRead;
		_client.Invocations.Clear();
		Got("Both", Over, Elsewhere);
		var page = Page(names);
		Assert.Equal("From Sam: Both. Over the limit (2002), Not on the server (2004)", page.Suggestions.Single().ToString());
		Assert.False(page.SomeHidden);
		await Task.Delay(100);
		Assert.Equal((0, before), (_asked, _limitsRead));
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

		var page = Page(names);
		await Until(() => page.Suggestions.Count == 1);
		Assert.Equal("Server film 1 (2001)", page.Suggestions[0].TitlesText);
		Assert.True(page.SomeHidden);
		page.Leave();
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
		var page = Page(names);
		await Until(() => _asked == 1);
		await Task.Delay(100);
		Assert.Empty(page.Suggestions);
		Assert.True(page.SomeHidden);
		page.Leave();

		_answers = true;
		var again = Page(names);
		await Until(() => again.Suggestions.Count == 1);
		Assert.False(again.SomeHidden);
		again.Leave();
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
		Assert.True(page.SomeHidden);

		_slow.SetResult();
		await Task.Delay(150);
		Assert.Empty(page.Suggestions);
		Assert.Equal(2, _asked);
		page.Leave();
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
