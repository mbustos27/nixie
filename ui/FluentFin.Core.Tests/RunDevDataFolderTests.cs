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

	private string DryRun(string? dataDirVariable, params string[] arguments)
	{
		// never a script without -DryRun or with an unknown parameter let through: it would close the dev build, build and start it
		var script = File.ReadAllText(Path.Combine(Root(), "run-dev.ps1"));
		Assert.Contains("[CmdletBinding(", script);
		Assert.Contains("[switch]$DryRun", script);
		var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
		foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Root(), "run-dev.ps1"), "-DryRun" }.Concat(arguments))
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

	private static string Started(string output) =>
		output.Split('\n').Select(l => l.TrimEnd('\r')).Single(l => l.StartsWith("Would start: ", StringComparison.Ordinal));

	[Fact]
	public void ByDefault_TheDevBuildGetsItsOwnDataFolder_NotTheInstalledCopys()
	{
		var said = DryRun(null);
		var own = Path.Combine(LocalAppData, "Nixie-dev");
		Assert.EndsWith($"Nixie.exe --data-dir \"{own}\"", Started(said));
		Assert.Contains($"Data: {own} (the dev build's own", said);
	}

	[Fact]
	public void TheSelfTest_IsOnTheSameOwnFolder()
	{
		var own = Path.Combine(LocalAppData, "Nixie-dev");
		Assert.EndsWith($"Nixie.exe --mpv-selftest --data-dir \"{own}\"", Started(DryRun(null, "-SelfTest")));
	}

	[Fact]
	public void DataDir_IsPassedInFull_WithNoTrailingBackslash()
	{
		var folder = Path.Combine(_scratch.FullName, "a data folder");
		Assert.EndsWith($"Nixie.exe --data-dir \"{folder}\"", Started(DryRun(null, "-DataDir", folder + "\\")));
		// and it wins over the variable, as Nixie's own --data-dir does
		Assert.EndsWith($"Nixie.exe --data-dir \"{folder}\"", Started(DryRun(Path.Combine(_scratch.FullName, "other"), "-DataDir", folder)));
	}

	[Fact]
	public void TheVariable_IsLeftToNixie_AndNamedAsTheDataFolder()
	{
		var folder = Path.Combine(_scratch.FullName, "from the variable");
		var said = DryRun(folder);
		Assert.EndsWith("Nixie.exe", Started(said).TrimEnd());
		Assert.Contains($"Data: {folder} ({KnownFolders.DataDirVariable})", said);
	}

	[Fact]
	public void SharedData_StartsOnTheInstalledCopysFolder_OnlyWhenAskedFor()
	{
		var said = DryRun(null, "-SharedData");
		Assert.DoesNotContain("--data-dir", Started(said));
		Assert.Contains($"Data: the installed copy's, {Path.Combine(LocalAppData, KnownFolders.FolderName)} (-SharedData)", said);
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
