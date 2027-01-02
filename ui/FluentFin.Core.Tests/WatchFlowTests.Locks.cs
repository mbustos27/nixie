using System.Collections.Concurrent;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Locks;
using FluentFin.Core.Social.Relay;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.26 (Watch together lock): the gate and the guard, with real locks and real parties between two PCs. A locked title starts nowhere outside a party
/// with that friend, whatever asked for it; in the party it plays; and what plays stops when the friend is gone.
/// </summary>
public sealed partial class WatchFlowTests
{
	private static readonly PackTitle LockedShow = new(PackTitle.Show, "Example Show", Tvdb: "2002");
	private static readonly PackTitle LockedFilm = new(PackTitle.Movie, "Example Film", Tmdb: "1001");

	private static BaseItemDto Dto(BaseItemDto_Type type, string? tmdb = null, string? tvdb = null, Guid? show = null)
	{
		Dictionary<string, object> ids = [];
		if (tmdb is not null)
		{
			ids["Tmdb"] = tmdb;
		}

		if (tvdb is not null)
		{
			ids["Tvdb"] = tvdb;
		}

		return new() { Id = Guid.NewGuid(), Name = "x", Type = type, SeriesId = show, ProviderIds = new() { AdditionalData = ids }, RunTimeTicks = 1 };
	}

	/// <summary>One PC's gate, over a made-up server.</summary>
	private sealed class Gated
	{
		public required Pc Pc { get; init; }

		public required WatchLocks Locks { get; init; }

		public required LockParty Party { get; init; }

		public required WatchLockGate Gate { get; init; }

		public BaseItemDto Film { get; } = Dto(BaseItemDto_Type.Movie, tmdb: "1001");

		public BaseItemDto Other { get; } = Dto(BaseItemDto_Type.Movie, tmdb: "2002"); // the show's number, and it is a film

		public BaseItemDto Show { get; } = Dto(BaseItemDto_Type.Series, tvdb: "2002");

		public BaseItemDto Season { get; private set; } = null!;

		public BaseItemDto Episode { get; private set; } = null!;

		public BaseItemDto Special { get; private set; } = null!;

		public ConcurrentQueue<Guid> Read { get; } = [];

		/// <summary>The server gives no answer.</summary>
		public bool Fails { get; set; }

		/// <summary>An item as a card has it: with none of its shared ids.</summary>
		public static BaseItemDto Card(BaseItemDto dto) => new() { Id = dto.Id, Name = dto.Name, Type = dto.Type, SeriesId = dto.SeriesId, RunTimeTicks = 1 };

		public Task<BaseItemDto?> Get(Guid id)
		{
			Read.Enqueue(id);
			return Task.FromResult(Fails ? null : new[] { Film, Other, Show, Season, Episode, Special }.FirstOrDefault(d => d.Id == id));
		}

		public Gated With(Guid show)
		{
			(Season, Episode, Special) = (Dto(BaseItemDto_Type.Season, show: show), Dto(BaseItemDto_Type.Episode, show: show), Dto(BaseItemDto_Type.Episode, show: show));
			return this;
		}
	}

	private readonly List<WatchLocks> _locks = [];

	private Gated Gate(Pc pc, string folder = "locks")
	{
		var locks = new WatchLocks(new FileLockStore(Path.Combine(_dir, folder + _pcs.IndexOf(pc), FileLockStore.FileName)), pc.Inbox, () => "server|user", pc.Clock);
		_locks.Add(locks);
		var party = new LockParty(pc.Session, pc.Flow!, pc.Clock);
		Gated? made = null;
		made = new() { Pc = pc, Locks = locks, Party = party, Gate = new WatchLockGate(locks, party, id => made!.Get(id)) };
		return made.With(made.Show.Id!.Value);
	}

	private async Task<(Gated Sam, Gated Bob)> Locked(params PackTitle[] titles)
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		var (a, b) = (Gate(sam), Gate(bob));
		foreach (var title in titles)
		{
			Assert.True(a.Locks.Ask(sam.Friend, title, null).Done);
			await Until(() => b.Locks.Of(title) is not null);
			Assert.True(b.Locks.Answer(b.Locks.Of(title)!, yes: true).Done);
			await Until(() => a.Locks.Of(title)!.IsLocked);
		}

