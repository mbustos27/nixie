using CommunityToolkit.Mvvm.ComponentModel;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Mpv;

/// <summary>A line the viewer can pick as the one they heard: its words and the video time it shows at now.</summary>
public sealed record SubtitleLineChoice(SubtitleCue Cue, string Time)
{
	public string Text => Cue.Text;

	/// <summary>Narrator: "12:03, Where were you?".</summary>
	public string Name => $"{Time}, {Cue.Text}";
}

/// <summary>One found subtitle, as the panel lists it.</summary>
public sealed record FoundSubtitle(RemoteSubtitleInfo Info, string Title, string Detail)
{
	public string Name => Detail.Length > 0 ? $"Get {Title}, {Detail}" : $"Get {Title}";
}

/// <summary>A search's answer: <see cref="SubtitleSearchResult"/> and the language asked for ("English").</summary>
public sealed record SubtitleFindings(SubtitleSearchResult Result, string Language);

/// <summary>Nixie 1.22: the two things the panel over the video does, each with its own way in ("Sync subtitles", "Find subtitles").</summary>
public enum SubtitleToolsPart
{
	/// <summary>The timing, worked out by ear.</summary>
	Sync,
	/// <summary>The server's subtitle search.</summary>
	Find,
}

/// <summary>
/// Nixie 1.21: the player's panel for subtitles over the video (1.22: "Sync and find subtitles" on screen). Sync: the viewer presses when a line is said, and again when it is shown, or picks the line
/// from the track's text; two lines far enough apart also tell a file made for another frame rate, and the player then follows it
/// (<c>set_subtitle_delay</c>'s <c>scale</c>, docs/BRIDGE.md §4) so it stays right to the end. Find: the server's subtitle search, best match
/// first. The arithmetic is <see cref="SubtitleSync"/>'s and the order <see cref="SubtitleSearch"/>'s. The timing is the item's, and what Sync
/// worked out is the track's own: another of either starts plain. Nothing is saved.
/// </summary>
public sealed partial class MpvControlsViewModel
{
	/// <summary>The most lines offered around the moment a line was heard.</summary>
	public const int LinesOffered = 15;

	/// <summary>The most search results listed.</summary>
	public const int ResultsOffered = 20;

	// -- set by the page -------------------------------------------------------------------------------------------------

	/// <summary>A subtitle track's text, from the server; null when it has none to give. Never throws.</summary>
	public Func<SubtitleTextAsk, Task<string?>>? SubtitleTextOf { get; set; }

	/// <summary>Where a play session's stream starts in the item, in seconds (a Silo stream that starts part-way); null: always at its start. A restart moves it.</summary>
	public Func<string?, double>? StreamOffsetOf { get; set; }

	/// <summary>The search for an item, given the track showing (null: none). Never throws.</summary>
	public Func<string, BridgeTrack?, Task<SubtitleFindings>>? FindSubtitles { get; set; }

	/// <summary>Has the server fetch a found subtitle; true once the item has it, false when that couldn't be seen. Never throws.</summary>
	public Func<string, RemoteSubtitleInfo, Task<bool>>? GetSubtitle { get; set; }

	/// <summary>This server and account can search (Jellyfin, with leave to manage subtitles).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasTrackChoice), nameof(HasSubtitleTools))]
	public partial bool CanFindSubtitles { get; set; }

	/// <summary>Why there is no search, in plain words; empty with one.</summary>
	[ObservableProperty]
	public partial string FindUnavailable { get; set; } = "";

	// -- the panel -------------------------------------------------------------------------------------------------------

	/// <summary>The panel has something to do: a subtitle to sync, or a server to search.</summary>
	public bool HasSubtitleTools => HasSubtitleChoice || CanFindSubtitles;

	[ObservableProperty]
	public partial bool IsSubtitleToolsOpen { get; set; }

	/// <summary>The part the panel opens at (the keyboard goes to its first button); Sync again once it closes.</summary>
	public SubtitleToolsPart SubtitleToolsPart { get; private set; }

