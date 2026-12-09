using System.Diagnostics;
using System.Xml.Linq;
using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.2 (the gate's simulated 2K monitor; the owner: "just simulate 2k"): the dev build's hook that maximises the window as on a
/// 2560 x 1440 monitor whatever the PC's displays are (<see cref="HarnessMonitor"/>), and that a release package carries none of it.
/// </summary>
public sealed class HarnessMonitorTests
{
	// the repository (FluentFin.sln is in its ui folder)
	private static string Repo => Path.GetDirectoryName(FlyleafEngineTests.RepoRoot)!;

	[Theory]
	[InlineData("2560x1392", false, 2560, 1392)]
	[InlineData(" 2560x1392 ", false, 2560, 1392)]
	[InlineData("3840X2112", false, 3840, 2112)]
	[InlineData("2560x1392", true, 0, 0)]       // a release package: never
	[InlineData(null, false, 0, 0)]
	[InlineData("", false, 0, 0)]
	[InlineData("real", false, 0, 0)]
	[InlineData("2560", false, 0, 0)]
	[InlineData("2560x1392x2", false, 0, 0)]
	[InlineData("-2560x1392", false, 0, 0)]
	[InlineData("200x1392", false, 0, 0)]       // under 320: not a monitor
	[InlineData("99999x1392", false, 0, 0)]
	public void TheWorkArea_IsReadOnlyInADevBuild_AndOnlyAsWxH(string? value, bool release, int width, int height)
	{
		var area = HarnessMonitor.Parse(value, release);
		if (width == 0)
		{
			Assert.Null(area);
		}
		else
		{
			Assert.Equal(new HarnessMonitor.Size(width, height), area);
		}
	}

	[Fact]
	public void MinMaxInfo_OnA1920Display_LetsANormalWindowTakeThe2560MonitorsSize()
	{
		// what Windows offers on the 1920 x 1080 virtual display: a normal window stops at about the display's size
		var info = new HarnessMonitor.MINMAXINFO
		{
			ptMaxSize = new() { X = 1936, Y = 1048 },
			ptMaxPosition = new() { X = -8, Y = -8 },
			ptMinTrackSize = new() { X = 500, Y = 500 },
			ptMaxTrackSize = new() { X = 1940, Y = 1100 },
		};
		HarnessMonitor.Fill(ref info, new(2560, 1392));
		Assert.True(info.ptMaxTrackSize.X >= 2576 && info.ptMaxTrackSize.Y >= 1408, $"{info.ptMaxTrackSize.X} x {info.ptMaxTrackSize.Y}");
		Assert.Equal((1936, 1048, -8, -8), (info.ptMaxSize.X, info.ptMaxSize.Y, info.ptMaxPosition.X, info.ptMaxPosition.Y)); // Windows keeps a maximise in its monitor anyway
		Assert.Equal((500, 500), (info.ptMinTrackSize.X, info.ptMinTrackSize.Y)); // the app's MinWidth and MinHeight stay

		// a bigger display's track size is kept (never smaller than what Windows allows)
		var big = new HarnessMonitor.MINMAXINFO { ptMaxTrackSize = new() { X = 6420, Y = 1460 } };
		HarnessMonitor.Fill(ref big, new(2560, 1392));
		Assert.Equal((6420, 1460), (big.ptMaxTrackSize.X, big.ptMaxTrackSize.Y));
	}

	[Fact]
	public void OnlyAMaximiseThatMissesTheWorkArea_IsMadeTheSimulatedOne()
	{
		var area = new HarnessMonitor.Size(2560, 1392);
		// maximised on a 1920 x 1080 monitor (all monitors off, or a side one): simulated
		Assert.True(HarnessMonitor.Simulates(maximised: true, framed: true, new(1920, 1032), area));
		// on a bigger monitor too: the gate wants the 2560 one's size, not more
		Assert.True(HarnessMonitor.Simulates(maximised: true, framed: true, new(3840, 2112), area));
		// maximised on the 2560 monitor: it is that already, and stays maximised
		Assert.False(HarnessMonitor.Simulates(maximised: true, framed: true, new(2560, 1392), area));
		// a normal window (any size), and full screen (no sizing frame): left alone
		Assert.False(HarnessMonitor.Simulates(maximised: false, framed: true, new(1264, 712), area));
		Assert.False(HarnessMonitor.Simulates(maximised: true, framed: false, new(1920, 1080), area));
	}

	[Fact]
	public void TheSimulatedWindow_HasTheWorkAreaAsItsClientArea_AtTheMonitorsCorner()
	{
		var area = new HarnessMonitor.Size(2560, 1392);
		// a normal WinUI window with its title bar in the client area: 8 px of frame left, right and bottom, none on top
		var window = new HarnessMonitor.Box(100, 100, 1380, 820);
		var client = new HarnessMonitor.Box(108, 100, 1372, 812);
		Assert.Equal(new HarnessMonitor.Box(-8, 0, 2568, 1400), HarnessMonitor.Place(window, client, (0, 0), area));
		// on the side monitor at 2560,235: its work area's corner
		Assert.Equal(new HarnessMonitor.Box(2552, 235, 5128, 1635), HarnessMonitor.Place(window, client, (2560, 235), area));
		// another frame (150 %: 12 px, a 1 px top line) is measured, not assumed
		var thick = HarnessMonitor.Place(new(0, 0, 1000, 700), new(12, 1, 988, 688), (-1920, 357), area);
		Assert.Equal(new HarnessMonitor.Box(-1932, 356, 652, 1761), thick);
		Assert.Equal((2584, 1405), (thick.Width, thick.Height));
	}

	/// <summary>
	/// A release package's build leaves the hook out: the file isn't compiled (FluentFinMpvRelease) and MainWindow's call is compiled
	/// out (NIXIE_RELEASE); tools\release\verify-package.ps1 checks the package's Nixie.dll for it.
	/// </summary>
	[Fact]
	public void AReleaseBuild_LeavesTheHookOut()
	{
		var project = XDocument.Load(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "FluentFin.csproj"));
		static bool ReleaseOnly(XElement e) => (string?)e.Parent?.Attribute("Condition") == "'$(FluentFinMpvRelease)' == 'true'";
		Assert.Contains(project.Descendants("Compile"), e => (string?)e.Attribute("Remove") == @"Services\HarnessMonitor.cs" && ReleaseOnly(e));
		Assert.Contains(project.Descendants("DefineConstants"), e => e.Value.Contains("NIXIE_RELEASE", StringComparison.Ordinal) && ReleaseOnly(e));

		var window = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "MainWindow.xaml.cs")).Replace("\r\n", "\n");
		var call = window.IndexOf("HarnessMonitor.Attach(this);", StringComparison.Ordinal);
		Assert.True(call > 0, "MainWindow attaches the hook");
		Assert.Equal(1, window.Split("HarnessMonitor.").Length - 1); // the one call, nowhere else
		var opened = window.LastIndexOf("#if !NIXIE_RELEASE", call, StringComparison.Ordinal);
		var closed = window.IndexOf("#endif", call, StringComparison.Ordinal);
		Assert.True(opened >= 0 && closed > call && window.IndexOf("#endif", opened, StringComparison.Ordinal) == closed, "the call is inside #if !NIXIE_RELEASE");

		var verify = File.ReadAllText(Path.Combine(Repo, "tools", "release", "verify-package.ps1"));
		Assert.Contains("Find-DevHookTraces (Join-Path $app 'Nixie.dll')", verify, StringComparison.Ordinal);
	}

	/// <summary>
	/// 1.12.3 (the rows review): the simulated monitor was on for every harness run (run-offscreen.ps1's default). The real monitor is
	/// the default now, and only the gate entries that need the 2560 monitor's size at "max" ask for it, in their Env.
	/// </summary>
	[Fact]
	public void TheHarnessRunsOnTheRealMonitor_ButForTheEntriesThatNeedThe2560MonitorsSize()
	{
		var runner = File.ReadAllText(Path.Combine(Repo, "tools", "ui-harness", "run-offscreen.ps1"));
		Assert.Contains("[string]$Monitor = $(if ($env:NIXIE_HARNESS_MONITOR) { $env:NIXIE_HARNESS_MONITOR } else { 'real' })", runner, StringComparison.Ordinal);

		var asking = new List<string>();
		foreach (var file in Directory.GetFiles(Path.Combine(Repo, "tools", "gate", "manifest"), "*.psd1"))
		{
			var text = string.Join('\n', File.ReadAllLines(file).Where(line => !line.TrimStart().StartsWith('#'))); // the entries, not their notes
			var ids = System.Text.RegularExpressions.Regex.Matches(text, @"\bId\s*=\s*'([^']+)'");
			foreach (System.Text.RegularExpressions.Match ask in System.Text.RegularExpressions.Regex.Matches(text, @"NIXIE_HARNESS_MONITOR\s*=\s*'([^']+)'"))
			{
				Assert.Equal("2560x1392", ask.Groups[1].Value);
				asking.Add(ids.Last(x => x.Index < ask.Index).Groups[1].Value); // the entry it is in
			}
		}

		Assert.Equal(["monitor2k", "rows", "rows190"], asking.Order(StringComparer.Ordinal));
	}

	/// <summary>verify-package's scan finds the hook in a dev build's Nixie.dll (this test's own), and nothing in a file without it.</summary>
	[Fact]
	public void ThePackagesScan_FindsTheHookInADevBuild_AndNothingWithoutIt()
	{
		var dll = typeof(HarnessMonitor).Assembly.Location;
		Assert.Equal("NIXIE_HARNESS_WORKAREA (UTF-16)|HarnessMonitor (UTF-8)", Scan(dll));

		var dir = Directory.CreateTempSubdirectory("nixie-dev-hooks-");
		try
		{
			var clean = Path.Combine(dir.FullName, "clean.dll");
			File.WriteAllBytes(clean, [.. System.Text.Encoding.UTF8.GetBytes("NIXIE_HARNESS_POINTER HarnessPointer"), 0, 1, 2]);
			Assert.Equal("", Scan(clean));
		}
		finally
		{
			dir.Delete(recursive: true);
		}
	}

	private static string Scan(string dll)
	{
		var start = new ProcessStartInfo("powershell.exe")
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
		};
		var script = Path.Combine(Repo, "tools", "release", "dev-hooks.ps1");
		foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", $"$ErrorActionPreference = 'Stop'; . '{script}'; @(Find-DevHookTraces '{dll}') -join '|'" })
		{
			start.ArgumentList.Add(arg);
		}

		using var process = Process.Start(start)!;
		var output = process.StandardOutput.ReadToEnd();
		var error = process.StandardError.ReadToEnd();
		Assert.True(process.WaitForExit(60_000), "powershell did not end");
		Assert.True(process.ExitCode == 0, error);
		return output.Trim();
	}
}
