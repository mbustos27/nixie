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
/// Nixie 1.21 (Silo, your way): Settings &gt; Audio and subtitles on a Silo sign-in: each value with where it comes from, a pick kept on this
/// PC, "Use profile's" back to the profile's, and nothing sent to Silo but by Save to Silo profile.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SettingsSiloProfileTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));
	private readonly Mock<IMpvBackend> _backend = new();
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Guid _userId = Guid.NewGuid();
	private readonly Settings.Settings _settings;
	private readonly Profile _silo = new();

	static SettingsSiloProfileTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	// the engine's own rules (SiloProfileSettings.Resolve) over a profile held here; SiloProfileSettingsTests has the real client
	private sealed class Profile
	{
		public SiloProfileValues OnSilo { get; set; } = new("jpn", "eng", UserConfiguration_SubtitleMode.Smart, true);

		public SiloKeptSettings Kept { get; set; } = new(SiloProfileValues.None, null);

		public bool Away { get; set; }

		public bool DiskFull { get; set; }

		public SiloProfileValues Refuse { get; set; } = SiloProfileValues.None;

		public List<SiloProfileValues> Sent { get; } = [];

		public Task Answers { get; set; } = Task.CompletedTask;

		public async Task<SiloResolvedSettings?> Read()
		{
			await Answers;
			if (!Away)
			{
				Kept = Kept with { Copy = OnSilo };
			}

			return SiloProfileSettings.Resolve(InForce, Away ? null : OnSilo);
		}

		/// <summary>Another window holds the file: a write waits for it.</summary>
		public TaskCompletionSource? FileHeld { get; set; }

		public int Writing { get; private set; }

		public List<SiloProfileValues> Written { get; } = [];

		private readonly List<(SiloProfileValues Picked, SiloProfileValues Back)> _waiting = [];
		private Task<bool> _last = Task.FromResult(true);

		/// <summary>The client's: a change is in force at once and written in its order.</summary>
		public Task<bool> Keep(SiloProfileValues picked, SiloProfileValues back)
		{
			_waiting.Add((picked, back));
			return _last = Write(_last, (picked, back));
		}

		private async Task<bool> Write(Task before, (SiloProfileValues Picked, SiloProfileValues Back) change)
		{
			await before;
			Writing++;
			if (FileHeld is { } held)
			{
				await held.Task;
			}

			if (!DiskFull)
			{
				Kept = On(Kept, change);
				Written.Add(change.Picked);
			}

			_waiting.Remove(change);
			return !DiskFull;
		}

		private static SiloKeptSettings On(SiloKeptSettings kept, (SiloProfileValues Picked, SiloProfileValues Back) change) =>
			kept with { ThisPc = change.Picked.Over(kept.ThisPc.Without(change.Back)) };

		public SiloKeptSettings InForce => _waiting.Aggregate(Kept, On);

		/// <summary>Silo is slow to take a save.</summary>
		public Task Takes { get; set; } = Task.CompletedTask;

		public async Task<SiloSettingsSaved?> Save(SiloProfileValues change)
		{
			var began = InForce.ThisPc;
			Sent.Add(change);
			await Takes;
			var taken = change.Without(Refuse);
			OnSilo = taken.Over(OnSilo);
			Kept = new SiloKeptSettings(Kept.ThisPc.Without(taken.Where(Kept.ThisPc, began)), OnSilo);
			return new SiloSettingsSaved(taken, change.Without(taken), SiloProfileSettings.Resolve(InForce, OnSilo), true);
		}
	}

	public SettingsSiloProfileTests()
	{
		_settings = new Settings.Settings(new LocalSettingsService(new KnownFolders(_root)));
		_backend.SetupGet(x => x.StatusChanged).Returns(Observable.Never<MpvBackendStatus>());
		_client.Setup(x => x.GetCultures()).ReturnsAsync([Culture("Japanese", "jpn"), Culture("English", "eng"), Culture("French", "fre")]);
		var silo = _client.As<ISiloProfileSettings>();
		silo.Setup(x => x.ReadProfileSettingsAsync(It.IsAny<CancellationToken>())).Returns(_silo.Read);
		silo.SetupGet(x => x.ProfileKey).Returns("p-main");
		silo.Setup(x => x.KeepOnThisPcAsync("p-main", It.IsAny<SiloProfileValues>(), It.IsAny<SiloProfileValues>())).Returns<string, SiloProfileValues, SiloProfileValues>((_, picked, back) => _silo.Keep(picked, back));
		silo.Setup(x => x.KeptProfileSettings(It.IsAny<bool>())).Returns<bool>(fresh => SiloProfileSettings.Resolve(_silo.InForce, fresh ? _silo.Kept.Copy : null));
		silo.Setup(x => x.SaveProfileSettingsAsync(It.IsAny<SiloProfileValues>(), It.IsAny<CancellationToken>())).Returns<SiloProfileValues, CancellationToken>((v, _) => _silo.Save(v));
		SessionInfo.CurrentUser = new UserDto { Id = _userId, Configuration = new UserConfiguration() };
	}

	public void Dispose()
	{
		SessionInfo.CurrentUser = null!;
		TestFolder.Delete(_root);
	}

	private static CultureDto Culture(string name, string code)
	{
		var culture = new CultureDto { DisplayName = name };
		typeof(CultureDto).GetProperty(nameof(CultureDto.ThreeLetterISOLanguageName))!.SetValue(culture, code);
		return culture;
	}

	private SettingsViewModel Create() => new(_settings, _backend.Object, _client.Object, TestHomeCache.Unused()) { SaveDelay = TimeSpan.FromMilliseconds(20) };

	private async Task<SettingsViewModel> Open()
	{
		var vm = Create();
		await vm.OnNavigatedTo(null!);
		Assert.True(vm.PlaybackPreferences.IsLoaded);
		return vm;
	}

	private static async Task Until(Func<bool> condition)
	{
		var waited = System.Diagnostics.Stopwatch.StartNew();
		while (!condition())
		{
			Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "timed out");
			await Task.Delay(10);
		}
	}

	[Fact]
	public async Task EachSetting_SaysWhereItsValueComesFrom()
	{
		_silo.OnSilo = new SiloProfileValues("jpn", null, UserConfiguration_SubtitleMode.Smart, true);
		_silo.Kept = new SiloKeptSettings(new SiloProfileValues(NextEpisode: false), null);
		var vm = await Open();

		Assert.True(vm.ShowsSiloProfile);
		Assert.Equal(("jpn", "", UserConfiguration_SubtitleMode.Smart, false), (vm.AudioLanguage?.Code, vm.SubtitleLanguage?.Code, vm.SubtitleMode?.Mode, vm.AutoPlayNextEpisode));
		Assert.Equal(("From your Silo profile.", "Nixie's default.", "From your Silo profile.", "Only on this PC."),
			(vm.AudioLanguageSource, vm.SubtitleLanguageSource, vm.SubtitleModeSource, vm.NextEpisodeSource));
		Assert.Equal((false, false, false, true), (vm.AudioLanguageIsThisPc, vm.SubtitleLanguageIsThisPc, vm.SubtitleModeIsThisPc, vm.NextEpisodeIsThisPc));
		Assert.True(vm.SaveToSiloProfileCommand.CanExecute(null));
		Assert.StartsWith("1 setting here is only on this PC", vm.SiloProfileNote, StringComparison.Ordinal);
		Assert.Empty(_silo.Sent); // showing them sent nothing
	}

	[Fact]
	public async Task APick_StaysOnThisPc_AndUseProfiles_GoesBack()
	{
		var vm = await Open();
		Assert.False(vm.SaveToSiloProfileCommand.CanExecute(null));

		vm.AudioLanguage = vm.Languages.Single(x => x.Code == "fre");
		await Until(() => vm.AudioLanguageIsThisPc);
		Assert.Equal(new SiloProfileValues("fre"), _silo.Kept.ThisPc); // only what was picked
		Assert.Equal(("Only on this PC.", "From your Silo profile."), (vm.AudioLanguageSource, vm.SubtitleLanguageSource));
		_client.Verify(x => x.SaveUserConfiguration(It.IsAny<Guid>(), It.IsAny<UserConfiguration>()), Times.Never);

		await vm.UseSiloProfileCommand.ExecuteAsync("audio");
		Assert.Equal(("jpn", false, "From your Silo profile."), (vm.AudioLanguage?.Code, vm.AudioLanguageIsThisPc, vm.AudioLanguageSource));
		Assert.Equal(SiloProfileValues.None, _silo.Kept.ThisPc);
		await Task.Delay(80); // showing the profile's value again isn't a pick
		Assert.Equal(SiloProfileValues.None, _silo.Kept.ThisPc);
		Assert.Empty(_silo.Sent);
	}

	[Fact]
	public async Task SaveToSiloProfile_SendsThisPcsChoicesOnly_EvenOneJustMade()
	{
		var vm = await Open();
		vm.SaveDelay = TimeSpan.FromMinutes(5); // still waiting when the button is pressed
		vm.SubtitleMode = SettingsViewModel.SubtitleModes.Single(x => x.Mode == UserConfiguration_SubtitleMode.Always);
		_silo.Kept = _silo.Kept with { ThisPc = SiloProfileValues.None };
		await vm.SaveToSiloProfileCommand.ExecuteAsync(null);

		Assert.Equal([new SiloProfileValues(SubtitleMode: UserConfiguration_SubtitleMode.Always)], _silo.Sent);
		Assert.Equal((false, "From your Silo profile.", "Saved to your Silo profile. Your other Silo apps follow it."), (vm.SubtitleModeIsThisPc, vm.SubtitleModeSource, vm.SiloProfileNote));
		Assert.False(vm.SaveToSiloProfileCommand.CanExecute(null));
	}

	[Fact]
	public async Task WhatSiloDoesntTake_IsNamed_AndStaysOnThisPc()
	{
		_silo.Kept = new SiloKeptSettings(new SiloProfileValues("fre", NextEpisode: false), null);
		_silo.Refuse = new SiloProfileValues("fre");
		var vm = await Open();
		await vm.SaveToSiloProfileCommand.ExecuteAsync(null);

		Assert.Equal("Silo didn't save: preferred audio language. That stays on this PC. Try again.", vm.SiloProfileNote);
		Assert.Equal(("fre", true, false), (vm.AudioLanguage?.Code, vm.AudioLanguageIsThisPc, vm.NextEpisodeIsThisPc));
		Assert.True(vm.SaveToSiloProfileCommand.CanExecute(null));
	}

	[Fact]
	public async Task TheCopy_ShowsAtOnce_AndSilosAnswerReplacesIt_ButNotAPickMadeMeanwhile()
	{
		var answer = new TaskCompletionSource();
		_silo.Kept = new SiloKeptSettings(SiloProfileValues.None, new SiloProfileValues("eng", "eng", UserConfiguration_SubtitleMode.Smart, true));
		_silo.Answers = answer.Task;
		var vm = await Open();
		Assert.Equal(("eng", "From your Silo profile, as last read."), (vm.AudioLanguage?.Code, vm.AudioLanguageSource));

		vm.SubtitleLanguage = vm.Languages.Single(x => x.Code == "fre");
		answer.SetResult();
		await vm.SiloRead;
		Assert.Equal(("jpn", "From your Silo profile."), (vm.AudioLanguage?.Code, vm.AudioLanguageSource));
		Assert.Equal(("fre", "Only on this PC."), (vm.SubtitleLanguage?.Code, vm.SubtitleLanguageSource));
	}

	[Fact]
	public async Task QuickChanges_WhileTheFileIsHeld_AreWrittenInTheirOrder_AndTheLastOneStays()
	{
		var vm = await Open();
		var held = _silo.FileHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		vm.AudioLanguage = vm.Languages.Single(x => x.Code == "fre");
		await Until(() => _silo.Writing == 1); // the page goes on while the write waits
		vm.AudioLanguage = vm.Languages.Single(x => x.Code == "eng");
		vm.AutoPlayNextEpisode = false;
		await Task.Delay(100);
		Assert.Equal(1, _silo.Writing); // one at a time

		held.SetResult();
		await Until(() => _silo.Written.Count == 3);
		Assert.Equal([new SiloProfileValues("fre"), new SiloProfileValues("eng"), new SiloProfileValues(NextEpisode: false)], _silo.Written);
		Assert.Equal(new SiloProfileValues("eng", NextEpisode: false), _silo.Kept.ThisPc);
		Assert.Equal(("eng", false, "", true), (vm.AudioLanguage?.Code, vm.AutoPlayNextEpisode, vm.SaveError, vm.NextEpisodeIsThisPc));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task APickMadeDuringASlowUseProfilesOrSave_StaysPicked_AndIsKept(bool use)
	{
		_silo.Kept = new SiloKeptSettings(new SiloProfileValues("fre"), null);
		var vm = await Open();
		var slow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_silo.FileHeld = use ? slow : null;
		_silo.Takes = use ? Task.CompletedTask : slow.Task;
		var running = use ? vm.UseSiloProfileCommand.ExecuteAsync("audio") : vm.SaveToSiloProfileCommand.ExecuteAsync(null);
		vm.AutoPlayNextEpisode = false;
		vm.AudioLanguage = vm.Languages.Single(x => x.Code == "eng"); // the very setting that is on its way
		await Task.Delay(vm.SaveDelay * 10); // well past the wait for the changes to stop
		slow.SetResult();
		await running;

		Assert.Equal(("eng", false), (vm.AudioLanguage?.Code, vm.AutoPlayNextEpisode));
		await Until(() => _silo.Kept.ThisPc == new SiloProfileValues("eng", NextEpisode: false));
		Assert.Equal((true, true, ""), (vm.AudioLanguageIsThisPc, vm.NextEpisodeIsThisPc, vm.SaveError));
	}

	[Fact]
	public async Task APickJustMade_IsKept_WhenThePageIsLeftOrReopenedAtOnce()
	{
		var vm = await Open();
		vm.SaveDelay = TimeSpan.FromMinutes(5);
		var held = _silo.FileHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		vm.AudioLanguage = vm.Languages.Single(x => x.Code == "fre");
		await vm.OnNavigatedFrom();
		var again = await Open(); // the write still waits
		Assert.Equal(("fre", true), (again.AudioLanguage?.Code, again.AudioLanguageIsThisPc));
		held.SetResult();
		await Until(() => _silo.Kept.ThisPc == new SiloProfileValues("fre"));
	}

	[Fact]
	public async Task UseProfiles_ThatCantBeWritten_ShowsThisPcsChoiceAgain_AndSaysSo()
	{
		_silo.Kept = new SiloKeptSettings(new SiloProfileValues("fre"), null);
		var vm = await Open();
		_silo.DiskFull = true;
		await vm.UseSiloProfileCommand.ExecuteAsync("audio");
		Assert.Equal(("fre", true), (vm.AudioLanguage?.Code, vm.AudioLanguageIsThisPc));
		Assert.NotEqual("", vm.SaveError);
	}

	[Fact]
	public async Task SilosAnswer_DuringASaveUnderWay_DoesNotTakeThePickBack()
	{
		var answer = new TaskCompletionSource();
		_silo.Kept = new SiloKeptSettings(SiloProfileValues.None, new SiloProfileValues("eng", "eng", UserConfiguration_SubtitleMode.Smart, true));
		_silo.Answers = answer.Task;
		var vm = await Open();
		var held = _silo.FileHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		vm.SubtitleLanguage = vm.Languages.Single(x => x.Code == "fre");
		await Until(() => _silo.Writing == 1);
		answer.SetResult();
		await Task.Delay(50);
		held.SetResult();
		await vm.SiloRead;
		Assert.Equal(("jpn", "fre", true), (vm.AudioLanguage?.Code, vm.SubtitleLanguage?.Code, vm.SubtitleLanguageIsThisPc));
	}

	[Fact]
	public async Task WithSiloAway_TheDefaultsShow_AndTheCardSaysSo()
	{
		_silo.Away = true;
		var vm = await Open();
		Assert.StartsWith("Silo couldn't be read just now", vm.SiloProfileNote, StringComparison.Ordinal);
		Assert.Equal("Nixie's default.", vm.AudioLanguageSource);
	}

	[Fact]
	public async Task APickThatCantBeKept_IsSaid()
	{
		var vm = await Open();
		_silo.DiskFull = true;
		vm.AutoPlayNextEpisode = false;
		await Until(() => vm.SaveError.Length > 0);
		Assert.False(vm.NextEpisodeIsThisPc);
	}

	[Fact]
	public async Task OnAJellyfinServer_NothingOfThisShows()
	{
		var jellyfin = new Mock<IJellyfinClient>();
		jellyfin.Setup(x => x.GetCurrentUser()).ReturnsAsync(new UserDto { Id = _userId, Configuration = new UserConfiguration { AudioLanguagePreference = "jpn" } });
		jellyfin.Setup(x => x.GetCultures()).ReturnsAsync([Culture("Japanese", "jpn")]);
		var vm = new SettingsViewModel(_settings, _backend.Object, jellyfin.Object, TestHomeCache.Unused());
		await vm.OnNavigatedTo(null!);
		Assert.True(vm.PlaybackPreferences.IsLoaded);
		Assert.Equal((false, "", "", false), (vm.ShowsSiloProfile, vm.AudioLanguageSource, vm.SiloProfileNote, vm.SaveToSiloProfileCommand.CanExecute(null)));
	}
}
