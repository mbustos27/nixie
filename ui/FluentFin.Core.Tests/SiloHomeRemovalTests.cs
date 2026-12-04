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
				["user_state"] = new { played = false, is_favorite = false, in_watchlist = false, not_interested = false },
			};
			if (_position > 0)
			{
				card["position_seconds"] = _position;
				card["duration_seconds"] = 60;
				card["progress_updated_at"] = "2026-12-02T07:30:51.000Z";
			}

			return new(200, JsonSerializer.Serialize(new { id = Section, section_type = "continue_watching", title = "Continue Watching", items = new[] { card } }));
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
	public async Task Remove_ClearsTheResumePointOnly_AndTheShowStaysInNextUp()
	{
		var home = await Home();
		Assert.Equal(["The Twilight Zone"], Names(home.ContinueItems));
		Assert.Empty(home.NextUpItems);

		await home.RemoveFromContinueWatching(home.ContinueItems[0].Dto);

		Assert.Empty(home.ContinueItems);
		Assert.Equal([$"DELETE /api/v2/progress/{Episode}/position"], Writes); // no dismissal: nothing else changes on Silo
		Assert.Equal("Removed The Twilight Zone S1 E1 from Continue watching", home.Notice!.Message);

		// Home asked again later (its saved page no longer fresh): the show is still Silo's Next up, its episode with no resume point
		Assert.Equal(["The Twilight Zone"], Names((await _client.GetNextUp())!.Items!.Select(BaseItemViewModel.FromDto)));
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

		Assert.True(SpinWait.SpinUntil(() => home.Notice is null, TimeSpan.FromSeconds(5)));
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
}
