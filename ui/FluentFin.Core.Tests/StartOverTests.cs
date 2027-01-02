using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Kiota.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.26: Start over (a show or a season for a rewatch) and its Undo, against a server kept in memory: what is sent, what is said, and
/// what every episode is at afterwards. Nixie TV's bugs of the same feature have a case each, here or in <see cref="SiloStartOverTests"/>.
/// </summary>
[Collection(ItemUserDataCollection.Name)]
public sealed class StartOverTests : IDisposable
{
	private static readonly Guid Me = Guid.NewGuid();
	private static readonly DateTimeOffset Seen = new(2026, 5, 1, 20, 0, 0, TimeSpan.Zero);

	private readonly Server _server = new();
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly QuickTime _time = new();
	private readonly StartOver _over;
	private readonly List<UndoOffer> _offers = [];
	private readonly List<string> _said = [];
	private readonly List<ItemUserDataChangedEventArgs> _changes = [];
	private readonly List<ConfirmPrompt> _asked = [];
	private readonly BaseItemDto _show = new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series, Name = "Long Road", UserData = new UserItemDataDto { Played = true, IsFavorite = true } };
	private readonly BaseItemDto _second;
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-startover-" + Guid.NewGuid().ToString("N"));
	private Guid _user = Me;

	public StartOverTests()
	{
		_second = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season, Name = "Season 2", SeriesName = "Long Road", SeriesId = _show.Id, IndexNumber = 2, UserData = new UserItemDataDto { Played = true } };
		_server.Seasons[_second.Id!.Value] = 2;
		_server.Add(0, 1, played: true);
		for (var season = 1; season <= 2; season++)
		{
			for (var n = 1; n <= 8; n++)
			{
				_server.Add(season, n, played: n < 8, position: n == 8 ? 9_000_000_000 : 0);
			}
		}

		_client.Setup(x => x.BaseUrl).Returns("https://media.example");
		_client.Setup(x => x.UserId).Returns(() => _user);
		_client.As<IStartOverServer>().Setup(x => x.OpenStartOver()).Returns(() => _server.Open ? _server : null);
		_server.Of = (IStartOverServer)_client.Object;
		_over = new StartOver(_client.Object, null, _time);
		ItemUserData.UndoOffered += OnOffer;
		ItemUserData.Refused += OnSaid;
		ItemUserData.Changed += OnChanged;
	}

	public void Dispose()
	{
		ItemUserData.UndoOffered -= OnOffer;
		ItemUserData.Refused -= OnSaid;
		ItemUserData.Changed -= OnChanged;
		TestFolder.Delete(_folder);
	}

	// a run of the app
	private StartOver Run() => new(_client.Object, null, _time, notes: new StartOverNotes(_folder));

	private static string Key => HomeCache.FileKey("https://media.example", Me);

	private string[] Kept => Directory.Exists(_folder) ? Directory.GetFiles(_folder) : [];

	[Fact]
	public async Task ClosedInTheMiddleOfAnUndo_TheNextRunPutsTheRestBack_AndLeavesWhatWasPlayedSince()
	{
		var before = Copy(_server.Episodes);
		var over = Run();
		await over.PressAsync(_show, _ => Task.FromResult(true));
		_server.OnRestore = back =>
		{
			_server.Put(back.Take(6));
			return new TaskCompletionSource().Task; // the rest is on its way when the app closes
		};
		_ = _offers[0].Undo();
		await over.CloseAsync(TimeSpan.FromMilliseconds(100));
		Assert.Contains(_server.Episodes, x => x.Started);
		Assert.Single(Kept);

		// played since, on another device
		var since = _server.Episodes.Last(x => x.SeasonNumber == 2 && before.Single(y => y.Id == x.Id).Played) with { PositionTicks = 50 };
		_server.Set(since);
		_server.OnRestore = null;
		_said.Clear();
		var home = new List<string>();
		HomeReads.Late += home.Add;
		await Run().FinishAsync(Key);
		HomeReads.Late -= home.Add;
		Assert.Equal([Key], home); // Home, read before it was all back, is read again
		Assert.Equal(before.Select(x => x.Id == since.Id ? since : x), _server.Episodes);
		Assert.Equal("Back as it was, apart from episodes played since.", Assert.Single(_said));
		Assert.Empty(Kept);
	}

	[Fact]
	public async Task TheClose_WaitsForTheUndoBeingSent()
	{
		var before = Copy(_server.Episodes);
		var over = Run();
		await over.PressAsync(_show, _ => Task.FromResult(true));
		_server.OnRestore = async back =>
		{
			await Task.Delay(200);
			_server.Put(back);
		};
		var undo = _offers[0].Undo();
		await over.CloseAsync(TimeSpan.FromSeconds(20));
		Assert.True(undo.IsCompletedSuccessfully);
		Assert.Equal(before, _server.Episodes);
		Assert.Empty(Kept);
	}

	[Fact]
	public async Task AnUndoNobodyPressed_IsNeverMade_AfterACrashNorAClose()
	{
		var note = "";
		_server.OnUnmark = all =>
		{
			note = File.ReadAllText(Assert.Single(Kept)); // there before it is sent
			_server.Clear(all);
			return Task.CompletedTask;
		};
		var over = Run();
		await over.PressAsync(_show, _ => Task.FromResult(true));
		Assert.DoesNotContain("Long Road", note, StringComparison.Ordinal);
		Assert.Single(Kept);
		await Run().FinishAsync(Key); // a crash
		Assert.Empty(Kept);
		Assert.All(_server.Episodes, x => Assert.False(x.Started));

		_server.Set(_server.Episodes[3] with { Played = true });
		await over.PressAsync(_show, _ => Task.FromResult(true));
		await over.CloseAsync(TimeSpan.FromSeconds(1));
		Assert.Empty(Kept);
	}

	[Fact]
	public async Task AnotherProfilesSignIn_FinishesNothing_ItsOwnDoes_AndTheWordsSayTheSignInEnded()
	{
		var before = Copy(_server.Episodes);
		var over = Run();
		await over.PressAsync(_show, _ => Task.FromResult(true));
		_server.OnRestore = _ => throw new ApiException("ended") { ResponseStatusCode = 401 };
		Assert.False(await _offers[0].Undo());
		Assert.Equal("Your sign-in ended before everything was back. Nixie puts back the rest when you sign in again.", Assert.Single(_said));
		Assert.Single(_offers); // no second Undo that can't work

		_server.OnRestore = null;
		_user = Guid.NewGuid();
		await over.FinishAsync(HomeCache.FileKey("https://media.example", _user));
		await over.FinishAsync(Key);
		Assert.All(_server.Episodes, x => Assert.False(x.Started));
		_user = Me;
		await over.FinishAsync(Key);
		Assert.Equal(before, _server.Episodes);
	}

	// the second review: an Undo of the whole show, cut off, put back a season started over after it
	private async Task<StartOver> CutOff()
	{
		var over = Run();
		await over.PressAsync(_show, _ => Task.FromResult(true));
		_server.OnRestore = _ => throw new HttpRequestException("lost");
		Assert.False(await _offers[^1].Undo());
		_server.OnRestore = null;
		return over;
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AnUndoCutOff_LeavesASeasonStartedOverAfterIt(bool refused)
	{
		var before = Copy(_server.Episodes);
		var over = await CutOff();
		_server.Put(before.Where(x => x.SeasonNumber == 2)); // that season was back already
		if (refused)
		{
			_server.OnUnmark = _ => throw new ApiException("no") { ResponseStatusCode = 403 };
		}

		Assert.Equal(!refused, await over.PressAsync(_second, _ => Task.FromResult(true)));
		await over.CloseAsync(TimeSpan.FromSeconds(1));
		await Run().FinishAsync(Key);
		Assert.Equal(before.Where(x => x.SeasonNumber != 2), _server.Episodes.Where(x => x.SeasonNumber != 2));
		Assert.All(_server.Episodes.Where(x => x.SeasonNumber == 2), x => Assert.Equal(refused, x.Started));
		Assert.Empty(Kept);
	}

	[Fact]
	public async Task AnUndoCutOff_LeavesWhatWasMarkedByHandAfterIt()
	{
		var before = Copy(_server.Episodes);
		var over = await CutOff();
		_client.Setup(x => x.SetPlayed(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync((BaseItemDto _, bool played) => new UserItemDataDto { Played = played });
		ItemUserData.MarkedByHand += over.OnMarkedByHand;
		try
		{
			var one = before.First(x => x.SeasonNumber == 1);
			await ItemUserData.SetPlayedAsync(_client.Object, new BaseItemDto { Id = one.Id, Type = BaseItemDto_Type.Episode, SeriesId = _show.Id }, false);
			await ItemUserData.SetPlayedAsync(_client.Object, _second, false);
			await Run().FinishAsync(Key);
			bool Marked(EpisodeWatch x) => x.Id == one.Id || x.SeasonNumber == 2;
			Assert.Equal(before.Where(x => !Marked(x)), _server.Episodes.Where(x => !Marked(x)));
			Assert.All(_server.Episodes.Where(Marked), x => Assert.False(x.Started));

			_server.Put(before);
			over = await CutOff();
			await ItemUserData.SetPlayedAsync(_client.Object, _show, false);
			Assert.Empty(Kept); // nothing is left of it
		}
		finally
		{
			ItemUserData.MarkedByHand -= over.OnMarkedByHand;
		}
	}

	[Fact]
	public async Task AnUndoCutOff_IsFinishedWithinADay()
	{
		await CutOff();
		_time.Advance(TimeSpan.FromHours(25));
		await Run().FinishAsync(Key);
		Assert.All(_server.Episodes, x => Assert.False(x.Started));
		Assert.Empty(Kept);
	}

	[Fact]
	public async Task EachThingStartedOver_HasAnUndoOfItsOwn()
	{
		var before = Copy(_server.Episodes);
		await Press(_second);
		await Press(_show);
		Assert.Equal(ItemMenuCommand.UndoStartOver, _over.EntryFor(_second)?.Command);
		Assert.Equal(ItemMenuCommand.UndoStartOver, _over.EntryFor(_show)?.Command);
		Assert.True(await _offers[1].Undo());
		Assert.All(_server.Episodes.Where(x => x.SeasonNumber == 2), x => Assert.False(x.Started));
		Assert.True(await _offers[0].Undo());
		Assert.Equal(before, _server.Episodes);
	}

	[Fact]
	public async Task ResumePointsTheServerKept_DontKeepTheUndoFromPuttingTheMarksBack()
	{
		_server.Set(_server.Episodes[3] with { PositionTicks = 70_000_000 });
		var before = Copy(_server.Episodes);
		_server.KeepsPositions = true;
		_server.OnClear = () => throw new HttpRequestException("lost");
		await Press(_show);
		await _offers[0].Undo();
		Assert.Equal(before.Select(x => (x.Played, x.PositionTicks)), _server.Episodes.Select(x => (x.Played, x.PositionTicks)));
	}

	[Fact]
	public async Task ASeasonThatListsSpecials_SaysSo()
	{
		_server.Seasons.Clear(); // its list has the special that airs within it
		await Press(_second);
		Assert.StartsWith("Clears every watched mark and resume point of this season, its Specials included.", _asked[0].Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task APromisedUndo_ComesBackAfterAnotherNotice_ForTheTimeLeft()
	{
		await Press(_show);
		var notices = new PromisedUndos();
		notices.Replaced(_offers[0], null);
		_time.Advance(TimeSpan.FromSeconds(12));
		var (offer, _) = notices.Next();
		Assert.Equal(("Started over. Undo is there for 18 seconds.", TimeSpan.FromSeconds(18)), (offer!.Message, offer.ShowFor));
		Assert.Equal((null, null), notices.Next());

		var work = new TaskCompletionSource();
		notices.Replaced(offer, null);
		notices.Replaced(null, new("Putting it back", work.Task));
		Assert.NotNull(notices.Next().Work);
		_time.Advance(TimeSpan.FromSeconds(18));
		Assert.Equal((null, null), notices.Next());

		notices.Replaced(_offers[0] with { Return = null }, null); // one not promised goes, as ever
		Assert.Equal((null, null), notices.Next());
	}

	private void OnOffer(object? sender, UndoOffer offer) => _offers.Add(offer);

	private void OnSaid(object? sender, string said) => _said.Add(said);

	private void OnChanged(object? sender, ItemUserDataChangedEventArgs e)
	{
		if (e.ItemId == _show.Id || e.ItemId == _second.Id)
		{
			_changes.Add(e);
		}
	}

	private Task<bool> Press(BaseItemDto item, bool yes = true) => _over.PressAsync(item, prompt =>
	{
		_asked.Add(prompt);
		return Task.FromResult(yes);
	});

	private static EpisodeWatch[] Copy(IEnumerable<EpisodeWatch> of) => [.. of];

	[Fact]
	public async Task AWholeShow_IsUnwatched_WithNoResumePoint_AndUndoPutsBackExactlyWhatWasThere()
	{
		var before = Copy(_server.Episodes);

		Assert.True(await Press(_show));

		Assert.All(_server.Episodes, x => Assert.False(x.Started));
		Assert.Equal(["unmark"], _server.Sent);
		var question = Assert.Single(_asked);
		Assert.Equal(("Start Long Road over?", "Start over"), (question.Title, question.ConfirmText));
		Assert.Equal("Clears every watched mark and resume point of the show, Specials included. Undo is there for 30 seconds.", question.Message);
		var offer = Assert.Single(_offers);
		Assert.Equal(("Started over. Undo is there for 30 seconds.", TimeSpan.FromSeconds(30), true), (offer.Message, offer.ShowFor, offer.Always));
		var change = Assert.Single(_changes);
		Assert.Equal((StartOverStep.Done, false, false, true), (change.StartOver, change.Mixed, change.UserData.Played, change.UserData.IsFavorite));

		Assert.True(await offer.UndoAs(_client.Object));

		Assert.Equal(before, _server.Episodes); // the date and the count too
		Assert.Equal("Back as it was.", Assert.Single(_said));
		Assert.Equal((StartOverStep.Undone, true), (_changes[^1].StartOver, _changes[^1].Mixed));
		Assert.Null(offer.AfterUndo(true)); // said already
	}

	[Fact]
	public async Task ASeason_StartsOverAlone()
	{
		var before = Copy(_server.Episodes);
		Assert.True(await Press(_second));
		Assert.Equal("Start Season 2 of Long Road over?", _asked[0].Title);
		Assert.Equal("Clears every watched mark and resume point of this season. Undo is there for 30 seconds.", _asked[0].Message);
		Assert.Equal("Season started over. Undo is there for 30 seconds.", _offers[0].Message);
		Assert.Equal(before.Where(x => x.SeasonNumber != 2), _server.Episodes.Where(x => x.SeasonNumber != 2));
		Assert.All(_server.Episodes.Where(x => x.SeasonNumber == 2), x => Assert.False(x.Started));
		await _offers[0].UndoAs(_client.Object);
		Assert.Equal(before, _server.Episodes);
	}

	[Fact]
	public async Task ANo_SendsNothing()
	{
		Assert.False(await Press(_show, yes: false));
		Assert.Empty(_server.Sent);
		Assert.Empty(_offers);
		Assert.Empty(_changes);
	}

	[Fact]
	public async Task AnEpisodeWatchedOrBegunSince_StaysAsItIs_AndTheWordsSaySo()
	{
		await Press(_show);
		var (first, second, third) = (_server.Episodes.First(x => x.SeasonNumber == 1), _server.Episodes.Where(x => x.SeasonNumber == 1).ElementAt(1), _server.Episodes.Last());
		_server.Set(first with { Played = true, LastPlayed = Seen.AddDays(200), PlayCount = 1 });
		_server.Set(second with { PositionTicks = 50 });
		Assert.True(await _offers[0].UndoAs(_client.Object));
		Assert.Equal((Seen.AddDays(200), 1), (_server[first.Id].LastPlayed!.Value, _server[first.Id].PlayCount));
		Assert.Equal((false, 50L), (_server[second.Id].Played, _server[second.Id].PositionTicks));
		Assert.Equal(9_000_000_000, _server[third.Id].PositionTicks);
		Assert.Equal("Back as it was, apart from episodes played since.", _said[^1]);
	}

	[Fact]
	public async Task EpisodesThatCantBeRead_MeanNoUndo_SaidBeforeTheYes()
	{
		_server.OnRead = () => throw new HttpRequestException("lost");
		Assert.True(await Press(_show));
		Assert.EndsWith("There is no Undo for this: what each episode is at couldn't be read. It can't be undone.", _asked[0].Message, StringComparison.Ordinal);
		Assert.Empty(_offers);
		Assert.Equal("Started over, but some resume points may still be there.", Assert.Single(_said)); // that couldn't be looked at either
	}

	[Fact]
	public async Task WhenOnlyTheSecondReadFails_NothingIsReset()
	{
		var reads = 0;
		_server.OnRead = () => ++reads == 1 ? Task.CompletedTask : throw new HttpRequestException("lost");
		Assert.False(await Press(_show));
		Assert.Empty(_server.Sent);
		Assert.StartsWith("Couldn't start Long Road over", Assert.Single(_said), StringComparison.Ordinal);
	}

	[Fact]
	public async Task ARefusal_IsBelieved_AndNothingIsClaimed()
	{
		_server.OnUnmark = _ => throw new ApiException("no") { ResponseStatusCode = 403 };
		Assert.False(await Press(_show));
		Assert.Empty(_offers);
		Assert.Empty(_changes);
		Assert.StartsWith("Couldn't start Long Road over", Assert.Single(_said), StringComparison.Ordinal);
		Assert.Equal(["unmark"], _server.Sent);
		Assert.Equal([(false, _server.HeldBefore)], _server.HoldEnded);
	}

	[Theory]
	[InlineData(17, "Started over. Undo is there for 30 seconds.")]
	[InlineData(5, "Only part of it started over. Undo is there for 30 seconds.")]
	public async Task ALostAnswer_IsNotTakenForANo_TheEpisodesSay(int done, string said)
	{
		var before = Copy(_server.Episodes);
		_server.OnUnmark = all =>
		{
			_server.Clear(all.Take(done));
			throw new HttpRequestException("lost");
		};
		Assert.True(await Press(_show));
		Assert.Equal(said, Assert.Single(_offers).Message);
		Assert.Equal(done != 17, _changes[0].Mixed);
		await _offers[0].UndoAs(_client.Object);
		Assert.Equal(before, _server.Episodes);
	}

	[Fact]
	public async Task ALostAnswer_WithEveryEpisodeAsItWas_OrThatCantBeLookedAt_IsSaid_AndKeepsTheUndo()
	{
		const string unknown = "No clear answer from the server: it may have started over. Undo is there for 30 seconds.";
		var before = Copy(_server.Episodes);
		_server.OnUnmark = _ => throw new HttpRequestException("lost");
		Assert.True(await Press(_show));
		Assert.Equal(unknown, Assert.Single(_offers).Message);
		_server.Clear(_server.Episodes); // it came after all
		await _offers[0].Undo();
		Assert.Equal(before, _server.Episodes);
		_offers.Clear();

		_server.OnUnmark = _ =>
		{
			_server.OnRead = () => throw new HttpRequestException("lost");
			throw new HttpRequestException("lost");
		};
		Assert.True(await Press(_show));
		Assert.Equal(unknown, Assert.Single(_offers).Message);
	}

	// Nixie TV's 7th: one 429, and the start over was lost
	[Fact]
	public async Task ABusyServer_IsWaitedFor_AndAskedAgain()
	{
		_server.OnUnmark = all =>
		{
			if (_server.Sent.Count(x => x == "unmark") == 1)
			{
				throw new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(7), code: "rate_limited");
			}

			_server.Clear(all);
			return Task.CompletedTask;
		};
		var began = _time.GetUtcNow();
		Assert.True(await Press(_show));
		Assert.Equal(["unmark", "unmark"], _server.Sent);
		Assert.InRange((_time.GetUtcNow() - began).TotalSeconds, 7, 12);
		Assert.Equal("Started over. Undo is there for 30 seconds.", _offers[0].Message);
	}

	[Fact]
	public async Task ResumePointsTheServerKept_AreTakenAwayToo_AtMostSixAtOnce()
	{
		foreach (var episode in Copy(_server.Episodes))
		{
			_server.Set(episode with { PositionTicks = 70 });
		}

		_server.KeepsPositions = true;
		await Press(_show);
		Assert.All(_server.Episodes, x => Assert.False(x.Started));
		Assert.Equal(17, _server.Sent.Count(x => x == "clear"));
		Assert.InRange(_server.MostAtOnce, 1, StartOver.AtOnce);

		_server.Set(_server.Episodes[3] with { PositionTicks = 70 });
		_server.OnClear = () => throw new HttpRequestException("lost");
		await Press(_show);
		Assert.Equal("Started over, but some resume points may still be there. Undo is there for 30 seconds.", _offers[^1].Message);
	}

	[Fact]
	public async Task AnUndoThatBreaksOff_OffersItselfAgain_AndAsksForWhatIsMissingAlone()
	{
		var before = Copy(_server.Episodes);
		await Press(_show);
		var restored = new List<Guid>();
		_server.OnRestore = back =>
		{
			if (restored.Count >= 6)
			{
				throw new HttpRequestException("lost");
			}

			restored.AddRange(back.Take(6).Select(x => x.Id));
			_server.Put(back.Take(6));
			throw new HttpRequestException("lost");
		};
		Assert.False(await _offers[0].UndoAs(_client.Object));
		Assert.Equal("Not everything is back yet. Press Undo again within 30 seconds.", _offers[1].Message);
		Assert.Equal("Undo start over", _over.EntryFor(_show)?.Text);

		_server.OnRestore = back =>
		{
			Assert.Empty(back.Select(x => x.Id).Intersect(restored));
			_server.Put(back);
			return Task.CompletedTask;
		};
		Assert.True(await _offers[1].UndoAs(_client.Object));
		Assert.Equal(before, _server.Episodes);
		Assert.Equal("Back as it was.", _said[^1]);
	}

	[Fact]
	public async Task AnUndo_WaitsForAResetThatStillRuns()
	{
		var before = Copy(_server.Episodes);
		var left = new Queue<EpisodeWatch>(before);
		_server.OnUnmark = _ =>
		{
			_server.Clear([left.Dequeue(), left.Dequeue()]);
			_server.OnRead = () =>
			{
				_server.Clear(left.Count > 4 ? [left.Dequeue(), left.Dequeue(), left.Dequeue(), left.Dequeue()] : left.ToArray());
				if (left.Count <= 4)
				{
					left.Clear();
				}

				return Task.CompletedTask;
			};
			throw new HttpRequestException("lost");
		};
		await Press(_show);
		Assert.StartsWith("Only part of it", _offers[0].Message, StringComparison.Ordinal);
		Assert.True(await _offers[0].UndoAs(_client.Object));
		Assert.Equal(before, _server.Episodes);
	}

	[Fact]
	public async Task SomebodyElseSignedIn_NothingMoreIsSent_NorSaid()
	{
		await Press(_show);
		var after = Copy(_server.Episodes);
		_server.Open = false;
		_user = Guid.NewGuid();
		Assert.False(await _offers[0].Undo());
		Assert.Null(_over.EntryFor(_show)?.Command is ItemMenuCommand.UndoStartOver ? "the Undo" : null);
		Assert.Equal(after, _server.Episodes);
		Assert.Equal(["unmark"], _server.Sent);
		Assert.Empty(_said);

		// and between the question and the reset
		_server.Open = true;
		_user = Me;
		_server.Put(after.Select(x => x with { Played = true }));
		_server.Sent.Clear();
		_offers.Clear();
		_changes.Clear();
		Assert.False(await _over.PressAsync(_show, _ =>
		{
			_server.Open = false;
			return Task.FromResult(true);
		}));
		Assert.Empty(_server.Sent);
		Assert.Empty(_offers);
		Assert.Empty(_changes);
	}

	[Fact]
	public async Task ASecondPress_WaitsItsTurn_AndSaysSo()
	{
		var gate = new TaskCompletionSource();
		_server.OnUnmark = async all =>
		{
			await gate.Task;
			_server.Clear(all);
		};
		var first = Press(_show);
		Assert.False(await Press(_second));
		Assert.Equal("One moment: Start over is still being sent.", Assert.Single(_said));
		Assert.Single(_asked);
		gate.SetResult();
		Assert.True(await first);
		Assert.Equal(["unmark"], _server.Sent);
	}

	[Fact]
	public async Task TheUndo_IsInTheMenuForItsTime_AndAnEarlierOneIsKeptWhenTheNextIsRefused()
	{
		await Press(_second);
		Assert.Equal((ItemMenuCommand.UndoStartOver, "Puts the season back as it was."), (_over.EntryFor(_second)!.Command, _over.EntryFor(_second)!.Detail));
		_time.Advance(TimeSpan.FromSeconds(20));
		_server.OnUnmark = _ => throw new ApiException("no") { ResponseStatusCode = 403 };
		Assert.False(await Press(_show));
		Assert.Equal(ItemMenuCommand.UndoStartOver, _over.EntryFor(_second)?.Command);
		_time.Advance(TimeSpan.FromSeconds(15));
		Assert.NotEqual(ItemMenuCommand.UndoStartOver, _over.EntryFor(_second)?.Command);
	}

	[Fact]
	public async Task TheMenusUndo_PutsItBack()
	{
		var before = Copy(_server.Episodes);
		await Press(_second);
		await _over.UndoPressAsync(_second);
		Assert.Equal(before, _server.Episodes);
		await _over.UndoPressAsync(_second); // over: nothing
		Assert.Equal(before, _server.Episodes);
	}

	[Fact]
	public void TheEntry_IsThereForAShowOrSeason_OnlyWithSomethingWatched_NeverOnACard()
	{
		Assert.Equal((ItemMenuCommand.StartOver, "Start over"), (_over.EntryFor(_show)!.Command, _over.EntryFor(_show)!.Text));
		Assert.Equal("Start season over", _over.EntryFor(_second)?.Text);
		Assert.Null(_over.EntryFor(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series, RecursiveItemCount = 9, UserData = new UserItemDataDto { UnplayedItemCount = 9 } }));
		Assert.NotNull(_over.EntryFor(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series, RecursiveItemCount = 9, UserData = new UserItemDataDto { UnplayedItemCount = 8 } }));
		Assert.Null(_over.EntryFor(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { Played = true } }));

		ItemMenuEntry entry = _over.EntryFor(_show)!;
		Assert.Contains(entry, ItemMenu.For(_show, null, includePlay: false, canEditSegments: false, startOver: entry).SelectMany(x => x));
		Assert.DoesNotContain(entry, ItemMenu.For(_show, null, includePlay: true, canEditSegments: false, startOver: entry).SelectMany(x => x));
		Assert.Null(new StartOver(Mock.Of<IJellyfinClient>(), null, _time).EntryFor(_show)); // a client without it
	}

	[Fact]
	public async Task OnePartWayOnly_GivesTheEntry_ByTheKeptEpisodes_AndTheyAreAskedAgainAfter()
	{
		var asked = 0;
		_client.Setup(x => x.GetSeriesEpisodes(_show.Id!.Value)).ReturnsAsync(() =>
		{
			asked++;
			return new BaseItemDtoQueryResult { Items = [.. _server.Episodes.Select(x => new BaseItemDto
			{
				Id = x.Id, Type = BaseItemDto_Type.Episode, ParentIndexNumber = x.SeasonNumber, SeasonId = x.SeasonNumber == 2 ? _second.Id : Guid.Empty,
				UserData = new UserItemDataDto { Played = x.Played, PlaybackPositionTicks = x.PositionTicks },
			})] };
		});
		_server.Clear(_server.Episodes.SkipLast(1));
		_show.UserData = new UserItemDataDto { Played = false };
		using var kept = new SeriesEpisodes(_client.Object, () => 0, TimeProvider.System, subscribe: true);
		var over = new StartOver(_client.Object, kept, _time);
		Assert.Null(over.EntryFor(_show)); // nothing says so yet
		await kept.Get(_show.Id!.Value);
		Assert.NotNull(over.EntryFor(_show));
		Assert.NotNull(over.EntryFor(_second));
		Assert.True(await over.PressAsync(_show, _ => Task.FromResult(true)));
		await kept.Get(_show.Id!.Value);
		Assert.Equal(2, asked);
		Assert.Equal(ItemMenuCommand.UndoStartOver, over.EntryFor(_show)?.Command);
		Assert.Null(over.EntryFor(_second));
	}

	[Fact]
	public async Task TheShowsPage_GoesToItsFirstSeason_AndUndoBackToTheOneItWasOn()
	{
		List<BaseItemDto> seasons = [.. Enumerable.Range(0, 4).Select(n => new BaseItemDto { Id = n == 2 ? _second.Id : Guid.NewGuid(), Type = BaseItemDto_Type.Season, IndexNumber = n, Name = $"Season {n}", SeriesId = _show.Id })];
		_client.Setup(x => x.GetItem(_show.Id!.Value)).ReturnsAsync(_show);
		_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync((BaseItemDto parent, bool _) => new BaseItemDtoQueryResult
		{
			Items = parent.Id == _show.Id ? [.. seasons] : [new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeasonId = parent.Id }],
		});
		var page = new SeriesViewModel(_client.Object);
		await page.OnNavigatedTo(_show);
		await page.SelectSeasonCommand.ExecuteAsync(seasons[3]);
		try
		{
			await Press(_show);
			await Until(() => page.SelectedSeason?.IndexNumber == 1);
			await _offers[0].UndoAs(_client.Object);
			await Until(() => page.SelectedSeason?.IndexNumber == 3);

			// a season chosen meanwhile stays
			await Press(_show);
			await Until(() => page.SelectedSeason?.IndexNumber == 1 && !page.IsLoadingEpisodes);
			await page.SelectSeasonCommand.ExecuteAsync(seasons[2]);
			await _offers[^1].UndoAs(_client.Object);
			await Task.Delay(100);
			Assert.Equal(2, page.SelectedSeason?.IndexNumber);
		}
		finally
		{
			await page.OnNavigatedFrom();
		}
	}

	private static async Task Until(Func<bool> done)
	{
		for (var i = 0; i < 200 && !done(); i++)
		{
			await Task.Delay(25);
		}

		Assert.True(done());
	}

	[Fact]
	public void WhereDatesDontComeBack_TheWordsSaySo()
	{
		Assert.Equal("Clears every watched mark and resume point of this season. Undo is there for 30 seconds. It brings back watched marks and resume points, not play dates or counts.",
			StartOverWords.Question(_second, specials: false, noUndo: false, dates: false).Message);
		Assert.Equal("Watched marks and resume points are back. Play dates and counts aren't.", StartOverWords.Undone(0, dates: false));
		Assert.Equal("Watched marks and resume points are back, apart from episodes played since. Play dates and counts aren't.", StartOverWords.Undone(2, dates: false));
	}

	// waits end at once, and the clock has moved by them
	private sealed class QuickTime : TimeProvider
	{
		private DateTimeOffset _now = Seen.AddDays(100);

		public override long TimestampFrequency => TimeSpan.TicksPerSecond;

		public override DateTimeOffset GetUtcNow() => _now;

		public override long GetTimestamp() => _now.Ticks;

		public void Advance(TimeSpan by) => _now += by;

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			_now += dueTime;
			return System.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
		}
	}

	private sealed class Server : IStartOverSession
	{
		private readonly Lock _lock = new();
		private readonly List<EpisodeWatch> _episodes = [];
		private int _atOnce;

		public IStartOverServer Of { get; set; } = null!;

		IStartOverServer IStartOverSession.Server => Of;

		public bool Open { get; set; } = true;

		public bool IsOpen => Open;

		public bool BringsDatesBack => true;

		public bool KeepsPositions { get; set; }

		public Dictionary<Guid, int> Seasons { get; } = [];

		public IReadOnlyList<EpisodeWatch> Episodes => _episodes;

		public EpisodeWatch this[Guid id] => _episodes.Single(x => x.Id == id);

		public List<string> Sent { get; } = [];

		public int MostAtOnce { get; private set; }

		public UpNextBefore HeldBefore { get; } = new("series-1", null);

		public List<(bool Undone, UpNextBefore Before)> HoldEnded { get; } = [];

		public Func<Task>? OnRead { get; set; }

		public Func<IReadOnlyList<EpisodeWatch>, Task>? OnUnmark { get; set; }

		public Func<Task>? OnClear { get; set; }

		public Func<IReadOnlyList<EpisodeWatch>, Task>? OnRestore { get; set; }

		public void Add(int season, int number, bool played, long position = 0) =>
			_episodes.Add(new(Guid.NewGuid(), season, played, position, played ? 2 : 1, Seen.AddHours(season * 24 + number)));

		public void Set(EpisodeWatch episode) => _episodes[_episodes.FindIndex(x => x.Id == episode.Id)] = episode;

		public void Put(IEnumerable<EpisodeWatch> back) => back.ToList().ForEach(Set);

		public void Clear(IEnumerable<EpisodeWatch> of) => Put([.. of.Select(x => x with { Played = false, PositionTicks = KeepsPositions ? x.PositionTicks : 0, PlayCount = 0, LastPlayed = null })]);

		private void Check()
		{
			if (!Open)
			{
				throw new OtherSignInException();
			}
		}

		private IReadOnlyList<EpisodeWatch> In(Guid item) => [.. _episodes.Where(x => !Seasons.TryGetValue(item, out var season) || x.SeasonNumber == season)];

		public async Task<IReadOnlyList<EpisodeWatch>> EpisodesAsync(Guid item)
		{
			Check();
			if (OnRead is { } read)
			{
				await read();
			}

			return In(item);
		}

		public Task UnmarkAsync(Guid item)
		{
			Check();
			Sent.Add("unmark");
			if (OnUnmark is { } unmark)
			{
				return unmark(In(item));
			}

			Clear(In(item));
			return Task.CompletedTask;
		}

		public async Task ClearPositionAsync(Guid episode)
		{
			Check();
			lock (_lock)
			{
				Sent.Add("clear");
				MostAtOnce = Math.Max(MostAtOnce, ++_atOnce);
			}

			await Task.Delay(10);
			lock (_lock)
			{
				_atOnce--;
				if (OnClear is null)
				{
					Set(this[episode] with { PositionTicks = 0 });
				}
			}

			if (OnClear is { } clear)
			{
				await clear();
			}
		}

		public Task RestoreAsync(IReadOnlyList<EpisodeWatch> back, IReadOnlyDictionary<Guid, EpisodeWatch> now)
		{
			Check();
			if (OnRestore is { } restore)
			{
				return restore(back);
			}

			Put(back);
			return Task.CompletedTask;
		}

		public Task<UpNextBefore?> HoldAsync(Guid show, IReadOnlyList<EpisodeWatch> episodes) => Task.FromResult<UpNextBefore?>(HeldBefore);

		public Task EndHoldAsync(UpNextBefore before, bool undone)
		{
			HoldEnded.Add((undone, before));
			return Task.CompletedTask;
		}
	}
}