	/// <summary>
	/// Nixie 1.22: "Sync subtitles" and "Find subtitles", wherever they are: the panel opens at that part, and moves to it when it is
	/// open already. A part that isn't there (no search on this server, no subtitle to sync) opens the one that is.
	/// </summary>
	public void OpenSubtitleTools(SubtitleToolsPart part)
	{
		var was = IsSubtitleToolsOpen;
		SubtitleToolsPart = part == SubtitleToolsPart.Find ? (CanFindSubtitles ? part : SubtitleToolsPart.Sync)
			: HasSubtitleChoice ? part : SubtitleToolsPart.Find;
		SetSubtitleToolsOpen(true);
		if (!IsSubtitleToolsOpen)
		{
			SubtitleToolsPart = SubtitleToolsPart.Sync; // the mini player, or nothing to open
		}
		else if (was)
		{
			OnPropertyChanged(nameof(SubtitleToolsPart));
		}
	}

	/// <summary>Opens or closes the panel (<see cref="OpenSubtitleTools"/>, the panel's Close, Esc). It and the Playback stats share their place.</summary>
	public void SetSubtitleToolsOpen(bool open)
	{
		NotifyActivity();
		if (open && (IsMini || !HasSubtitleTools))
		{
			return;
		}

		if (open)
		{
			IsStatsOpen = false;
		}

		IsSubtitleToolsOpen = open;
	}

	partial void OnIsSubtitleToolsOpenChanged(bool value)
	{
		ClearPresses();
		SyncMessage = "";
		if (value)
		{
			_ = LoadLines();
		}
		else
		{
			SubtitleToolsPart = SubtitleToolsPart.Sync;
		}
	}

	// -- the timing ------------------------------------------------------------------------------------------------------

	/// <summary>What the file's times are multiplied by (mpv's <c>sub-speed</c>): 1, or a known frame-rate mismatch's (<see cref="SubtitleTiming"/>).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSubtitleTiming), nameof(SubtitleTimingText))]
	public partial double SubtitleScale { get; set; } = 1;

	/// <summary>The timing is not the file's own: Reset has something to undo.</summary>
	public bool HasSubtitleTiming => SubtitleDelay != 0 || SubtitleScale != 1;

	/// <summary>The value as every place shows it (1.22): "1.2 s later", "Original", or "1.2 s later, made for 25 fps".</summary>
	public string SubtitleTimingText => SubtitleDelays.Describe(SubtitleDelay, SubtitleSync.RatesOf(SubtitleScale)?.File);

	private Task SetTiming(double scale, double seconds)
	{
		var value = SubtitleDelays.Clamp(seconds);
		if (scale == SubtitleScale && value == SubtitleDelay)
		{
			return Task.CompletedTask;
		}

		SubtitleScale = scale;
		SubtitleDelay = value;
		_delayFromSync &= HasSubtitleTiming;
		return _send(Bridge.Commands.SetSubtitleDelay, BridgeCommands.SubtitleDelay(value, scale));
	}

	/// <summary>Both Resets: the file's own times again, and the lines matched so far forgotten.</summary>
	public Task ResetSubtitleTiming()
	{
		NotifyActivity();
		_points.Clear();
		ClearPresses();
		SyncMessage = "";
		return SetTiming(1, 0);
	}

	// -- sync ------------------------------------------------------------------------------------------------------------

	private readonly List<SubtitleSyncPoint> _points = [];
	private double? _heardAt;
	private double? _shownAt;
	private int? _syncTrack;
	private string? _mediaSourceId;
	private string? _playSessionId;
	private IReadOnlyList<SubtitleCue> _cues = [];
	private (SubtitleTextAsk Ask, double Offset)? _cuesOf;
	private double _streamOffset;
	private bool _delayFromSync;

	/// <summary>A line was marked as heard, and waits for its second half.</summary>
	[ObservableProperty]
	public partial bool IsHeardMarked { get; set; }

	/// <summary>A line was marked as shown, and waits for its second half.</summary>
	[ObservableProperty]
	public partial bool IsShownMarked { get; set; }

	/// <summary>What the last press did, or what to do next.</summary>
	[ObservableProperty]
	public partial string SyncMessage { get; set; } = "";

	/// <summary>The lines around the moment a line was heard; empty until then.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<SubtitleLineChoice> SubtitleLines { get; set; } = [];

	/// <summary>Of <see cref="SubtitleLines"/>, the one the list opens at: the line before the one nearest the press.</summary>
	public SubtitleLineChoice? FirstLineInView { get; private set; }

	/// <summary>Whether the lines can be picked from: reading, why not, or how.</summary>
	[ObservableProperty]
	public partial string LinesNote { get; set; } = "";