		return (a, b);
	}

	private async Task Join(Gated host, Gated guest)
	{
		Assert.Null(await host.Pc.Flow!.InviteAsync(host.Pc.Friend));
		await Until(() => guest.Pc.Flow!.Pending is not null);
		Assert.Null(await guest.Pc.Flow!.JoinAsync());
		await Together(host.Pc, guest.Pc);
	}

	private static BridgePlayRequest Queue(int start, params BaseItemDto[] items) => BridgePlayRequest.FromPlaylist(items.Select(i => i.Id!.Value), start, 0, null);

	/// <summary>Everything the player's page is ever opened with for a locked title (each way to play, by what it hands over).</summary>
	private static IEnumerable<(string Way, object Play)> Ways(Gated pc)
	{
		yield return ("a film's page, and its card on Home with Space", pc.Film);
		yield return ("a film's card with no ids", Gated.Card(pc.Film));
		yield return ("play from the start, and a picked track", new PlaybackRequest(pc.Film, null, FromBeginning: true));
		yield return ("a show's page and Continue watching", Gated.Card(pc.Show));
		yield return ("a season", Gated.Card(pc.Season));
		yield return ("an episode's row, its still, Up next, the next episode by hand", Gated.Card(pc.Episode));
		yield return ("a special", new PlaybackRequest(Gated.Card(pc.Special), null));
		yield return ("continue here", new QueuePlayRequest(pc.Episode, Queue(0, pc.Episode, pc.Special)));
		yield return ("a playlist's item picked", new QueuePlayRequest(pc.Film, Queue(1, pc.Other, pc.Film)) { Items = [pc.Other, pc.Film] });
		yield return ("a playlist of nothing else", new QueuePlayRequest(pc.Film, Queue(0, pc.Film, pc.Episode)) { Items = [pc.Film, pc.Episode], AnyStart = true });
		yield return ("another device's Play", Queue(0, pc.Episode, pc.Other));
		yield return ("a group on the server", new PlayQueueUpdate { PlayingItemIndex = 0, Playlist = [new() { ItemId = pc.Film.Id }] });
	}

	[Fact]
	public async Task A_locked_title_starts_nowhere_outside_a_party_and_everywhere_in_one()
	{
		var (sam, bob) = await Locked(LockedFilm, LockedShow);
		foreach (var pc in new[] { sam, bob })
		{
			foreach (var (way, play) in Ways(pc))
			{
				var pass = await pc.Gate.PassAsync(play);
				Assert.True(pass.Held is not null, way);
				Assert.Same(play, pass.Play);
			}
		}

		await Join(sam, bob);
		foreach (var pc in new[] { sam, bob })
		{
			foreach (var (way, play) in Ways(pc))
			{
				var pass = await pc.Gate.PassAsync(play);
				Assert.True(pass is { Held: null, Skipped: [] }, way);
			}
		}

		// Nixie is started again: the party is gone with it, the lock isn't
		await sam.Pc.Flow!.CloseAsync();
		var again = Gate(sam.Pc);
		Assert.Equal(2, again.Locks.Locked.Count);
		Assert.NotNull((await again.Gate.PassAsync(again.Film)).Held);
	}

	[Fact]
	public async Task What_is_not_locked_plays_and_with_no_lock_nothing_is_asked()
	{
		var (sam, _) = await Locked(LockedShow);
		Assert.Null((await sam.Gate.PassAsync(sam.Film)).Held);
		Assert.Null((await sam.Gate.PassAsync(Gated.Card(sam.Other))).Held); // a film with the show's number
		var trailer = Dto(BaseItemDto_Type.Trailer, tvdb: "2002", show: sam.Show.Id);
		Assert.Null((await sam.Gate.PassAsync(trailer)).Held);

		sam.Locks.AskToEnd(sam.Locks.Of(LockedShow)!); // asked only: it holds
		Assert.NotNull((await sam.Gate.PassAsync(sam.Episode)).Held);
		sam.Locks.Forget(sam.Pc.Friend.Id);
		sam.Read.Clear();
		Assert.Null((await sam.Gate.PassAsync(Gated.Card(sam.Episode))).Held);
		Assert.Empty(sam.Read);
	}

	[Fact]
	public async Task A_lock_is_known_by_the_title_of_a_card_with_one_request_at_most()
	{
		var (sam, _) = await Locked(LockedShow);
		for (var i = 0; i < 5; i++)
		{
			Assert.NotNull((await sam.Gate.PassAsync(Gated.Card(i % 2 == 0 ? sam.Episode : sam.Special))).Held);
		}

		Assert.Equal(sam.Show.Id, Assert.Single(sam.Read));
	}

	[Fact]
	public async Task Play_all_and_shuffle_leave_locked_titles_out_and_say_so_once()
	{
		var (sam, _) = await Locked(LockedFilm, LockedShow);
		var second = Dto(BaseItemDto_Type.Movie, tmdb: "3003");
		BaseItemDto[] list = [sam.Film, sam.Episode, sam.Other, sam.Special, second];
		var pass = await sam.Gate.PassAsync(new QueuePlayRequest(list[0], Queue(0, list)) { Items = list, AnyStart = true });
		var queue = Assert.IsType<QueuePlayRequest>(pass.Play);
		Assert.Null(pass.Held);
		Assert.Equal(Queue(0, sam.Other, second).ItemIds, queue.Queue.ItemIds);
		Assert.Equal((0, sam.Other.Id), (queue.Queue.StartIndex, queue.First.Id));
		Assert.Equal("Skipped 2 titles you watch together with a friend.", pass.SkippedText);

		// one picked by hand in the middle plays, and the locked ones around it are left out
		pass = await sam.Gate.PassAsync(new QueuePlayRequest(sam.Other, Queue(1, sam.Film, sam.Other, second)) { Items = [sam.Film, sam.Other, second] });
		Assert.Equal((0, 2), (((QueuePlayRequest)pass.Play).Queue.StartIndex, ((QueuePlayRequest)pass.Play).Queue.ItemIds.Count));
		Assert.Equal("Skipped Example Film: you and Bob watch it together.", pass.SkippedText);

		Assert.Equal((2, "Skipped 2 titles you watch together with a friend."), await sam.Gate.FirstFreeAsync(list, 0)); // a player with no queue
		pass = await sam.Gate.PassAsync(Queue(0, sam.Other, sam.Film, second)); // another device's list
		Assert.Equal(Queue(0, sam.Other, second).ItemIds, ((BridgePlayRequest)pass.Play).ItemIds);
	}

	[Fact]
	public async Task A_play_sent_to_another_device_is_held_too_and_said()
	{
		var (sam, _) = await Locked(LockedFilm);
		var (said, sent) = (new List<string>(), new List<Guid?>());
		var client = new Mock<IJellyfinClient>();
		client.Setup(c => c.PlayOnSession(It.IsAny<string>(), It.IsAny<IEnumerable<Guid?>>())).Callback((string _, IEnumerable<Guid?> ids) => sent.AddRange(ids)).ReturnsAsync(true);
		var navigation = new Mock<INavigationServiceCore>();
		var settings = new Mock<ISettings>();
		var commands = new GlobalCommands(navigation.Object, client.Object, Mock.Of<INavigationViewServiceCore>(), settings.Object);
		var (session, remote) = (SessionInfo.SessionId, SessionInfo.RemoteSessionId);
		void Hear(object? sender, string text) => said.Add(text);
		ItemUserData.Refused += Hear;
		try
		{
			(WatchLockGate.App, SessionInfo.SessionId, SessionInfo.RemoteSessionId) = (sam.Gate, "here", "there");
			await commands.Play(sam.Film, null);
			await commands.PlayInOrder([sam.Film], 0);
			Assert.Empty(sent);
			Assert.Equal(["You and Bob watch this only together.", "You and Bob watch this only together."], said);

			await commands.PlayInOrder([sam.Film, sam.Other], 0, anyStart: true);
			Assert.Equal([sam.Other.Id], sent);
			Assert.Equal("Skipped Example Film: you and Bob watch it together.", said[^1]);
			Assert.Empty(navigation.Invocations);
		}
		finally
		{
			(WatchLockGate.App, SessionInfo.SessionId, SessionInfo.RemoteSessionId) = (null, session, remote);
			ItemUserData.Refused -= Hear;
		}
	}

	[Fact]
	public async Task A_party_with_somebody_else_or_by_a_pasted_code_does_not_count()
	{
		var (sam, bob) = await Locked(LockedFilm);
		var entry = sam.Locks.Locked.Single();
		await Join(sam, bob);
		Assert.True(sam.Party.IsOn(entry));
		Assert.False(sam.Party.IsOn(entry with { FriendId = "somebody else" }));
		Assert.True(sam.Party.IsOn(entry with { FriendId = "somebody else", Devices = [bob.Pc.Inbox.Book!.Me.Me.Id] })); // their TV, by their own word
		sam.Pc.Session.Leave(null);
		await Until(() => !bob.Pc.Session.IsActive);

		// Bob's code, pasted: nothing says whose it is
		using (var me = bob.Pc.Social.Identity("Bob"))
		{
			Assert.Null(bob.Pc.Session.HostRoom("Bob", me, null));
		}

		Assert.Null(await sam.Pc.Session.JoinAsync(bob.Pc.Session.InviteCode!, "Sam"));
		await Ticking(() => sam.Pc.Session.IsConnected && bob.Pc.Session.IsConnected, sam.Pc, bob.Pc);
		Assert.False(sam.Party.IsOn(entry));
		Assert.NotNull((await sam.Gate.PassAsync(sam.Film)).Held);
	}
}
