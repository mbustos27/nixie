namespace FluentFin.Core.Tests;

/// <summary>
/// 1.12: classes that time work at real shape (25,000 titles) against a budget, and whose timed work runs on the thread pool
/// (the lineup's and the published build's <c>Task.Run</c>): they run alone, after the parallel classes, so a full run times the
/// code and not the queue for a pool thread beside a hundred other classes. Their budgets stay as they were.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimedAloneCollection
{
	public const string Name = "Timed at real shape: alone";
}