	/// <summary>A subtitle is showing that can be moved (one the server burns in, or none, can't).</summary>
	private BridgeTrack? ShowingTrack => _subtitleTracks.FirstOrDefault(t => t.Index == _subtitleIndex);

	/// <summary>
	/// Where the video is. All of this is in the item's time, which a restart of the stream elsewhere doesn't move: the lines are put on it
	/// as they are read (<see cref="LoadLines"/>), and the backend turns the timing into the stream's own (docs/BRIDGE.md §4).
	/// </summary>
	private double VideoSeconds => TimeSpan.FromTicks(CurrentPosition(_now())).TotalSeconds;

	private double StreamOffset => StreamOffsetOf?.Invoke(_playSessionId) ?? 0;

	/// <summary>"I hear it": a line is being said now.</summary>
	public Task MarkHeard()
	{
		NotifyActivity();
		if (!CanSync())
		{
			return Task.CompletedTask;
		}

		_heardAt = VideoSeconds;
		IsHeardMarked = true;
		OfferLines();
		return Pressed();
	}

	/// <summary>"I see it": the same line is being shown now.</summary>
	public Task MarkShown()
	{
		NotifyActivity();
		if (!CanSync())
		{
			return Task.CompletedTask;
		}

		_shownAt = VideoSeconds;
		IsShownMarked = true;
		return Pressed();
	}

	private bool CanSync()
	{
		if (ShowingTrack is not null)
		{
			return true;
		}

		SyncMessage = "Turn subtitles on first.";
		return false;
	}

	private Task Pressed()
	{
		if (_heardAt is not { } heard || _shownAt is not { } shown)
		{
			SyncMessage = _heardAt is null ? "Now press “I hear it” when that line is said."
				: _cues.Count > 0 ? "Now press “I see it” when that line shows, or pick it below."
				: "Now press “I see it” when that line shows.";
			return Task.CompletedTask;
		}

		ClearPresses();
		if (SubtitleSync.FromTaps(SubtitleDelay, heard, shown) is not { } delay)
		{
			SyncMessage = "Those two were too far apart to be one line. Try again.";
			return Task.CompletedTask;
		}

		// the line that had just come up is known when the text is: where it was said counts towards the frame rate too
		var file = (shown - SubtitleDelay) / SubtitleScale;
		var line = _cues.LastOrDefault(c => c.Start <= file);
		return line is not null && file - line.Start <= PressLag
			? Matched(line, SubtitleDelay + line.Start * SubtitleScale + heard - shown)
			: Apply(SubtitleScale, delay);
	}

	/// <summary>How late a press on a line coming up may be, in seconds.</summary>
	private const double PressLag = 1.0;

	/// <summary>The viewer picked the line they heard.</summary>
	public Task PickLine(SubtitleLineChoice choice)
	{
		ArgumentNullException.ThrowIfNull(choice);
		NotifyActivity();
		if (_heardAt is not { } heard)
		{
			return Task.CompletedTask;
		}

		ClearPresses();
		return Matched(choice.Cue, heard);
	}

	/// <summary>A line of the file and where it is said: the delay there, and the frame rate once two are far enough apart.</summary>
	private Task Matched(SubtitleCue line, double heard)
	{
		_points.RemoveAll(p => Math.Abs(p.LineStart - line.Start) < SubtitleSync.MinSpan / 10); // the same place again: the newer say counts
		_points.Add(new SubtitleSyncPoint(line.Start, heard));
		if (SubtitleSync.Fit(_points) is { } fit && SubtitleSync.Within(fit.Offset) is { } start)
		{
			SyncMessage = SubtitleSync.RatesOf(fit.Scale) is { } rates
				? $"This file was made for {rates.File} fps and the video runs at {rates.Video}. The subtitles now follow the video to the end."
				: $"In sync: {Say(start)}, and the frame rate matches.";
			return Synced(fit.Scale, start);
		}

		var far = _points.Max(p => p.LineStart) - _points.Min(p => p.LineStart) >= SubtitleSync.MinSpan;
		if (SubtitleSync.Within(heard - line.Start * SubtitleScale) is not { } delay)
		{
			_points.Remove(new SubtitleSyncPoint(line.Start, heard));
			SyncMessage = "That line is over 30 seconds away. This file may be for another cut of the video.";
			return Task.CompletedTask;
		}

		if (far)
		{
			// no known frame rate explains them: a slip, or another cut. The latest is right for this part
			_points.RemoveRange(0, _points.Count - 1);
			SyncMessage = $"In sync here: {Say(delay)}. It was off by another amount earlier, so this file may be for another cut.";
			return Synced(SubtitleScale, delay);
		}

		return Apply(SubtitleScale, delay);
	}

