using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Core.Mpv;
using FluentFin.Core.Shortcuts;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (subtitle timing): one name wherever a person reads it, the value in words, a 1 s step beside the 0.1 s one, one
/// "Reset timing" in every theme, and entries named for what they do. The view model's rules for Sync are SubtitleToolsPanelTests'.
/// </summary>
public sealed partial class SubtitleTiming122Tests
{
	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	private DateTimeOffset _now = new(2026, 12, 22, 1, 0, 0, TimeSpan.Zero);
	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly MpvControlsViewModel _vm;

	public SubtitleTiming122Tests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => _now);
	}

	private double[] Seconds() => [.. _sent.Where(x => x.Command == Bridge.Commands.SetSubtitleDelay).Select(x => (double)x.Args!["seconds"]!)];

	private static string Root()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			if (File.Exists(Path.Combine(dir.FullName, "ui", "FluentFin", "Controls", "MpvPlayerControls.xaml")))
			{
				return dir.FullName;
			}
		}

		throw new DirectoryNotFoundException("the repository's root");
	}

	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

	private static XDocument Markup(params string[] parts) => XDocument.Load(Path.Combine([Root(), "ui", "FluentFin", .. parts]));

	private static XElement Named(XDocument doc, string name) => doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == name);

	private static string? Said(XElement element, string attribute) => (string?)element.Attribute(attribute);

	// -- 1: one name, and the value in words ---------------------------------------------------------------------------------

	[Theory]
	[InlineData(0.0, "Original", "Subtitle timing: Original", "Subtitles: original timing")]
	[InlineData(double.NaN, "Original", "Subtitle timing: Original", "Subtitles: original timing")]
	[InlineData(0.04, "Original", "Subtitle timing: Original", "Subtitles: original timing")]
	[InlineData(0.1, "0.1 s later", "Subtitle timing: 0.1 s later", "Subtitles 0.1 s later")]
	[InlineData(-0.5, "0.5 s earlier", "Subtitle timing: 0.5 s earlier", "Subtitles 0.5 s earlier")]
	[InlineData(1.5, "1.5 s later", "Subtitle timing: 1.5 s later", "Subtitles 1.5 s later")]
	[InlineData(-12, "12.0 s earlier", "Subtitle timing: 12.0 s earlier", "Subtitles 12.0 s earlier")]
	[InlineData(29.9, "29.9 s later", "Subtitle timing: 29.9 s later", "Subtitles 29.9 s later")]
	[InlineData(30, "30.0 s later", "Subtitle timing: 30.0 s later", "Subtitles 30.0 s later (the most)")]
	[InlineData(-45, "30.0 s earlier", "Subtitle timing: 30.0 s earlier", "Subtitles 30.0 s earlier (the most)")]
	public void A_value_is_said_as_a_person_says_it(double seconds, string value, string name, string notice)
	{
		Assert.Equal(value, SubtitleDelays.Describe(seconds));
		Assert.Equal(name, SubtitleDelays.Name(seconds));
		Assert.Equal(notice, SubtitleDelays.Notice(seconds));
		Assert.DoesNotMatch(@"[+−-]\d|ms\b", value);
	}

	[Theory]
	[InlineData(0.0, null, "Original")]
	[InlineData(1.2, null, "1.2 s later")]
	[InlineData(1.2, "25", "1.2 s later, made for 25 fps")]
	[InlineData(-0.4, "23.976", "0.4 s earlier, made for 23.976 fps")]
	[InlineData(0.0, "25", "Made for 25 fps")]
	public void A_frame_rate_worked_out_for_the_file_is_said_after_the_value(double seconds, string? fps, string text) =>
		Assert.Equal(text, SubtitleDelays.Describe(seconds, fps));

	[Fact]
	public async Task The_view_model_shows_the_same_words_in_the_panel_and_on_a_key()
	{
		Assert.Equal("Original", _vm.SubtitleTimingText);
		await _vm.SetSubtitleDelay(1.5);
		Assert.Equal("1.5 s later", _vm.SubtitleTimingText);
		_vm.HandleKey(MpvControlsViewModel.Keys.Z);
		Assert.Equal("Subtitles 1.4 s later", _vm.ToastText);
		await _vm.ResetSubtitleTiming();
		Assert.Equal("Original", _vm.SubtitleTimingText);
	}

	[Fact]
	public void The_menu_names_it_Subtitle_timing_and_shows_the_value_in_words()
	{
		var menu = Markup("Controls", "MpvPlayerControls.xaml");
		var value = Named(menu, "SubtitleDelayValue");
		// the whole timing, as the panel shows it: with only the seconds a frame rate read "Original" beside a Reset that was on
		Assert.Equal("{x:Bind Controls.SubtitleTimingText, Mode=OneWay}", Said(value, "Text"));
		Assert.Equal("{x:Bind DelayName(Controls.SubtitleTimingText), Mode=OneWay}", Said(value, "AutomationProperties.Name"));
		Assert.Equal("WrapWholeWords", Said(value, "TextWrapping"));
		var label = value.Parent!.Elements(Presentation + "TextBlock").First();
		Assert.Equal("Subtitle timing", Said(label, "Text"));

		var code = Source("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs");
		Assert.Contains("public string DelayName(string timing) => SubtitleDelays.Name(timing);", code, StringComparison.Ordinal);
		Assert.Equal(2, code.Split("Announce(DelayName(controls.SubtitleTimingText), \"SubtitleDelay\");").Length - 1); // a step and Reset say it too
		Assert.DoesNotContain("DelayName(controls.SubtitleDelay)", code, StringComparison.Ordinal);
		Assert.Equal("Subtitle timing: Made for 25 fps", SubtitleDelays.Name("Made for 25 fps"));

		var cinematic = Source("ui", "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml.cs");
		Assert.Contains("DelayText.Text = controls.SubtitleTimingText;", cinematic, StringComparison.Ordinal);
		Assert.Contains("AutomationProperties.SetName(DelayText, SubtitleDelays.Name(controls.SubtitleTimingText));", cinematic, StringComparison.Ordinal);
		Assert.Contains(Markup("Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml").Descendants(Presentation + "TextBlock"), t => Said(t, "Text") == "SUBTITLE TIMING");
	}

	[Fact]
	public void The_key_help_uses_the_same_name()
	{
		var entry = ShortcutCatalog.Sections.SelectMany(s => s.Entries).Single(e => e.Keys == "Z, X");
		Assert.Equal("Subtitle timing: 0.1 s earlier or later", entry.Description);
		Assert.Equal(ShortcutScope.Player, entry.Scope);
	}

	// -- 2: steps that fit the problem ---------------------------------------------------------------------------------------

	private const int Z = MpvControlsViewModel.Keys.Z, X = MpvControlsViewModel.Keys.X;

	[Theory]
	// from, tenths, comes to, and the line over the video
	[InlineData(0.0, 1, 0.1, "Subtitles 0.1 s later")]
	[InlineData(0.0, -1, -0.1, "Subtitles 0.1 s earlier")]
	[InlineData(0.0, 10, 1.0, "Subtitles 1.0 s later")]
	[InlineData(0.0, -10, -1.0, "Subtitles 1.0 s earlier")]
	[InlineData(0.5, 10, 1.5, "Subtitles 1.5 s later")]
	[InlineData(0.3, -10, -0.7, "Subtitles 0.7 s earlier")] // across zero
	[InlineData(-0.3, 10, 0.7, "Subtitles 0.7 s later")]
	[InlineData(0.1, -1, 0.0, "Subtitles: original timing")]
	[InlineData(-1.0, 10, 0.0, "Subtitles: original timing")]
	[InlineData(29.5, 10, 30.0, "Subtitles 30.0 s later (the most)")] // the limits: a step that doesn't fit stops there
	[InlineData(30.0, 1, 30.0, "Subtitles 30.0 s later (the most)")]
	[InlineData(30.0, 10, 30.0, "Subtitles 30.0 s later (the most)")]
	[InlineData(-29.5, -10, -30.0, "Subtitles 30.0 s earlier (the most)")]
	[InlineData(-30.0, -1, -30.0, "Subtitles 30.0 s earlier (the most)")]
	[InlineData(30.0, -10, 29.0, "Subtitles 29.0 s later")]
	public async Task A_step_moves_the_timing_and_says_where_it_is(double from, int tenths, double to, string notice)
	{
		await _vm.SetSubtitleDelay(from);
		_sent.Clear();

		await _vm.StepSubtitleDelay(tenths, announce: true);

		Assert.Equal(to, _vm.SubtitleDelay);
		Assert.Equal(notice, _vm.ToastText);
		Assert.True(_vm.ToastVisible);
		double[] sent = to == SubtitleDelays.Clamp(from) ? [] : [to]; // at a limit nothing more is sent
		Assert.Equal(sent, Seconds());
		Assert.Equal(to != 0, _vm.HasSubtitleTiming);
	}

	[Fact]
	public void The_coarse_step_is_a_whole_second() => Assert.Equal(1.0, SubtitleDelays.CoarseSteps * SubtitleDelays.Step, 10);

	[Theory]
	[InlineData(Z, false, MpvControlsAction.SubtitleEarlier, "Subtitles 0.1 s earlier")]
	[InlineData(X, false, MpvControlsAction.SubtitleLater, "Subtitles 0.1 s later")]
	[InlineData(Z, true, MpvControlsAction.SubtitleEarlierSecond, "Subtitles 1.0 s earlier")]
	[InlineData(X, true, MpvControlsAction.SubtitleLaterSecond, "Subtitles 1.0 s later")]
	public void Z_and_X_are_a_tenth_and_with_Shift_a_second(int key, bool shift, MpvControlsAction action, string notice)
	{
		Assert.Equal(action, MpvControlsViewModel.ActionFor(key, control: false, shift, alt: false));
		Assert.Null(MpvControlsViewModel.ActionFor(key, control: true, shift, alt: false));
		Assert.Null(MpvControlsViewModel.ActionFor(key, control: false, shift, alt: true));
		// not a key of the browsing pages
		Assert.Null(AppShortcuts.For(key, false, shift, false, inTextInput: false));

		Assert.True(_vm.HandleKey(key, shift: shift));
		Assert.Equal(notice, _vm.ToastText);
	}

	[Theory]
	[InlineData(PlayerFocus.Player)]
	[InlineData(PlayerFocus.Button)]
	[InlineData(PlayerFocus.SeekBar)]
	public void The_keys_work_wherever_the_keyboard_is_in_the_player_and_type_in_a_text_box(PlayerFocus focus)
	{
		foreach (var (key, shift, action) in new[] { (Z, true, MpvControlsAction.SubtitleEarlierSecond), (X, true, MpvControlsAction.SubtitleLaterSecond), (Z, false, MpvControlsAction.SubtitleEarlier) })
		{
			Assert.Equal(new PlayerKeyDecision(PlayerKeyRoute.Player, action), PlayerKeyRouter.Route(key, false, shift, false, repeat: false, videoShown: true, focus));
			Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(key, false, shift, false, repeat: false, videoShown: true, PlayerFocus.TextInput));
			Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(key, false, shift, false, repeat: false, videoShown: true, PlayerFocus.Modal));
		}
	}

	[Fact]
	public void A_held_Z_or_X_goes_on_in_tenths_and_a_held_Shift_step_moves_once()
	{
		Assert.True(PlayerKeyRouter.Repeats(MpvControlsAction.SubtitleEarlier));
		Assert.True(PlayerKeyRouter.Repeats(MpvControlsAction.SubtitleLater));
		Assert.False(PlayerKeyRouter.Repeats(MpvControlsAction.SubtitleEarlierSecond));
		Assert.False(PlayerKeyRouter.Repeats(MpvControlsAction.SubtitleLaterSecond));

		// held X: the press and 29 repeats, as the router hands them on
		for (var i = 0; i < 30; i++)
		{
			var decision = PlayerKeyRouter.Route(X, false, false, false, repeat: i > 0, videoShown: true, PlayerFocus.Player);
			Assert.Equal(PlayerKeyRoute.Player, decision.Route);
			_ = _vm.RunKey(decision.Action!.Value);
		}

		Assert.Equal(3.0, _vm.SubtitleDelay);

		// held Shift+X: the press moves a second, its repeats nothing (a second 30 times a second would cross the whole range)
		for (var i = 0; i < 30; i++)
		{
			var decision = PlayerKeyRouter.Route(X, false, true, false, repeat: i > 0, videoShown: true, PlayerFocus.Player);
			Assert.Equal(i == 0 ? PlayerKeyRoute.Player : PlayerKeyRoute.Swallow, decision.Route);
			if (decision.Action is { } action)
			{
				_ = _vm.RunKey(action);
			}
		}

		Assert.Equal(4.0, _vm.SubtitleDelay);
		Assert.Equal("Subtitles 4.0 s later", _vm.ToastText);
	}

	[Fact]
	public void Twelve_seconds_off_is_twelve_presses_not_a_hundred_and_twenty()
	{
		for (var i = 0; i < 12; i++)
		{
			Assert.True(_vm.HandleKey(X, shift: true));
		}

		Assert.Equal(12.0, _vm.SubtitleDelay);
		Assert.Equal("Subtitles 12.0 s later", _vm.ToastText);
		Assert.Equal(12, Seconds().Length);
		Assert.Equal(12.0, Seconds()[^1]);

		// mixed with the fine step, and back across zero
		_vm.HandleKey(Z);
		_vm.HandleKey(Z);
		Assert.Equal(11.8, _vm.SubtitleDelay);
		for (var i = 0; i < 12; i++)
		{
			_vm.HandleKey(Z, shift: true);
		}

		Assert.Equal(-0.2, _vm.SubtitleDelay);
		Assert.Equal("Subtitles 0.2 s earlier", _vm.ToastText);
	}

	[Fact]
	public void The_menu_and_Cinematic_have_the_same_four_steps_in_the_same_words()
	{
		(string Button, string Words, string Narrator, string Key)[] steps =
		[
			("Earlier", "0.1 s earlier", "Subtitles 0.1 seconds earlier", "Z"),
			("Later", "0.1 s later", "Subtitles 0.1 seconds later", "X"),
			("EarlierSecond", "1 s earlier", "Subtitles 1 second earlier", "Shift+Z"),
			("LaterSecond", "1 s later", "Subtitles 1 second later", "Shift+X"),
		];
		var menu = Markup("Controls", "MpvPlayerControls.xaml");
		var cinematic = Markup("Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml");
		foreach (var (button, words, narrator, key) in steps)
		{
			foreach (var element in new[] { Named(menu, $"Subtitle{button}Button"), Named(cinematic, $"{button}Button") })
			{
				Assert.Equal(words, Said(element, "Content"));
				Assert.Equal(narrator, Said(element, "AutomationProperties.Name"));
				Assert.Equal(key, Said(element, "AutomationProperties.AcceleratorKey"));
				Assert.Equal($"{words} ({key})", Said(element, "ToolTipService.ToolTip"));
			}

			Assert.Equal($"OnSubtitle{button}Click", Said(Named(menu, $"Subtitle{button}Button"), "Click"));
			Assert.Equal($"{button}Button_Click", Said(Named(cinematic, $"{button}Button"), "Click"));
		}

		var code = Source("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs");
		Assert.Contains("OnSubtitleEarlierSecondClick(object sender, RoutedEventArgs e) => StepDelay(-SubtitleDelays.CoarseSteps);", code, StringComparison.Ordinal);
		Assert.Contains("OnSubtitleLaterSecondClick(object sender, RoutedEventArgs e) => StepDelay(SubtitleDelays.CoarseSteps);", code, StringComparison.Ordinal);
		var theme = Source("ui", "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml.cs");
		Assert.Contains("EarlierSecondButton_Click(object sender, RoutedEventArgs e) => _ = _controls?.StepSubtitleDelay(-SubtitleDelays.CoarseSteps, announce: true);", theme, StringComparison.Ordinal);
		Assert.Contains("LaterSecondButton_Click(object sender, RoutedEventArgs e) => _ = _controls?.StepSubtitleDelay(SubtitleDelays.CoarseSteps, announce: true);", theme, StringComparison.Ordinal);
	}

	[Fact]
	public void The_key_help_has_the_second_step_and_every_chord_it_lists_does_it()
	{
		var entry = ShortcutCatalog.Sections.SelectMany(s => s.Entries).Single(e => e.Keys == "Shift+Z, Shift+X");
		Assert.Equal("Subtitle timing: 1 s earlier or later", entry.Description);
		Assert.Equal(ShortcutScope.Player, entry.Scope);
		Assert.Equal([MpvControlsAction.SubtitleEarlierSecond, MpvControlsAction.SubtitleLaterSecond],
			entry.Chords.Select(c => MpvControlsViewModel.ActionFor(c.Key, c.Control, c.Shift, c.Alt)!.Value));
		Assert.Contains("| Shift+Z, Shift+X | Subtitle timing: 1 s earlier / later", Source("docs", "SHORTCUTS.md"), StringComparison.Ordinal);
	}

	// -- 3: one Reset in every theme ------------------------------------------------------------------------------------------

	[Fact]
	public async Task Reset_is_on_only_while_there_is_something_to_reset()
	{
		List<string?> changed = [];
		_vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		Assert.False(_vm.HasSubtitleTiming);

		await _vm.StepSubtitleDelay(SubtitleDelays.CoarseSteps);
		Assert.True(_vm.HasSubtitleTiming);
		Assert.Contains(nameof(MpvControlsViewModel.HasSubtitleTiming), changed);

		await _vm.StepSubtitleDelay(-SubtitleDelays.CoarseSteps); // back by hand: nothing left to reset
		Assert.False(_vm.HasSubtitleTiming);

		_vm.HandleKey(Z);
		Assert.True(_vm.HasSubtitleTiming);
		changed.Clear();
		_sent.Clear();
		await _vm.ResetSubtitleTiming();
		Assert.False(_vm.HasSubtitleTiming);
		Assert.Equal(0, _vm.SubtitleDelay);
		Assert.Equal("Original", _vm.SubtitleTimingText);
		Assert.Contains(nameof(MpvControlsViewModel.HasSubtitleTiming), changed);
		Assert.Equal([0.0], Seconds());

		// a second Reset (a double click) sends nothing more
		await _vm.ResetSubtitleTiming();
		Assert.Equal([0.0], Seconds());
	}

	[Fact]
	public void Every_theme_has_one_Reset_timing_with_the_same_words_off_while_there_is_nothing_to_reset()
	{
		var menu = Markup("Controls", "MpvPlayerControls.xaml"); // Classic, Drive-in and Editorial share it
		var panel = Markup("Controls", "SubtitleToolsPanel.xaml"); // every theme
		var cinematic = Markup("Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml");
		XElement[] resets = [Named(menu, "SubtitleDelayReset"), Named(panel, "ResetTimingButton"), Named(cinematic, "TimingResetButton")];
		Assert.All(resets, reset =>
		{
			Assert.Equal("Reset timing", Said(reset, "Content"));
			Assert.Equal("Reset timing", Said(reset, "AutomationProperties.Name"));
			Assert.Equal("Shows the subtitles at the file's own times again", Said(reset, "AutomationProperties.HelpText"));
		});
		Assert.Equal("{x:Bind Controls.HasSubtitleTiming, Mode=OneWay}", Said(resets[0], "IsEnabled"));
		Assert.Equal("{x:Bind Controls.HasSubtitleTiming, Mode=OneWay}", Said(resets[1], "IsEnabled"));

		// Cinematic's panel is filled from code: off in markup, and set with the value, whenever the delay or a frame rate changes
		Assert.Equal("False", Said(resets[2], "IsEnabled"));
		Assert.Equal("TimingResetButton_Click", Said(resets[2], "Click"));
		var code = Source("ui", "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml.cs");
		Assert.Contains("TimingResetButton.IsEnabled = controls.HasSubtitleTiming;", code, StringComparison.Ordinal);
		Assert.Matches(@"nameof\(MpvControlsViewModel\.SubtitleDelay\)\s+or nameof\(MpvControlsViewModel\.SubtitleTimingText\):", code);
		Assert.Matches(@"TimingResetButton_Click\(object sender, RoutedEventArgs e\)\s*\{[^}]*\}\s*_ = _controls\?\.ResetSubtitleTiming\(\);", code);

		// one in each place: no second button that resets the timing under another name
		foreach (var doc in new[] { menu, panel, cinematic })
		{
			var named = doc.Descendants(Presentation + "Button").Where(b => (Said(b, "Content") ?? "").StartsWith("Reset", StringComparison.Ordinal)).Select(b => Said(b, "Content")).ToList();
			Assert.Equal(1, named.Count(n => n == "Reset timing"));
			Assert.All(named, n => Assert.True(n is "Reset timing" or "Reset size", n));
		}
	}

	// -- 4: the buttons say what they do ---------------------------------------------------------------------------------------

	[Fact]
	public void The_ways_in_are_Sync_subtitles_and_Find_subtitles_in_every_theme()
	{
		var menu = Markup("Controls", "MpvPlayerControls.xaml");
		var cinematic = Markup("Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml");
		foreach (var doc in new[] { menu, cinematic })
		{
			var sync = Named(doc, "SubtitleToolsButton");
			Assert.Equal("Sync subtitles", Said(sync, "Content"));
			Assert.Equal("Sync subtitles", Said(sync, "AutomationProperties.Name"));
			Assert.Equal("Press as a line is said and as it shows, and the timing is worked out for you", Said(sync, "AutomationProperties.HelpText"));
			var find = Named(doc, "FindSubtitlesButton");
			Assert.Equal("Find subtitles", Said(find, "Content"));
			Assert.Equal("Find subtitles", Said(find, "AutomationProperties.Name"));
			Assert.Equal("Searches for other subtitles for this title", Said(find, "AutomationProperties.HelpText"));
		}

		// the shared menu: Sync beside the timing's Reset, inside the part a title with subtitles shows; Find outside it (there with
		// no track too), only where this server and account can search
		var syncButton = Named(menu, "SubtitleToolsButton");
		Assert.Same(syncButton.Parent, Named(menu, "SubtitleDelayReset").Parent);
		Assert.Contains(syncButton.Ancestors(), a => Said(a, "Visibility") == "{x:Bind VisibleIf(Controls.HasSubtitleChoice), Mode=OneWay}");
		var findButton = Named(menu, "FindSubtitlesButton");
		Assert.Equal("{x:Bind VisibleIf(Controls.CanFindSubtitles), Mode=OneWay}", Said(findButton, "Visibility"));
		Assert.DoesNotContain(findButton.Ancestors(), a => Said(a, "Visibility") == "{x:Bind VisibleIf(Controls.HasSubtitleChoice), Mode=OneWay}");
		Assert.Equal("OnSyncSubtitlesClick", Said(syncButton, "Click"));
		Assert.Equal("OnFindSubtitlesClick", Said(findButton, "Click"));

		var code = Source("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs");
		Assert.Contains("OnSyncSubtitlesClick(object sender, RoutedEventArgs e) => OpenSubtitleToolsAfterTheMenu(SubtitleToolsPart.Sync);", code, StringComparison.Ordinal);
		Assert.Contains("OnFindSubtitlesClick(object sender, RoutedEventArgs e) => OpenSubtitleToolsAfterTheMenu(SubtitleToolsPart.Find);", code, StringComparison.Ordinal);
		Assert.Contains("Controls?.OpenSubtitleTools(part);", code, StringComparison.Ordinal);

		var theme = Source("ui", "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml.cs");
		Assert.Contains("SubtitleToolsButton.Visibility = controls?.HasSubtitleChoice == true ? Visibility.Visible : Visibility.Collapsed;", theme, StringComparison.Ordinal);
		Assert.Contains("FindSubtitlesButton.Visibility = controls?.CanFindSubtitles == true ? Visibility.Visible : Visibility.Collapsed;", theme, StringComparison.Ordinal);
		Assert.Contains("SyncSubtitlesButton_Click(object sender, RoutedEventArgs e) => OpenSubtitleTools(SubtitleToolsPart.Sync);", theme, StringComparison.Ordinal);
		Assert.Contains("FindSubtitlesButton_Click(object sender, RoutedEventArgs e) => OpenSubtitleTools(SubtitleToolsPart.Find);", theme, StringComparison.Ordinal);
	}

	[Fact]
	public void The_panel_is_named_for_what_it_does_and_opens_at_the_part_asked_for()
	{
		var panel = Markup("Controls", "SubtitleToolsPanel.xaml");
		Assert.Equal("Sync and find subtitles", Said(Named(panel, "Plate"), "AutomationProperties.Name"));
		Assert.Equal("Close sync and find subtitles", Said(Named(panel, "CloseButton"), "AutomationProperties.Name"));
		var headings = panel.Descendants(Presentation + "TextBlock").Where(t => Said(t, "AutomationProperties.HeadingLevel") is not null
			|| Said(t, "Style") == "{StaticResource SubtitleToolsHeadingStyle}").Select(t => Said(t, "Text")).ToList();
		Assert.Equal(["Sync and find subtitles", "Subtitle timing", "Find subtitles"], headings);
		// on Silo the reason stays where the search would be, and the Search button goes
		Assert.Equal("{x:Bind Controls.FindUnavailable, Mode=OneWay}", Said(Named(panel, "FindUnavailableText"), "Text"));
		Assert.Equal("{x:Bind Show(Controls.CanFindSubtitles), Mode=OneWay}", Said(Named(panel, "FindButton"), "Visibility"));

		var code = Source("ui", "FluentFin", "Controls", "SubtitleToolsPanel.xaml.cs");
		Assert.Contains("protected override string GetNameCore() => \"Sync and find subtitles\";", code, StringComparison.Ordinal);
		Assert.Contains("\"Sync and find subtitles shown. Esc hides it.\" : \"Sync and find subtitles hidden.\"", code, StringComparison.Ordinal);
		Assert.Contains("(controls.SubtitleToolsPart == SubtitleToolsPart.Find && controls.CanFindSubtitles) || !controls.HasSubtitleChoice ? FindButton : HeardButton;", code, StringComparison.Ordinal);
		Assert.Contains("case nameof(MpvControlsViewModel.SubtitleToolsPart) when controls.IsSubtitleToolsOpen:", code, StringComparison.Ordinal);

		Assert.Contains("\"Not available on Silo.\"", Source("ui", "FluentFin", "ViewModels", "VideoPlayerViewModel.SubtitleTools.cs"), StringComparison.Ordinal);
	}

	// -- the retired names -----------------------------------------------------------------------------------------------------

	/// <summary>The attributes of markup that hold words a person reads or hears.</summary>
	private static readonly string[] s_read =
		["Text", "Content", "Header", "Description", "PlaceholderText", "ToolTipService.ToolTip", "AutomationProperties.Name", "AutomationProperties.HelpText"];

	/// <summary>In the files that draw or name the player's subtitle controls, any of these is the timing under an old name.</summary>
	[GeneratedRegex(@"\b(delay|delays|delayed|offset|offsets|subtitle tools)\b", RegexOptions.IgnoreCase)]
	private static partial Regex RetiredInThePlayer();

	/// <summary>Anywhere else, only with "subtitle" beside it (another page may one day delay something else).</summary>
	[GeneratedRegex(@"\b(subtitles?|captions?) (delay|offset|tools)\b|\b(delay|offset) (of|for) the subtitles?\b", RegexOptions.IgnoreCase)]
	private static partial Regex RetiredAnywhere();

	[GeneratedRegex(@"\$?""(?<text>(?:[^""\\]|\\.)*)""")]
	private static partial Regex Literal();

	[GeneratedRegex(@"\{[^{}]*\}")]
	private static partial Regex Hole();

	[GeneratedRegex("`[^`]*`")]
	private static partial Regex CodeSpan();

	private static IEnumerable<(string Where, string Words)> Read(string file)
	{
		var name = Path.GetRelativePath(Root(), file);
		if (file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
		{
			foreach (var attribute in XDocument.Load(file).Descendants().Attributes())
			{
				if (s_read.Contains(attribute.Name.LocalName) && !attribute.Value.StartsWith('{'))
				{
					yield return ($"{name}: {attribute.Parent!.Name.LocalName}.{attribute.Name.LocalName}", attribute.Value);
				}
			}

			yield break;
		}

		if (file.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
		{
			var at = 0;
			foreach (var line in File.ReadLines(file))
			{
				at++;
				// a table's row is what the key help's page says; a bridge command's own name (`set_subtitle_delay`) is code
				if (line.StartsWith('|'))
				{
					yield return ($"{name}:{at}", CodeSpan().Replace(line, ""));
				}
			}

			yield break;
		}

		var number = 0;
		foreach (var line in File.ReadLines(file))
		{
			number++;
			var code = line.TrimStart();
			if (code.IndexOf(" // ", StringComparison.Ordinal) is > 0 and var comment)
			{
				code = code[..comment]; // a comment after the code
			}

			// comments, and what goes to the log, are not read on screen
			if (code.StartsWith("//", StringComparison.Ordinal) || code.Contains("logger.", StringComparison.Ordinal) || code.StartsWith('['))
			{
				continue;
			}

			foreach (Match literal in Literal().Matches(code))
			{
				yield return ($"{name}:{number}", Hole().Replace(literal.Groups["text"].Value, " "));
			}
		}
	}

	private static readonly string[][] s_player =
	[
		["ui", "FluentFin", "Controls", "MpvPlayerControls.xaml"],
		["ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs"],
		["ui", "FluentFin", "Controls", "SubtitleToolsPanel.xaml"],
		["ui", "FluentFin", "Controls", "SubtitleToolsPanel.xaml.cs"],
		["ui", "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml"],
		["ui", "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPlayerPanel.xaml.cs"],
		["ui", "FluentFin", "ViewModels", "VideoPlayerViewModel.SubtitleTools.cs"],
		["ui", "FluentFin.Core", "Mpv", "MpvControlsViewModel.cs"],
		["ui", "FluentFin.Core", "Mpv", "MpvControlsViewModel.SubtitleTools.cs"],
		["ui", "FluentFin.Core", "Mpv", "SubtitleDelays.cs"],
		["ui", "FluentFin.Core", "Shortcuts", "AppShortcuts.cs"],
		["docs", "SHORTCUTS.md"],
	];

	[Fact]
	public void No_words_a_person_reads_in_the_player_use_a_retired_name()
	{
		var files = s_player.Select(parts => Path.Combine([Root(), .. parts])).ToList();
		Assert.All(files, f => Assert.True(File.Exists(f), f));
		var found = files.SelectMany(Read).Where(x => RetiredInThePlayer().IsMatch(x.Words)).Select(x => $"{x.Where}: {x.Words}").ToList();
		Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
	}

	[Fact]
	public void And_no_page_of_the_app_names_the_subtitle_timing_another_way()
	{
		var ui = Path.Combine(Root(), "ui");
		var files = new[] { "FluentFin", "FluentFin.Core" }
			.SelectMany(project => Directory.EnumerateFiles(Path.Combine(ui, project), "*.*", SearchOption.AllDirectories))
			.Where(f => f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
			.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
				&& !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
			.ToList();
		Assert.True(files.Count > 200, $"{files.Count} files read");
		var found = files.SelectMany(Read).Where(x => RetiredAnywhere().IsMatch(x.Words)).Select(x => $"{x.Where}: {x.Words}").ToList();
		Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
	}

	[Theory]
	[InlineData("Subtitle delay", true)]
	[InlineData("Reset delay", true)]
	[InlineData("Subtitles: no delay", true)]
	[InlineData("The offset is 2 s", true)]
	[InlineData("Subtitle tools", true)]
	[InlineData("Close subtitle tools", true)]
	[InlineData("Subtitle timing", false)]
	[InlineData("Find subtitles", false)]
	[InlineData("Reset timing", false)]
	[InlineData("Sync subtitles", false)]
	[InlineData("SubtitleDelay", false)] // an identifier (a Narrator notice's id) stays
	[InlineData("set_subtitle_delay", false)]
	public void The_check_itself_knows_a_retired_name(string words, bool retired) => Assert.Equal(retired, RetiredInThePlayer().IsMatch(words));

	[Fact]
	public void The_check_reads_the_words_of_code_and_not_its_holes_comments_or_log_lines()
	{
		var file = Path.Combine(Path.GetTempPath(), $"nixie-timing-{Guid.NewGuid():N}.cs");
		try
		{
			File.WriteAllLines(file,
			[
				"// \"a delay in a comment\"",
				"\tlogger.LogInformation(\"The delay: a log line\");",
				"\tvar a = $\"In sync here: {Say(delay)}.\";",
				"\tvar b = \"Subtitle delay\"; // \"and one after the code\"",
			]);
			var read = Read(file).Select(x => x.Words).ToList();
			Assert.Equal(["In sync here:  .", "Subtitle delay"], read);
		}
		finally
		{
			File.Delete(file);
		}
	}
}
