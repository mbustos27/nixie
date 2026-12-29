using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B8): "Hide show from Continue watching and Next up" on an episode's card, on Silo. Silo's home dismissal drops the whole
/// show from both rows until an episode of it is watched again, so every card of the show leaves both rows at once, the notice says so, and
/// its Undo puts them back where they were and sends the dismissal's DELETE. Home's view model on <see cref="SiloClient"/>, whose session
/// (<see cref="FakeHomeSession"/>) keeps the dropped shows as Silo does (its Continue watching section leaves them out).
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed partial class SiloHomeHideTests : IDisposable
{
	static SiloHomeHideTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private const string Section = "154015615873494125";
	private const string NextUpSection = "system-next-up";
	private const string Heat = "movie-tmdb-949";
	private const string Zone = "episode-tvdb-73587-1-3";         // The Twilight Zone S1 E3, under way
	private const string ZoneNext = "episode-tvdb-73587-1-4";     // and its next episode, which Silo lists too (Home shows the show once)
	private const string Severance = "episode-tvdb-371980-1-2";   // Severance S1 E2, up next
	private const string Breaking = "episode-tvdb-81189-2-1";     // Breaking Bad S2 E1, up next

	private readonly FakeHomeSession _silo = new();
	private readonly SiloClient _client;
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-b8-hide-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;
	private readonly HashSet<string> _dropped = []; // the shows Silo has dropped (by series id)
	private bool _combined; // 1.23.3: the profile's Next Up mode is "combined": one Continue Watching row with every card, no Next Up row
	private readonly HashSet<string> _watched = []; // 1.23.3: the cards Silo marks watched (user_state.played), by content id
	private readonly Dictionary<string, double> _resumeAt = []; // 1.23.3: a resume point (seconds) Silo sends on a card, whatever its item_source
	private bool _leaveOutRewatching; // 1.23.3: Settings' "Include shows I'm rewatching" turned off

	/// <summary>Set: Silo's answer to a dismissal's PUT (null: taken).</summary>
	private FakeHomeSession.Reply? _refusePut;

	/// <summary>Set: Silo's answer to a dismissal's DELETE (null: taken).</summary>
	private FakeHomeSession.Reply? _refuseDelete;

	/// <summary>Set: Silo's answer to a resume point's removal (Remove from Continue watching; null: taken).</summary>
	private FakeHomeSession.Reply? _refuseRemoval;

	public SiloHomeHideTests()
	{
		// 1.23.11: the libraries answer too (with none): unread, they are a part of Home that couldn't be loaded
		_client = new SiloClient(new CoreListLogger<SiloClient>()) { HomeSessionForTests = _silo, ViewsForTests = () => [] };
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		_silo.Answer = Answer;
	}

	public void Dispose()
	{
		_ui.Dispose();
		_cache.Dispose();
		TestFolder.Delete(_folder);
	}

	private static Dictionary<string, object?> Card(string contentId, string title, string source, string? series = null, string? show = null, int season = 1, int episode = 1,
		double? position = null, string? updated = null)
	{
		var card = new Dictionary<string, object?>
		{
			["content_id"] = contentId, ["play_content_id"] = contentId, ["type"] = series is null ? "movie" : "episode", ["title"] = title, ["genres"] = Array.Empty<string>(),
			["keywords"] = Array.Empty<string>(), ["status"] = "matched", ["item_source"] = source,
			["user_state"] = new { played = false, is_favorite = false, in_watchlist = false, not_interested = false },
		};
		if (series is not null)
		{
			card["series_id"] = series;
			card["series_title"] = show;
			card["season_number"] = season;
			card["episode_number"] = episode;
		}

		if (position is { } p)
		{
			card["position_seconds"] = p;
			card["duration_seconds"] = 3000;
			card["progress_updated_at"] = updated;
		}

		return card;
	}

	private static string SeriesOf(string contentId) => contentId switch
	{
		Zone or ZoneNext => "series-tvdb-73587",
		Severance => "series-tvdb-371980",
		Breaking => "series-tvdb-81189",
		_ => contentId,
	};

	// Silo, as far as these tests go: the profile's Continue watching section (newest activity first) less the dropped shows, and the
	// dismissals: a PUT drops the card's show, its DELETE shows it again
	private FakeHomeSession.Reply Answer(HttpMethod method, string path, string? body)
	{
		if (path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal))
		{
			// 1.12.3: a profile whose Next Up mode is separate (Silo's own Next Up row); in the combined mode (_combined, 1.23.3) Silo lists no
			// Next Up row and its next episodes are in its Continue Watching row
			var listed = new[] { new { id = Section, section_type = "continue_watching", title = "Continue Watching", items = Array.Empty<object>() },
				new { id = NextUpSection, section_type = "next_up", title = "Next Up", items = Array.Empty<object>() } };
			return new(200, JsonSerializer.Serialize(new { sections = _combined ? listed[..1] : listed }));
		}

		if (path.StartsWith($"/api/v2/home/sections/{Section}/items", StringComparison.Ordinal) || path.StartsWith($"/api/v2/home/sections/{NextUpSection}/items", StringComparison.Ordinal))
		{
			var next = path.Contains(NextUpSection, StringComparison.Ordinal);
			var cards = new[]
			{
				Card(Zone, "The Lonely", "in_progress", "series-tvdb-73587", "The Twilight Zone", 1, 3, position: 300, updated: "2026-12-02T07:30:51.000Z"),
				Card(Heat, "Heat", "in_progress", position: 1200, updated: "2026-12-02T07:00:00.000Z"),
				Card(Severance, "Half Loop", "next_up", "series-tvdb-371980", "Severance", 1, 2),
				Card(ZoneNext, "Mr. Denton on Doomsday", "next_up", "series-tvdb-73587", "The Twilight Zone", 1, 4),
				Card(Breaking, "Seven Thirty-Seven", "next_up", "series-tvdb-81189", "Breaking Bad", 2, 1),
			};
			foreach (var card in cards)
			{
				var id = (string)card["content_id"]!;
				if (_watched.Contains(id))
				{
					card["user_state"] = new { played = true, is_favorite = false, in_watchlist = false, not_interested = false };
				}

				if (_resumeAt.TryGetValue(id, out var at))
				{
					card["position_seconds"] = at;
					card["duration_seconds"] = 3000;
					card["progress_updated_at"] = "2026-12-02T06:00:00.000Z";
				}
			}

			return new(200, JsonSerializer.Serialize(new { id = Section, section_type = "continue_watching", title = "Continue Watching",
				items = cards.Where(x => (_combined || (string)x["item_source"]! == (next ? "next_up" : "in_progress")) &&!_dropped.Contains(SeriesOf((string)x["content_id"]!))) }));
		}

		if (Dismissal().Match(path) is { Success: true } m)
		{
			if ((method == HttpMethod.Put ? _refusePut : _refuseDelete) is { } refused)
			{
				return refused;
			}

			if (method == HttpMethod.Put)
			{
				_dropped.Add(SeriesOf(m.Groups[2].Value));
			}
			else
			{
				_dropped.Remove(SeriesOf(m.Groups[2].Value));
			}

			return new(204);
		}

		if (method == HttpMethod.Delete && path.StartsWith("/api/v2/progress/", StringComparison.Ordinal) && path.EndsWith("/position", StringComparison.Ordinal))
		{
			return _refuseRemoval ?? new(204); // Remove from Continue watching
		}

		if (method == HttpMethod.Post && path == "/api/v2/sync/progress")
		{
			return new(200, """{"items":[{"status":"success","index":0}],"summary":{"total":1,"succeeded":1,"failed":0}}"""); // a removal's Undo (1.23.3)
		}

		return new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");
	}

	[GeneratedRegex("^/api/v2/home/dismissals/(continue_watching|next_up)/([^/?]+)$")]
	private static partial Regex Dismissal();

	private async Task<HomeViewModel> Home()
	{
		var home = new HomeViewModel(_client, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()),
			_cache, Mock.Of<ILocalSettingsService>(x => x.ReadSetting(Settings.SettingKeys.LeaveOutRewatching.Name, It.IsAny<bool>()) == _leaveOutRewatching), _clock);
		// 1.23.3: on one thread, as the app's page is. Continue watching's and Next up's answers come from one read of Silo's, and each
		// makes Next up from what Continue watching shows; on the pool's threads the two ran at once, and the one that read Continue
		// watching before it was set could write its Next up last (a next episode of a show under way then stayed on Home)
		await _ui.Run(() => home.OnNavigatedTo(null!));
		return home;
	}

	private readonly UiThread _ui = new();

	private static List<string?> Names(IEnumerable<BaseItemViewModel> items) => [.. items.Select(x => x.Dto.SeriesName ?? x.Dto.Name)];

	private static BaseItemDto Of(IEnumerable<BaseItemViewModel> row, string show) => row.Single(x => (x.Dto.SeriesName ?? x.Dto.Name) == show).Dto;

	private List<string> Writes => [.. _silo.Paths.Where(x => !x.StartsWith("GET ", StringComparison.Ordinal))];

	private static readonly UserDto Viewer = new() { Id = Guid.NewGuid(), Name = "viewer", Policy = new UserPolicy { IsAdministrator = false } };

	// the card's menu, as the converter asks for it (JellyfinFlyoutConverter.Groups)
	private static List<ItemMenuEntry> Menu(BaseItemDto dto) =>
		[.. ItemMenu.For(dto, Viewer, includePlay: true, canEditSegments: false, inContinueWatching: ContinueWatchingRows.RowOf(dto) is not null, hideShow: HomeHides.CanHide(dto)).SelectMany(x => x)];

	[Fact]
	public async Task HidingANextUpCard_TakesItsShowOutOfBothRows_AndAsksSiloOnce()
	{
		var home = await Home();
		Assert.Equal(["The Twilight Zone", "Heat"], Names(home.ContinueItems));
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems)); // The Twilight Zone once on Home: it's under way
		var card = home.NextUpItems[0];

		await home.HideShow(card.Dto);

		Assert.Equal(["Breaking Bad"], Names(home.NextUpItems));
		Assert.Equal(["The Twilight Zone", "Heat"], Names(home.ContinueItems));
		Assert.Equal([$"PUT /api/v2/home/dismissals/next_up/{Severance}"], Writes); // the hide only: no resume point, no watched mark
		Assert.Equal("""{"series_id":"series-tvdb-371980"}""", _silo.Sent.Last().Body);
		Assert.Equal(HomeHides.HiddenText("Severance"), home.Notice!.Message);
		Assert.True(home.Notice.CanUndo);
		Assert.Same(card, home.Notice.Card);

		// Home asked again later: Silo keeps the show hidden
		_clock.Advance(TimeSpan.FromHours(1));
		var again = await Home();
		Assert.Equal(["Breaking Bad"], Names(again.NextUpItems));
	}

	[Fact]
	public async Task HidingAContinueWatchingEpisode_TakesTheWholeShow_AndKeepsItsResumePoint()
	{
		var home = await Home();

		await home.HideShow(Of(home.ContinueItems, "The Twilight Zone"));

		Assert.Equal(["Heat"], Names(home.ContinueItems));
		// its next episode, which Home left out while the show was under way, doesn't come up in its place: the whole show is hidden
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems));
		Assert.Equal([$"PUT /api/v2/home/dismissals/continue_watching/{Zone}"], Writes); // no DELETE progress/…/position: the resume point stays
		Assert.Equal("""{"progress_updated_at":"2026-12-02T07:30:51.000Z"}""", _silo.Sent.Last().Body);
		Assert.Equal(HomeHides.HiddenText("The Twilight Zone"), home.Notice!.Message);
	}

	[Fact]
	public async Task Undo_PutsTheCardsBackWhereTheyWere_AndSendsTheDelete()
	{
		var home = await Home();
		var continuing = home.ContinueItems.ToList();
		var nextUp = home.NextUpItems.ToList();
		await home.HideShow(Of(home.ContinueItems, "The Twilight Zone"));

		await home.UndoRemoval(); // the notice's Undo (every theme's button and Ctrl+Z)

		Assert.Equal(continuing, home.ContinueItems); // the same cards, in the same places
		Assert.Equal(nextUp, home.NextUpItems);
		Assert.Equal([$"PUT /api/v2/home/dismissals/continue_watching/{Zone}", $"DELETE /api/v2/home/dismissals/continue_watching/{Zone}"], Writes);
		Assert.Null(_silo.Sent.Last().Body);
		Assert.Null(home.Notice);

		await home.UndoRemoval(); // a second Undo (Ctrl+Z held down) does nothing more
		Assert.Equal(2, Writes.Count);

		_clock.Advance(TimeSpan.FromHours(1));
		var again = await Home(); // and Silo shows it again
		Assert.Equal(["The Twilight Zone", "Heat"], Names(again.ContinueItems));
	}

	[Fact]
	public async Task AHideSiloRefuses_PutsTheCardsBack_AndSaysSo_WithNoUndo()
	{
		var home = await Home();
		var nextUp = home.NextUpItems.ToList();
		_refusePut = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");

		await home.HideShow(Of(home.NextUpItems, "Severance"));

		Assert.Equal(nextUp, home.NextUpItems);
		var words = home.Notice!.Message;
		Assert.StartsWith("Couldn't hide Severance: ", words);
		Assert.False(home.Notice.CanUndo);
		Assert.DoesNotContain("Jellyfin", words, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
		// the review's Minor 5: Silo answered, and said no: not "didn't answer"
		Assert.Equal($"Couldn't hide Severance: {LoadMessages.ServerName()} refused it.", words);
	}

	[Theory]
	[InlineData(400)]
	[InlineData(403)]
	[InlineData(409)]
	[InlineData(422)]
	public async Task AnyRefusal_SaysSiloRefusedIt(int status)
	{
		var home = await Home();
		_refusePut = new(status, $$"""{"type":"https://siloserver.org/docs/api/v2/problems/x","status":{{status}}}""");

		await home.HideShow(Of(home.NextUpItems, "Severance"));

		Assert.Equal($"Couldn't hide Severance: {LoadMessages.ServerName()} refused it.", home.Notice!.Message);
	}

	[Fact]
	public async Task TheNotice_SaysTheWholeEffect_BesideItsUndo()
	{
		// the review's Major: a click straight away never saw the menu's help text, so the notice says it all, with the Undo
		var home = await Home();

		await home.HideShow(Of(home.NextUpItems, "Severance"));

		Assert.Equal("Severance is hidden from Continue watching and Next up until you watch it again. If a watch service is connected, Silo may tell it you dropped the show.",
			home.Notice!.Message);
		Assert.True(home.Notice.CanUndo);
		Assert.StartsWith("The show is hidden", HomeHides.HiddenText("the show"), StringComparison.Ordinal); // no name: a sentence all the same
	}

	[Fact]
	public async Task AProfileSwitchedWhileSiloTookTheHide_SavesNothingAsTheNewProfilesHome()
	{
		// the review's Minor 2: Silo held the hide; meanwhile the profile was switched; the rows here (the first profile's) aren't saved as
		// the new profile's Home
		var home = await Home();
		var hold = new TaskCompletionSource();
		_silo.Hold = hold.Task;
		var hiding = home.HideShow(Of(home.NextUpItems, "Severance"));
		Assert.Single(Writes); // asked, and held
		_silo.Hold = null;
		var other = Guid.NewGuid();
		typeof(SiloClient).GetProperty(nameof(SiloClient.UserId))!.SetValue(_client, other);

		hold.SetResult();
		await hiding;

		Assert.Null((await _cache.Get(_client.BaseUrl!, other)).Snapshot);
	}

	[Fact]
	public async Task AProfileSwitchedWhileSiloTookARemoval_SavesNothingAsTheNewProfilesHome()
	{
		// the review's Minor 2, the same in Remove from Continue watching
		var home = await Home();
		var hold = new TaskCompletionSource();
		_silo.Hold = hold.Task;
		var removing = home.RemoveFromContinueWatching(Of(home.ContinueItems, "Heat"));
		Assert.Single(Writes); // asked, and held
		_silo.Hold = null;
		var other = Guid.NewGuid();
		typeof(SiloClient).GetProperty(nameof(SiloClient.UserId))!.SetValue(_client, other);

		hold.SetResult();
		await removing;

		Assert.Contains($"DELETE /api/v2/progress/{Heat}/position", Writes); // Silo took it
		Assert.Null((await _cache.Get(_client.BaseUrl!, other)).Snapshot);
	}

	[Fact]
	public async Task AHideRefusedAfterAnotherHide_KeepsTheOthersUndo()
	{
		// the review's Minor 3: hide A (Silo holds it), hide B, then A refused: B's notice and Undo stay, A's failure said before them
		var home = await Home();
		var hold = new TaskCompletionSource();
		_silo.Hold = hold.Task;
		var hidingA = home.HideShow(Of(home.NextUpItems, "Severance"));
		Assert.Single(Writes); // asked, and held
		_silo.Hold = null;
		await home.HideShow(Of(home.NextUpItems, "Breaking Bad"));
		var b = home.Notice!.Hide!;
		_refusePut = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");

		hold.SetResult();
		await hidingA;

		Assert.Same(b, home.Notice!.Hide);
		Assert.True(home.Notice.CanUndo);
		Assert.Equal($"Couldn't hide Severance: {LoadMessages.ServerName()} refused it. {HomeHides.HiddenText("Breaking Bad")}", home.Notice.Message);
		Assert.Equal(["Severance"], Names(home.NextUpItems)); // A's card back, B's still out

		_refusePut = null;
		await home.UndoRemoval(); // B's Undo still works
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems));
		Assert.Equal($"DELETE /api/v2/home/dismissals/next_up/{Breaking}", Writes.Last());
	}

	[Fact]
	public async Task ARemovalRefusedWhileAHideWaitsOnItsUndo_KeepsTheHidesUndo()
	{
		// the review's Minor 3, from Remove from Continue watching: remove Heat (Silo holds it), hide Severance, then the removal refused:
		// its failure doesn't take the hide's Undo away
		var home = await Home();
		var hold = new TaskCompletionSource();
		_silo.Hold = hold.Task;
		var removing = home.RemoveFromContinueWatching(Of(home.ContinueItems, "Heat"));
		Assert.Single(Writes); // asked, and held
		_silo.Hold = null;
		await home.HideShow(Of(home.NextUpItems, "Severance"));
		var hide = home.Notice!.Hide!;
		_refuseRemoval = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");

		hold.SetResult();
		await removing;

		Assert.Same(hide, home.Notice!.Hide);
		Assert.True(home.Notice.CanUndo);
		Assert.StartsWith("Couldn't remove Heat: ", home.Notice.Message);
		Assert.EndsWith(HomeHides.HiddenText("Severance"), home.Notice.Message);
		Assert.Equal(["The Twilight Zone", "Heat"], Names(home.ContinueItems)); // Heat back
	}

	[Fact]
	public async Task AHideRefusedWithItsOwnNoticeShown_SaysItAlone()
	{
		// its own notice is the one shown: the failure replaces it (no Undo: nothing was hidden)
		var home = await Home();
		_refusePut = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");

		await home.HideShow(Of(home.NextUpItems, "Severance"));

		Assert.False(home.Notice!.CanUndo);
		Assert.DoesNotContain("is hidden", home.Notice.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task AHideNeverSent_SaysWhy_NotThatTheServerDidntAnswer()
	{
		var home = await Home();
		var card = Of(home.NextUpItems, "Severance");
		_client.HomeSessionForTests = null; // the native sign-in ended meanwhile; the menu was open

		await home.HideShow(card);

		// no session: the client is still Silo's, so the entry was there; nothing is sent and the words say why
		Assert.Equal(["Severance", "Breaking Bad"], Names(home.NextUpItems));
		var words = home.Notice!.Message;
		Assert.StartsWith("Couldn't hide Severance", words);
		Assert.True(words.Contains("isn't signed in to", StringComparison.Ordinal) || SignInState.Ended, words);
		Assert.DoesNotContain("didn't answer", words, StringComparison.Ordinal);
		Assert.Empty(Writes);
	}

	[Fact]
	public async Task AnUndoSiloRefuses_TakesTheShowOutAgain_AndSaysSo()
	{
		var home = await Home();
		await home.HideShow(Of(home.NextUpItems, "Severance"));
		_refuseDelete = new(500, """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}""");

		await home.UndoRemoval();

		Assert.Equal(["Breaking Bad"], Names(home.NextUpItems)); // still hidden on Silo: so on Home too
		Assert.StartsWith("Couldn't put Severance back: ", home.Notice!.Message);
		Assert.False(home.Notice.CanUndo);
		// a 500: Silo's own problem (its owner named), not "didn't answer" (the review's Minor 5)
		Assert.Equal($"Couldn't put Severance back: {LoadMessages.ServerName()} had a problem with it just now. Try again in a minute; if it keeps happening, its owner may need to know.",
			home.Notice.Message);
	}

	[Fact]
	public async Task TheSavedPage_HasTheShowHidden_SoComingBackDoesntBringItBack()
	{
		var home = await Home();
		await home.HideShow(Of(home.NextUpItems, "Severance"));
		await home.OnNavigatedFrom();
		var asked = _silo.Sent.Count;

		var back = await Home(); // within the saved page's freshness: shown from it, its rows not asked again

		Assert.DoesNotContain(_silo.Paths.Skip(asked), x => x.Contains("/home/sections", StringComparison.Ordinal));
		Assert.Equal(["Breaking Bad"], Names(back.NextUpItems));
		Assert.Equal(["The Twilight Zone", "Heat"], Names(back.ContinueItems));
	}

	[Fact]
	public async Task TheMenu_OffersTheHide_OnAnEpisodesCard_OnEitherRow_InWordsThatSayWhatItDoes()
	{
		var home = await Home();

		var continuing = Menu(Of(home.ContinueItems, "The Twilight Zone"));
		var hide = Assert.Single(continuing, x => x.Command == ItemMenuCommand.HideShow);
		Assert.Equal("Hide show from Continue watching and Next up", hide.Text);
		Assert.Equal("Until you watch an episode of it again. If a watch service is connected with dropped-show sync on, the server may tell it you dropped the show.", hide.Detail);
		// after Remove from Continue watching, which is another thing (the resume point cleared)
		Assert.Equal(continuing.FindIndex(x => x.Command == ItemMenuCommand.RemoveFromContinueWatching) + 1, continuing.IndexOf(hide));

		var nextUp = Menu(Of(home.NextUpItems, "Severance"));
		Assert.Contains(nextUp, x => x.Command == ItemMenuCommand.HideShow);
		Assert.DoesNotContain(nextUp, x => x.Command == ItemMenuCommand.RemoveFromContinueWatching);

		// a film's hide would only keep its resume point out of sight: Remove is the entry there
		Assert.DoesNotContain(Menu(Of(home.ContinueItems, "Heat")), x => x.Command == ItemMenuCommand.HideShow);
		Assert.False(home.CanHideShow(Of(home.ContinueItems, "Heat")));

		// the same episode's card anywhere else (its own record) has no entry
		var elsewhere = new BaseItemDto { Id = home.NextUpItems[0].Dto.Id, Type = BaseItemDto_Type.Episode, SeriesId = home.NextUpItems[0].Dto.SeriesId, Name = "Half Loop" };
		Assert.DoesNotContain(Menu(elsewhere), x => x.Command == ItemMenuCommand.HideShow);
	}

	[Fact]
	public async Task OffHome_TheEntryGoes_AndAnOpenMenusHideDoesNothing()
	{
		var home = await Home();
		var card = Of(home.NextUpItems, "Severance");
		Assert.True(HomeHides.CanHide(card));

		await home.OnNavigatedFrom();

		Assert.False(HomeHides.CanHide(card));
		Assert.Null(HomeHides.RowOf(card));
		await home.HideShow(card); // a menu opened before: nothing happens
		Assert.Empty(Writes);
	}

	[Fact]
	public async Task OnJellyfin_NoCardOffersIt()
	{
		var jellyfin = new Mock<IJellyfinClient>();
		jellyfin.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example");
		jellyfin.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		jellyfin.Setup(x => x.GetUserViews()).ReturnsAsync([]);
		var episode = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeriesId = Guid.NewGuid(), SeriesName = "Severance", Name = "Half Loop", UserData = new() };
		var under = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeriesId = Guid.NewGuid(), SeriesName = "Andor", Name = "Kassa",
			UserData = new UserItemDataDto { PlaybackPositionTicks = 5_000 } };
		jellyfin.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [under] });
		jellyfin.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [episode] });
		var home = new HomeViewModel(jellyfin.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), jellyfin.Object, Mock.Of<INavigationViewServiceCore>(),
			Mock.Of<Settings.ISettings>()), _cache, Mock.Of<ILocalSettingsService>(), _clock);
		await home.OnNavigatedTo(null!);

		Assert.Equal(["Andor"], Names(home.ContinueItems));
		Assert.Equal(["Severance"], Names(home.NextUpItems));
		Assert.All(home.ContinueItems.Concat(home.NextUpItems), x => Assert.DoesNotContain(Menu(x.Dto), e => e.Command == ItemMenuCommand.HideShow));
		await home.HideShow(episode);
		Assert.Equal(["Severance"], Names(home.NextUpItems));
		Assert.Null(home.Notice);
	}

	[Fact]
	public async Task AnUndoAfterSigningInAsSomeoneElse_DoesNothing()
	{
		var home = await Home();
		await home.HideShow(Of(home.NextUpItems, "Severance"));
		var notice = home.Notice!;
		typeof(SiloClient).GetProperty(nameof(SiloClient.UserId))!.SetValue(_client, Guid.NewGuid()); // someone else signed in on this Silo meanwhile

		await home.UndoRemoval();

		Assert.Null(home.Notice);
		Assert.Single(Writes); // the PUT only: their hide isn't undone as someone else
		Assert.True(notice.Hide!.Settled);
	}
}
