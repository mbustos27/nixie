using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core;

/// <summary>
/// Nixie 1.25.3: how the run before this one ended, in one line of the log ("it closed by itself" left no trace when Windows or a crash
/// outside the app's own handlers ended it). Each run keeps a small file in the data folder (<c>run-{process id}.txt</c>: when it started and
/// how it ended); the next start reads those of runs that are gone, and deletes them. Another window that still runs is left alone.
/// </summary>
public sealed class LastRun
{
	private const string Running = "running";
	private readonly string _file;
	private readonly DateTimeOffset _started;
	private readonly Lock _lock = new();
	private bool _said;

	private LastRun(string file, DateTimeOffset started)
	{
		_file = file;
		_started = started;
	}

	/// <summary>This process's run begins: says how the last one ended, and keeps its own file. Never throws.</summary>
	public static LastRun Begin(string folder, ILogger log)
	{
		using var me = Process.GetCurrentProcess();
		return Begin(folder, log, Environment.ProcessId, me.StartTime, TimeProvider.System.GetUtcNow(), IsAlive);
	}

	internal static LastRun Begin(string folder, ILogger log, int process, DateTimeOffset started, DateTimeOffset now, Func<int, DateTimeOffset, bool> alive)
	{
		var run = new LastRun(Path.Combine(folder, $"run-{process.ToString(CultureInfo.InvariantCulture)}.txt"), started);
		try
		{
			(DateTimeOffset Started, string How, DateTimeOffset Written)? last = null;
			foreach (var file in Directory.EnumerateFiles(folder, "run-*.txt"))
			{
				var found = Read(file, out var id);
				if (found is { } read && id != process && alive(id, read.Started))
				{
					continue;
				}

				File.Delete(file);
				last = found is { } one && (last is null || one.Started > last.Value.Started) ? one : last;
			}

			if (last is { } before)
			{
				if (before.How == Running)
				{
					log.LogWarning("[run] the run before this one ended without closing: a crash, or it was ended from outside (it had started {Ago} before)", Span(now - before.Started));
				}
				else
				{
					log.LogInformation("[run] the run before this one: {How}, {Ago} ago, after {Lasted}", before.How, Span(now - before.Written), Span(before.Written - before.Started));
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			log.LogInformation("[run] how the run before this one ended can't be read ({Error})", ex.GetType().Name);
		}

		run.Write(Running);
		return run;
	}

	/// <summary>This run ends, and how; the first reason stays (Windows' session end comes before the process's own exit).</summary>
	public void Ending(string how)
	{
		lock (_lock)
		{
			if (!_said)
			{
				_said = true;
				Write(how);
			}
		}
	}

	private void Write(string how)
	{
		try
		{
			File.WriteAllText(_file, $"{_started.UtcTicks.ToString(CultureInfo.InvariantCulture)}\n{how}");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// only a line of the next run's log depends on it
		}
	}

	private static (DateTimeOffset Started, string How, DateTimeOffset Written)? Read(string file, out int process)
	{
		var lines = File.ReadAllText(file).Split('\n');
		return int.TryParse(Path.GetFileNameWithoutExtension(file)["run-".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out process)
			&& lines.Length == 2 && long.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) && ticks <= DateTimeOffset.MaxValue.UtcTicks
			? (new DateTimeOffset(ticks, TimeSpan.Zero), lines[1], File.GetLastWriteTimeUtc(file)) : null;
	}

	// the same process, not a later one Windows gave the same id
	private static bool IsAlive(int process, DateTimeOffset started)
	{
		try
		{
			using var found = Process.GetProcessById(process);
			return (found.StartTime.ToUniversalTime() - started.UtcDateTime).Duration() < TimeSpan.FromSeconds(2);
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
		{
			return false;
		}
		catch (System.ComponentModel.Win32Exception)
		{
			return true; // there, and not ours to look at
		}
	}

	private static string Span(TimeSpan span) => span.TotalMinutes < 2 ? $"{Math.Max(0, (int)span.TotalSeconds)} s" : span.TotalHours < 2 ? $"{(int)span.TotalMinutes} min" : $"{(int)span.TotalHours} h";
}
