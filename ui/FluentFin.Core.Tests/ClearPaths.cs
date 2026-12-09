namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.13 (clear): the clear stream's tests read the app's sources from the <c>ui</c> folder (the one with FluentFin.sln).</summary>
internal static class ClearPaths
{
	public static string Ui { get; } = Find();

	public static string Text(params string[] path) => File.ReadAllText(Path.Combine([Ui, .. path]));

	private static string Find()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new InvalidOperationException("no FluentFin.sln above the test's folder");
	}
}
