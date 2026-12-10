using System.Text.Json.Nodes;
using System.Xml.Linq;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 habits (the owner, 2026-12-06: "let's work on making ease of use features toggleable, such as double click to full
/// screen"): Settings &gt; Playback's "In the player" switches. Each is on by default, as every version before; each one off changes
/// only its own habit, and the keys and buttons that do the same thing keep working. Kept on this PC, across a restart.
/// </summary>
public sealed class PlayerHabitsTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));
	private DateTimeOffset _now = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);
	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly List<bool> _fullScreen = [];
	private readonly List<string> _log = [];
	private readonly MpvControlsViewModel _vm;

	public PlayerHabitsTests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => _now)
		{
			SetFullScreen = _fullScreen.Add,
			PlayPauseLog = _log.Add,
		};
	}

	public void Dispose()
	{
		if (Directory.Exists(_root))
		{
			Directory.Delete(_root, true);
		}
	}

	private Settings.Settings NewSettings() => new(new LocalSettingsService(new KnownFolders(_root)));

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private void Playing(bool paused = false) => _vm.OnState(new BridgeState
	{
		State = paused ? Bridge.States.Paused : Bridge.States.Playing,
		Volume = 80,
		DurationTicks = Ticks(600),
	});

	private void Wait(double seconds)
	{
		_now += TimeSpan.FromSeconds(seconds);
		_vm.Tick();
	}

	private ulong _input = 5_000_000; // the pointer's own clock, in microseconds
	private long _app = 7_000_000; // the app's clock as each press is handled, in microseconds

	/// <summary>A pointer press at (x, y), <paramref name="afterMs"/> after the one before on both clocks, in Windows' default 4 by 4 rectangle.</summary>
	private void Press(double x, double y, int afterMs)
	{
		_input += (ulong)afterMs * 1000;
		_app += afterMs * 1000L;
		_vm.PointerPressed(x, y, _input, _app, 4, 4);
	}

	private List<string> PlayCommands() => [.. _sent.Select(x => x.Command).Where(x => x is Bridge.Commands.TogglePause or Bridge.Commands.Pause or Bridge.Commands.Unpause)];

	// ---- kept on this PC ---------------------------------------------------------------------------------------------------

	[Fact]
	public void EveryHabit_IsOnByDefault_WithTheBarsWaitingThreeSeconds()
	{
		var habits = NewSettings().PlayerHabits;

		Assert.Equal(PlayerHabits.Default, habits);
		Assert.True(habits.DoubleClickFullScreen);
		Assert.True(habits.ClickPauses);
		Assert.True(habits.HideControls);
		Assert.True(habits.HideCursor);
		Assert.Equal(3, habits.HideControlsAfterSeconds);
		Assert.Equal(MpvControlsViewModel.HideAfter, habits.HideAfter);
		// the controls before Settings reach them: as every version before 1.13
		var fresh = new MpvControlsViewModel((_, _) => Task.CompletedTask);
		Assert.True(fresh.DoubleClickFullScreen && fresh.ClickPauses && fresh.AutoHide && fresh.HideCursorWithControls && fresh.WheelChangesVolume);
		Assert.Equal(MpvControlsViewModel.HideAfter, fresh.HideDelay);
	}

	[Fact]
	public void EachHabit_IsKeptOnItsOwn_AcrossARestart()
	{
		var off = new PlayerHabits { DoubleClickFullScreen = false, ClickPauses = false, HideControls = false, HideControlsAfterSeconds = 10, HideCursor = false };
		NewSettings().PlayerHabits = off;
		Assert.Equal(off, NewSettings().PlayerHabits);

		// one at a time: each switch on again leaves the others as they were
		var settings = NewSettings();
		settings.PlayerHabits = settings.PlayerHabits with { ClickPauses = true };
		var reread = NewSettings().PlayerHabits;
		Assert.True(reread.ClickPauses);
		Assert.False(reread.DoubleClickFullScreen);
		Assert.False(reread.HideControls);
		Assert.False(reread.HideCursor);
		Assert.Equal(10, reread.HideControlsAfterSeconds);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(-4)]
	[InlineData(4)]
	[InlineData(3600)]
	public void AWaitSettingsDoesNotOffer_ReadsAsThreeSeconds(int seconds)
	{
		new LocalSettingsService(new KnownFolders(_root)).SaveSetting(PlayerHabits.HideControlsAfterSecondsKey.Name, seconds);

		Assert.Equal(3, NewSettings().PlayerHabits.HideControlsAfterSeconds);
		Assert.Equal(3, new PlayerHabits { HideControlsAfterSeconds = seconds }.HideControlsAfterSeconds);
	}

	[Fact]
	public void TheSettingsGroup_ChangesWhatIsKept_AndSaysSo()
	{
		var settings = NewSettings();
		var group = new PlayerHabitsSettings(settings);
		var said = new List<string?>();
		group.PropertyChanged += (_, e) => said.Add(e.PropertyName);

		Assert.True(group.DoubleClickFullScreen && group.ClickPauses && group.WheelChangesVolume && group.HideControls && group.HideCursor);
		Assert.Equal("3 seconds", group.SelectedHideAfter.Name);
		Assert.Equal(["2 seconds", "3 seconds", "5 seconds", "10 seconds"], PlayerHabitsSettings.HideAfterChoices.Select(c => c.Name));

		group.DoubleClickFullScreen = false;
		group.ClickPauses = false;
		group.WheelChangesVolume = false;
		group.HideControls = false;
		group.SelectedHideAfter = PlayerHabitsSettings.HideAfterChoices.Single(c => c.Seconds == 5);
		group.HideCursor = false;

		Assert.Equal(new PlayerHabits { DoubleClickFullScreen = false, ClickPauses = false, HideControls = false, HideControlsAfterSeconds = 5, HideCursor = false }, NewSettings().PlayerHabits);
		Assert.False(NewSettings().MouseWheelVolume);
		Assert.Equal(
			[nameof(group.DoubleClickFullScreen), nameof(group.ClickPauses), nameof(group.WheelChangesVolume), nameof(group.HideControls), nameof(group.SelectedHideAfter), nameof(group.HideCursor)],
			said);

		// the same value again: nothing written, nothing said
		group.HideCursor = false;
		group.SelectedHideAfter = null!;
		Assert.Equal(6, said.Count);
	}

	[Fact]
	public void TheSettingsGroup_OverASettingsDoubleThatKnowsNothingOfThem_ShowsEveryHabitOn()
	{
		var settings = new Mock<ISettings>();
		var group = new PlayerHabitsSettings(settings.Object);

		Assert.True(group.DoubleClickFullScreen && group.ClickPauses && group.HideControls && group.HideCursor);
		Assert.Equal(3, group.SelectedHideAfter.Seconds);
	}

	// ---- a click and a double click on the video --------------------------------------------------------------------------

	[Fact]
	public void ClickToPauseOff_AClickOnTheVideoOnlyShowsTheControls()
	{
		_vm.ClickPauses = false;
		Playing();
		_vm.HideControls();

		_ = _vm.VideoClicked();

		Assert.Empty(PlayCommands());
		Assert.False(_vm.IsPaused);
		Assert.True(_vm.ControlsVisible);
		Assert.False(_vm.CursorHidden);
		Assert.Contains(_log, l => l.Contains("no play or pause", StringComparison.Ordinal) && l.Contains("Click the video to pause or play", StringComparison.Ordinal));

		// paused, it doesn't play either
		Playing(paused: true);
		_ = _vm.VideoClicked();
		Assert.Empty(PlayCommands());
		Assert.True(_vm.IsPaused);
	}

	[Fact]
	public void ClickToPauseOff_TheKeysAndThePlayButtonStillPauseAndPlay()
	{
		_vm.ClickPauses = false;
		Playing();

		Assert.True(_vm.HandleKey(MpvControlsViewModel.Keys.Space));
		Assert.True(_vm.IsPaused);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Assert.False(_vm.IsPaused);
		Assert.Equal([Bridge.Commands.TogglePause, Bridge.Commands.TogglePause], PlayCommands());
	}

	[Fact]
	public void ClickToPauseOff_ADoubleClickStillGoesFullScreen_WithNothingToPutBack()
	{
		_vm.ClickPauses = false;
		Playing();

		_ = _vm.VideoClicked();
		_now += TimeSpan.FromMilliseconds(200);
		_vm.VideoDoubleClicked();

		Assert.Equal([true], _fullScreen);
		Assert.Empty(PlayCommands());
		Assert.False(_vm.IsPaused);
	}

	[Fact]
	public void ClickToPauseOff_ADoubleClickWhoseSecondClickLandsOnPlayPause_PlaysOrPausesNothing()
	{
		// the review of wip/113-habits (Minor 1): the bars hidden, a double click low in the middle; the first click is the
		// video's (it only shows the bars), the second lands on Play/Pause, come under the pointer. Before the fix it paused
		_vm.ClickPauses = false;
		_vm.DoubleClickTime = TimeSpan.FromMilliseconds(500);
		Playing();
		_vm.HideControls();

		Press(800, 1340, 0);
		_ = _vm.VideoClicked();
		Press(800, 1340, 150);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Empty(PlayCommands());
		Assert.False(_vm.IsPaused);
		Assert.True(_vm.ControlsVisible);
		Assert.Contains(_log, l => l.StartsWith("the second click of a double click on Play/Pause", StringComparison.Ordinal));

		// a click on Play/Pause of its own, later, still pauses; and a double click on it pauses once, as since 1.12.4
		Press(800, 1340, 1200);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Assert.Equal([Bridge.Commands.TogglePause], PlayCommands());
		Assert.True(_vm.IsPaused);
		Press(800, 1340, 1200);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Press(800, 1340, 150);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Assert.Equal([Bridge.Commands.TogglePause, Bridge.Commands.TogglePause], PlayCommands());
		Assert.False(_vm.IsPaused);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void DoubleClickOff_ADoubleClickIsOneClick_OnePlayOrPause_NoFullScreen(bool pausedBefore)
	{
		_vm.DoubleClickFullScreen = false;
		Playing(paused: pausedBefore);

		_ = _vm.VideoClicked();
		_now += TimeSpan.FromMilliseconds(200);
		_vm.VideoDoubleClicked();

		Assert.Empty(_fullScreen);
		// the first click's play or pause stands: no second toggle, and nothing put back
		Assert.Equal([Bridge.Commands.TogglePause], PlayCommands());
		Assert.Equal(!pausedBefore, _vm.IsPaused);
		Assert.True(_vm.ControlsVisible);
		Assert.Contains(_log, l => l.Contains("no full screen", StringComparison.Ordinal) && l.Contains("Double-click the video for full screen", StringComparison.Ordinal));
	}

	[Fact]
	public void DoubleClickOff_AClickLaterIsAClickOfItsOwn_AndFAndTheButtonStillGoFullScreen()
	{
		_vm.DoubleClickFullScreen = false;
		Playing();

		_ = _vm.VideoClicked();
		_now += TimeSpan.FromMilliseconds(200);
		_vm.VideoDoubleClicked();
		_now += TimeSpan.FromSeconds(2);
		_ = _vm.VideoClicked();
		Assert.Equal([Bridge.Commands.TogglePause, Bridge.Commands.TogglePause], PlayCommands());
		Assert.False(_vm.IsPaused);

		Assert.True(_vm.HandleKey(MpvControlsViewModel.Keys.F));
		_vm.ToggleFullScreen();
		Assert.Equal([true, true], _fullScreen);
	}

	[Fact]
	public void BothOff_ADoubleClickDoesNothingButShowTheControls()
	{
		_vm.DoubleClickFullScreen = false;
		_vm.ClickPauses = false;
		Playing();
		_vm.HideControls();

		_ = _vm.VideoClicked();
		_now += TimeSpan.FromMilliseconds(200);
		_vm.VideoDoubleClicked();

		Assert.Empty(_fullScreen);
		Assert.Empty(PlayCommands());
		Assert.True(_vm.ControlsVisible);
	}

	// ---- the bars and the pointer -----------------------------------------------------------------------------------------

	[Fact]
	public void HideControlsOff_TheBarsStayWhilePlaying_AndBCanStillHideThem()
	{
		_vm.AutoHide = false;
		Playing();
		_vm.NotifyActivity();

		for (var i = 0; i < 12; i++)
		{
			Wait(5);
			Assert.True(_vm.ControlsVisible, $"{(i + 1) * 5} s without input");
			Assert.False(_vm.CursorHidden);
		}

		// the gamepad's B with the keyboard on them (VideoPlayerPage.OnGamepadB), the way out of bars that stay
		_vm.HideControls();
		Assert.False(_vm.ControlsVisible);
		Assert.True(_vm.CursorHidden, "the pointer goes with them, as its own switch says");
		Wait(30);
		Assert.False(_vm.ControlsVisible);
		_vm.NotifyActivity();
		Assert.True(_vm.ControlsVisible);
		Wait(30);
		Assert.True(_vm.ControlsVisible, "and they stay again");
	}

	[Theory]
	[InlineData(2)]
	[InlineData(5)]
	[InlineData(10)]
	public void TheBarsWaitTheTimeSettingsGives(int seconds)
	{
		_vm.HideDelay = TimeSpan.FromSeconds(seconds);
		Playing();
		_vm.NotifyActivity();

		Wait(seconds - 0.1);
		Assert.True(_vm.ControlsVisible);
		Wait(0.2);
		Assert.False(_vm.ControlsVisible);
		Assert.True(_vm.CursorHidden);
	}

	[Fact]
	public void TheWait_StaysBetweenOneAndSixtySeconds()
	{
		_vm.HideDelay = TimeSpan.Zero;
		Assert.Equal(TimeSpan.FromSeconds(1), _vm.HideDelay);
		_vm.HideDelay = TimeSpan.FromHours(1);
		Assert.Equal(TimeSpan.FromSeconds(60), _vm.HideDelay);
	}

	[Fact]
	public void HideCursorOff_ThePointerStaysWhenTheBarsGo_ByThemselvesOrByB()
	{
		_vm.HideCursorWithControls = false;
		Playing();
		_vm.NotifyActivity();

		Wait(3.1);
		Assert.False(_vm.ControlsVisible, "the bars still hide by themselves");
		Assert.False(_vm.CursorHidden);

		_vm.NotifyActivity();
		_vm.HideControls();
		Assert.False(_vm.ControlsVisible);
		Assert.False(_vm.CursorHidden);
	}

	[Fact]
	public void HideCursorTurnedOff_WithThePointerHidden_ShowsItAtOnce()
	{
		Playing();
		_vm.HideControls();
		Assert.True(_vm.CursorHidden);

		_vm.HideCursorWithControls = false;

		Assert.False(_vm.CursorHidden);
	}

	[Fact]
	public void TheWheelOff_ChangesNoVolume_AndTheArrowsStillDo()
	{
		_vm.WheelChangesVolume = false;
		Playing();

		_ = _vm.Wheel(120);
		_ = _vm.Wheel(-240);
		Assert.Equal(80, _vm.Volume);
		Assert.DoesNotContain(_sent, x => x.Command == Bridge.Commands.SetVolume);

		Assert.True(_vm.HandleKey(MpvControlsViewModel.Keys.Up));
		Assert.Equal(85, _vm.Volume);
	}

	// ---- Settings, as the page shows it -------------------------------------------------------------------------------------

	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
	private static readonly XNamespace Toolkit = "using:CommunityToolkit.WinUI.Controls";

	private static XDocument Load(string relative) => XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, relative));

	[Fact]
	public void SettingsPlayback_EndsWithTheGroup_AndTheWheelSwitchIsOnlyInIt()
	{
		var page = Load("FluentFin/Views/SettingsPage.xaml");
		var playback = page.Descendants(Presentation + "StackPanel").Single(p => p.Elements(Presentation + "TextBlock").Any(t => (string?)t.Attribute("Text") == "Playback"));
		var last = playback.Elements().Last();
		Assert.Equal("PlayerHabitsSettingsPanel", last.Name.LocalName);
		Assert.DoesNotContain(page.Descendants(Presentation + "ToggleSwitch"), s => ((string?)s.Attribute("AutomationProperties.Name"))?.Contains("wheel", StringComparison.OrdinalIgnoreCase) == true);
	}

	[Fact]
	public void EverySwitchAndChoiceOfTheGroup_IsNamedAsItsCardSays_AndBoundTwoWay()
	{
		var panel = Load("FluentFin/Controls/PlayerHabitsSettingsPanel.xaml");
		var heading = panel.Descendants(Presentation + "TextBlock").First();
		Assert.Equal("Level3", (string?)heading.Attribute("AutomationProperties.HeadingLevel"));

		var inputs = panel.Descendants().Where(e => e.Name == Presentation + "ToggleSwitch" || e.Name == Presentation + "ComboBox").ToList();
		Assert.Equal(6, inputs.Count);
		foreach (var input in inputs)
		{
			var card = input.Ancestors().First(a => a.Name == Toolkit + "SettingsCard" || a.Name == Toolkit + "SettingsExpander");
			Assert.Equal((string?)card.Attribute("Header"), (string?)input.Attribute("AutomationProperties.Name"));
			Assert.NotNull(card.Attribute("Description"));
			var bound = (string?)input.Attribute(input.Name.LocalName == "ComboBox" ? "SelectedItem" : "IsOn");
			Assert.Contains("Mode=TwoWay", bound, StringComparison.Ordinal);
			Assert.NotNull(input.Attribute(Xaml + "Name"));
		}
	}

	[Fact]
	public void TheGroupsWords_AreSentenceCase_PlainAndNeverAboutTheServer()
	{
		string[] words =
		[
			PlayerHabitsSettings.GroupHeader, PlayerHabitsSettings.GroupNote,
			PlayerHabitsSettings.DoubleClickHeader, PlayerHabitsSettings.DoubleClickDescription,
			PlayerHabitsSettings.ClickHeader, PlayerHabitsSettings.ClickDescription,
			PlayerHabitsSettings.WheelHeader, PlayerHabitsSettings.WheelDescription,
			PlayerHabitsSettings.HideHeader, PlayerHabitsSettings.HideDescription,
			PlayerHabitsSettings.HideAfterHeader, PlayerHabitsSettings.HideAfterDescription,
			PlayerHabitsSettings.CursorHeader, PlayerHabitsSettings.CursorDescription,
		];
		foreach (var text in words)
		{
			Assert.DoesNotContain("your server", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("colour", text, StringComparison.OrdinalIgnoreCase);
		}

		foreach (var header in new[] { PlayerHabitsSettings.GroupHeader, PlayerHabitsSettings.DoubleClickHeader, PlayerHabitsSettings.ClickHeader, PlayerHabitsSettings.HideHeader, PlayerHabitsSettings.HideAfterHeader, PlayerHabitsSettings.CursorHeader })
		{
			// sentence case: a capital only at the start
			Assert.Equal(header[..1].ToUpperInvariant() + header[1..].ToLowerInvariant(), header);
		}
	}
}
