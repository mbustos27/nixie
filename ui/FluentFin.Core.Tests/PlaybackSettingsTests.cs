using System.Reactive.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// fluentfin-mpv: Settings > Playback (docs/research/ux-review.md T1). Languages, subtitle mode and auto-play are the
/// user's configuration on the server (as in jellyfin-web); skip button, wheel volume and the volume step are kept on this
/// PC and used by FluentFin's own players (the bridge has no field for them yet).
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class PlaybackSettingsTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<IMpvBackend> _backend = new();
	private readonly Guid _userId = Guid.NewGuid();
	private readonly List<UserConfiguration> _posted = [];
	private readonly List<Guid> _postedFor = [];
	private readonly Settings.Settings _settings;
	private UserConfiguration _onServer = new()
	{
		AudioLanguagePreference = "jpn",
		SubtitleLanguagePreference = "eng",
		SubtitleMode = UserConfiguration_SubtitleMode.Smart,
		EnableNextEpisodeAutoPlay = false,
		HidePlayedInLatest = true,
		OrderedViews = [Guid.NewGuid()],
	};

	static PlaybackSettingsTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public PlaybackSettingsTests()
	{
		_settings = new Settings.Settings(new LocalSettingsService(new KnownFolders(_root)));
		_backend.SetupGet(x => x.StatusChanged).Returns(Observable.Never<MpvBackendStatus>());
		// a fresh copy each time, as from the server: the page must not get by on changing the one it loaded in place
		_client.Setup(x => x.GetCurrentUser()).ReturnsAsync(() => new UserDto { Id = _userId, Configuration = Copy(_onServer) });
		_client.Setup(x => x.GetCultures()).ReturnsAsync(
		[
			Culture("Japanese", "jpn"),
			Culture("English", "eng"),
			Culture("French", "fre"),
		]);
		_client.Setup(x => x.SaveUserConfiguration(It.IsAny<Guid>(), It.IsAny<UserConfiguration>())).ReturnsAsync((Guid user, UserConfiguration c) =>
		{
			_postedFor.Add(user);
			_posted.Add(Copy(c));
			_onServer = Copy(c);
			_changed.Release();
			return true;
		});
		// the copy FluentFin took at sign-in
		SessionInfo.CurrentUser = new UserDto { Id = _userId, Configuration = new UserConfiguration { EnableNextEpisodeAutoPlay = false } };
	}

	public void Dispose()
	{
		SessionInfo.CurrentUser = null!;
		if (Directory.Exists(_root))
		{
			Directory.Delete(_root, true);
		}
	}

	[Fact]
	public async Task TheServersPreferences_AreShown_AnyLanguageFirst_AndLoadingPostsNothing()
	{
		var vm = Create();

		await vm.OnNavigatedTo(null!);

		Assert.True(vm.PlaybackPreferences.IsLoaded);
		Assert.Equal(["Any language", "English", "French", "Japanese"], vm.Languages.Select(x => x.Name));
		Assert.Equal("jpn", vm.AudioLanguage?.Code);
		Assert.Equal("eng", vm.SubtitleLanguage?.Code);
		Assert.Equal(UserConfiguration_SubtitleMode.Smart, vm.SubtitleMode?.Mode);
		Assert.False(vm.AutoPlayNextEpisode);
		Assert.Empty(_posted);
	}

	[Fact]
	public async Task AChange_GoesToTheServer_ForTheUserShown_WithTheRestOfTheConfigurationKept()
	{
		var views = _onServer.OrderedViews!.ToList();
		var vm = Create();
		await vm.OnNavigatedTo(null!);

		vm.SubtitleMode = VideoSubtitleMode(UserConfiguration_SubtitleMode.Always);
		await WaitUntil(() => _posted.Count == 1);
		vm.AudioLanguage = vm.Languages.Single(x => x.Code == "");
		vm.AutoPlayNextEpisode = true;
		await WaitUntil(() => _posted.Count == 2);

		Assert.Equal([_userId, _userId], _postedFor);
		var last = _posted[^1];
		Assert.Equal(UserConfiguration_SubtitleMode.Always, last.SubtitleMode);
		Assert.Equal("", last.AudioLanguagePreference);
		Assert.Equal("eng", last.SubtitleLanguagePreference);
		Assert.True(last.EnableNextEpisodeAutoPlay);
		// the server replaces the whole configuration: what this page does not show goes back as it came
		Assert.True(last.HidePlayedInLatest);
		Assert.Equal(views, last.OrderedViews);
		// FluentFin's own players follow at once
		Assert.True(PlaybackPreferences.PlaysNextItem());
	}

	[Fact]
	public async Task AListThatEmptiesItsSelection_IsNotAChoice_AndSavesNothing()
	{
		// a ComboBox whose items are replaced sets its selection to nothing for a moment
		var vm = Create();
		await vm.OnNavigatedTo(null!);

		vm.AudioLanguage = null;
		vm.SubtitleMode = null;
		await Task.Delay(50);

		Assert.Empty(_posted);
	}

	[Fact]
	public async Task ASaveThatFails_IsSaid_AndTryAgainSendsItOnceMore()
	{
		var vm = Create();
		await vm.OnNavigatedTo(null!);
		var accept = false;
		_client.Setup(x => x.SaveUserConfiguration(It.IsAny<Guid>(), It.IsAny<UserConfiguration>())).ReturnsAsync((Guid _, UserConfiguration c) =>
		{
			_posted.Add(Copy(c));
			return accept;
		});

		vm.AutoPlayNextEpisode = true;
		await WaitUntil(() => vm.HasSaveError);
		Assert.Contains("didn't reach", vm.SaveError, StringComparison.Ordinal);
		Assert.True(vm.AutoPlayNextEpisode);
		// not saved, so FluentFin's own players do not act on it yet
		Assert.False(PlaybackPreferences.PlaysNextItem());

		accept = true;
		await vm.SavePlaybackPreferencesCommand.ExecuteAsync(null);

		Assert.False(vm.HasSaveError);
		Assert.Equal(2, _posted.Count);
		Assert.True(_posted[^1].EnableNextEpisodeAutoPlay);
	}

	[Fact]
	public async Task PreferencesThatCannotBeLoaded_AreSaidWithRetry_AndNothingIsPosted()
	{
		var answers = new Queue<UserDto?>([null, new UserDto { Id = _userId, Configuration = Copy(_onServer) }]);
		_client.Setup(x => x.GetCurrentUser()).ReturnsAsync(() => answers.Count > 0 ? answers.Dequeue() : new UserDto { Id = _userId, Configuration = Copy(_onServer) });
		var vm = Create();

		await vm.OnNavigatedTo(null!);
		Assert.True(vm.PlaybackPreferences.IsFailed);
		Assert.Equal("Couldn't load your playback preferences", vm.PlaybackPreferences.Title);
		vm.AutoPlayNextEpisode = true;
		await Task.Delay(50);
		Assert.Empty(_posted);

		await vm.PlaybackPreferences.RetryCommand.ExecuteAsync(null);
		Assert.True(vm.PlaybackPreferences.IsLoaded);
		Assert.False(vm.AutoPlayNextEpisode);
	}

	[Fact]
	public async Task ASavedLanguageTheServerDoesNotList_IsKept_NotTurnedIntoAnyLanguage()
	{
		_onServer.AudioLanguagePreference = "tlh";
		_client.Setup(x => x.GetCultures()).ReturnsAsync([]);
		var vm = Create();

		await vm.OnNavigatedTo(null!);
		vm.AutoPlayNextEpisode = true;
		await WaitUntil(() => _posted.Count == 1);

		Assert.Equal("tlh", vm.AudioLanguage?.Code);
		Assert.Equal("tlh", _posted[0].AudioLanguagePreference);
	}

	[Fact]
	public async Task AChangeMadeElsewhereWhileThePageIsOpen_IsKept_NotUndoneByTheNextSave()
	{
		// the reviewer's R2: jellyfin-web, or another device, changes the configuration while Settings is open here
		var vm = Create();
		await vm.OnNavigatedTo(null!);

		_onServer.HidePlayedInLatest = false;
		_onServer.SubtitleLanguagePreference = "fre";
		vm.AutoPlayNextEpisode = true;
		await WaitUntil(() => _posted.Count == 1);

		Assert.False(_posted[0].HidePlayedInLatest);
		Assert.True(_posted[0].EnableNextEpisodeAutoPlay);
		// the four fields are the page's: what it shows is what is saved
		Assert.Equal("eng", _posted[0].SubtitleLanguagePreference);
	}

	[Fact]
	public async Task ASaveAfterASwitchOfUser_IsDropped_NotPostedForTheNewUser()
	{
		var vm = Create();
		await vm.OnNavigatedTo(null!);
		var other = Guid.NewGuid();
		_client.Setup(x => x.GetCurrentUser()).ReturnsAsync(() => new UserDto { Id = other, Configuration = new UserConfiguration() });

		vm.AutoPlayNextEpisode = true;
		await vm.SavePlaybackPreferencesCommand.ExecuteAsync(null);
		await Task.Delay(100);

		Assert.Empty(_posted);
		Assert.False(vm.HasSaveError);
	}

	[Fact]
	public async Task ChangesInQuickSuccession_AreOneSave_WithTheLastValues()
	{
		// the reviewer's R3: arrowing through a closed list passes every item on the way
		var vm = Create();
		vm.SaveDelay = TimeSpan.FromMilliseconds(500);
		await vm.OnNavigatedTo(null!);

		foreach (var mode in SettingsViewModel.SubtitleModes)
		{
			vm.SubtitleMode = mode;
		}

		await WaitUntil(() => _posted.Count == 1);
		await Task.Delay(700);

		var posted = Assert.Single(_posted);
		Assert.Equal(SettingsViewModel.SubtitleModes[^1].Mode, posted.SubtitleMode);
	}

	[Fact]
	public async Task LeavingThePage_SavesAChangeStillWaiting()
	{
		var vm = Create();
		vm.SaveDelay = TimeSpan.FromSeconds(30);
		await vm.OnNavigatedTo(null!);

		vm.AutoPlayNextEpisode = true;
		await Task.Delay(50);
		Assert.Empty(_posted);
		await vm.OnNavigatedFrom();
		await WaitUntil(() => _posted.Count == 1);

		Assert.True(_posted[0].EnableNextEpisodeAutoPlay);
	}

	/// <summary>The user's choice (2026-11-15): FluentFin's own controls unless mpv's are chosen; a choice is kept on this PC.</summary>
	[Fact]
	public async Task FluentFinsPlayerControls_AreTheDefault_AndAChoiceIsKept()
	{
		Assert.Equal(MpvPlayerControls.FluentFin, SettingKeys.MpvPlayerControls.Default.Value);
		var vm = Create();
		await vm.OnNavigatedTo(null!);
		Assert.Equal(MpvPlayerControls.FluentFin, _settings.MpvPlayerControls);
		Assert.Equal(MpvPlayerControls.FluentFin, vm.PlayerControls);
		Assert.Equal("Nixie", vm.SelectedPlayerControls?.Name);

		vm.SelectedPlayerControls = SettingsViewModel.PlayerControlsChoices.Single(x => x.Controls == MpvPlayerControls.Mpv);
		Assert.Equal(MpvPlayerControls.Mpv, new Settings.Settings(new LocalSettingsService(new KnownFolders(_root))).MpvPlayerControls);
	}

	[Fact]
	public void TheLocalSettings_AreKeptOnThisPC_AndTheStepStaysBetween1And20()
	{
		var vm = Create();
		Assert.True(vm.ShowSkipPrompt);
		Assert.True(vm.MouseWheelVolume);
		Assert.Equal(5, vm.VolumeStep);

		vm.ShowSkipPrompt = false;
		vm.MouseWheelVolume = false;
		vm.VolumeStep = 12.4;
		var reread = new Settings.Settings(new LocalSettingsService(new KnownFolders(_root)));
		Assert.False(reread.ShowSkipPrompt);
		Assert.False(reread.MakeFramePreviews); // Nixie 1.15 (bar): off until turned on
		vm.MakeFramePreviews = true;
		Assert.True(new Settings.Settings(new LocalSettingsService(new KnownFolders(_root))).MakeFramePreviews);
		vm.MakeFramePreviews = false;
		Assert.False(reread.MouseWheelVolume);
		Assert.Equal(12, reread.VolumeStep);

		vm.VolumeStep = 400;
		Assert.Equal(20, _settings.VolumeStep);
		vm.VolumeStep = double.NaN;
		Assert.Equal(20, vm.VolumeStep);
		vm.VolumeStep = 0;
		Assert.Equal(1, _settings.VolumeStep);
	}

	[Theory]
	[InlineData(50, 120, 5, 100, 55)]
	[InlineData(50, -120, 5, 100, 45)]
	[InlineData(98, 1, 5, 100, 100)]
	[InlineData(2, -1, 5, 100, 0)]
	[InlineData(50, 0, 5, 100, 50)]
	[InlineData(50, 1, 0, 100, 51)]
	// Windows' player counts 0 to 1: a notch is 5 % of that, not 5 (which muted or went out of range)
	[InlineData(0.5, 120, 5, 1, 0.55)]
	[InlineData(0.5, -120, 5, 1, 0.45)]
	[InlineData(0.98, 1, 5, 1, 1)]
	[InlineData(0.02, -1, 5, 1, 0)]
	public void AWheelNotchOrArrowKey_MovesTheVolumeByTheStep_WithinThePlayersScale(double volume, double direction, int step, double full, double expected)
	{
		Assert.Equal(expected, PlaybackPreferences.StepVolume(volume, direction, step, full), precision: 9);
	}

	// 1.12.3 play: the subtitles kept on or off in the player are the Subtitles mode's exception: changing the mode here forgets
	// them (forget_subtitle_choices, for this account), so Settings still means what it says; any other change keeps them
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ChangingTheSubtitlesMode_ForgetsTheKeptSubtitles_OnJellyfinAndSilo(bool silo)
	{
		var saved = (SessionInfo.BaseUrl, SessionInfo.AccessToken, SessionInfo.ServerId);
		var forgets = new List<string>();
		_backend.Setup(x => x.StartAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
		_backend.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<System.Text.Json.Nodes.JsonObject?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
			.Callback((string cmd, System.Text.Json.Nodes.JsonObject? args, TimeSpan? _, CancellationToken _) =>
			{
				if (cmd == Bridge.Commands.ForgetSubtitleChoices)
				{
					lock (forgets)
					{
						forgets.Add(args!.ToJsonString());
					}

					_changed.Release();
				}
			})
			.ReturnsAsync((System.Text.Json.Nodes.JsonNode?)null);
		try
		{
			SessionInfo.BaseUrl = "http://127.0.0.1:8096";
			SessionInfo.ServerId = "srv1";
			SessionInfo.AccessToken = "tok-settings-123";
			using var kind = SessionInfo.KindForTests(silo ? ServerSessionKind.Silo : ServerSessionKind.Jellyfin);
			var vm = Create();
			await vm.OnNavigatedTo(null!);

			// not the mode: nothing forgotten
			vm.AudioLanguage = vm.Languages.Single(x => x.Code == "eng");
			vm.AutoPlayNextEpisode = true;
			await WaitUntil(() => _posted.Count >= 1 && _posted[^1].EnableNextEpisodeAutoPlay == true);
			await Task.Delay(100);
			Assert.Empty(forgets);

			// the mode: forgotten once, for this account, with no token
			vm.SubtitleMode = VideoSubtitleMode(UserConfiguration_SubtitleMode.None);
			await WaitUntil(() => { lock (forgets) { return forgets.Count == 1; } });
			Assert.Equal($"{{\"serverId\":\"srv1\",\"userId\":\"{_userId:N}\"}}", forgets[0]);
			Assert.DoesNotContain("tok-settings", forgets[0], StringComparison.Ordinal);

			// away and back before the save: no change reached the server, nothing more forgotten
			vm.SubtitleMode = VideoSubtitleMode(UserConfiguration_SubtitleMode.Always);
			vm.SubtitleMode = VideoSubtitleMode(UserConfiguration_SubtitleMode.None);
			vm.AutoPlayNextEpisode = false;
			await WaitUntil(() => _posted[^1].EnableNextEpisodeAutoPlay == false);
			await Task.Delay(100);
			Assert.Single(forgets);
		}
		finally
		{
			(SessionInfo.BaseUrl, SessionInfo.AccessToken, SessionInfo.ServerId) = saved;
		}
	}

	// 1.12.3 play (the review): a new preferred subtitle language didn't apply: the kept choice ("on, in English") went on
	// over it. Changing the language forgets them too; the audio language doesn't
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ChangingThePreferredSubtitleLanguage_ForgetsTheKeptSubtitles_OnJellyfinAndSilo(bool silo)
	{
		var saved = (SessionInfo.BaseUrl, SessionInfo.AccessToken, SessionInfo.ServerId);
		var forgets = new List<string>();
		_backend.Setup(x => x.StartAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
		_backend.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<System.Text.Json.Nodes.JsonObject?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
			.Callback((string cmd, System.Text.Json.Nodes.JsonObject? args, TimeSpan? _, CancellationToken _) =>
			{
				if (cmd == Bridge.Commands.ForgetSubtitleChoices)
				{
					lock (forgets)
					{
						forgets.Add(args!.ToJsonString());
					}

					_changed.Release();
				}
			})
			.ReturnsAsync((System.Text.Json.Nodes.JsonNode?)null);
		try
		{
			SessionInfo.BaseUrl = "http://127.0.0.1:8096";
			SessionInfo.ServerId = "srv1";
			SessionInfo.AccessToken = "tok-settings-123";
			using var kind = SessionInfo.KindForTests(silo ? ServerSessionKind.Silo : ServerSessionKind.Jellyfin);
			var vm = Create();
			await vm.OnNavigatedTo(null!);

			// the audio language: nothing forgotten
			vm.AudioLanguage = vm.Languages.Single(x => x.Code == "fre");
			await WaitUntil(() => _posted.Count >= 1 && _posted[^1].AudioLanguagePreference == "fre");
			await Task.Delay(100);
			Assert.Empty(forgets);

			// the subtitle language (English to French): forgotten once, for this account, with no token
			vm.SubtitleLanguage = vm.Languages.Single(x => x.Code == "fre");
			await WaitUntil(() => { lock (forgets) { return forgets.Count == 1; } });
			Assert.Equal("fre", _posted[^1].SubtitleLanguagePreference);
			Assert.Equal($"{{\"serverId\":\"srv1\",\"userId\":\"{_userId:N}\"}}", forgets[0]);
			Assert.DoesNotContain("tok-settings", forgets[0], StringComparison.Ordinal);

			// to "any language" (no preference) is a change too
			vm.SubtitleLanguage = vm.Languages[0];
			await WaitUntil(() => { lock (forgets) { return forgets.Count == 2; } });
			Assert.Equal("", _posted[^1].SubtitleLanguagePreference);
		}
		finally
		{
			(SessionInfo.BaseUrl, SessionInfo.AccessToken, SessionInfo.ServerId) = saved;
		}
	}

	[Fact]
	public async Task AForgetTheBackendCantTake_IsNoFailure_TheNextPlayNamesTheMode()
	{
		_backend.Setup(x => x.StartAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("no backend"));
		Assert.False(await KeptTrackChoices.ForgetSubtitlesAsync(_backend.Object, "srv1", "u1"));
		Assert.False(await KeptTrackChoices.ForgetSubtitlesAsync(_backend.Object, null, "u1"));

		SessionInfo.CurrentUser = new UserDto { Configuration = new UserConfiguration { SubtitleMode = UserConfiguration_SubtitleMode.OnlyForced } };
		Assert.Equal("OnlyForced", PlaybackPreferences.SubtitleModeName());
		var play = BridgeCommands.Play(new BridgePlayRequest(["a1"], SubtitleMode: PlaybackPreferences.SubtitleModeName()));
		Assert.Equal("OnlyForced", (string?)play["subtitleMode"]);
		SessionInfo.CurrentUser = null!;
		Assert.Null(PlaybackPreferences.SubtitleModeName());
		Assert.False(BridgeCommands.Play(new BridgePlayRequest(["a1"])).ContainsKey("subtitleMode"));
	}

	[Fact]
	public void TheNextItemPlaysByItself_UnlessTheUserTurnedItOff()
	{
		SessionInfo.CurrentUser = null!;
		Assert.True(PlaybackPreferences.PlaysNextItem());
		SessionInfo.CurrentUser = new UserDto { Configuration = new UserConfiguration { EnableNextEpisodeAutoPlay = false } };
		Assert.False(PlaybackPreferences.PlaysNextItem());
	}

	/// <summary>The SDK's culture has a read-only code (the server fills it in): set as the app sets MediaStream.DisplayTitle.</summary>
	private static CultureDto Culture(string name, string code)
	{
		var culture = new CultureDto { DisplayName = name };
		typeof(CultureDto).GetProperty(nameof(CultureDto.ThreeLetterISOLanguageName))!.SetValue(culture, code);
		return culture;
	}

	private SettingsViewModel Create()
	{
		var vm = new SettingsViewModel(_settings, _backend.Object, _client.Object, TestHomeCache.Unused()) { SaveDelay = TimeSpan.FromMilliseconds(20) };
		vm.PropertyChanged += (_, _) => _changed.Release(); // what the page says changed (a save's error): a wait looks again
		return vm;
	}

	private static SubtitleModeChoice VideoSubtitleMode(UserConfiguration_SubtitleMode mode) => SettingsViewModel.SubtitleModes.Single(x => x.Mode == mode);

	private static UserConfiguration Copy(UserConfiguration c) => new()
	{
		AudioLanguagePreference = c.AudioLanguagePreference,
		SubtitleLanguagePreference = c.SubtitleLanguagePreference,
		SubtitleMode = c.SubtitleMode,
		EnableNextEpisodeAutoPlay = c.EnableNextEpisodeAutoPlay,
		HidePlayedInLatest = c.HidePlayedInLatest,
		OrderedViews = c.OrderedViews is null ? null : [.. c.OrderedViews],
	};

	// released by what a wait looks for: a save reaching the server, a forget reaching the backend, the page saying something new
	private readonly SemaphoreSlim _changed = new(0);

	/// <summary>How long a wait gives the page's save to come: a backstop for one that never comes, not a time it is expected to take.</summary>
	private static readonly TimeSpan WaitMost = TimeSpan.FromSeconds(60);

	/// <summary>
	/// 1.22 (test flake): waits for a signal, not for a time. It polled every 10 ms against 5 seconds, and both the poll and the
	/// page's save after <see cref="SettingsViewModel.SaveDelay"/> resume on xUnit's worker threads (the page is made on one, so its
	/// awaits come back to it): in a full run those are held by other collections' classes, and a wait made of three or more resumes
	/// ran out of its 5 seconds in the queue with the save still waiting its turn behind it. Now the save's and the forget's own
	/// callbacks wake the wait (they run on the save's thread, with no resume of the test's needed first); the look again every
	/// 250 ms is for a signal that isn't one of those, and the minute is only for a save that never comes.
	/// </summary>
	private async Task WaitUntil(Func<bool> condition)
	{
		var watch = System.Diagnostics.Stopwatch.StartNew();
		while (!condition())
		{
			Assert.True(watch.Elapsed < WaitMost, "the save never came");
			await _changed.WaitAsync(TimeSpan.FromMilliseconds(250));
		}
	}
}
