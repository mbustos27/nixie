using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.21: the mini player's sizing stays wired the way its rules say. The page cannot run without a window, so these read its source:
/// where the kept size may be written (only the user's own acts), what the drag's hot path may not do, and the parts Narrator and the harness rely on.
/// </summary>
public sealed class MiniSizePageTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string Find(params string[] parts)
	{
		var relative = Path.Combine(["ui", "FluentFin", .. parts]);
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, relative);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(relative);
	}

	private static string Page() => File.ReadAllText(Find("Views", "VideoPlayerPage.MiniPlayer.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);

	/// <summary>The method a line of the source is in (the nearest "private/public ... Name(" line above it).</summary>
	private static string MethodOf(string code, int index)
	{
		var before = code[..index];
		var match = Regex.Matches(before, @"^\t(?:private|public|internal)[^\n=;]*?\b(\w+)\([^\n]*\)\n", RegexOptions.Multiline).LastOrDefault();
		return match?.Groups[1].Value ?? "?";
	}

	/// <summary>One method's text, from its name to its closing brace.</summary>
	private static string Body(string code, string name)
	{
		var start = code.IndexOf($" {name}(", StringComparison.Ordinal);
		Assert.True(start > 0, name);
		var end = code.IndexOf("\n\t}\n", start, StringComparison.Ordinal);
		return code[start..end];
	}

	[Fact]
	public void TheKeptSize_IsWrittenOnlyByTheUsersOwnActs()
	{
		var code = Page();
		var sites = Regex.Matches(code, @"\.UserSized\(").Select(m => MethodOf(code, m.Index)).Order().ToArray();
		// the user's own acts only: a drop of a resize the user made, and the size key, a step and the wheel. Never Windows' snap or a minimize
		// (OnMiniConvergeTick), a window found on another monitor (RefitMini), the aspect, DPI, display, standby, pausing or a new video.
		Assert.Equal(["EndMiniDrag", "SizeMiniFromControls"], sites);
		foreach (var quiet in new[] { "OnMiniAspect", "MiniScaleChanged", "OnMiniRefitTick", "ApplyEnter", "LeaveMini", "OnMiniConvergeTick", "RefitMini", "ScheduleMiniConverge" })
		{
			var start = code.IndexOf($" {quiet}(", StringComparison.Ordinal);
			Assert.True(start > 0, quiet);
			var end = code.IndexOf("\n\t}\n", start, StringComparison.Ordinal);
			Assert.DoesNotContain("UserSized(", code[start..end]);
		}
	}

	[Fact]
	public void TheDragsHotPath_DoesNoCallIntoXamlTheInputStackOrALog()
	{
		var code = Page();
		var start = code.IndexOf("case WM_SIZING:", StringComparison.Ordinal);
		var end = code.IndexOf("case WM_GETMINMAXINFO", start, StringComparison.Ordinal);
		var hot = code[start..end];
		foreach (var banned in new[] { "Work()", "Scale()", "TryEnqueue", "Log", "SetMiniDragRegion", "await ", "MoveAndResize", "XamlRoot", "ViewModel" })
		{
			Assert.DoesNotContain(banned, hot);
		}

		Assert.DoesNotContain("ScheduleMiniDragRegion", hot); // the caption area is set once, at the drop (EndMiniDrag), not during the drag
		Assert.Contains("SetMiniDragRegion()", Body(code, "EndMiniDrag"));
		var locked = code[code.IndexOf("private PixelRect LockMiniDrag", StringComparison.Ordinal)..];
		locked = locked[..locked.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.Contains("_miniDragWork", locked); // the work area and scale read once when the drag began
		Assert.DoesNotContain("Work()", locked);
	}

	[Fact]
	public void TheSizingNeverTalksToTheBridge()
	{
		var code = Page();
		Assert.DoesNotContain("Bridge", code);
		Assert.DoesNotContain("SendCommand", code);
	}

	[Fact]
	public void EveryMessageThatChangesTheEnvironment_ReFitsInsteadOfWriting()
	{
		var code = Page();
		foreach (var message in new[] { "WM_DISPLAYCHANGE", "WM_DPICHANGED", "WM_SETTINGCHANGE", "WM_POWERBROADCAST", "WM_GETMINMAXINFO", "WM_ENTERSIZEMOVE", "WM_EXITSIZEMOVE", "WM_WINDOWPOSCHANGED" })
		{
			Assert.Contains($"case {message}", code);
		}

		Assert.Contains("if (!AltOrShiftHeld())", code); // Alt or Shift while dropping turns the snap off

		// each message does what its name says, and the handlers it reaches (not just that the words are there)
		var proc = Body(code, "MiniWindowProc");
		Assert.Matches(@"case WM_ENTERSIZEMOVE:\s+BeginMiniDrag\(\);", proc);
		Assert.Matches(@"case WM_EXITSIZEMOVE:\s+DispatcherQueue\.TryEnqueue\(EndMiniDrag\);", proc);
		Assert.Matches(@"case WM_WINDOWPOSCHANGED:\s+ScheduleMiniConverge\(\);", proc);
		Assert.Matches(@"case WM_DISPLAYCHANGE:\s+DispatcherQueue\.TryEnqueue\(\(\) => RefitMiniLater\(", proc);
		Assert.Matches(@"case WM_SETTINGCHANGE when \(int\)wParam == SPI_SETWORKAREA:\s+DispatcherQueue\.TryEnqueue\(\(\) => RefitMiniLater\(", proc);
		Assert.Matches(@"case WM_DPICHANGED:\s+DispatcherQueue\.TryEnqueue\(MiniScaleChanged\);", proc);
		Assert.Matches(@"case WM_POWERBROADCAST when .*\s+DispatcherQueue\.TryEnqueue\(\(\) => RefitMiniLater\(", proc);
		Assert.Contains("MiniPlayerGeometry.WindowLimits(", proc);
		Assert.Contains("MiniPlayerGeometry.LockAspect(", Body(code, "LockMiniDrag"));
	}

	[Fact]
	public void WindowsOwnResizes_AreFittedBackToTheKeptSize_NeverKept()
	{
		var code = Page();
		var tick = Body(code, "OnMiniConvergeTick");
		Assert.DoesNotContain("UserSized(", tick);
		Assert.DoesNotContain("LockAspect(", tick); // it reads no new size off the window
		Assert.Contains("IsIconic(", tick); // a minimized window (160x28) is nobody's size
		Assert.Contains("MiniConverge.Target(", tick);
		Assert.Contains("RefitMini(", tick);
	}

	[Fact]
	public void TheSizePaths_WriteTheSettingsOnlyThroughTheDebouncedSave()
	{
		var code = Page();
		foreach (var path in new[] { "RefitMini", "SizeMiniFromControls", "EndMiniDrag", "OnMiniConvergeTick", "ApplyEnter" })
		{
			var body = Body(code, path);
			Assert.DoesNotMatch(@"(?<!Soon)\bSaveMini\(\)", body); // never a synchronous write on the UI thread per change
		}

		var soon = Body(code, "SaveMiniSoon");
		Assert.DoesNotContain("SaveMini();", soon); // handed to the delayed writer, never called here
		Assert.Contains("_miniWriter.Changed();", soon);
		Assert.Contains("SaveMiniSoon()", Body(code, "SizeMiniFromControls"));
		Assert.Contains("SaveMiniSoon()", Body(code, "EndMiniDrag"));
		var leave = Body(code, "LeaveMini");
		Assert.Contains("_miniWriter?.Flush()", leave);
		Assert.Contains("SaveMini()", leave); // what waits is written on the way out (the window's close leaves first)
		Assert.Contains("App.IsClosing", Body(code, "OnMiniSaveTick"));
	}

	[Fact]
	public void ADrop_CarriesNoSizeToAnotherMonitor_AndKeepsTheFrameGapAndAspectItHad()
	{
		var code = Page();
		var drop = Body(code, "EndMiniDrag");
		Assert.True(drop.IndexOf("MeasureMiniGap()", StringComparison.Ordinal) is > 0 and var measure && measure < drop.IndexOf("UserSized(", StringComparison.Ordinal),
			"a drop on a monitor of another scale measures its frame gap before it keeps a size");
		Assert.DoesNotMatch(@"UserSized\([^)]*_miniMonitor", drop);
		Assert.Contains("_miniDragAspect", Body(code, "BeginMiniDrag"));
		Assert.Contains("_miniDragAspect", Body(code, "LockMiniDrag"));
		Assert.Contains("TraceSuspended = true", Body(code, "BeginMiniDrag")); // no log line per frame during a drag
		Assert.Contains("MiniPlayerGeometry.FrameGap(", Body(code, "MeasureMiniGap"));
	}

	[Fact]
	public void WhileMinimized_NothingIsMeasuredOrRefitted()
	{
		var code = Page();
		var gap = Body(code, "MeasureMiniGap");
		Assert.True(gap.IndexOf("IsIconic(_miniHwnd)", StringComparison.Ordinal) is > 0 and var early && early < gap.IndexOf("AppWindow.Size", StringComparison.Ordinal));
		var refit = Body(code, "RefitMini");
		Assert.True(refit.IndexOf("IsIconic(_miniHwnd)", StringComparison.Ordinal) is > 0 and var guard && guard < refit.IndexOf("ApplyMiniRect(", StringComparison.Ordinal));
	}

	[Fact]
	public void TheAnchorCorner_IsChosenByADropOrTheKeptPlace_NotByASizeChange()
	{
		var code = Page();
		Assert.Contains("_miniAnchor = MiniPlayerGeometry.AnchorOf(rect, work);", Body(code, "EndMiniDrag"));
		Assert.Contains("model.UserMoved(monitor, x, y, _miniAnchor);", Body(code, "EndMiniDrag"));
		Assert.DoesNotContain("_miniAnchor =", Body(code, "SizeMiniFromControls"));
		Assert.Contains("InsetOf(_miniHwnd, now), _miniAnchor)", Body(code, "RefitMini"));
		var enter = Body(code, "ApplyEnter");
		Assert.Contains("model.MonitorFor(", enter); // the monitor it was last put on
		Assert.True(enter.IndexOf("appWindow.MoveAndResize(", StringComparison.Ordinal) is > 0 and var move && move < enter.IndexOf("var scale = Scale();", StringComparison.Ordinal));
		Assert.Contains("MiniPlayerGeometry.Landing(onto.Work)", enter); // 1.21.1: wholly on that monitor, never by its corner alone
		Assert.DoesNotContain("_miniMonitor != bigOn", enter); // the monitor it is on too: a window over two shrank onto the other
	}

	[Fact]
	public void TheBars_FourButtonsAndTheTime_HaveNamesAndKeysForNarrator()
	{
		var doc = XDocument.Load(Find("Controls", "MpvPlayerControls.xaml"));
		XElement Named(string name) => doc.Descendants().Single(e => (string?)e.Attribute(X + "Name") == name);
		static string? Auto(XElement e, string what) => (string?)e.Attribute("AutomationProperties." + what);
		Assert.Equal("Mini player size", Auto(Named("MiniSizeButton"), "Name"));
		Assert.Equal("T", Auto(Named("MiniSizeButton"), "AcceleratorKey"));
		Assert.Equal("Back to full", Auto(Named("MiniRestoreButton"), "Name"));
		Assert.Equal("Close and go back", Auto(Named("MiniCloseButton"), "Name"));
		var time = Named("MiniTime");
		Assert.Equal("CharacterEllipsis", (string?)time.Attribute("TextTrimming")); // the time is trimmed, never overflows
		Assert.Equal("1", (string?)time.Attribute("MaxLines"));
		var columns = Named("MiniBar").Elements().First(e => e.Name.LocalName == "Grid.ColumnDefinitions").Elements().ToArray();
		Assert.Equal(6, columns.Length);
		Assert.Equal(["Auto", "*", "Auto", "Auto", "Auto", "Auto"], columns.Select(c => (string)c.Attribute("Width")!).ToArray());
		// all four buttons are in the one style (the 44 px circles)
		Assert.All(new[] { "MiniPlayPauseButton", "MiniSizeButton", "MiniRestoreButton", "MiniCloseButton" }, n => Assert.Equal("{StaticResource PlayerButton}", (string?)Named(n).Attribute("Style")));
	}

	[Fact]
	public void SettingsPlayback_HasTheMiniPlayerSizeCard()
	{
		var xaml = File.ReadAllText(Find("Views", "SettingsPage.xaml"));
		var card = xaml[xaml.IndexOf("x:Name=\"MiniSizeCard\"", StringComparison.Ordinal)..];
		card = card[..card.IndexOf("</ctk:SettingsCard>", StringComparison.Ordinal)];
		Assert.Contains("MiniSize.Choices", card);
		Assert.Contains("AutomationProperties.Name=\"{x:Bind MiniSize.Header}\"", card);
		Assert.True(xaml.IndexOf("MiniSizeCard", StringComparison.Ordinal) > xaml.IndexOf("Text=\"Playback\"", StringComparison.Ordinal));
	}

	[Fact]
	public void TheWheel_ResizesOnlyWithCtrl_InTheMiniPlayer()
	{
		var code = File.ReadAllText(Find("Controls", "MpvPlayerControls.xaml.cs"));
		Assert.Contains("controls.IsMini && e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control)", code);
		var mini = File.ReadAllText(Find("Controls", "MpvPlayerControls.Mini.cs"));
		Assert.Contains("e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control)", mini);
	}

	/// <summary>The mini player hides "Skip this every episode?", so Narrator hears it only once it shows: at once in full, or back from mini.</summary>
	[Fact]
	public void TheSkipQuestion_IsReadOnlyWhileItShows()
	{
		var changed = Body(File.ReadAllText(Find("Controls", "MpvPlayerControls.Skip.cs")).Replace("\r\n", "\n", StringComparison.Ordinal), "OnSkipPropertyChanged");
		Assert.Contains("nameof(MpvControlsViewModel.IsMini)", changed);
		Assert.Contains("IsSuggestionVisible: true, IsMini: false", changed);
	}
}