	private Task Apply(double scale, double delay)
	{
		SyncMessage = $"In sync here: {Say(delay)}. If it drifts, do this again 10 minutes or more from here.";
		return Synced(scale, delay);
	}

	/// <summary>A timing worked out from this file's lines: it goes with the file (<see cref="NoteSubtitleTrack"/>).</summary>
	private Task Synced(double scale, double delay)
	{
		_delayFromSync = scale != 1 || SubtitleDelays.Clamp(delay) != 0;
		return SetTiming(scale, delay);
	}

	private static string Say(double delay) => delay == 0 ? "no change needed" : SubtitleDelays.Describe(delay);

	private void ClearPresses()
	{
		_heardAt = _shownAt = null;
		IsHeardMarked = IsShownMarked = false;
		SubtitleLines = [];
	}

	// -- the track's text --------------------------------------------------------------------------------------------------

	private SubtitleTextAsk? TextAsk => ShowingTrack is { } track && Guid.TryParse(ItemId, out var id)
		? new SubtitleTextAsk(id, _mediaSourceId, _playSessionId, track.Index) : null;

	/// <summary>Reads the showing track's lines, once per track and play session, while the panel is open.</summary>
	private async Task LoadLines()
	{
		if (TextAsk is not { } ask)
		{
			_cues = [];
			_cuesOf = null;
			LinesNote = "";
			return;
		}

		var of = (ask, StreamOffset);
		if (of == _cuesOf)
		{
			return;
		}

		_cuesOf = of;
		_cues = [];
		if (IsPicture(ShowingTrack?.Codec))
		{
			LinesNote = "This track is pictures, not text, so its lines can’t be listed. The two buttons work.";
			return;
		}

		LinesNote = "Reading this track’s lines…";
		var text = SubtitleTextOf is { } read ? await read(ask) : null;
		var cues = text is null ? [] : await Task.Run(() => SubtitleCues.Parse(text));
		if (of != _cuesOf)
		{
			return; // another track, item or stream by now
		}

		// a stream that starts part-way has the lines on its own clock
		_cues = of.StreamOffset == 0 ? cues : [.. cues.Select(c => c with { Start = c.Start + of.StreamOffset, End = c.End + of.StreamOffset })];
		LinesNote = cues.Count > 0 ? "" : "This track’s lines couldn’t be read. The two buttons work.";
		OfferLines();
	}

	private void OfferLines()
	{
		if (_heardAt is not { } heard || _cues.Count == 0)
		{
			return;
		}

		// by the file's own clock: with a frame-rate mismatch the delay there is not the one at the start
		var file = (heard - SubtitleDelay) / SubtitleScale;
		List<SubtitleLineChoice> lines = [.. SubtitleCues.Near(_cues, file, count: LinesOffered)
			.Select(c => new SubtitleLineChoice(c, FormatTime(TimeSpan.FromSeconds(c.Start * SubtitleScale + SubtitleDelay))))];
		FirstLineInView = lines[Math.Max(0, lines.IndexOf(lines.MinBy(l => Math.Abs(l.Cue.Start - file))!) - 1)];
		SubtitleLines = lines;
	}

	private static bool IsPicture(string? codec) => codec?.ToLowerInvariant() is
		"pgs" or "pgssub" or "hdmv_pgs_subtitle" or "dvdsub" or "dvd_subtitle" or "dvbsub" or "dvb_subtitle" or "xsub" or "vobsub";

	// -- another item, track or stream -------------------------------------------------------------------------------------

	/// <summary>
	/// The <c>state</c>'s stream (<see cref="OnState"/>, before its tracks). A restart keeps the timing, the lines matched and, on Silo, the
	/// session; the stream's text and where it starts are new.
	/// </summary>
	private void NoteSubtitleStream(BridgeState state)
	{
		_mediaSourceId = state.MediaSourceId;
		var session = _playSessionId;
		_playSessionId = state.PlaySessionId;
		if (session != _playSessionId || _streamOffset != StreamOffset)
		{
			_streamOffset = StreamOffset;
			RereadLines();
		}
	}

