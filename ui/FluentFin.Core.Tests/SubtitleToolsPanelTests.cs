using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21: the player's Subtitle tools panel (MpvControlsViewModel.SubtitleTools.cs): what a press, a picked line and a search come to.</summary>
public sealed class SubtitleToolsPanelTests
{
	private const double Film = 24000d / 1001;
	private static readonly string Item = Guid.NewGuid().ToString("N");
	private static readonly BridgeTrack English = new(3, "eng", "English - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack Spanish = new(4, "spa", "Spanish - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack Pictures = new(5, "eng", "English - PGS", Codec: "pgssub");

	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly List<SubtitleTextAsk> _asked = [];
	private readonly MpvControlsViewModel _vm;

	public SubtitleToolsPanelTests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero))
		{
			SubtitleTextOf = ask =>
			{
				_asked.Add(ask);
				return Task.FromResult<string?>(Srt());
			},
		};
		_vm.OnItem(new BridgeItem(Item, "Film", "Movie"));
		Tracks(English, Spanish, Pictures);
		At(0);
	}

	/// <summary>A line every 10 s for two hours: "line 0" at 0:00, "line 1" at 0:10.</summary>
	/// <param name="from">A stream that starts there: the lines from then on, on its clock.</param>
	private static string Srt(double from = 0)
	{
		var text = new StringBuilder();
		for (var i = (int)(from / 10); i < 720; i++)
		{
			var start = TimeSpan.FromSeconds((i * 10) - from);
			text.Append(CultureInfo.InvariantCulture, $"{i + 1}\n{start:hh\\:mm\\:ss\\,fff} --> {start + TimeSpan.FromSeconds(2):hh\\:mm\\:ss\\,fff}\nline {i}\n\n");
		}

		return text.ToString();
	}

	private void Tracks(params BridgeTrack[] subtitles) =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Tracks, JsonSerializer.SerializeToNode(new BridgeTracks([], subtitles), Bridge.JsonOptions)));

	/// <summary>The player paused at a position: what a press then takes.</summary>
	private void At(double seconds, int subtitle = 3)
	{
		var (at, length) = (TimeSpan.FromSeconds(seconds).Ticks, TimeSpan.FromHours(2).Ticks);
		_vm.OnState(new BridgeState
		{
			State = Bridge.States.Paused, ItemId = Item, MediaSourceId = "m1", PlaySessionId = "s1", DurationTicks = length,
			SubtitleStreamIndex = subtitle, PositionTicks = at,
		});
		_vm.OnPosition(new BridgePosition(at, length));
	}

	private async Task Open(int subtitle = 3)
	{
		At(0, subtitle);
		_vm.SetSubtitleToolsOpen(true);
		await Until(() => _vm.LinesNote.Length == 0 || !_vm.LinesNote.StartsWith("Reading", StringComparison.Ordinal));
	}

	private static async Task Until(Func<bool> done)
	{
		for (var i = 0; i < 500 && !done(); i++)
		{
			await Task.Delay(10);
		}

		Assert.True(done());
	}

	private async Task HearAndPick(double heard, string line)
	{
		At(heard);
		await _vm.MarkHeard();
		await _vm.PickLine(_vm.SubtitleLines.Single(l => l.Text == line));
	}

	private (double Seconds, double? Scale)[] Sent => [.. _sent.Where(x => x.Command == Bridge.Commands.SetSubtitleDelay)
		.Select(x => ((double)x.Args!["seconds"]!, (double?)x.Args["scale"]))];

	// -- two presses ---------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Two_presses_in_either_order_set_the_delay(bool heardFirst)
	{
		_vm.SubtitleTextOf = null; // no text needed for this
		await Open();
		At(100);
		await (heardFirst ? _vm.MarkHeard() : _vm.MarkShown());
		Assert.Empty(Sent);
		Assert.Contains(heardFirst ? "I see it" : "I hear it", _vm.SyncMessage, StringComparison.Ordinal);
		At(102);
		await (heardFirst ? _vm.MarkShown() : _vm.MarkHeard());

		Assert.Equal([(heardFirst ? -2.0 : 2.0, null)], Sent);
		Assert.StartsWith("In sync here", _vm.SyncMessage, StringComparison.Ordinal);
		Assert.False(_vm.IsHeardMarked || _vm.IsShownMarked);
	}

	[Fact]
	public async Task Presses_too_far_apart_change_nothing_and_say_so()
	{
		await Open();
		At(100);
		await _vm.MarkHeard();
		At(200);
		await _vm.MarkShown();
		Assert.Empty(Sent);
		Assert.Contains("too far apart", _vm.SyncMessage, StringComparison.Ordinal);
	}

	[Fact]
	public async Task With_subtitles_off_a_press_says_to_turn_them_on()
	{
		await Open(subtitle: -1);
		await _vm.MarkHeard();
		Assert.False(_vm.IsHeardMarked);
		Assert.Equal("Turn subtitles on first.", _vm.SyncMessage);
	}

	// -- the line just heard -------------------------------------------------------------------------------------------

	[Fact]
	public async Task The_lines_around_the_press_are_offered_and_the_picked_one_sets_the_delay()
	{
		await Open();
		At(101.5);
		await _vm.MarkHeard();
		Assert.Equal(MpvControlsViewModel.LinesOffered, _vm.SubtitleLines.Count);
		Assert.Contains(_vm.SubtitleLines, l => l.Name == "1:40, line 10");
		Assert.Equal("line 9", _vm.FirstLineInView!.Text); // the list opens just before the line heard
		await _vm.PickLine(_vm.SubtitleLines.Single(l => l.Text == "line 10"));
		Assert.Equal([(1.5, null)], Sent);
		Assert.Empty(_vm.SubtitleLines);
	}

	[Fact]
	public async Task Near_the_start_the_list_opens_at_the_start_not_its_middle()
	{
		await Open();
		At(2);
		await _vm.MarkHeard();
		Assert.Equal("line 0", _vm.FirstLineInView!.Text);
	}

	[Fact]
	public async Task The_text_is_asked_for_once_per_track_and_only_with_the_panel_open()
	{
		At(5);
		Assert.Empty(_asked);
		await Open();
		_vm.SetSubtitleToolsOpen(false);
		await Open();
		Assert.Equal([new SubtitleTextAsk(Guid.Parse(Item), "m1", "s1", 3)], _asked);
		At(5, subtitle: 4);
		Assert.Equal(2, _asked.Count);
	}

	[Fact]
	public async Task A_picture_track_isnt_asked_for_and_the_buttons_still_work()
	{
		await Open(subtitle: 5);
		Assert.Empty(_asked);
		Assert.Contains("pictures", _vm.LinesNote, StringComparison.Ordinal);
		At(100, 5);
		await _vm.MarkHeard();
		At(101, 5);
		await _vm.MarkShown();
		Assert.Equal([(-1.0, null)], Sent);
	}

	[Fact]
	public async Task A_stream_that_starts_part_way_is_measured_on_its_own_clock()
	{
		_vm.StreamOffsetOf = session => session == "s1" ? 1000 : 0; // Silo converting from 16:40: the player's 0 is the video's 1000
		await Open();
		At(1101);
		await _vm.MarkHeard();
		var line = _vm.SubtitleLines.Single(l => l.Text == "line 10");
		Assert.Equal("18:20", line.Time); // shown to the viewer in the video's time
		await _vm.PickLine(line);
		Assert.Equal([(1.0, null)], Sent);
	}

	// -- a delay or a frame rate ---------------------------------------------------------------------------------------

	[Fact]
	public async Task Two_lines_far_apart_find_a_file_made_for_25_fps_and_send_its_scale_once()
	{
		await Open();
		// a 25 fps file over a 23.976 video: each line is said 25/23.976 times later than the file has it, plus half a second
		var scale = 25 / Film;
		await HearAndPick((600 * scale) + 0.5, "line 60");
		Assert.False(_vm.SubtitleScale != 1);
		var later = (1300 * scale) + 0.5;
		await HearAndPick(later, "line 130");

		Assert.Equal(scale, _vm.SubtitleScale, 9);
		Assert.Equal(0.5, _vm.SubtitleDelay);
		Assert.Equal((0.5, scale), (Sent[^1].Seconds, Math.Round(Sent[^1].Scale!.Value, 9) == Math.Round(scale, 9) ? scale : -1));
		Assert.Contains("made for 25 fps", _vm.SubtitleTimingText, StringComparison.Ordinal);
		Assert.Contains("runs at 23.976", _vm.SyncMessage, StringComparison.Ordinal);

		// the timing holds to the end: nothing more is sent as the video plays on
		var sent = _sent.Count;
		At(3600);
		At(7000);
		Assert.Equal(sent, _sent.Count);
	}

	[Fact]
	public async Task Two_lines_off_by_the_same_are_a_plain_delay()
	{
		await Open();
		await HearAndPick(102, "line 10");
		await HearAndPick(1302.2, "line 130");
		Assert.Equal(1, _vm.SubtitleScale);
		Assert.All(Sent, s => Assert.Null(s.Scale));
		Assert.Contains("the frame rate matches", _vm.SyncMessage, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Another_cut_is_said_and_is_right_for_this_part()
	{
		await Open();
		await HearAndPick(100, "line 10");
		await HearAndPick(1312, "line 130"); // 12 s later than a line 20 minutes back: no frame rate does that
		Assert.Equal(12, _vm.SubtitleDelay);
		Assert.Equal(1, _vm.SubtitleScale);
		Assert.Contains("another cut", _vm.SyncMessage, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Steps_keep_the_frame_rate_and_Reset_takes_both_back()
	{
		await Drifted();
		await _vm.StepSubtitleDelay(1);
		Assert.NotNull(Sent[^1].Scale);
		Assert.True(_vm.HasSubtitleTiming);
		await _vm.ResetSubtitleTiming();
		Assert.Equal((0.0, null), Sent[^1]);
		Assert.False(_vm.HasSubtitleTiming);
	}

	[Fact]
	public async Task Another_track_or_another_item_starts_without_the_frame_rate()
	{
		await Drifted();
		At(1400, subtitle: -1); // off and on again: the same file
		At(1400);
		Assert.NotEqual(1, _vm.SubtitleScale);
		At(1400, subtitle: 4);
		Assert.Equal((0.0, null), Sent[^1]);

		At(0);
		await Drifted();
		_vm.OnItem(new BridgeItem(Guid.NewGuid().ToString("N"), "Next", "Movie"));
		Assert.False(_vm.HasSubtitleTiming);
	}

	[Fact]
	public async Task A_timing_from_Sync_is_the_tracks_own_and_a_delay_set_by_hand_stays()
	{
		await Open();
		await HearAndPick(112, "line 10");
		Assert.Equal(12, _vm.SubtitleDelay);
		At(120, subtitle: 4);
		Assert.Equal((0.0, null), Sent[^1]);
		Assert.False(_vm.HasSubtitleTiming);

		await _vm.SetSubtitleDelay(3);
		At(120, subtitle: 3);
		Assert.Equal(3, _vm.SubtitleDelay);
	}

	/// <summary>
	/// 1.22: the 1 s step is a step like any other. Under a frame rate it keeps the rate; added to a timing Sync worked out it still goes
	/// with that track; set by hand it stays for the next track; and Reset takes all of it back, the file's own speed with it.
	/// </summary>
	[Fact]
	public async Task The_second_step_keeps_the_rules_of_the_tenth()
	{
		await Drifted();
		var scale = _vm.SubtitleScale;
		var before = _vm.SubtitleDelay;
		await _vm.StepSubtitleDelay(SubtitleDelays.CoarseSteps);
		Assert.Equal(before + 1, _vm.SubtitleDelay, 9);
		Assert.Equal(scale, _vm.SubtitleScale);
		Assert.Equal(scale, Sent[^1].Scale!.Value, 9);
		Assert.Contains("made for 25 fps", _vm.SubtitleTimingText, StringComparison.Ordinal);
		await _vm.ResetSubtitleTiming();
		Assert.Equal((0.0, null), Sent[^1]); // no scale: the backend puts the viewer's own sub-speed back
		Assert.Equal("Original", _vm.SubtitleTimingText);

		// worked out by Sync, then nudged a second: still that track's own
		At(0);
		await HearAndPick(112, "line 10");
		await _vm.StepSubtitleDelay(SubtitleDelays.CoarseSteps);
		Assert.Equal(13, _vm.SubtitleDelay);
		At(120, subtitle: 4);
		Assert.Equal((0.0, null), Sent[^1]);
		Assert.False(_vm.HasSubtitleTiming);

		// by hand alone: it stays
		await _vm.StepSubtitleDelay(-SubtitleDelays.CoarseSteps);
		At(120, subtitle: 3);
		Assert.Equal(-1, _vm.SubtitleDelay);
		Assert.True(_vm.HasSubtitleTiming);
	}

	/// <summary>
	/// 1.22 (the review's Minor 2): the value every theme shows is never "Original" while Reset has something to undo. A sync that found
	/// only a frame rate read "Original" in the menu and in Cinematic, beside a Reset that was on.
	/// </summary>
	[Fact]
	public async Task The_value_shown_and_Reset_agree_with_a_frame_rate_alone_with_a_delay_and_after_Reset()
	{
		List<string?> changed = [];
		_vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		Assert.Equal("Original", _vm.SubtitleTimingText);
		Assert.False(_vm.HasSubtitleTiming);

		await Drifted(); // a frame rate, and no shift
		Assert.Equal(0, _vm.SubtitleDelay);
		Assert.True(_vm.HasSubtitleTiming);
		Assert.Equal("Made for 25 fps", _vm.SubtitleTimingText);
		Assert.Equal("Subtitle timing: Made for 25 fps", SubtitleDelays.Name(_vm.SubtitleTimingText));
		Assert.Contains(nameof(MpvControlsViewModel.SubtitleTimingText), changed); // what the menu and Cinematic's panel redraw on

		await _vm.StepSubtitleDelay(SubtitleDelays.CoarseSteps); // a frame rate plus a delay
		Assert.Equal("1.0 s later, made for 25 fps", _vm.SubtitleTimingText);
		await _vm.StepSubtitleDelay(-SubtitleDelays.CoarseSteps); // stepped back by hand: the frame rate is still there to reset
		Assert.True(_vm.HasSubtitleTiming);
		Assert.Equal("Made for 25 fps", _vm.SubtitleTimingText);

		changed.Clear();
		await _vm.ResetSubtitleTiming();
		Assert.False(_vm.HasSubtitleTiming);
		Assert.Equal("Original", _vm.SubtitleTimingText);
		Assert.Contains(nameof(MpvControlsViewModel.SubtitleTimingText), changed);
	}

	/// <summary>1.21.1: Silo restarts a converted stream at another place, under the same session: the timing found before holds, nothing is reset.</summary>
	[Fact]
	public async Task A_restart_elsewhere_keeps_the_frame_rate_and_the_lines_already_matched()
	{
		var offset = 0.0;
		_vm.StreamOffsetOf = _ => offset;
		_vm.SubtitleTextOf = ask =>
		{
			_asked.Add(ask);
			return Task.FromResult<string?>(Srt(offset)); // the stream's subtitles start where it does
		};
		var scale = 25 / Film;
		await Open();
		await HearAndPick((600 * scale) + 0.5, "line 60");
		offset = 1200;
		At(1250);
		await Until(() => _asked.Count == 2 && _vm.LinesNote.Length == 0);
		Assert.Equal((0.5, null), (Math.Round(_vm.SubtitleDelay - (600 * (scale - 1)), 1), Sent[^1].Scale)); // one line so far: a plain delay

		await HearAndPick((1300 * scale) + 0.5, "line 130"); // the other line, in the new stream
		Assert.Equal(scale, _vm.SubtitleScale, 9);
		Assert.Equal(0.5, _vm.SubtitleDelay);

		var sent = Sent.Length;
		offset = 3600;
		At(3700);
		await Until(() => _asked.Count == 3 && _vm.LinesNote.Length == 0);
		Assert.Equal((scale, 0.5, sent), (_vm.SubtitleScale, _vm.SubtitleDelay, Sent.Length)); // the backend has it for any stream (docs/BRIDGE.md §4)
		At((4200 * scale) + 0.5);
		await _vm.MarkHeard();
		var line = _vm.SubtitleLines.Single(l => l.Text == "line 420");
		Assert.Equal("1:12:59", line.Time);
		await _vm.PickLine(line);
		Assert.Equal((scale, 0.5), (_vm.SubtitleScale, _vm.SubtitleDelay));
	}

	private async Task Drifted()
	{
		await Open();
		await HearAndPick(600 * 25 / Film, "line 60");
		await HearAndPick(1300 * 25 / Film, "line 130");
		Assert.NotEqual(1, _vm.SubtitleScale);
	}

	// -- the panel ------------------------------------------------------------------------------------------------------

	[Fact]
	public async Task Esc_closes_the_panel_before_anything_else_and_the_stats_share_its_place()
	{
		await Open();
		_vm.ToggleStats();
		Assert.True(_vm.IsStatsOpen);
		Assert.False(_vm.IsSubtitleToolsOpen);
		_vm.SetSubtitleToolsOpen(true);
		Assert.False(_vm.IsStatsOpen);
		Assert.True(_vm.ClosePanels());
		Assert.False(_vm.IsSubtitleToolsOpen);
		Assert.False(_vm.ClosePanels());
	}

	[Fact]
	public void With_no_subtitles_the_panel_opens_only_to_search()
	{
		Tracks();
		Assert.False(_vm.HasSubtitleTools);
		_vm.SetSubtitleToolsOpen(true);
		Assert.False(_vm.IsSubtitleToolsOpen);
		_vm.CanFindSubtitles = true;
		Assert.True(_vm.HasSubtitleTools);
		Assert.True(_vm.HasTrackChoice, "the bar's button opens the menu that has it");
	}

	// -- 1.22: "Sync subtitles" and "Find subtitles" open the panel at their own part -------------------------------------------

	[Fact]
	public void Each_way_in_opens_the_panel_at_its_part_and_a_close_forgets_it()
	{
		_vm.CanFindSubtitles = true;
		Assert.Equal(SubtitleToolsPart.Sync, _vm.SubtitleToolsPart);

		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.True(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Find, _vm.SubtitleToolsPart);

		// Esc, the panel's Close, the stats taking its place: the next plain open is at Sync again
		Assert.True(_vm.ClosePanels());
		Assert.False(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Sync, _vm.SubtitleToolsPart);

		_vm.OpenSubtitleTools(SubtitleToolsPart.Sync);
		Assert.True(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Sync, _vm.SubtitleToolsPart);
	}

	[Fact]
	public void The_other_way_in_moves_an_open_panel_to_its_part_and_closes_the_stats()
	{
		_vm.CanFindSubtitles = true;
		_vm.OpenSubtitleTools(SubtitleToolsPart.Sync);
		List<string?> changed = [];
		_vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.True(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Find, _vm.SubtitleToolsPart);
		Assert.Contains(nameof(MpvControlsViewModel.SubtitleToolsPart), changed); // the panel moves the keyboard on this
		Assert.DoesNotContain(nameof(MpvControlsViewModel.IsSubtitleToolsOpen), changed);

		// the same way in twice (a double click): still open, still there
		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.True(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Find, _vm.SubtitleToolsPart);

		_vm.ToggleStats();
		Assert.False(_vm.IsSubtitleToolsOpen);
		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.False(_vm.IsStatsOpen);
		Assert.True(_vm.IsSubtitleToolsOpen);
	}

	[Fact]
	public void A_part_that_isnt_there_opens_the_one_that_is()
	{
		// Silo, or an account that can't search: no Find, so the panel opens at Sync (its Find part says why)
		_vm.CanFindSubtitles = false;
		_vm.FindUnavailable = "Not available on Silo.";
		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.True(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Sync, _vm.SubtitleToolsPart);
		Assert.Equal("Not available on Silo.", _vm.FindUnavailable);
		_vm.SetSubtitleToolsOpen(false);

		// no subtitle to sync, a server that can search: Find
		Tracks();
		_vm.CanFindSubtitles = true;
		_vm.OpenSubtitleTools(SubtitleToolsPart.Sync);
		Assert.True(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Find, _vm.SubtitleToolsPart);
		_vm.SetSubtitleToolsOpen(false);

		// neither: nothing opens, and nothing is remembered for later
		_vm.CanFindSubtitles = false;
		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.False(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Sync, _vm.SubtitleToolsPart);
	}

	[Fact]
	public void Neither_way_in_opens_the_panel_in_the_mini_player()
	{
		_vm.CanFindSubtitles = true;
		_vm.IsMini = true;
		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.False(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Sync, _vm.SubtitleToolsPart);

		_vm.IsMini = false;
		_vm.OpenSubtitleTools(SubtitleToolsPart.Find);
		Assert.True(_vm.IsSubtitleToolsOpen);
		_vm.IsMini = true; // and on the way in it closes, as before
		Assert.False(_vm.IsSubtitleToolsOpen);
		Assert.Equal(SubtitleToolsPart.Sync, _vm.SubtitleToolsPart);
	}

	// -- find -------------------------------------------------------------------------------------------------------------

	private static SubtitleFindings Found(params RemoteSubtitleInfo[] infos) => new(new SubtitleSearchResult(true, infos), "English");

	[Fact]
	public async Task Results_keep_their_order_and_say_what_they_are()
	{
		_vm.CanFindSubtitles = true;
		_vm.FindSubtitles = (item, track) =>
		{
			Assert.Equal((Item, 3), (item, track?.Index ?? 3));
			return Task.FromResult(Found(
				new RemoteSubtitleInfo { Id = "a", Name = "Best", IsHashMatch = true, DownloadCount = 1200 },
				new RemoteSubtitleInfo { Id = "b", Name = " ", AiTranslated = true, FrameRate = 23.976f }));
		};
		await _vm.Find();
		Assert.Equal(["Get Best, made for this file · 1,200 downloads", "Get Untitled subtitle, machine translated · 23.976 fps"], _vm.FoundSubtitles.Select(f => f.Name));
		Assert.Equal("English, best match first. Pick one to get it.", _vm.FindMessage);
	}

	[Fact]
	public async Task Without_a_search_nothing_is_asked()
	{
		var asked = 0;
		_vm.FindSubtitles = (_, _) =>
		{
			asked++;
			return Task.FromResult(Found());
		};
		await _vm.Find();
		Assert.Equal(0, asked);
	}

	[Fact]
	public async Task An_answer_for_the_last_item_is_dropped()
	{
		_vm.CanFindSubtitles = true;
		var answer = new TaskCompletionSource<SubtitleFindings>();
		_vm.FindSubtitles = (_, _) => answer.Task;
		var search = _vm.Find();
		_vm.OnItem(new BridgeItem(Guid.NewGuid().ToString("N"), "Next", "Movie"));
		answer.SetResult(Found(new RemoteSubtitleInfo { Id = "a", Name = "Old" }));
		await search;
		Assert.Empty(_vm.FoundSubtitles);
		Assert.False(_vm.IsFinding);
	}

	[Theory]
	[InlineData(true, "Got it")]
	[InlineData(false, "hasn’t turned up")]
	public async Task A_pick_says_whether_the_server_has_it(bool there, string says)
	{
		_vm.GetSubtitle = (_, info) => Task.FromResult(there && info.Id == "a");
		await _vm.Get(new FoundSubtitle(new RemoteSubtitleInfo { Id = "a" }, "Best", ""));
		Assert.Contains(says, _vm.FindMessage, StringComparison.Ordinal);
	}

	// -- the parts below ----------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData("ger", "fre", "de")] // the profile's own first, in the older code servers write
	[InlineData("", "fre", "fr")]
	[InlineData(null, "zz9", "es")]  // neither names one: this PC's
	[InlineData("en-US", null, "en")]
	public void The_search_asks_in_the_viewers_language(string? preferred, string? showing, string expected) =>
		Assert.Equal(expected, SubtitleSearch.LanguageFor(preferred, showing, CultureInfo.GetCultureInfo("es-MX")).TwoLetterISOLanguageName);

	[Fact]
	public void SubStation_lines_are_read_without_their_styling()
	{
		var cues = SubtitleCues.Parse("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:01:02.50,0:01:04.00,Default,,0,0,0,,{\\i1}Hello,{\\i0}\\Nyou\n");
		Assert.Equal([new SubtitleCue(62.5, 64, "Hello, you")], cues);
	}

	[Fact]
	public async Task A_subtitle_too_large_to_be_one_is_refused()
	{
		Assert.Null(await SubtitleText.ReadAsync(new MemoryStream(new byte[SubtitleText.MaxBytes + 1])));
		Assert.Equal("é", await SubtitleText.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes("é"))));
	}

	/// <summary>1.21: the mini player hides the panel, so it closes on the way in and can't be opened there (left open, it took the first Esc).</summary>
	[Fact]
	public void The_panel_closes_on_the_way_into_the_mini_player_and_stays_shut_there()
	{
		_vm.SetSubtitleToolsOpen(true);
		Assert.True(_vm.IsSubtitleToolsOpen);

		_vm.IsMini = true;
		Assert.False(_vm.IsSubtitleToolsOpen);

		_vm.SetSubtitleToolsOpen(true);
		Assert.False(_vm.IsSubtitleToolsOpen);

		_vm.IsMini = false;
		_vm.SetSubtitleToolsOpen(true);
		Assert.True(_vm.IsSubtitleToolsOpen);
	}
}
