using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Locks;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.26 (Watch together lock): what the menu, the Friends page and the notices say of it.</summary>
public sealed partial class WatchLocksTests
{
	private static BaseItemDto Dto(Guid id, bool ids = true) => new()
	{
		Id = id,
		Name = "Example Show",
		Type = BaseItemDto_Type.Series,
		ProviderIds = ids ? new() { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = "1001" } } : null,
	};

	[Fact]
	public async Task The_menu_asks_and_then_says_where_it_stands_and_what_can_be_done()
	{
		var (sam, alex) = await Friends();
		var dto = Dto(Guid.NewGuid(), ids: false); // a card: its ids are read as it is chosen
		ItemMenuEntry? Menu(Pc pc, BaseItemDto d) => WatchLockActions.MenuFor(d, pc.Locks, pc.At.Inbox, _w.Now);
		Task<string> Press(Pc pc, string? choice = null) => WatchLockActions.RunAsync(dto, choice, pc.Locks, pc.At.Inbox, id => Task.FromResult<BaseItemDto?>(Dto(id)));

		Assert.Equal(("Only watch with Bob", null), (Menu(sam, dto)!.Text, Menu(sam, dto)!.Choices));
		Assert.Equal("Asked Bob. Nothing is locked until they say yes.", await Press(sam));
		var asked = Menu(sam, Dto(dto.Id!.Value, ids: false))!; // known by the item, with no ids on the card
		Assert.Equal(("Asked Bob to only watch together", "Take it back"), (asked.Text, Assert.Single(asked.Choices!).Name));
		await Until(() => alex.State(Show) == LockState.Question);
		var question = Menu(alex, Dto(Guid.NewGuid()))!;
		Assert.Equal(["Yes, only together", "No"], question.Choices!.Select(c => c.Name));
		Assert.Equal("You and Sam watch this only together.", await Press(alex, question.Choices![0].Id));
		await Until(() => sam.State(Show) == LockState.Locked);
		Assert.Equal(("Only with Bob", "Ask to end it"), (Menu(sam, dto)!.Text, Assert.Single(Menu(sam, dto)!.Choices!).Name));
		Assert.Equal("Asked Bob to end it. It holds until they say yes.", await Press(sam, WatchLockText.End));
		_w.Skew += TimeSpan.FromDays(4);
		Assert.Equal(["End it now", "Keep it"], Menu(sam, dto)!.Choices!.Select(c => c.Name));
		await Press(sam, WatchLockText.Alone);
		Assert.Equal("Only watch with Bob", Menu(sam, dto)!.Text);

		Assert.Null(Menu(sam, new BaseItemDto { Id = Guid.NewGuid(), Name = "x", Type = BaseItemDto_Type.Episode }));
		Assert.Null(Menu(sam, new BaseItemDto { Id = Guid.NewGuid(), Name = "x", Type = BaseItemDto_Type.Movie, ProviderIds = new() })); // nothing a friend could find it by
		await sam.At.Inbox.SetEnabledAsync(false);
		Assert.Null(Menu(sam, dto)); // nobody to ask
	}

	[Fact]
	public async Task The_friends_page_lists_them_per_friend_and_answers()
	{
		var (sam, alex) = await Friends();
		var page = new FriendsViewModel(alex.At.Social, inbox: alex.At.Inbox, presence: alex.At.Status) { Locks = alex.Locks };
		page.Load();
		Assert.False(page.HasTogetherOnly);
		sam.Locks.Ask(alex.At.Me, Show, null);
		sam.Locks.Ask(alex.At.Me, Film, null);
		await Until(() => page.TogetherOnly.SingleOrDefault()?.Rows.Count == 2);
		Assert.Equal("Only together with Sam", page.TogetherOnly[0].Heading);
		var film = page.TogetherOnly[0].Rows[0];
		Assert.Equal(("Example Film", true, "Yes, only together", "No"), (film.Name, film.IsQuestion, film.FirstText, film.SecondText));
		page.LockFirstCommand.Execute(film);
		Assert.Equal("You and Sam watch this only together.", page.Notice);
		film = page.TogetherOnly[0].Rows.Single(r => r.Name == "Example Film");
		Assert.Equal(("You and Sam watch this only together.", "Ask to end it", false), (film.Line, film.FirstText, film.HasSecond));
		page.LockSecondCommand.Execute(page.TogetherOnly[0].Rows.Single(r => r.Name == "Example Show"));
		Assert.Single(page.TogetherOnly[0].Rows);

		alex.At.Inbox.Book!.Remove(sam.At.Me);
		alex.Locks.Forget(sam.At.Me.Id);
		await Until(() => !page.HasTogetherOnly);
		page.Leave();
	}

	[Fact]
	public async Task A_lock_with_a_friends_earlier_key_says_so_and_removing_them_ends_it()
	{
		var (sam, alex) = await Agreed();
		Assert.DoesNotContain("older one", sam.Locks.LineOf(sam.Locks.Of(Show)!, _w.Now));
		_w.Skew += TimeSpan.FromMinutes(1);
		var again = _w.Make("Bob", Path.Combine(alex.At.Folder, "new")); // the same person on a new key
		await _w.Befriend(sam.At, again);
		await Until(() => sam.Locks.LineOf(sam.Locks.Of(Show)!, _w.Now).EndsWith("You have two friends called Bob, and this is with the older one. If that is their old key, removing it in Friends ends this.", StringComparison.Ordinal));
		sam.Locks.Forget(alex.At.Me.Id);
		Assert.Empty(sam.Locks.Locked);
	}

	[Fact]
	public async Task A_notice_waits_for_the_film_and_names_no_title_to_who_may_not_read_it()
	{
		var (sam, alex) = await Friends();
		var (said, free, names) = (new List<string>(), false, false);
		var onPageSaid = new List<string>();
		using var news = new WatchLockNews(alex.Locks, () => free, () => names, said.Add);
		sam.Locks.Ask(alex.At.Me, Show, null);
		await Until(() => alex.State(Show) == LockState.Question && news.Waits == 1);
		news.Look();
		Assert.Empty(said);
		free = true;
		news.Look();
		news.Look();
		Assert.Equal("Sam wants to watch a show only together with you. Open Friends to answer.", Assert.Single(said));
		using var onPage = new WatchLockNews(alex.Locks, () => true, () => true, onPageSaid.Add, () => true); // with the Friends page open: the question is on it
		names = true;
		alex.Locks.Answer(alex.Locks.Of(Show)!, yes: true);
		await Until(() => sam.State(Show) == LockState.Locked);
		sam.Locks.AskToEnd(sam.Locks.Of(Show)!);
		await Until(() => said.Count == 2);
		Assert.Equal("Sam asks to end watching Example Show only together. Open Friends to answer.", said[1]);
		Assert.Equal("Sam asks to end watching Example Show only together.", Assert.Single(onPageSaid));

		free = false;
		sam.Locks.TakeBack(sam.Locks.Of(Show)!);
		await Until(() => alex.State(Show) == LockState.Locked);
		sam.Locks.Ask(alex.At.Me, Film, null);
		await Until(() => alex.State(Film) == LockState.Question && news.Waits == 1);
		sam.Locks.TakeBack(sam.Locks.Of(Film)!);
		await Until(() => alex.Locks.Of(Film) is null && news.Waits == 0);
		free = true;
		news.Look();
		Assert.Equal(2, said.Count); // taken back before it was said
	}
}
