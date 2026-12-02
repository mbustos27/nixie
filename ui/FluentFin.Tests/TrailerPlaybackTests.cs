using System.Xml.Linq;
using FluentFin.Core;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.4.0 (the user: "when it doesnt find a trailer sometimes it just opens a browser"): the Trailer button never opens
/// the browser. Every way it can go (YouTube, another site, a local trailer the server can't give, no theatre) ends in the
/// player, the theatre, Nixie's message or a dialog; the browser opens only through <see cref="TrailerBrowser"/>, from the
/// user's click, and never under the harness.
/// </summary>
public sealed class TrailerPlaybackTests
{
	private const string YouTube = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
	private const string Vimeo = "https://vimeo.com/76979871";

	private static string App(params string[] parts) => Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. parts]);

	private static BaseItemDto Item(int local, params string[] remote) => new()
	{
		Id = Guid.NewGuid(),
		Name = "Heat",
		Type = BaseItemDto_Type.Movie,
		LocalTrailerCount = local,
		RemoteTrailers = [.. remote.Select(u => new MediaUrl { Url = u })],
	};

	/// <summary>A stage that records what the Trailer button did.</summary>
	private sealed class Stage(bool theater, BaseItemDto? local = null, bool localFails = false) : TrailerPlayback.ITrailerStage
	{
		public List<string> Done { get; } = [];

		public bool HasTheater => theater;

		// 1.10 trailer (B11): TMDb's answer (a completed task: an answer kept from earlier; Pending: on its way)
		public Task<Core.Outside.TrailerLookupResult>? Lookup { get; set; }

		public TaskCompletionSource<Core.Outside.TrailerLookupResult>? Pending { get; set; }

		/// <summary>The theatre was closed before TMDb answered (Continue finds another ticket).</summary>
		public bool ClosedMeanwhile { get; set; }

		/// <summary>The server's whole item (a page's record may not list its trailers); throws when <see cref="WholeFails"/>.</summary>
		public BaseItemDto? Whole { get; set; }

		public bool WholeFails { get; set; }

		/// <summary>The whole item on its way (a press's read held open), in place of <see cref="Whole"/>.</summary>
		public TaskCompletionSource<BaseItemDto?>? WholePending { get; set; }

		/// <summary>The server's local trailer on its way (a press held before any theatre), in place of the given one.</summary>
		public TaskCompletionSource<BaseItemDto?>? LocalPending { get; set; }

		/// <summary>TMDb through a real lookup (<see cref="Core.Outside.TmdbTrailerLookup.FindAsync"/>), in place of the canned answers.</summary>
		public Func<Core.Outside.TmdbTitle, Task<Core.Outside.TrailerLookupResult>>? LookUpWith { get; set; }

		public Task<BaseItemDto?> WholeItem(Guid itemId)
		{
			Done.Add("read whole");
			return WholePending?.Task ?? (WholeFails ? Task.FromException<BaseItemDto?>(new HttpRequestException("down")) : Task.FromResult(Whole));
		}

		public Task<BaseItemDto?> LocalTrailer(Guid itemId)
		{
			Done.Add("ask local");
			if (LocalPending is { } pending)
			{
				return pending.Task;
			}

			return localFails ? Task.FromException<BaseItemDto?>(new HttpRequestException("down")) : Task.FromResult(local);
		}

		public Task PlayLocal(BaseItemDto trailer)
		{
			Done.Add("play local");
			return Task.CompletedTask;
		}

		public void OpenTheater(string videoId, string title) => Done.Add($"theatre {videoId} {title}");

		public void ShowMessage(TrailerMessage message, string title) => Done.Add($"message {message.LinkText ?? message.AutomationText}");

		public Task ShowDialog(TrailerMessage message)
		{
			Done.Add($"dialog {message.LinkText ?? message.AutomationText}");
			return Task.CompletedTask;
		}

		public Task<Core.Outside.TrailerLookupResult> LookUp(Core.Outside.TmdbTitle title)
		{
			Done.Add($"ask TMDb {title.Path}");
			return LookUpWith?.Invoke(title) ?? Lookup ?? Pending?.Task ?? throw new InvalidOperationException("no TMDb in this case");
		}

		public long? OpenLooking(TrailerMessage message, string title)
		{
			Done.Add($"looking {message.Heading} {title}");
			return 7;
		}

		public bool ContinueTheater(long ticket, string videoId)
		{
			Done.Add($"then theatre {videoId}{(ClosedMeanwhile ? " (closed)" : "")}");
			return ticket == 7 && !ClosedMeanwhile;
		}

		public bool ContinueMessage(long ticket, TrailerMessage message)
		{
			Done.Add($"then message {message.Heading}{(ClosedMeanwhile ? " (closed)" : "")}");
			return ticket == 7 && !ClosedMeanwhile;
		}
	}

	public static TheoryData<string, BaseItemDto?, bool, BaseItemDto?, bool, string[]> Cases()
	{
		var listed = new BaseItemDto { Id = Guid.NewGuid(), Name = "Heat trailer" };
		return new()
		{
			{ "YouTube", Item(0, YouTube), true, null, false, ["theatre dQw4w9WgXcQ Heat"] },
			{ "YouTube, no theatre", Item(0, YouTube), false, null, false, ["dialog Watch on YouTube"] },
			{ "another site", Item(0, Vimeo), true, null, false, ["message Open vimeo.com in browser"] },
			{ "another site, no theatre", Item(0, Vimeo), false, null, false, ["dialog Open vimeo.com in browser"] },
			{ "local", Item(1, Vimeo), true, listed, false, ["ask local", "play local"] },
			{ "local not listed, YouTube", Item(1, YouTube), true, null, false, ["ask local", "theatre dQw4w9WgXcQ Heat"] },
			{ "local not listed, another site", Item(1, Vimeo), true, null, false, ["ask local", "message Open vimeo.com in browser"] },
			{ "local request failed, another site", Item(1, Vimeo), true, null, true, ["ask local", "message Open vimeo.com in browser"] },
			{ "local not listed, nothing else", Item(1), true, null, false, ["ask local"] },
			{ "none", Item(0), true, null, false, [] },
			{ "no item", null, true, null, false, [] },
		};
	}

	[Theory]
	[MemberData(nameof(Cases))]
	public async Task TheTrailerButton_NeverOpensTheBrowser(string name, BaseItemDto? dto, bool theater, BaseItemDto? local, bool localFails, string[] expected)
	{
		var launched = new List<Uri>();
		var launch = TrailerBrowser.Launch;
		TrailerBrowser.Launch = uri => { launched.Add(uri); return Task.FromResult(true); };
		try
		{
			var stage = new Stage(theater, local, localFails);

			await TrailerPlayback.PlayAsync(dto, stage, null);

			Assert.Equal(expected, stage.Done);
			Assert.True(launched.Count == 0, $"{name}: the browser was opened ({string.Join(", ", launched)})");
		}
		finally
		{
			TrailerBrowser.Launch = launch;
		}
	}

	// ---------- 1.10 trailer (B11): Nixie's own lookup on TMDb when the server gives no trailer

	private const string NoneFound = "No trailer found. Nixie got no trailer from the server, and TMDb has none in English.";

	private static BaseItemDto Titled(BaseItemDto_Type type, int local, params string[] remote)
	{
		var dto = Item(local, remote);
		dto.Type = type;
		dto.ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = "603" } };
		return dto;
	}

	private static Core.Outside.TrailerLookupResult Found { get; } =
		Core.Outside.TrailerLookupResult.Found(new Core.Outside.TmdbVideo("FVI84Dfx2-I", "Official Trailer", "Trailer", "en", true));

	private static Core.Outside.TrailerLookupResult NoneInEnglish { get; } = Core.Outside.TrailerLookupResult.NoneFound(["en"]);

	/// <summary>Runs the press with the browser's launcher held: it must never open.</summary>
	private static async Task Press(BaseItemDto dto, Stage stage)
	{
		var launched = new List<Uri>();
		var launch = TrailerBrowser.Launch;
		TrailerBrowser.Launch = uri => { launched.Add(uri); return Task.FromResult(true); };
		try
		{
			await TrailerPlayback.PlayAsync(dto, stage, null);
		}
		finally
		{
			TrailerBrowser.Launch = launch;
		}

		Assert.Empty(launched);
	}

	[Fact]
	public async Task TheServersOwnTrailers_StayFirst_TMDbIsNeverAsked()
	{
		var youTube = new Stage(true);
		await Press(Titled(BaseItemDto_Type.Movie, 0, YouTube), youTube);
		Assert.Equal(["theatre dQw4w9WgXcQ Heat"], youTube.Done);

		var vimeo = new Stage(true);
		await Press(Titled(BaseItemDto_Type.Movie, 0, Vimeo), vimeo);
		Assert.Equal(["message Open vimeo.com in browser"], vimeo.Done);

		var local = new Stage(true, new BaseItemDto { Id = Guid.NewGuid(), Name = "Heat trailer" });
		await Press(Titled(BaseItemDto_Type.Movie, 1), local);
		Assert.Equal(["ask local", "play local"], local.Done);
	}

	[Fact]
	public async Task NoServerTrailer_AnAnswerKeptFromEarlier_PlaysAtOnce_WithNoLooking()
	{
		var stage = new Stage(true) { Lookup = Task.FromResult(Found) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), stage);
		Assert.Equal(["ask TMDb movie/603", "theatre FVI84Dfx2-I Heat"], stage.Done);
	}

	[Fact]
	public async Task NoServerTrailer_TheTheatreSaysLooking_ThenTMDbsTrailerPlaysInItsPlace()
	{
		var stage = new Stage(true) { Pending = new TaskCompletionSource<Core.Outside.TrailerLookupResult>(TaskCreationOptions.RunContinuationsAsynchronously) };
		var press = Press(Titled(BaseItemDto_Type.Movie, 0), stage);

		Assert.False(press.IsCompleted);
		Assert.Equal(["ask TMDb movie/603", "looking Looking for a trailer Heat"], stage.Done);

		stage.Pending.SetResult(Found);
		await press;
		Assert.Equal(["ask TMDb movie/603", "looking Looking for a trailer Heat", "then theatre FVI84Dfx2-I"], stage.Done);
	}

	[Fact]
	public async Task NothingFound_SaysNoTrailerFound_InTheLanguagesLookedIn()
	{
		var asked = new Stage(true) { Pending = new TaskCompletionSource<Core.Outside.TrailerLookupResult>() };
		var press = Press(Titled(BaseItemDto_Type.Series, 0), asked);
		asked.Pending.SetResult(NoneInEnglish);
		await press;
		Assert.Equal(["ask TMDb tv/603", "looking Looking for a trailer Heat", "then message No trailer found"], asked.Done);

		var kept = new Stage(true) { Lookup = Task.FromResult(NoneInEnglish) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), kept);
		Assert.Equal(["ask TMDb movie/603", $"message {NoneFound}"], kept.Done);
	}

	[Fact]
	public async Task TheSwitchOff_NoKey_OrAFailure_IsAnHonestLine_NeverAStrangersPage()
	{
		var off = new Stage(true) { Lookup = Task.FromResult(Core.Outside.TrailerLookupResult.Off) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), off);
		Assert.Equal(["ask TMDb movie/603", "message No trailer found. Nixie got no trailer from the server and didn't ask TMDb: Look up trailers on TMDb is off in Settings, under Playback."], off.Done);

		var noKey = new Stage(true) { Lookup = Task.FromResult(Core.Outside.TrailerLookupResult.NoKey) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), noKey);
		Assert.StartsWith("message No trailer found. Nixie got no trailer from the server, and this copy of Nixie has no TMDb key", noKey.Done[^1], StringComparison.Ordinal);

		var failed = new Stage(true) { Lookup = Task.FromResult(Core.Outside.TrailerLookupResult.Failed("TMDb asked Nixie to slow down. Try again in 5 minutes.")) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), failed);
		Assert.Equal("message Couldn't look up a trailer. TMDb asked Nixie to slow down. Try again in 5 minutes.", failed.Done[^1]);

		var thrown = new Stage(true) { Lookup = Task.FromException<Core.Outside.TrailerLookupResult>(new InvalidOperationException("boom")) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), thrown);
		Assert.Equal("message Couldn't look up a trailer. Nixie couldn't reach TMDb. Check this PC's internet connection, then try again.", thrown.Done[^1]);
	}

	[Fact]
	public async Task TheTheatreClosedBeforeTMDbAnswered_ShowsNothing()
	{
		var stage = new Stage(true) { Pending = new TaskCompletionSource<Core.Outside.TrailerLookupResult>(), ClosedMeanwhile = true };
		var press = Press(Titled(BaseItemDto_Type.Movie, 0), stage);
		stage.Pending.SetResult(Found);
		await press;

		Assert.Equal(["ask TMDb movie/603", "looking Looking for a trailer Heat", "then theatre FVI84Dfx2-I (closed)"], stage.Done);
	}

	[Fact]
	public async Task NoTheatre_TheSameAnswersInADialog()
	{
		var found = new Stage(false) { Pending = new TaskCompletionSource<Core.Outside.TrailerLookupResult>() };
		var press = Press(Titled(BaseItemDto_Type.Movie, 0), found);
		found.Pending.SetResult(Found);
		await press;
		Assert.Equal(["ask TMDb movie/603", "dialog Watch on YouTube"], found.Done);

		var none = new Stage(false) { Lookup = Task.FromResult(NoneInEnglish) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), none);
		Assert.Equal(["ask TMDb movie/603", $"dialog {NoneFound}"], none.Done);
	}

	/// <summary>
	/// A page drawn from a list's record (its TMDb id, not its trailers: RemoteTrailers null): the theatre opens at once, looking,
	/// and only then is the whole item read; the server's own trailer then takes the screen; TMDb only when the whole item lists
	/// none too, or can't be had.
	/// </summary>
	[Fact]
	public async Task APagesRecordWithoutItsTrailers_LooksAtOnce_ThenTheWholeItemDecides_TheServersTrailerFirst()
	{
		var record = Titled(BaseItemDto_Type.Movie, 0);
		record.RemoteTrailers = null;
		record.LocalTrailerCount = null;

		var listed = new Stage(true) { WholePending = new TaskCompletionSource<BaseItemDto?>() };
		var press = Press(record, listed);
		Assert.Equal(["looking Looking for a trailer Heat", "read whole"], listed.Done); // the press shows before the server answers
		listed.WholePending.SetResult(Titled(BaseItemDto_Type.Movie, 0, YouTube));
		await press;
		Assert.Equal(["looking Looking for a trailer Heat", "read whole", "then theatre dQw4w9WgXcQ"], listed.Done);

		var vimeo = new Stage(true) { Whole = Titled(BaseItemDto_Type.Movie, 0, Vimeo) };
		await Press(record, vimeo);
		Assert.Equal(["looking Looking for a trailer Heat", "read whole", "then message This trailer can't play in Nixie"], vimeo.Done);

		var local = new Stage(true, new BaseItemDto { Id = Guid.NewGuid(), Name = "Heat trailer" }) { Whole = Titled(BaseItemDto_Type.Movie, 1) };
		await Press(record, local);
		Assert.Equal(["looking Looking for a trailer Heat", "read whole", "ask local", "play local"], local.Done);

		var none = new Stage(true) { Whole = Titled(BaseItemDto_Type.Movie, 0), Lookup = Task.FromResult(Found) };
		await Press(record, none);
		Assert.Equal(["looking Looking for a trailer Heat", "read whole", "ask TMDb movie/603", "then theatre FVI84Dfx2-I"], none.Done);

		var down = new Stage(true) { WholeFails = true, Lookup = Task.FromResult(Found) };
		await Press(record, down);
		Assert.Equal(["looking Looking for a trailer Heat", "read whole", "ask TMDb movie/603", "then theatre FVI84Dfx2-I"], down.Done);

		var whole = new Stage(true) { Lookup = Task.FromResult(Found) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), whole);
		Assert.DoesNotContain("read whole", whole.Done);
	}

	/// <summary>
	/// A second press while the first is under way with nothing on screen yet (the server's local trailer, or the whole item, being
	/// read) is ignored: one opening, never two stacked; once the theatre is up the press lets go, so a press after Esc works.
	/// </summary>
	[Fact]
	public async Task APressWhileTheLastIsUnderWay_IsIgnored_NoStackedOpenings()
	{
		var first = new Stage(true) { LocalPending = new TaskCompletionSource<BaseItemDto?>(), Lookup = Task.FromResult(Found) };
		var pressing = Press(Titled(BaseItemDto_Type.Movie, 1), first);
		var second = new Stage(true) { Lookup = Task.FromResult(Found) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), second);
		Assert.Empty(second.Done); // ignored

		first.LocalPending.SetResult(null);
		await pressing;
		Assert.Equal(["ask local", "ask TMDb movie/603", "theatre FVI84Dfx2-I Heat"], first.Done);

		// the theatre up and TMDb still asked: the press has let go, a press after Esc opens again
		var looking = new Stage(true) { Pending = new TaskCompletionSource<Core.Outside.TrailerLookupResult>() };
		var waiting = Press(Titled(BaseItemDto_Type.Movie, 0), looking);
		var again = new Stage(true) { Lookup = Task.FromResult(Found) };
		await Press(Titled(BaseItemDto_Type.Movie, 0), again);
		Assert.Equal(["ask TMDb movie/603", "theatre FVI84Dfx2-I Heat"], again.Done);
		looking.Pending.SetResult(Found);
		await waiting;
	}

	[Fact]
	public async Task ALocalTrailerTheServerCantGive_WithNoRemoteOne_ThenTMDb()
	{
		var stage = new Stage(true) { Lookup = Task.FromResult(Found) };
		await Press(Titled(BaseItemDto_Type.Movie, 1), stage);
		Assert.Equal(["ask local", "ask TMDb movie/603", "theatre FVI84Dfx2-I Heat"], stage.Done);
	}

	[Fact]
	public async Task TheButton_ShowsForAFilmOrShowWithATmdbId_WhileTheLookupIsOffered_AnEpisodeIsNeverAsked()
	{
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, TrailerPlayback.ButtonVisibility(Titled(BaseItemDto_Type.Movie, 0), () => true));
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, TrailerPlayback.ButtonVisibility(Titled(BaseItemDto_Type.Series, 0), () => true));
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, TrailerPlayback.ButtonVisibility(Titled(BaseItemDto_Type.Movie, 0), () => false));
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, TrailerPlayback.ButtonVisibility(Titled(BaseItemDto_Type.Movie, 0, YouTube), () => false));
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, TrailerPlayback.ButtonVisibility(Titled(BaseItemDto_Type.Episode, 0), () => true));
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, TrailerPlayback.ButtonVisibility(Titled(BaseItemDto_Type.Season, 0), () => true));
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, TrailerPlayback.ButtonVisibility(Item(0), () => true));

		var episode = new Stage(true);
		await Press(Titled(BaseItemDto_Type.Episode, 0), episode);
		Assert.Empty(episode.Done);
	}

	/// <summary>
	/// The page's own calls against a real lookup on a counting TMDb: 10,000 items drawn (the button's visibility, as every
	/// theme's page asks it) send nothing; one press (the Trailer button's steps, the theatre's stage) sends one request and plays
	/// TMDb's trailer.
	/// </summary>
	[Fact]
	public async Task DrawingTenThousandButtons_AsksTMDbNothing_ThePressAsksOnce()
	{
		var requests = 0;
		var handler = new CountingTmdb(() => Interlocked.Increment(ref requests));
		var settings = new SettingsInMemory();
		var lookup = new Core.Outside.TmdbTrailerLookup(Core.Outside.TmdbTrailerLookup.CreateSource(new HttpClient(handler), Core.Outside.OutsideRouting.Real, "1.10.0"),
			settings, null, "eyJhbGciOiJIUzI1NiJ9.eyJuaXhpZSI6ImFwcCJ9.bml4aWUtYXBwLWtleQ");
		var items = Enumerable.Range(1, 10_000).Select(i => Titled(i % 2 == 0 ? BaseItemDto_Type.Movie : BaseItemDto_Type.Series, 0)).ToList();

		Assert.All(items, i => Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, TrailerPlayback.ButtonVisibility(i, () => lookup.Offered)));
		Assert.Equal(0, requests);

		var stage = new Stage(true) { LookUpWith = title => lookup.FindAsync(title) };
		await Press(items[1], stage);
		Assert.Equal(1, requests);
		Assert.Matches("^(then )?theatre CountedTrlr", stage.Done[^1]); // at once, or after Looking: TMDb's trailer either way

		// the switch off: the same 10,000 draw no TMDb-only button
		lookup.SetOn(false);
		Assert.All(items.Take(100), i => Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, TrailerPlayback.ButtonVisibility(i, () => lookup.Offered)));
	}

	/// <summary>A TMDb answering every title's request with one official YouTube trailer, counting what it's asked.</summary>
	private sealed class CountingTmdb(Action counted) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			counted();
			return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
			{
				Content = new StringContent("""{"id":603,"original_language":"en","videos":{"results":[{"iso_639_1":"en","key":"CountedTrlr","site":"YouTube","type":"Trailer","official":true}]}}"""),
			});
		}
	}

	/// <summary>A settings store in memory (a new install's).</summary>
	private sealed class SettingsInMemory : Core.Contracts.Services.ILocalSettingsService
	{
		private readonly Dictionary<string, System.Text.Json.Nodes.JsonNode?> _values = [];

		public System.Text.Json.Nodes.JsonNode? ReadSettingRaw(string key) => _values.GetValueOrDefault(key);

		public T ReadSetting<T>(string key, T defaultValue) =>
			_values.TryGetValue(key, out var v) && v is not null ? System.Text.Json.JsonSerializer.Deserialize<T>(v)! : defaultValue;

		public void SaveSetting<T>(string key, T value) => _values[key] = System.Text.Json.JsonSerializer.SerializeToNode(value);

		public void RemoveSetting(string key) => _values.Remove(key);

		public byte[] GetEntropyBytes() => [];
	}

	/// <summary>The theatre asks its state (TrailerWindowState, driven for real in Core's TmdbTrailerTests) whether a ticket holds.</summary>
	[Fact]
	public void TheTheatre_TakesAnAnswer_OnlyForItsOwnTicket_AndKeepsTheKeyboardInside()
	{
		var source = File.ReadAllText(App("Controls", "TrailerTheater.cs"));
		Assert.Contains("private bool IsOpenFor(long ticket) => _state.Holds(ticket);", source);
		Assert.Contains("return _state.Ticket;", source);
		Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(source, @"KeepKeyboardInside\(\);").Count);
	}
	// end 1.10 trailer

	[Fact]
	public async Task TheBrowser_OpensForTheUsersChoice_AWebAddressOnly_AndNeverUnderTheHarness()
	{
		var launched = new List<Uri>();
		var (launch, harness) = (TrailerBrowser.Launch, TrailerBrowser.HarnessOn);
		TrailerBrowser.Launch = uri => { launched.Add(uri); return Task.FromResult(true); };
		try
		{
			TrailerBrowser.HarnessOn = () => false;
			Assert.True(await TrailerBrowser.Open(new Uri(YouTube), "test", null));
			Assert.False(await TrailerBrowser.Open(new Uri("file:///c:/windows/notepad.exe"), "test", null));
			Assert.False(await TrailerBrowser.Open(new Uri("ms-settings:privacy"), "test", null));
			Assert.False(await TrailerBrowser.Open(null, "test", null));
			Assert.Equal([new Uri(YouTube)], launched);

			TrailerBrowser.HarnessOn = () => true;
			Assert.False(await TrailerBrowser.Open(new Uri(YouTube), "test", null));
			Assert.Single(launched);
		}
		finally
		{
			(TrailerBrowser.Launch, TrailerBrowser.HarnessOn) = (launch, harness);
		}
	}

	/// <summary>The one launcher: no other trailer code calls the system's launcher itself.</summary>
	[Fact]
	public void OnlyTrailerBrowser_LaunchesAnything()
	{
		foreach (var file in new[] { App("Controls", "TrailerTheater.cs"), App("Services", "TrailerPlayback.cs"), App("Controls", "TrailerMessageView.xaml.cs") })
		{
			var source = File.ReadAllText(file);
			Assert.DoesNotContain("LaunchUriAsync", source);
			Assert.DoesNotContain("Process.Start", source);
		}

		Assert.Contains("LaunchUriAsync", File.ReadAllText(App("Services", "TrailerBrowser.cs")));
	}

	/// <summary>The theatre's web view stays locked (1.3.1's settings) and gets no bridge to the app; it is muted under the harness.</summary>
	[Fact]
	public void TheWebView_StaysLocked_WithNoBridgeIntoTheApp()
	{
		var source = File.ReadAllText(App("Controls", "TrailerTheater.cs"));

		foreach (var setting in new[] { "AreHostObjectsAllowed = false", "IsWebMessageEnabled = false", "AreDefaultContextMenusEnabled = false",
			"AreDevToolsEnabled = !AppVersion.IsReleasePackage" })
		{
			Assert.Contains(setting, source);
		}

		// the permission and download handlers themselves (a bare "e.Cancel = true" also matched the navigation handlers)
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"core\.PermissionRequested \+= \(_, e\) => e\.State = CoreWebView2PermissionState\.Deny;"));
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"core\.DownloadStarting \+= \(_, e\) => e\.Cancel = true;"));
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"DownloadStarting"));

		// Nixie 1.4.0 (review): InPrivate, so YouTube's stored data never outlives the web view (a lasting per-install id)
		Assert.Contains("controller.IsInPrivateModeEnabled = true;", source);
		Assert.Contains("await web.EnsureCoreWebView2Async(environment, controller);", source);

		Assert.DoesNotContain("AddHostObjectToScript", source);
		Assert.DoesNotContain("WebMessageReceived", source);
		Assert.DoesNotContain("PostWebMessage", source);
		Assert.DoesNotContain("Referer", source.Replace("a Referer it accepts", ""));
		Assert.Contains("core.IsMuted = true", source);
		// the user's click on Trailer starts it: no second click inside YouTube's player (it sat unstarted, state -1, live)
		Assert.Contains("AdditionalBrowserArguments = Trailers.BrowserArguments", source);
		Assert.Equal("--autoplay-policy=no-user-gesture-required", FluentFin.Core.Trailers.BrowserArguments);
		Assert.Contains("AddWebResourceRequestedFilter(Trailers.WrapperFilter", source);
		Assert.Contains("FrameNavigationStarting", source);
		Assert.Contains("e.IsUserInitiated", source);
	}

	/// <summary>
	/// The message: the button system's Secondary for both buttons (no Primary, no pill), Close named as it reads, the dark
	/// colours on the screen's black, and Narrator told as it appears.
	/// </summary>
	[Fact]
	public void TheMessage_UsesTheButtonSystem_AndNarratorHearsIt()
	{
		var xaml = XDocument.Load(App("Controls", "TrailerMessageView.xaml"));
		XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var buttons = xaml.Descendants().Where(e => e.Name.LocalName == "Button").ToList();

		Assert.Equal(["LinkButton", "CloseButton"], buttons.Select(b => (string?)b.Attribute(x + "Name")));
		Assert.All(buttons, b => Assert.Equal("{StaticResource NixieButtonStyle}", (string?)b.Attribute("Style")));
		Assert.All(buttons, b => Assert.Null(b.Attribute("CornerRadius")));
		Assert.Equal("Close", (string?)buttons[1].Attribute("Content"));
		Assert.Equal("Close", (string?)buttons[1].Attribute("AutomationProperties.Name"));
		Assert.Equal("Dark", (string?)xaml.Root!.Attribute("RequestedTheme"));
		Assert.Contains(xaml.Descendants(), e => (string?)e.Attribute("AutomationProperties.LiveSetting") == "Assertive");
		Assert.DoesNotContain("NixiePrimary", xaml.ToString());

		var code = File.ReadAllText(App("Controls", "TrailerMessageView.xaml.cs"));
		Assert.Contains("RaiseNotificationEvent", code);
		Assert.Contains("AutomationProperties.SetName(this, message.AutomationText)", code);
		Assert.Contains("CloseButton.Focus(how)", code);
	}
}
