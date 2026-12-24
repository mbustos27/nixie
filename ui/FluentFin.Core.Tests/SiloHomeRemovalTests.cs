using System.Reactive.Subjects;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S4; the review's Major 1): on Silo, Home's Remove from Continue watching is what it is on Jellyfin: the resume point
/// cleared (<c>DELETE progress/{id}/position</c>), nothing else. No dismissal (it would drop the whole show from both rows, and may reach a
/// connected watch service); the show stays in Next up; the Undo puts the position back with one <c>sync/progress</c>. Home's view model on
/// <see cref="SiloClient"/>, whose session (<see cref="FakeHomeSession"/>) keeps the episode's resume point as Silo does.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloHomeRemovalTests : IDisposable
{
	static SiloHomeRemovalTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private const string Section = "154015615873494125";
	private const string Episode = "episode-tvdb-73587-1-1";
	private readonly FakeHomeSession _silo = new();
	private readonly SiloClient _client;
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-s4-remove-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;
	private double _position = 3.5; // Silo's resume point of the episode, in seconds (0: none)
	private bool _played; // 1.12.3: the episode marked watched (a show watched again: its next episode was watched before)
	private bool _gone; // 1.23.3: Silo's row holds the episode no longer (watched to the end)

	public SiloHomeRemovalTests()
	{
		_client = new SiloClient(new CoreListLogger<SiloClient>()) { HomeSessionForTests = _silo };
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		_silo.Answer = Answer;
	}

	public void Dispose()
	{
		_cache.Dispose();
		TestFolder.Delete(_folder);
	}

	private static Guid EpisodeId => SiloIds.Compat(SiloIdKind.Item, Episode);

	// Silo, as far as these tests go: the Continue watching section from the episode's resume point (under way, or the show's next episode
	// once it has none), the position's removal, and sync/progress putting one back
	private FakeHomeSession.Reply Answer(HttpMethod method, string path, string? body)
	{
		if (path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal))
		{
			return new(200, JsonSerializer.Serialize(new { sections = new[] { new { id = Section, section_type = "continue_watching", title = "Continue Watching", items = Array.Empty<object>() } } }));
		}

		if (path.StartsWith($"/api/v2/home/sections/{Section}/items", StringComparison.Ordinal))
		{
			var card = new Dictionary<string, object?>
			{
				["content_id"] = Episode, ["play_content_id"] = Episode, ["type"] = "episode", ["title"] = "Where Is Everybody?", ["series_id"] = "series-tvdb-73587",
				["series_title"] = "The Twilight Zone", ["season_number"] = 1, ["episode_number"] = 1, ["genres"] = Array.Empty<string>(), ["keywords"] = Array.Empty<string>(),
				["status"] = "matched", ["item_source"] = _position > 0 ? "in_progress" : "next_up",
				["user_state"] = new { played = _played, is_favorite = false, in_watchlist = false, not_interested = false },
			};
			if (_position > 0)
			{
				card["position_seconds"] = _position;
				card["duration_seconds"] = 60;
				card["progress_updated_at"] = "2026-12-02T07:30:51.000Z";
			}

			return new(200, JsonSerializer.Serialize(new { id = Section, section_type = "continue_watching", title = "Continue Watching", items = _gone ? [] : new[] { card } }));
		}

		if (path.StartsWith("/api/v2/home/dismissals/", StringComparison.Ordinal) && (method == HttpMethod.Put || method == HttpMethod.Delete))
		{
			_gone = method == HttpMethod.Put; // 1.23.3: a hide Silo takes drops the show from its row; its DELETE shows it again
			return new(204);
		}

		if (method == HttpMethod.Delete && path == $"/api/v2/progress/{Episode}/position")
		{
			_position = 0;
			return new(204);
		}

		if (method == HttpMethod.Post && path == "/api/v2/sync/progress")
		{
			using var sent = JsonDocument.Parse(body!);
			_position = sent.RootElement.GetProperty("items")[0].GetProperty("position_ms").GetInt64() / 1000.0;
			return new(200, JsonSerializer.Serialize(new { items = new[] { new { media_item_id = Episode, status = "success", index = 0 } }, summary = new { total = 1, succeeded = 1, failed = 0 } }));
		}

		return new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");
	}

	private async Task<HomeViewModel> Home()
	{
		var home = new HomeViewModel(_client, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()),
			_cache, Mock.Of<ILocalSettingsService>(), _clock);
		await home.OnNavigatedTo(null!);
		return home;
	}

	private static List<string?> Names(IEnumerable<BaseItemViewModel> items) => [.. items.Select(x => x.Dto.SeriesName ?? x.Dto.Name)];

	private List<string> Writes => [.. _silo.Paths.Where(x => !x.StartsWith("GET ", StringComparison.Ordinal))];

	private static UserDataChangedMessage Changed(Guid id, long ticks, bool played = false) => new()
	{
		Data = new UserDataChangeInfo { UserDataList = [new UserItemDataDto { ItemId = id, PlaybackPositionTicks = ticks, Played = played }] },
	};

	[Fact]
	public async Task Remove_ClearsTheResumePointOnly_AndSilosRowKeepsTheShow_AsItsNextEpisode()
	{
		var home = await Home();
		Assert.Equal(["The Twilight Zone"], Names(home.ContinueItems));
		Assert.Empty(home.NextUpItems);

		await home.RemoveFromContinueWatching(home.ContinueItems[0].Dto);

		Assert.Empty(home.ContinueItems);
		Assert.Equal([$"DELETE /api/v2/progress/{Episode}/position"], Writes); // no dismissal: nothing else changes on Silo
		Assert.Equal("Removed The Twilight Zone S1 E1 from Continue watching", home.Notice!.Message);

		// Home asked again later (its saved page no longer fresh): Silo's Continue Watching row (Next Up mode "combined") keeps the show, its
		// episode now a next episode with no resume point. 1.23.3: that is Home's Next up (Silo lists no Next Up row of its own), not a
		// Continue watching card with nothing to resume
		Assert.Empty((await _client.GetContinueWatching())!.Items!);
		var silos = (await _client.GetNextUp())!.Items!;
		Assert.Equal(["The Twilight Zone"], Names(silos.Select(BaseItemViewModel.FromDto)));
		Assert.Equal(0, silos[0].UserData!.PlaybackPositionTicks ?? 0);
		_clock.Advance(TimeSpan.FromHours(1));
		var again = await Home();
		Assert.Empty(again.ContinueItems);
		Assert.Equal(["The Twilight Zone"], Names(again.NextUpItems));
	}

	[Fact]
	public async Task Undo_PutsThePositionBack_WithOneSyncProgress()
	{
		var home = await Home();
		await home.RemoveFromContinueWatching(home.ContinueItems[0].Dto);

		await home.UndoRemoval();

		Assert.Equal(["The Twilight Zone"], Names(home.ContinueItems));
		Assert.Equal([$"DELETE /api/v2/progress/{Episode}/position", "POST /api/v2/sync/progress"], Writes);
		using var sync = JsonDocument.Parse(_silo.Sent.Last().Body!);
		var item = sync.RootElement.GetProperty("items")[0];
		Assert.Equal((Episode, 3_500L, true), (item.GetProperty("media_item_id").GetString(), item.GetProperty("position_ms").GetInt64(), item.GetProperty("force_overwrite").GetBoolean()));
		Assert.Equal(3.5, _position);

		_clock.Advance(TimeSpan.FromHours(1));
		var again = await Home(); // and Silo has it under way again
		Assert.Equal(["The Twilight Zone"], Names(again.ContinueItems));
		Assert.Empty(again.NextUpItems);
	}

	[Fact]
	public async Task TheRemovalsOwnMessage_WhileItIsPending_KeepsTheUndo()
	{
		var home = await Home();
		var held = new TaskCompletionSource();
		_silo.Hold = held.Task;
		var removing = home.RemoveFromContinueWatching(home.ContinueItems[0].Dto);
		_silo.Hold = null;

		// Silo's change message about the removal itself (S7: user_state.changed, the position now 0), before Silo's answer
		_socket.OnNext(Changed(EpisodeId, 0));
		Assert.True(SpinWait.SpinUntil(() => _silo.Sent.Count > 0, TimeSpan.FromSeconds(5)));
		held.SetResult();
		await removing;

		Assert.Empty(home.ContinueItems);
		Assert.True(home.Notice is { CanUndo: true }); // its own message isn't a change made elsewhere

		await home.UndoRemoval();
		Assert.Equal(["The Twilight Zone"], Names(home.ContinueItems));
		Assert.Equal(3.5, _position);
	}

	[Fact]
	public async Task APlayElsewhere_WhileTheRemovalIsPending_TakesTheUndoAway()
	{
		var home = await Home();
		await home.RemoveFromContinueWatching(home.ContinueItems[0].Dto);

		// played on another device meanwhile: a new resume point; the Undo would put the old one over it
		_socket.OnNext(Changed(EpisodeId, TimeSpan.FromSeconds(40).Ticks));

		Assert.True(SpinWait.SpinUntil(() => home.Notice is null && home.ContinueItems.Count > 0, TimeSpan.FromSeconds(5)));
		Assert.Equal(["The Twilight Zone"], Names(home.ContinueItems)); // back, as Silo has it
		Assert.Equal([$"DELETE /api/v2/progress/{Episode}/position"], Writes);
	}

	[Fact]
	public async Task ARemovalNeverSent_SaysWhy_NotThatTheServerDidntAnswer()
	{
		var home = await Home();
		var card = home.ContinueItems[0].Dto;
		_client.HomeSessionForTests = null; // the native sign-in ended meanwhile

		await home.RemoveFromContinueWatching(card);

		Assert.Equal(["The Twilight Zone"], Names(home.ContinueItems)); // put back
		var words = home.Notice!.Message;
		Assert.StartsWith("Couldn't remove The Twilight Zone S1 E1", words);
		Assert.True(words.Contains("isn't signed in to", StringComparison.Ordinal) || SignInState.Ended, words);
		Assert.DoesNotContain("didn't answer", words, StringComparison.Ordinal);
		Assert.DoesNotContain("Jellyfin", words, StringComparison.OrdinalIgnoreCase);
	}
	// ---- 1.12.3 ("Match Silo"): a next episode in Silo's Continue Watching row (Next Up mode "combined") ----

	[Fact]
	public async Task ANextEpisodeInSilosRow_IsHomesNextUp_OffersNoRemove_AndStaysOnAChangeThatLeavesItNoResumePoint_UntilItsWatched()
	{
		_position = 0; // the show's next episode: Silo's row holds it with no resume point
		var home = await Home();
		Assert.Empty(home.ContinueItems); // 1.23.3: Next up's, not a Continue watching card with nothing to resume
		Assert.False(home.HasContinueItems);
		var card = Assert.Single(home.NextUpItems);
		Assert.True(home.HasNextUpItems);
		Assert.Equal(1, home.DriveInUpNextCount); // Drive-in's sign lists it (it said "Nothing up next")
		Assert.Equal(0, card.Dto.UserData!.PlaybackPositionTicks ?? 0);
		Assert.Null(ContinueWatchingRows.RowOf(card.Dto)); // Remove from Continue watching clears a resume point: none to clear, not offered
		Assert.True(home.CanHideShow(card.Dto));

		_socket.OnNext(Changed(EpisodeId, 0)); // a change that leaves it none (a favourite): it stays
		await Task.Delay(200);
		Assert.Equal(["The Twilight Zone"], Names(home.NextUpItems));

		_gone = true; // watched: Silo's row holds it no longer, and Next up is asked again
		_socket.OnNext(Changed(EpisodeId, 0, played: true));
		// the list, then its flag, are set off this thread: waited for together (the flag read right after the list was once still set)
		Assert.True(SpinWait.SpinUntil(() => home.NextUpItems.Count == 0 && !home.HasNextUpItems, TimeSpan.FromSeconds(5)));
	}

	[Fact]
	public async Task AnEpisodeUnderWay_IsStillRemovable_AndLeavesOnAChangeThatClearsItsResumePoint()
	{
		var home = await Home(); // 3.5 s in
		var card = Assert.Single(home.ContinueItems);
		Assert.NotNull(ContinueWatchingRows.RowOf(card.Dto));

		_socket.OnNext(Changed(EpisodeId, 0)); // its resume point cleared elsewhere: out, as on Jellyfin
		Assert.True(SpinWait.SpinUntil(() => home.ContinueItems.Count == 0, TimeSpan.FromSeconds(5)));
	}

	[Fact]
	public async Task ANextEpisodeMarkedWatched_AShowWatchedAgain_IsShownInNextUp_WithNoRemove_AndStaysOnAChangeThatLeavesItSo()
	{
		// 1.12.3, the review's Major: the next episode of a show watched again was watched before; Silo's row holds it marked watched with no
		// resume point, and Home's watched filter (the Jellyfin resume list's) took it out. 1.23.3: it is Next up's, where no such filter is
		_position = 0;
		_played = true;
		var home = await Home();
		var card = Assert.Single(home.NextUpItems);
		Assert.True(home.HasNextUpItems);
		Assert.Empty(home.ContinueItems);
		Assert.True(card.Dto.UserData!.Played);
		Assert.Null(ContinueWatchingRows.RowOf(card.Dto)); // no resume point to clear: no Remove from Continue watching

		_socket.OnNext(Changed(EpisodeId, 0, played: true)); // a change that leaves it watched (a favourite: Silo's frame reads the state again)
		await Task.Delay(200);
		Assert.Equal(["The Twilight Zone"], Names(home.NextUpItems)); // asked again, and Silo's row still holds it
	}

	[Fact]
	public async Task HidingANextEpisodeTakenFromSilosRow_IsHiddenAsNextUps_AsSilosOwnPageDoes_AndItsUndoNamesTheSameRow()
	{
		// 1.23.3: the card is on Home's Next up now, and Silo is told what it was told while the card sat in Continue watching: next_up's
		// surface with the show's id (a continue_watching dismissal needs a progress_updated_at the card doesn't have)
		_position = 0;
		var home = await Home();
		var card = Assert.Single(home.NextUpItems);

		await home.HideShow(card.Dto);

		Assert.Empty(home.NextUpItems);
		Assert.Empty(home.ContinueItems);
		Assert.Equal([$"PUT /api/v2/home/dismissals/next_up/{Episode}"], Writes);
		Assert.Equal("""{"series_id":"series-tvdb-73587"}""", _silo.Sent.Last().Body);
		Assert.True(home.Notice is { CanUndo: true });

		await home.UndoRemoval();

		Assert.Equal(["The Twilight Zone"], Names(home.NextUpItems)); // back where it was, not in Continue watching
		Assert.Empty(home.ContinueItems);
		Assert.Equal($"DELETE /api/v2/home/dismissals/next_up/{Episode}", Writes.Last());
	}

	[Fact]
	public async Task ASavedHome_ShowsTheNextUpTakenFromSilosRow_BeforeSiloAnswers()
	{
		_position = 0;
		var first = await Home(); // read and saved
		Assert.Single(first.NextUpItems);
		await first.OnNavigatedFrom();

		_silo.Answer = (_, _, _) => new(500, """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}"""); // Silo doesn't answer the next visit
		_clock.Advance(TimeSpan.FromHours(1));
		var again = await Home();

		Assert.Equal(["The Twilight Zone"], Names(again.NextUpItems)); // the saved copy, kept: a read that failed is never an empty Next up
		Assert.Empty(again.ContinueItems);
	}
}
