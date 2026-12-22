using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Subjects;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.16 (Silo, your way): a Silo profile's own playback settings: Silo's words read and written as Nixie for TV does, this PC's choice over
/// the profile's over the default, the copy kept for when Silo can't be read, and the choices kept before 1.16.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloProfileSettingsTests : IDisposable
{
	private const string Silo = "http://silo.test:8290";
	private const string Effective = "/api/v2/settings/values/effective";
	private const string Values = "/api/v2/settings/values/";
	private static readonly Guid Main = SiloIds.ProfileUser("acct-1", "p-main");
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silosettings-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly FakeSettings _silo = new();
	private readonly SiloBudget _budget = SiloBudget.Fresh();
	private readonly SiloSessions _sessions;
	private readonly SiloClient _client;

	/// <summary>S1's fake Silo, with the settings routes as Nixie for TV's fake has them: a value per profile, the server's default under it.</summary>
	private sealed class FakeSettings : DelegatingHandler
	{
		public FakeSettings() => InnerHandler = Native;

		public FakeNativeSilo Native { get; } = new();

		public Dictionary<string, string> Defaults { get; } = new()
		{
			["playback.audio_language"] = "null", ["playback.subtitle_language"] = "null", ["playback.subtitle_mode"] = "\"auto\"",
			["playback.show_forced_subtitles"] = "true", ["playback.auto_play_next"] = "true",
		};

		public Dictionary<(string Profile, string Key), string> Own { get; } = [];

		/// <summary>Values set for this device alone: they beat the profile's, as on the QA Silo.</summary>
		public Dictionary<string, string> Device { get; } = [];

		public List<(string Method, string Key, string Query, string Profile, string Body)> Writes { get; } = [];

		public List<string> Reads { get; } = [];

		public int ReadStatus { get; set; } = 200;

		public HashSet<string> Refuse { get; } = [];

		public Action? OnWrite { get; set; }

		/// <summary>Every write answered 429 with this Retry-After.</summary>
		public TimeSpan? BusyFor { get; set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			if (!path.StartsWith(Values, StringComparison.Ordinal))
			{
				return await base.SendAsync(request, cancellationToken);
			}

			var profile = request.Headers.GetValues("X-Profile-Id").Single();
			if (path == Effective)
			{
				Reads.Add(request.RequestUri.Query);
				return ReadStatus != 200 ? Problem(ReadStatus) : Answer("""{"revision":30,"items":[""" + string.Join(',', Defaults.Select(x => Device.TryGetValue(x.Key, out var device) ? $$"""{"key":"{{x.Key}}","value":{{device}},"source":"profile_device"}""" :
					Own.TryGetValue((profile, x.Key), out var own) ? $$"""{"key":"{{x.Key}}","value":{{own}},"source":"profile"}""" : $$"""{"key":"{{x.Key}}","value":{{x.Value}},"source":"default"}""")) + "]}");
			}

			var key = path[Values.Length..];
			var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
			Writes.Add((request.Method.Method, key, request.RequestUri.Query, profile, body));
			OnWrite?.Invoke();
			if (BusyFor is { } pause)
			{
				var busy = Problem(429);
				busy.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(pause);
				return busy;
			}

			if (Refuse.Contains(key))
			{
				return Problem(422);
			}

			if (request.Method == HttpMethod.Delete)
			{
				return Own.Remove((profile, key)) ? new HttpResponseMessage(HttpStatusCode.NoContent) : Problem(404);
			}

			using var sent = JsonDocument.Parse(body);
			var value = sent.RootElement.GetProperty("value").GetRawText();
			Own[(profile, key)] = value;
			return Answer($$"""{"key":"{{key}}","value":{{value}}}""");
		}

		private static HttpResponseMessage Answer(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

		private static HttpResponseMessage Problem(int status) => new((HttpStatusCode)status)
		{
			Content = new StringContent($$"""{"type":"x","title":"x","status":{{status}}}""", Encoding.UTF8, "application/problem+json"),
		};
	}

	public SiloProfileSettingsTests()
	{
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(new ObservableCollection<SavedServer>());
		_sessions = new SiloSessions(settings.Object, null, _homeCache, new CoreListLogger<SiloSessions>())
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => _budget,
			Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
			Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
		};
		_client = NewClient();
	}

	private SiloClient NewClient() => new(_sessions, _homeCache, Path.Combine(_folder, "Data"), new CoreListLogger<SiloClient>()) { UsePictures = false };

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	private async Task SignIn(SiloClient? client = null, Guid? user = null, string profile = "p-main")
	{
		var id = user ?? Main;
		var kept = SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 28_800) { AccountId = "acct-1" }, profile, null, null, DateTimeOffset.UtcNow);
		_sessions.UseNative(Silo, id, kept, "qa", remembered: false);
		await (client ?? _client).Initialize(Silo, new AuthenticationResult { AccessToken = "", ServerId = "srv", User = new UserDto { Id = id, Name = "Main", ServerId = "srv" } });
	}

	private static SiloProfileValues? Read(string items)
	{
		using var doc = JsonDocument.Parse($$"""{"revision":30,"items":[{{items}}]}""");
		return SiloProfileSettings.FromEffective(doc.RootElement);
	}

	private string FileOf(string end) => Path.Combine(_folder, "Data", "SiloPreferences", _client.SessionKey + end);

	// ---- Silo's words

	[Fact]
	public void SilosAnswer_IsRead_InThePickersWords_AndWhatIsntUnderstoodSaysNothing()
	{
		// Nixie for TV's own sample of the answer
		Assert.Equal(new SiloProfileValues("jpn", "por", UserConfiguration_SubtitleMode.OnlyForced, false), Read(
			"""{"key":"playback.audio_language","value":"ja","source":"profile"},{"key":"playback.subtitle_language","value":"pt-BR","source":"profile"},{"key":"playback.subtitle_mode","value":"off","source":"profile"},{"key":"playback.show_forced_subtitles","value":true,"source":"default"},{"key":"playback.auto_play_next","value":false,"source":"profile"},{"key":"ui.theme","value":"midnight-cinema","source":"default"}"""));
		Assert.Equal(SiloProfileValues.None, Read(""));
		Assert.Equal(SiloProfileValues.None, Read(
			"""{"key":"playback.audio_language","value":7},{"key":"playback.subtitle_mode","value":"sometimes"},{"key":"playback.auto_play_next","value":"yes"},{"value":1},3"""));
		using var other = JsonDocument.Parse("""{"settings":{}}""");
		Assert.Null(SiloProfileSettings.FromEffective(other.RootElement)); // not the answer: as if not read
	}

	[Theory]
	[InlineData("null", "")]
	[InlineData("\"x-silo-original\"", "")]
	[InlineData("\"eng\"", "eng")]
	[InlineData("\"fr\"", "fre")] // the pickers' form (LocalCultures), as Jellyfin's list
	[InlineData("\"fra\"", "fre")]
	[InlineData("\"DE-at\"", "ger")]
	public void ALanguage_IsThePickersCode(string silo, string expected)
	{
		var read = Read($$"""{"key":"playback.audio_language","value":{{silo}}}""")!.AudioLanguage;
		Assert.Equal(expected, read);
		Assert.True(read is "" || LocalCultures.All().Any(x => x.ThreeLetterISOLanguageName == read));
	}

	[Fact]
	public void Changes_AreOnlyWhatSiloWouldKeepDifferently()
	{
		var before = new SiloProfileValues("fre", "", UserConfiguration_SubtitleMode.Smart, true);
		Assert.Equal(SiloProfileValues.None, SiloProfileSettings.Changes(before, before with { AudioLanguage = "fra", SubtitleMode = UserConfiguration_SubtitleMode.Default }));
		Assert.Equal(new SiloProfileValues("", null, UserConfiguration_SubtitleMode.None, false),
			SiloProfileSettings.Changes(before, new SiloProfileValues("", "", UserConfiguration_SubtitleMode.None, false)));
	}

	// ---- which value wins

	[Fact]
	public void ThisPcsChoice_Wins_ThenSilos_ThenTheDefault_SettingBySetting()
	{
		var kept = new SiloKeptSettings(new SiloProfileValues(AudioLanguage: ""), new SiloProfileValues("jpn", "spa", UserConfiguration_SubtitleMode.Always, false));
		var now = SiloProfileSettings.Resolve(kept, new SiloProfileValues("eng", "ita"));

		// "" is a choice (any language), not silence; and what Silo's answer leaves out isn't taken from the older copy
		Assert.Equal(new SiloProfileValues("", "ita", UserConfiguration_SubtitleMode.Default, true), now.Values);
		Assert.Equal((SiloSettingOrigin.ThisPc, SiloSettingOrigin.Silo, SiloSettingOrigin.Default, SiloSettingOrigin.Default, true),
			(now.AudioLanguage, now.SubtitleLanguage, now.SubtitleMode, now.NextEpisode, now.Read));

		var away = SiloProfileSettings.Resolve(kept, null);
		Assert.Equal(new SiloProfileValues("", "spa", UserConfiguration_SubtitleMode.Always, false), away.Values);
		Assert.Equal((SiloSettingOrigin.ThisPc, SiloSettingOrigin.SavedCopy, false), (away.AudioLanguage, away.NextEpisode, away.Read));

		var nothing = SiloProfileSettings.Resolve(SiloKeptSettings.None, null).ToConfiguration();
		Assert.Equal(("", "", UserConfiguration_SubtitleMode.Default, true),
			(nothing.AudioLanguagePreference, nothing.SubtitleLanguagePreference, nothing.SubtitleMode, nothing.EnableNextEpisodeAutoPlay));
	}

	// ---- what is kept on this PC

	[Fact]
	public void TheChoicesKeptBefore116_AreThisPcsOwn_AndTheirFileIsLeft()
	{
		Directory.CreateDirectory(_folder);
		var older = Path.Combine(_folder, "k.json");
		File.WriteAllText(older, """{"Audio":"jpn","Subtitles":"","SubtitleMode":"Default","NextEpisode":false}""");
		var store = new SiloProfileSettingsStore(_folder);
		Assert.Equal(new SiloKeptSettings(new SiloProfileValues("jpn", null, null, false), null), store.Read("k")); // the defaults were nobody's choice

		Assert.True(store.Change("k", x => x with { ThisPc = SiloProfileValues.None }));
		Assert.Equal(SiloKeptSettings.None, new SiloProfileSettingsStore(_folder).Read("k")); // followed Silo since: the older file doesn't come back
		Assert.Contains("jpn", File.ReadAllText(older), StringComparison.Ordinal);
		Assert.Equal(SiloKeptSettings.None, store.Read("another"));
	}

	[Fact]
	public void ADamagedFile_IsKeptAside_AndOneThatCantBeRead_IsNeverWrittenOver()
	{
		Directory.CreateDirectory(_folder);
		var store = new SiloProfileSettingsStore(_folder);
		File.WriteAllText(Path.Combine(_folder, "k.profile.json"), "{ cut");
		Assert.Equal(SiloKeptSettings.None, store.Read("k"));
		Assert.Equal("{ cut", File.ReadAllText(Path.Combine(_folder, "k.profile.json.corrupt")));

		using (new FileStream(Path.Combine(_folder, "held.profile.json"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
		{
			Assert.Null(store.Read("held"));
			Assert.False(store.Change("held", _ => SiloKeptSettings.None));
		}

		// one held after it was read: what it said is still in force
		var chosen = new SiloKeptSettings(new SiloProfileValues("jpn"), null);
		Assert.True(store.Change("later", _ => chosen));
		using (new FileStream(Path.Combine(_folder, "later.profile.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			Assert.Equal(chosen, store.InForce("later"));
		}
	}

	// ---- with Silo

	[Fact]
	public async Task TheSettings_AreReadAsTheProfile_OnlyTheKeysNixieFollows_AndTheCopyStandsInWhenSiloCant()
	{
		Assert.Null(await _client.ReadProfileSettingsAsync()); // before a sign-in
		_silo.Own[("p-main", "playback.audio_language")] = "\"ja\"";
		_silo.Own[("p-main", "playback.auto_play_next")] = "false";
		await SignIn();

		var now = await _client.ReadProfileSettingsAsync();
		Assert.Equal(new SiloProfileValues("jpn", "", UserConfiguration_SubtitleMode.Smart, false), now!.Values);
		Assert.True(now.Read);
		Assert.Equal("?keys=playback.audio_language&keys=playback.subtitle_language&keys=playback.subtitle_mode&keys=playback.show_forced_subtitles&keys=playback.auto_play_next",
			Assert.Single(_silo.Reads));

		_silo.ReadStatus = 502;
		var restarted = NewClient();
		await SignIn(restarted);
		var away = await restarted.ReadProfileSettingsAsync();
		Assert.Equal((now.Values, false, SiloSettingOrigin.SavedCopy), (away!.Values, away.Read, away.AudioLanguage));
		Assert.Equal(now.Values, (await restarted.ReadProfileSettingsAsync())!.Values); // a failed read took nothing from the copy
		Assert.Empty(_silo.Writes);
	}

	[Fact]
	public async Task ASave_WritesOnlyWhatItSays_AtTheProfilesScope_AndDropsThisPcsChoiceOfIt()
	{
		_silo.Own[("p-main", "playback.audio_language")] = "\"ja\"";
		await SignIn();
		Assert.True(await Keep(new SiloProfileValues("eng", "eng")));
		Assert.Empty(_silo.Writes);

		var saved = await _client.SaveProfileSettingsAsync(new SiloProfileValues(AudioLanguage: "", SubtitleMode: UserConfiguration_SubtitleMode.None));
		Assert.True(saved!.All);
		Assert.Equal(
		[
			("DELETE", "playback.audio_language", "?scope=profile", "p-main", ""),
			("PUT", "playback.subtitle_mode", "?scope=profile", "p-main", """{"value":"off"}"""),
			("PUT", "playback.show_forced_subtitles", "?scope=profile", "p-main", """{"value":false}"""),
		], _silo.Writes);
		Assert.Equal(new SiloProfileValues("", "eng", UserConfiguration_SubtitleMode.None, true), saved.Now.Values);
		Assert.Equal((SiloSettingOrigin.SiloDefault, SiloSettingOrigin.ThisPc), (saved.Now.AudioLanguage, saved.Now.SubtitleLanguage)); // taken away on the profile: Silo's default is in force

		// none of its own left to take away (404): as asked. And a picker's "fre" goes out in the form TV sends
		Assert.True((await _client.SaveProfileSettingsAsync(new SiloProfileValues("", "fre")))!.All);
		Assert.Equal(("PUT", """{"value":"fra"}"""), (_silo.Writes[^1].Method, _silo.Writes[^1].Body));
	}

	private Task<bool> Keep(SiloProfileValues picked) => _client.KeepOnThisPcAsync(_client.SessionKey, picked, SiloProfileValues.None);

	private SiloProfileSettingsStore OtherWindow() => new(Path.Combine(_folder, "Data", "SiloPreferences"));

	// another window writing the profile's file, until the action this returns
	private Func<Task> HoldFile(string profile)
	{
		var name = OtherWindow().LockName(profile);
		var held = new ManualResetEventSlim();
		var release = new ManualResetEventSlim();
		var other = Task.Factory.StartNew(() =>
		{
			using var window = new Mutex(true, name);
			try
			{
				held.Set();
				release.Wait();
			}
			finally
			{
				window.ReleaseMutex();
			}
		}, TaskCreationOptions.LongRunning);
		held.Wait();
		return () =>
		{
			release.Set();
			return other;
		};
	}

	[WindowsFact(NeedsWindows.TwoWindows)]
	public async Task WhileAnotherWindowHoldsTheFile_AChangeDoesNotHoldItsCaller_NorARead()
	{
		await SignIn();
		await _client.ReadProfileSettingsAsync();
		var release = HoldFile(_client.SessionKey);

		var waited = System.Diagnostics.Stopwatch.StartNew();
		var kept = Keep(new SiloProfileValues("eng"));
		var called = waited.Elapsed;
		await Task.Delay(200); // the write is at the lock by now
		waited.Restart();
		Assert.Equal("eng", _client.KeptProfileSettings(copyIsFresh: false)!.Values.AudioLanguage); // in force before it's written
		var read = waited.Elapsed;
		await _client.SettingsWrittenAsync(TimeSpan.FromMilliseconds(50)); // a close waits its time, no more
		var waiting = !kept.IsCompleted;
		await release();

		await _client.SettingsWrittenAsync(TimeSpan.FromSeconds(20));
		Assert.True(kept.IsCompletedSuccessfully && await kept);
		Assert.True(waiting, "the test's window didn't hold the lock the client takes");
		Assert.True(called < TimeSpan.FromSeconds(2) && read < TimeSpan.FromSeconds(2), $"the caller waited {called}, a read {read}");
		Assert.Equal("eng", OtherWindow().Read(_client.SessionKey)!.ThisPc.AudioLanguage);
	}

	[WindowsFact(NeedsWindows.TwoWindows)]
	public async Task ChangesQueued_AreWrittenForTheirOwnProfile_AfterASwitch_OverOnlyWhatTheyChange()
	{
		await SignIn();
		var main = _client.SessionKey;
		Assert.True(OtherWindow().Change(main, x => x with { ThisPc = new SiloProfileValues(SubtitleLanguage: "spa") }));
		var release = HoldFile(main);
		var first = Keep(new SiloProfileValues("eng"));
		var second = Keep(new SiloProfileValues("fre"));
		await SignIn(user: Kid, profile: "p-kid");
		Assert.NotEqual("fre", _client.KeptProfileSettings(copyIsFresh: false)!.Values.AudioLanguage);
		await release();

		Assert.True(await first && await second);
		Assert.Equal(new SiloProfileValues("fre", "spa"), OtherWindow().Read(main)!.ThisPc);
		Assert.Equal(SiloProfileValues.None, OtherWindow().Read(_client.SessionKey)!.ThisPc);
	}

	[Fact]
	public async Task APickOfASettingWhileItIsBeingSaved_IsNotDroppedByTheSave()
	{
		await SignIn();
		Assert.True(await Keep(new SiloProfileValues("eng")));
		_silo.OnWrite = () =>
		{
			_silo.OnWrite = null;
			Assert.True(Keep(new SiloProfileValues("fre")).GetAwaiter().GetResult());
		};
		var saved = await _client.SaveProfileSettingsAsync(new SiloProfileValues("eng"));
		Assert.Equal(("fre", SiloSettingOrigin.ThisPc), (saved!.Now.Values.AudioLanguage, saved.Now.AudioLanguage));
	}

	// the 1.21 hunt's H1: on the real QA Silo a value set for one device beats the profile's
	[Theory]
	[InlineData(true, 200)]
	[InlineData(false, 200)]
	[InlineData(true, 502)]
	public async Task ASaveTheDevicesOwnValueBeats_IsSaid_AndThisPcsChoiceStays(bool readBefore, int after)
	{
		_silo.Device["playback.subtitle_mode"] = "\"off\"";
		await SignIn();
		if (readBefore)
		{
			Assert.Equal(SiloSettingOrigin.SiloDevice, (await _client.ReadProfileSettingsAsync())!.SubtitleMode);
		}

		var always = new SiloProfileValues(SubtitleMode: UserConfiguration_SubtitleMode.Always);
		Assert.True(await Keep(always with { NextEpisode = false }));
		_silo.ReadStatus = after;
		var saved = await _client.SaveProfileSettingsAsync(always with { NextEpisode = false });

		Assert.False(saved!.All);
		Assert.Equal((always, SiloProfileValues.None), (saved.Overruled, saved.Refused));
		Assert.Equal((UserConfiguration_SubtitleMode.Always, SiloSettingOrigin.ThisPc), (saved.Now.Values.SubtitleMode, saved.Now.SubtitleMode));
		Assert.Equal(false, saved.Now.Values.NextEpisode);
		Assert.NotEqual(SiloSettingOrigin.ThisPc, saved.Now.NextEpisode); // the other one is the profile's now
		Assert.Equal("Saved to your Silo profile, but Silo uses another value on this device for: subtitles. Your choice stays on this PC.",
			ViewModels.SettingsViewModel.SavedWords(saved));

		_silo.ReadStatus = 200;
		_silo.Device.Clear(); // taken away on Silo: the save after it is whole
		Assert.True((await _client.SaveProfileSettingsAsync(always))!.All);
		Assert.Equal(SiloSettingOrigin.Silo, (await _client.ReadProfileSettingsAsync())!.SubtitleMode);
	}

	// H2
	[Fact]
	public async Task WithNothingSetOnTheProfile_EachValueIsSilosDefault_NotTheProfiles()
	{
		_silo.Own[("p-main", "playback.audio_language")] = "\"ja\"";
		await SignIn();
		foreach (var now in new[] { await _client.ReadProfileSettingsAsync(), _client.KeptProfileSettings(copyIsFresh: true) })
		{
			Assert.Equal((SiloSettingOrigin.Silo, SiloSettingOrigin.SiloDefault, SiloSettingOrigin.SiloDefault, SiloSettingOrigin.SiloDefault),
				(now!.AudioLanguage, now.SubtitleLanguage, now.SubtitleMode, now.NextEpisode));
		}

		Assert.Equal("Silo's default.", ViewModels.SettingsViewModel.SourceWords(SiloSettingOrigin.SiloDefault));
	}

	// H3
	[Fact]
	public async Task DefaultSaved_StaysDefault_AndSmartSavedLater_IsSmart()
	{
		await SignIn();
		foreach (var mode in new[] { UserConfiguration_SubtitleMode.Default, UserConfiguration_SubtitleMode.Smart, UserConfiguration_SubtitleMode.Default })
		{
			Assert.True(await Keep(new SiloProfileValues(SubtitleMode: mode)));
			var saved = await _client.SaveProfileSettingsAsync(new SiloProfileValues(SubtitleMode: mode));
			Assert.True(saved!.All);
			Assert.Equal((mode, SiloSettingOrigin.Silo), (saved.Now.Values.SubtitleMode, saved.Now.SubtitleMode));
		}

		var restarted = NewClient();
		await SignIn(restarted);
		Assert.Equal(UserConfiguration_SubtitleMode.Default, (await restarted.ReadProfileSettingsAsync())!.Values.SubtitleMode);
		_silo.Own[("p-main", "playback.subtitle_mode")] = "\"always\""; // changed in another app
		Assert.Equal(UserConfiguration_SubtitleMode.Always, (await restarted.ReadProfileSettingsAsync())!.Values.SubtitleMode);
	}

	[Fact]
	public async Task ASettingSiloRefuses_IsSaid_AndThisPcsChoiceOfItStays()
	{
		await SignIn();
		Assert.True(await Keep(new SiloProfileValues(SubtitleMode: UserConfiguration_SubtitleMode.Always, NextEpisode: true)));
		_silo.Refuse.Add("playback.show_forced_subtitles"); // half of the mode

		var saved = await _client.SaveProfileSettingsAsync(new SiloProfileValues("not a language", null, UserConfiguration_SubtitleMode.None, false));
		Assert.False(saved!.All);
		Assert.Equal(new SiloProfileValues(NextEpisode: false), saved.Taken);
		Assert.Equal(new SiloProfileValues("not a language", null, UserConfiguration_SubtitleMode.None), saved.Refused);
		Assert.Equal((UserConfiguration_SubtitleMode.Always, SiloSettingOrigin.ThisPc), (saved.Now.Values.SubtitleMode, saved.Now.SubtitleMode));
		Assert.Equal((false, SiloSettingOrigin.Silo), (saved.Now.Values.NextEpisode, saved.Now.NextEpisode));
		Assert.DoesNotContain(_silo.Writes, x => x.Key == "playback.audio_language");
	}

	[Fact]
	public async Task ASaveWhoseReadAfterFails_KeepsWhatWasTaken_AndNoLongerWhatWasTakenAway()
	{
		_silo.Own[("p-main", "playback.audio_language")] = "\"ja\"";
		await SignIn();
		await _client.ReadProfileSettingsAsync();
		_silo.ReadStatus = 502;

		var saved = await _client.SaveProfileSettingsAsync(new SiloProfileValues("", "spa"));
		Assert.True(saved!.All);
		Assert.Equal(("", "spa"), (saved.Now.Values.AudioLanguage, saved.Now.Values.SubtitleLanguage));
		Assert.Equal((SiloSettingOrigin.Default, SiloSettingOrigin.SavedCopy), (saved.Now.AudioLanguage, saved.Now.SubtitleLanguage));
	}

	[Fact]
	public async Task ASaveStoppedPartway_LeavesThisPcSayingWhatSiloTook()
	{
		await SignIn();
		await _client.ReadProfileSettingsAsync();
		Assert.True(await Keep(new SiloProfileValues("eng", "eng")));
		using var stop = new CancellationTokenSource();
		_silo.OnWrite = () =>
		{
			if (_silo.Writes.Count == 2)
			{
				stop.Cancel(); // the page closes as the second write goes out
				stop.Token.ThrowIfCancellationRequested();
			}
		};

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.SaveProfileSettingsAsync(new SiloProfileValues("jpn", "spa"), stop.Token));
		_silo.ReadStatus = 502;
		var now = await _client.ReadProfileSettingsAsync();
		Assert.Equal(("jpn", SiloSettingOrigin.SavedCopy), (now!.Values.AudioLanguage, now.AudioLanguage)); // taken: "eng" no longer wins
		Assert.Equal(("eng", SiloSettingOrigin.ThisPc), (now.Values.SubtitleLanguage, now.SubtitleLanguage));
	}

	[Fact]
	public async Task ALongPauseSiloAskedFor_FailsTheSaveAtOnce_WithNothingMoreSent()
	{
		await SignIn();
		_silo.BusyFor = TimeSpan.FromMinutes(10);
		var saved = await _client.SaveProfileSettingsAsync(new SiloProfileValues("jpn", "spa")).WaitAsync(TimeSpan.FromSeconds(20));
		Assert.Equal((SiloProfileValues.None, new SiloProfileValues("jpn", "spa")), (saved!.Taken, saved.Refused));
		Assert.Single(_silo.Writes);
	}

	[Fact]
	public async Task AProfileSwitchedMidSave_NeverGetsTheOtherProfilesSettings()
	{
		await SignIn();
		var main = _client.SessionKey;
		_silo.OnWrite = () =>
		{
			_silo.OnWrite = null;
			SignIn(user: Kid, profile: "p-kid").GetAwaiter().GetResult();
		};

		Assert.Null(await _client.SaveProfileSettingsAsync(new SiloProfileValues("jpn", "spa")));
		Assert.NotEqual(main, _client.SessionKey);
		Assert.Equal("p-main", Assert.Single(_silo.Writes).Profile); // the rest isn't sent: the sign-in it was for is over
		Assert.False(File.Exists(FileOf(".profile.json"))); // nothing kept for the new one
		Assert.Equal(new SiloProfileValues("", "", UserConfiguration_SubtitleMode.Smart, true), (await _client.ReadProfileSettingsAsync())!.Values);
	}

	// ---- 1.21: the players follow

	[Fact]
	public async Task ASignIn_PutsWhatThisPcKeepsInForce_ThenSilosOwnAnswer_WithSettingsNeverOpened()
	{
		await SignIn();
		await _client.ReadProfileSettingsAsync();
		Assert.True(await Keep(new SiloProfileValues(NextEpisode: false)));
		Assert.False(SessionInfo.CurrentUser.Configuration!.EnableNextEpisodeAutoPlay); // at once, with no restart

		_silo.Own[("p-main", "playback.audio_language")] = "\"ja\""; // changed in another Silo app
		var restarted = NewClient();
		restarted.ProfileSettingsAfter = TimeSpan.FromMilliseconds(200);
		SessionInfo.CurrentUser = null!;
		await SignIn(restarted);
		Assert.Equal((false, ""), (SessionInfo.CurrentUser!.Configuration!.EnableNextEpisodeAutoPlay, SessionInfo.CurrentUser.Configuration.AudioLanguagePreference));
		var waited = System.Diagnostics.Stopwatch.StartNew();
		while (SessionInfo.CurrentUser.Configuration.AudioLanguagePreference != "jpn")
		{
			Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "Silo's answer never came into force");
			await Task.Delay(20);
		}

		Assert.False(SessionInfo.CurrentUser.Configuration.EnableNextEpisodeAutoPlay); // this PC's still wins
		Assert.Empty(_silo.Writes);
	}

	// ---- 1.21: the connection-speed check on Silo

	private sealed class Pictures : HttpMessageHandler
	{
		public System.Collections.Concurrent.ConcurrentQueue<HttpRequestMessage> Asked { get; } = new();

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Asked.Enqueue(request);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[50_000]) });
		}
	}

	private async Task<(long Bytes, Pictures Asked)> ReadForSpeed()
	{
		var pictures = new Pictures();
		_client.SpeedHttpForTests = new HttpClient(pictures);
		long came = 0;
		await _client.PrepareForSpeedAsync(CancellationToken.None);
		await _client.ReadForSpeedAsync(1_000_000, n => Interlocked.Add(ref came, n), CancellationToken.None);
		return (came, pictures);
	}

	[Fact]
	public async Task TheSpeedCheck_ReadsPicturesAgain_FromSilosOwnAddressOnly_WithNoToken()
	{
		await SignIn();
		for (var i = 0; i < 12; i++)
		{
			_client.Artwork!.Note(Guid.NewGuid(), "Primary", $"/api/v2/artwork/p{i}/w500.a.png?exp=1&sig=s");
			_client.Artwork.Note(Guid.NewGuid(), "Primary", $"https://image.tmdb.org/t/p/w500/x{i}.jpg");
		}

		var (bytes, pictures) = await ReadForSpeed();
		Assert.True(bytes >= 1_000_000, $"{bytes} bytes");
		Assert.All(pictures.Asked, x => Assert.Equal(("silo.test", null, false), (x.RequestUri!.Host, x.Headers.Authorization, x.Headers.Contains("X-Profile-Id"))));
		Assert.Equal(12, pictures.Asked.Select(x => x.RequestUri).Distinct().Count());
	}

	[Fact]
	public async Task ASiloWithTmdbsPictures_IsMeasuredByATitlesSeekBarPreviews()
	{
		await SignIn();
		_client.Artwork!.Note(SiloPlaybackFake.Item, "Primary", "https://image.tmdb.org/t/p/w500/x.jpg");
		_client.UsePlayback(new SiloPlays(new SiloPlayback(new SiloApiTransport(new SiloApi(new HttpClient(new SiloPlaybackFake()), Silo), "TOKEN-R", SiloPlaybackFake.Profile)), "1.21.0"));

		var (bytes, pictures) = await ReadForSpeed();
		Assert.True(bytes >= 1_000_000, $"{bytes} bytes");
		Assert.All(pictures.Asked, x => Assert.StartsWith("/api/v2/artwork/trickplay/", x.RequestUri!.AbsolutePath, StringComparison.Ordinal));
	}

	[Fact]
	public async Task ASiloWithNothingOfItsOwnToRead_IsntMeasured()
	{
		await SignIn();
		_client.Artwork!.Note(Guid.NewGuid(), "Primary", "https://image.tmdb.org/t/p/w500/x.jpg");
		await Assert.ThrowsAsync<HttpRequestException>(ReadForSpeed);
	}
}
