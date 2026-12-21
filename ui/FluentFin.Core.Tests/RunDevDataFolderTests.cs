using System.Diagnostics;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.5: run-dev.ps1 starts the dev build on its own data folder (%LOCALAPPDATA%\Nixie-dev, or -DataDir, or
/// FLUENTFIN_MPV_DATA_DIR), never the installed copy's unless -SharedData asks for it. Before, it shared
/// %LOCALAPPDATA%\Nixie (its saved sign-ins, settings and logs), while its help named the old FluentFinMpv folder. Run with
/// -DryRun (it says what it would start and does nothing else) and a scratch LOCALAPPDATA, so no real folder is named.
/// </summary>
public sealed class RunDevDataFolderTests : IDisposable
{
	private readonly DirectoryInfo _scratch = Directory.CreateTempSubdirectory("nixie-rundev-");

	public void Dispose() => _scratch.Delete(recursive: true);

	private static string Root()
	{
		var root = AppContext.BaseDirectory;
		while (root is not null && !File.Exists(Path.Combine(root, "run-dev.ps1")))
		{
			root = Path.GetDirectoryName(root);
		}

		Assert.NotNull(root);
		return root!;
	}

	private string LocalAppData => Path.Combine(_scratch.FullName, "local");

	private string DryRun(string? dataDirVariable, params string[] arguments) => Run(dataDirVariable, thenTheShellsVariable: false, arguments);

	/// <summary>
	/// -DryRun in the shell's own process (powershell -Command "&amp; run-dev.ps1 ...", as .\run-dev.ps1 runs in the user's
	/// shell), then "Shell after: " and the shell's FLUENTFIN_MPV_DATA_DIR.
	/// </summary>
	private string DryRunThenTheShellsVariable(string? dataDirVariable, params string[] arguments) => Run(dataDirVariable, thenTheShellsVariable: true, arguments);

	private string Run(string? dataDirVariable, bool thenTheShellsVariable, string[] arguments)
	{
		// never a script without -DryRun or with an unknown parameter let through: it would close the dev build, build and start it
		var path = Path.Combine(Root(), "run-dev.ps1");
		var script = File.ReadAllText(path);
		Assert.Contains("[CmdletBinding(", script);
		Assert.Contains("[switch]$DryRun", script);
		var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
		IEnumerable<string> command = thenTheShellsVariable
			? ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
				string.Join(' ', new[] { "&", Quoted(path), "-DryRun" }.Concat(arguments.Select(a => a.StartsWith('-') ? a : Quoted(a))))
					+ $"; Write-Host ('Shell after: ' + $env:{KnownFolders.DataDirVariable})"]
			: new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", path, "-DryRun" }.Concat(arguments);
		foreach (var arg in command)
		{
			start.ArgumentList.Add(arg);
		}

		start.Environment["LOCALAPPDATA"] = LocalAppData;
		start.Environment.Remove(KnownFolders.DataDirVariable);
		if (dataDirVariable is not null)
		{
			start.Environment[KnownFolders.DataDirVariable] = dataDirVariable;
		}

		using var process = Process.Start(start)!;
		var stdout = process.StandardOutput.ReadToEndAsync();
		var stderr = process.StandardError.ReadToEnd();
		Assert.True(process.WaitForExit(60_000), "powershell did not end");
		var all = stdout.Result + stderr;
		Assert.True(process.ExitCode == 0, "run-dev.ps1 -DryRun failed: " + all);
		return all;
	}

	private static string Quoted(string text) => "'" + text.Replace("'", "''") + "'";

	private static string Started(string output) => Line(output, "Would start: ");

	private static string Line(string output, string start) =>
		output.Split('\n').Select(l => l.TrimEnd('\r')).Single(l => l.StartsWith(start, StringComparison.Ordinal));

	/// <summary>The arguments Nixie gets from the "Would start: " line, as Windows splits them (Nixie.exe ends the path).</summary>
	private static string[] ArgumentsNixieGets(string output)
	{
		var started = Started(output);
		var afterExe = started.IndexOf("Nixie.exe", StringComparison.Ordinal) + "Nixie.exe".Length;
		// a first word of its own: Windows reads the program name by other rules
		var argv = CommandLineToArgvW("x" + started[afterExe..], out var count);
		Assert.NotEqual(0, argv);
		try
		{
			return [.. Enumerable.Range(1, count - 1).Select(i => System.Runtime.InteropServices.Marshal.PtrToStringUni(System.Runtime.InteropServices.Marshal.ReadIntPtr(argv, i * IntPtr.Size))!)];
		}
		finally
		{
			LocalFree(argv);
		}
	}

	[System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	private static extern nint CommandLineToArgvW(string commandLine, out int count);

	[System.Runtime.InteropServices.DllImport("kernel32.dll")]
	private static extern nint LocalFree(nint memory);

	[WindowsFact(NeedsWindows.PowerShell)]
	public void ByDefault_TheDevBuildGetsItsOwnDataFolder_NotTheInstalledCopys()
	{
		var said = DryRun(null);
		var own = Path.Combine(LocalAppData, "Nixie-dev");
		Assert.EndsWith($"Nixie.exe --data-dir \"{own}\"", Started(said));
		Assert.Contains($"Data: {own} (the dev build's own", said);
	}

	[WindowsFact(NeedsWindows.PowerShell)]
	public void TheSelfTest_IsOnTheSameOwnFolder()
	{
		var own = Path.Combine(LocalAppData, "Nixie-dev");
		Assert.EndsWith($"Nixie.exe --mpv-selftest --data-dir \"{own}\"", Started(DryRun(null, "-SelfTest")));
	}

	[WindowsFact(NeedsWindows.PowerShell)]
	public void DataDir_IsPassedInFull_WithNoTrailingBackslash()
	{
		var folder = Path.Combine(_scratch.FullName, "a data folder");
		Assert.EndsWith($"Nixie.exe --data-dir \"{folder}\"", Started(DryRun(null, "-DataDir", folder + "\\")));
		// and it wins over the variable, as Nixie's own --data-dir does
		Assert.EndsWith($"Nixie.exe --data-dir \"{folder}\"", Started(DryRun(Path.Combine(_scratch.FullName, "other"), "-DataDir", folder)));
	}

	[WindowsFact(NeedsWindows.PowerShell)]
	public void TheVariable_IsLeftToNixie_AndNamedAsTheDataFolder()
	{
		var folder = Path.Combine(_scratch.FullName, "from the variable");
		var said = DryRun(folder);
		Assert.EndsWith("Nixie.exe", Started(said).TrimEnd());
		Assert.Contains($"Data: {folder} ({KnownFolders.DataDirVariable})", said);
	}

	// review m2 (1.12.5): "D:\" lost its backslash and reached Nixie as "D:", that drive's current folder
	[WindowsFact(NeedsWindows.PowerShell)]
	public void DataDir_ADriveRoot_StaysTheRoot()
	{
		var driveRoot = Path.GetPathRoot(_scratch.FullName)!;
		Assert.Equal(driveRoot, Path.GetFullPath(driveRoot));   // "C:\", not a share
		var said = DryRun(null, "-DataDir", driveRoot);
		Assert.Equal(["--data-dir", driveRoot], ArgumentsNixieGets(said));
		Assert.Equal($"Data: {driveRoot}", Line(said, "Data: "));
		// and a folder's trailing backslash still goes, with nothing doubled in the middle
		var folder = Path.Combine(driveRoot, "a b", "c");
		Assert.Equal(["--data-dir", folder], ArgumentsNixieGets(DryRun(null, "-DataDir", folder + "\\")));
	}

	[WindowsFact(NeedsWindows.PowerShell)]
	public void SharedData_StartsOnTheInstalledCopysFolder_OnlyWhenAskedFor()
	{
		var said = DryRun(null, "-SharedData");
		Assert.DoesNotContain("--data-dir", Started(said));
		Assert.Equal("With FLUENTFIN_MPV_DATA_DIR: (none)", Line(said, "With "));
		Assert.Equal($"Data: the installed copy's, {Path.Combine(LocalAppData, KnownFolders.FolderName)} (-SharedData)", Line(said, "Data: "));
	}

	// review m1 (1.12.5): with the variable set, -SharedData said the installed copy's folder while Nixie, started with the
	// variable and no --data-dir, used the variable's
	[WindowsFact(NeedsWindows.PowerShell)]
	public void SharedData_LeavesTheVariableOutOfNixiesEnvironment_AndTheShellKeepsIt()
	{
		var variable = Path.Combine(_scratch.FullName, "from the variable");
		var said = DryRunThenTheShellsVariable(variable, "-SharedData");
		Assert.DoesNotContain("--data-dir", Started(said));
		Assert.Equal("With FLUENTFIN_MPV_DATA_DIR: (none)", Line(said, "With "));
		Assert.Equal($"Data: the installed copy's, {Path.Combine(LocalAppData, KnownFolders.FolderName)} (-SharedData); this shell's "
			+ $"{KnownFolders.DataDirVariable} ({variable}) left out of Nixie's environment", Line(said, "Data: "));
		Assert.Equal($"Shell after: {variable}", Line(said, "Shell after: "));
		// without -SharedData Nixie gets it, and it is named as the folder
		said = DryRunThenTheShellsVariable(variable);
		Assert.Equal($"With FLUENTFIN_MPV_DATA_DIR: {variable}", Line(said, "With "));
		Assert.Equal($"Data: {variable} ({KnownFolders.DataDirVariable})", Line(said, "Data: "));
	}

	[Fact]
	public void TheHelp_SaysWhatHappens_NotTheOldFolderOrInstaller()
	{
		var script = File.ReadAllText(Path.Combine(Root(), "run-dev.ps1"));
		Assert.DoesNotContain("FluentFinMpv", script);
		Assert.DoesNotContain("dotnet publish + Inno Setup", script);
		Assert.Contains("%LOCALAPPDATA%\\Nixie-dev", script);
		Assert.Contains("tools\\release\\build-release.ps1", script);
	}
}
