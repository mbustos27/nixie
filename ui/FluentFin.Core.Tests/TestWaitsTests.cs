using System.Diagnostics;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.23.12: a program a test runs has a limit that ends the wait (<see cref="TestWaits.Run"/>).</summary>
public sealed class TestWaitsTests
{
	private static ProcessStartInfo PowerShell(string command)
	{
		var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
		foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", command })
		{
			start.ArgumentList.Add(arg);
		}

		return start;
	}

	[WindowsFact(NeedsWindows.PowerShell)]
	public void AProgramThatDoesNotEnd_FailsTheTestAtItsLimit()
	{
		var watch = Stopwatch.StartNew();
		var failed = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => TestWaits.Run(PowerShell("Start-Sleep -Seconds 60"), seconds: 2));

		Assert.Contains("powershell.exe did not end in 2 s", failed.Message, StringComparison.Ordinal);
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(40), $"{watch.Elapsed}");
	}

	[Fact]
	public void AProgramHasThreeMinutes_UnlessItsTestSaysOtherwise() => // a git took over 60 s on a busy machine
		Assert.Equal(180, typeof(TestWaits).GetMethod(nameof(TestWaits.Run))!.GetParameters()[1].DefaultValue);

	[WindowsFact(NeedsWindows.PowerShell)]
	public void AProgramThatFillsItsErrorOutputFirst_IsReadToItsEnd()
	{
		// more than a pipe holds, written before anything on the other output
		var (code, output, error) = TestWaits.Run(PowerShell("[Console]::Error.Write('e' * 200000); [Console]::Out.Write('done'); exit 3"));

		Assert.Equal((3, "done", 200_000), (code, output, error.Length));
	}
}
