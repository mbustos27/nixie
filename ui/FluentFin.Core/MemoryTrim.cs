using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace FluentFin.Core;

/// <summary>What one <see cref="MemoryTrim.Run"/> did: durations and sizes only (design rule 10).</summary>
public sealed record TrimResult(long CommittedBefore, long CommittedAfter, long WorkingSetBefore, long WorkingSetAfter, int Milliseconds)
{
	public override string ToString() =>
		$"GC committed {CommittedBefore >> 20} -> {CommittedAfter >> 20} MB, working set {WorkingSetBefore >> 20} -> {WorkingSetAfter >> 20} MB, {Milliseconds} ms";
}

/// <summary>
/// Nixie 1.16 (optimization, stage 0): hands memory the app no longer uses back to Windows. At 25,000 titles the library index's
/// load and save leave about 100 MB of large buffers (the 21 MB saved file's bytes and text, copies of it) in the large object heap, and the
/// first screens leave a gen 0 budget of tens of MB; the runtime keeps both committed until a full compacting collection. This
/// runs that collection, once, with the large object heap compacted, and (<paramref name="workingSet"/>) empties the working set so
/// pages not touched again stay out of RAM. It blocks the thread it runs on: the callers run it only while nobody is using the app
/// (minimised, display off, idle) and never during a play.
/// </summary>
public static class MemoryTrim
{
	public static TrimResult Run(bool workingSet)
	{
		var watch = Stopwatch.StartNew();
		var committedBefore = GC.GetGCMemoryInfo().TotalCommittedBytes;
		var workingSetBefore = Environment.WorkingSet;

		GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
		GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
		var committedAfter = GC.GetGCMemoryInfo().TotalCommittedBytes;

		if (workingSet)
		{
			try
			{
				using var self = Process.GetCurrentProcess();
				_ = EmptyWorkingSet(self.Handle);
			}
			catch (Exception)
			{
				// no handle to ask with: the collection above still gave its memory back
			}
		}

		return new TrimResult(committedBefore, committedAfter, workingSetBefore, Environment.WorkingSet, (int)watch.ElapsedMilliseconds);
	}

	[DllImport("psapi.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool EmptyWorkingSet(nint process);
}
