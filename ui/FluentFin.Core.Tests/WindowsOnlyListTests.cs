using System.Reflection;

namespace FluentFin.Core.Tests;

/// <summary>
/// docs\CORE-TESTS-LINUX.md lists every test skipped off Windows with its reason, and no other: a new skip is a line in it, where a
/// reviewer sees it.
/// </summary>
public sealed class WindowsOnlyListTests
{
	[Fact]
	public void TheDoc_ListsEveryWindowsOnlyTest_WithItsReason_AndNoOther()
	{
		var marked = typeof(WindowsOnlyListTests).Assembly.GetTypes()
			.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
			.Select(m => (Method: m, Reason: m.GetCustomAttribute<WindowsFactAttribute>()?.Reason ?? m.GetCustomAttribute<WindowsTheoryAttribute>()?.Reason))
			.Where(x => x.Reason is not null)
			.Select(x => $"| `{x.Method.DeclaringType!.Name}.{x.Method.Name}` | {x.Reason} |")
			.Order(StringComparer.Ordinal);

		var listed = File.ReadAllLines(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "..", "docs", "CORE-TESTS-LINUX.md"))
			.Where(l => l.StartsWith("| `", StringComparison.Ordinal))
			.Order(StringComparer.Ordinal);

		Assert.Equal(marked, listed);
	}
}