	/// <summary>
	/// After any change of the tracks: another subtitle is another file, so a timing worked out for the last one goes (a delay the viewer
	/// set by hand stays, as before 1.21). Off, or not known yet, and then the same track again changes nothing.
	/// </summary>
	private void NoteSubtitleTrack()
	{
		if (_subtitleIndex is not (>= 0 and var index) || index == _syncTrack)
		{
			return;
		}

		var first = _syncTrack is null;
		_syncTrack = index;
		if (!first)
		{
			ForgetSync();
			if (_delayFromSync || SubtitleScale != 1)
			{
				_ = SetTiming(1, 0);
			}
		}

		RereadLines();
	}

	private void RereadLines()
	{
		if (IsSubtitleToolsOpen)
		{
			_ = LoadLines();
		}
	}

	private void ForgetSync()
	{
		_points.Clear();
		ClearPresses();
		SyncMessage = "";
	}

	/// <summary>Another item: its own subtitles, lines and results. Its timing starts plain (<see cref="OnItem"/>).</summary>
	private void ResetSubtitleTools()
	{
		ForgetSync();
		_delayFromSync = false;
		_syncTrack = null;
		_cues = [];
		_cuesOf = null;
		LinesNote = "";
		FoundSubtitles = [];
		FindMessage = "";
		_findRun++;
		IsFinding = false;
	}

	// -- find --------------------------------------------------------------------------------------------------------------

	private int _findRun;

	/// <summary>The search's results, best first.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<FoundSubtitle> FoundSubtitles { get; set; } = [];

	/// <summary>What the search or a pick came to.</summary>
	[ObservableProperty]
	public partial string FindMessage { get; set; } = "";

	/// <summary>A search or a pick is under way.</summary>
	[ObservableProperty]
	public partial bool IsFinding { get; set; }

	/// <summary>The Find button: asks the server's subtitle search for the item playing.</summary>
	public async Task Find()
	{
		NotifyActivity();
		if (IsFinding || !CanFindSubtitles || FindSubtitles is not { } find || ItemId is not { } item)
		{
			return;
		}

		var run = ++_findRun;
		IsFinding = true;
		FoundSubtitles = [];
		FindMessage = "Searching…";
		var findings = await find(item, ShowingTrack);
		if (run != _findRun)
		{
			return;
		}

		IsFinding = false;
		if (!findings.Result.Available)
		{
			FindMessage = "Subtitle search isn’t available here.";
			return;
		}

		FoundSubtitles = [.. findings.Result.Subtitles.Take(ResultsOffered).Select(Describe)];
		FindMessage = FoundSubtitles.Count > 0 ? $"{findings.Language}, best match first. Pick one to get it."
			: $"No {findings.Language} subtitles came back. The search may be off or busy: try again later.";
	}

	/// <summary>A result picked: the server fetches it and keeps it with the video.</summary>
	public async Task Get(FoundSubtitle found)
	{
		ArgumentNullException.ThrowIfNull(found);
		NotifyActivity();
		if (IsFinding || GetSubtitle is not { } get || ItemId is not { } item)
		{
			return;
		}

		var run = ++_findRun;
		IsFinding = true;
		FindMessage = $"Getting {found.Title}…";
		var there = await get(item, found.Info);
		if (run != _findRun)
		{
			return;
		}

		IsFinding = false;
		FindMessage = there
			? "Got it. It’s in Audio and subtitles the next time you play this."
			: "Asked for it, but it hasn’t turned up yet. Look in Audio and subtitles the next time you play this, or pick another.";
	}

	private static FoundSubtitle Describe(RemoteSubtitleInfo info)
	{
		List<string> facts = [];
		void Fact(bool? say, string words)
		{
			if (say == true)
			{
				facts.Add(words);
			}
		}

		Fact(info.IsHashMatch, "made for this file");
		Fact(info.Forced, "forced");
		Fact(info.HearingImpaired, "hearing impaired");
		Fact(info.MachineTranslated == true || info.AiTranslated == true, "machine translated");
		Fact(info.FrameRate > 0, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{info.FrameRate:0.###} fps"));
		Fact(info.DownloadCount > 0, string.Create(System.Globalization.CultureInfo.GetCultureInfo("en-US"), $"{info.DownloadCount:N0} downloads"));
		return new FoundSubtitle(info, string.IsNullOrWhiteSpace(info.Name) ? "Untitled subtitle" : info.Name.Trim(), string.Join(" · ", facts));
	}
}
