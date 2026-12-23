using System.Text.Json.Nodes;
using System.Xml.Linq;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (qol #2, the QOL pass of 2026-12-07; the feature review of the same night): the countdown to the next episode had
/// Keep watching and a pill that plays it now, but Esc only showed the bars and a gamepad's B left the player (no next episode, no
/// way to stay). Now Esc and B stop the countdown first, as Keep watching does, and the next press does what it did. The switch in
/// Settings is named as the player names it ("Next episode countdown", "Next episode in 8").
/// </summary>
public sealed class CountdownStopTests
{
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private const string NextItem = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee2";

	private DateTimeOffset _now = new(2026, 12, 9, 21, 0, 0, TimeSpan.Zero);
	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly MpvControlsViewModel _vm;

	public CountdownStopTests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => _now);
	}

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private void Wait(double seconds)
	{
		_now += TimeSpan.FromSeconds(seconds);
		_vm.Tick();
		_vm.OnPosition(new BridgePosition(_vm.PositionTicks, _vm.DurationTicks));
	}

	private void CountingDown()
	{
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""
			{"itemId": "{{Item}}", "name": "Pilot", "type": "Episode", "seriesName": "Spike Show", "seasonNumber": 1, "episodeNumber": 1, "runTimeTicks": {{Ticks(1320)}}}
			""")));
		_vm.OnState(new BridgeState
		{
			State = Bridge.States.Playing,
			ItemId = Item,
			DurationTicks = Ticks(1320),
			Queue = new BridgeQueue { ItemIds = [Item, NextItem], Index = 0 },
		});
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Next, JsonNode.Parse($$"""{"itemId": "{{Item}}", "nextItemId": "{{NextItem}}", "autoPlay": true}""")));
		_vm.OnPosition(new BridgePosition(Ticks(1229), Ticks(1320)));
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Segments, JsonNode.Parse($$"""
			{"itemId": "{{Item}}", "segments": [{"type": "Outro", "startTicks": {{Ticks(1230)}}, "endTicks": {{Ticks(1320)}}, "action": "ask", "source": "chapters"}], "current": null}
			""")));
		Wait(1);
		Assert.True(_vm.IsCountingDown);
		Assert.Equal("Next episode in 10", _vm.NextPromptText);
	}

	// ---- Esc's ladder ---------------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Esc_stops_the_countdown_first_in_a_window_and_full_screen(bool fullScreen) =>
		Assert.Equal(PlayerEscape.Action.StopCountdown, PlayerEscape.For(fullScreen, starting: false, countingDown: true));

	[Fact]
	public void Without_a_countdown_Esc_is_as_it_was()
	{
		Assert.Equal(PlayerEscape.Action.LeaveFullScreen, PlayerEscape.For(fullScreen: true, starting: false, countingDown: false));
		Assert.Equal(PlayerEscape.Action.ShowControls, PlayerEscape.For(fullScreen: false, starting: false, countingDown: false));
		// the loading screen's Cancel stays Esc's while nothing plays
		Assert.Equal(PlayerEscape.Action.CancelStart, PlayerEscape.For(fullScreen: false, starting: true, countingDown: true));
	}

	// ---- B's ladder -----------------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(true, false, false)]
	[InlineData(true, true, true)]
	[InlineData(false, true, true)]
	[InlineData(false, false, false)]
	// until 1.13 this one left the player: the bars up, the keyboard on the player, and no next episode ever started
	[InlineData(false, false, true)]
	public void B_stops_the_countdown_first_whatever_else(bool fullScreen, bool onControls, bool controlsShown) =>
		Assert.Equal(PlayerEscape.PadAction.StopCountdown, PlayerEscape.ForPad(fullScreen, onControls, controlsShown, countingDown: true));

	[Fact]
	public void Without_a_countdown_B_is_as_it_was() =>
		Assert.Equal(PlayerEscape.PadAction.LeavePlayer, PlayerEscape.ForPad(fullScreen: false, onControls: false, controlsShown: true, countingDown: false));

	// ---- what the stop does -----------------------------------------------------------------------------------------------------

	[Fact]
	public async Task The_stop_keeps_this_episode_and_the_prompt_without_the_count_and_holds_the_backends_autoplay_off()
	{
		CountingDown();
		_sent.Clear();

		await _vm.CancelNextCountdown();

		Assert.False(_vm.IsCountingDown);
		Assert.True(_vm.CountdownStopped);
		Assert.True(_vm.IsNextPromptVisible, "the prompt stays: a press still plays the next episode");
		Assert.Equal("Next episode", _vm.NextPromptText);
		var (command, args) = Assert.Single(_sent);
		Assert.Equal(Bridge.Commands.SetAutoPlay, command);
		Assert.False(args?["autoPlay"]?.GetValue<bool>() ?? true);

		// the count never comes back for this episode, and nothing starts the next one by itself
		Wait(12);
		Assert.False(_vm.IsCountingDown);
		Assert.DoesNotContain(Bridge.Commands.Next, _sent.Select(x => x.Command));
	}

	[Fact]
	public async Task A_second_stop_sends_nothing_more()
	{
		CountingDown();
		await _vm.CancelNextCountdown();
		_sent.Clear();
		await _vm.CancelNextCountdown();
		Assert.Empty(_sent);
	}

	// ---- the page wires Esc and B to it, after the Skip pill and the panels ---------------------------------------------------

	[Fact]
	public void The_page_asks_the_countdown_before_full_screen_and_the_bars()
	{
		var page = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Views", "VideoPlayerPage.xaml.cs"));
		var onEscape = page[page.IndexOf("private async void OnEscape", StringComparison.Ordinal)..page.IndexOf("private bool CountingDown()", StringComparison.Ordinal)];
		var hide = onEscape.IndexOf("HideSkipFromKeyboard()", StringComparison.Ordinal);
		var panels = onEscape.IndexOf("ClosePanels()", StringComparison.Ordinal);
		// (1.14.5, BH-1123-m2: the loading screen, under way or failed, is StartScreenUp)
		var ladder = onEscape.IndexOf("PlayerEscape.For(_mpvFullScreen || _miniOn, startScreen, !startScreen && CountingDown())", StringComparison.Ordinal);
		Assert.True(hide > 0 && panels > hide && ladder > panels, $"hide {hide}, panels {panels}, the ladder {ladder}");
		var stop = onEscape[onEscape.IndexOf("case PlayerEscape.Action.StopCountdown:", StringComparison.Ordinal)..onEscape.IndexOf("case PlayerEscape.Action.CancelStart:", StringComparison.Ordinal)];
		Assert.Contains("await MpvControlsView.StopCountdownFromKey(\"Esc\");", stop);

		var onB = page[page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)..page.IndexOf("private async void OnEscape", StringComparison.Ordinal)];
		Assert.Contains("PlayerEscape.ForPad(_mpvFullScreen || _miniOn, MpvControlsView.KeyboardOnControls, ViewModel.MpvControls?.ControlsVisible == true, !startScreen && CountingDown(), startScreen)", onB);
		var padStop = onB[onB.IndexOf("case PlayerEscape.PadAction.StopCountdown:", StringComparison.Ordinal)..onB.IndexOf("case PlayerEscape.PadAction.LeaveFullScreen:", StringComparison.Ordinal)];
		Assert.Contains("await MpvControlsView.StopCountdownFromKey(\"B\");", padStop);

		Assert.Contains("private bool CountingDown() => ViewModel.UsesFluentFinControls && ViewModel.MpvControls is { IsCountdownShown: true };", page);
		var controls = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerControls.xaml.cs"));
		Assert.Contains("await controls.CancelNextCountdown();", controls[controls.IndexOf("public async Task StopCountdownFromKey", StringComparison.Ordinal)..]);
	}

	// ---- the mini player (1.21): it hides the prompt, so the keys are not the countdown's there -------------------------------

	[Fact]
	public void In_the_mini_player_Esc_and_B_leave_it_and_the_countdown_runs_on()
	{
		CountingDown();
		_vm.IsMini = true;

		Assert.True(_vm.IsCountingDown);
		Assert.False(_vm.IsCountdownShown);
		Assert.Equal(PlayerEscape.Action.LeaveFullScreen, PlayerEscape.For(fullScreen: true, starting: false, _vm.IsCountdownShown));
		Assert.Equal(PlayerEscape.PadAction.LeaveFullScreen, PlayerEscape.ForPad(fullScreen: true, onControls: false, controlsShown: true, _vm.IsCountdownShown));

		// back in full the prompt shows, still counting: the next press is the countdown's again
		_vm.IsMini = false;
		Assert.True(_vm.IsCountdownShown);
		Assert.Equal(PlayerEscape.Action.StopCountdown, PlayerEscape.For(fullScreen: false, starting: false, _vm.IsCountdownShown));
	}

	// ---- one name ---------------------------------------------------------------------------------------------------------------

	[Fact]
	public void The_switch_in_Settings_has_the_name_the_player_shows()
	{
		XNamespace toolkit = "using:CommunityToolkit.WinUI.Controls";
		var settings = XDocument.Load(Path.Combine(RepoRoot, "FluentFin", "Views", "SettingsPage.xaml"));
		XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
		var card = Assert.Single(settings.Descendants(toolkit + "SettingsCard"), c => (string?)c.Attribute(xaml + "Name") == "AutoPlayCard");
		Assert.Equal("Next episode countdown", (string?)card.Attribute("Header"));
		XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
		Assert.Equal("Next episode countdown", (string?)card.Descendants(presentation + "ToggleSwitch").Single().Attribute(XName.Get("AutomationProperties.Name")));
		// the player's prompt: "Next episode in 8", then "Next episode"
		var vm = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin.Core", "Mpv", "MpvControlsViewModel.cs"));
		Assert.Contains("private const string NextEpisode = \"Next episode\";", vm);
		// Nixie 1.23.1: the count is added to the prompt's words ("Next episode" for an episode; "Up next" for a film in a queue)
		Assert.Contains("NextPromptWords => _isEpisode ? NextEpisode : \"Up next\";", vm);
		Assert.Contains("$\"{NextPromptWords} in {seconds}\"", vm);
		Assert.DoesNotContain(settings.Descendants(), e => e.Attributes().Any(a => a.Value.Contains("Play the next episode automatically", StringComparison.Ordinal)));
	}

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new InvalidOperationException("ui folder not found");
	}
}
