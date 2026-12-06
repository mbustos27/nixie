using FluentFin.Core;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.7.3, the fix round's re-review (privacy): the app logs to its own file only, through the redacting formatter (no
/// token in the log). The host's default builder also adds the console, debug, event source and Windows Event Log providers;
/// the Event Log one wrote every Warning and Error to the Application log, unmasked. They are cleared first.
/// devlogs (2026-12-06): this run's level (<see cref="LogDetail"/>) decides what is written, through one switch
/// (<see cref="Level"/>) that Settings' Detailed logs moves at once; the framework's own categories stay at Information.
/// </summary>
public static class NixieLogging
{
	/// <summary>
	/// devlogs: a detailed run's file: a new one at 50 MB, and at most <see cref="DetailedFilesKept"/> kept: 1.7 GB, and the backend's
	/// six logs of at most 50 MB each (docs/BRIDGE.md §1) bring the whole to about 2 GB on a PC that runs it every day.
	/// </summary>
	public const long DetailedFileBytes = 50L * 1024 * 1024;

	/// <summary>devlogs: how many of the app's log files a detailed run keeps.</summary>
	public const int DetailedFilesKept = 34;

	/// <summary>devlogs: the level the app's log writes from now; Settings' switch moves it (<see cref="Follow"/>).</summary>
	public static LoggingLevelSwitch Level { get; } = new(LogEventLevel.Information);

	/// <summary>Whether lines are written in the detailed form now (<see cref="RedactingLogFormatter"/>).</summary>
	public static bool Detailed => Level.MinimumLevel <= LogEventLevel.Debug;

	/// <summary>The app's logging: nothing but Nixie's own (Serilog's file, <c>App</c> configures it).</summary>
	public static void OnlyNixiesLog(ILoggingBuilder builder)
	{
		builder.ClearProviders();
		builder.AddSerilog();
		// devlogs: Serilog's switch decides (Level) for Nixie's own lines (AddSerilog's own rule passes them all on); the
		// framework's (the host, HTTP: their Trace lines carry the request headers) stay at Information. The rules name Serilog's
		// provider: a rule for a provider outranks every rule for none.
		builder.AddFilter<Serilog.Extensions.Logging.SerilogLoggerProvider>("Microsoft", Microsoft.Extensions.Logging.LogLevel.Information);
		builder.AddFilter<Serilog.Extensions.Logging.SerilogLoggerProvider>("System", Microsoft.Extensions.Logging.LogLevel.Information);
	}

	/// <summary>devlogs: Serilog's level for <paramref name="choice"/>.</summary>
	public static LogEventLevel SerilogLevel(LogLevelChoice choice) => choice.Level switch
	{
		<= Microsoft.Extensions.Logging.LogLevel.Trace => LogEventLevel.Verbose,
		Microsoft.Extensions.Logging.LogLevel.Debug => LogEventLevel.Debug,
		_ => LogEventLevel.Information,
	};

	/// <summary>devlogs: <paramref name="level"/> (<see cref="Level"/>) follows <paramref name="detail"/> from now (its switch included).</summary>
	public static void Follow(LogDetail detail, LoggingLevelSwitch? level = null)
	{
		level ??= Level;
		level.MinimumLevel = SerilogLevel(detail.Current);
		detail.Changed += choice => level.MinimumLevel = SerilogLevel(choice);
	}

	/// <summary>
	/// devlogs: the app's log, to <paramref name="file"/> (daily files, <c>log20261206.txt</c>) at <see cref="Level"/>. A run detailed at
	/// its start rolls to a new file at <see cref="DetailedFileBytes"/> and keeps <see cref="DetailedFilesKept"/>; an installed run keeps
	/// Serilog's defaults, as before (31 files of at most 1 GB, which also bounds a day the switch turned on).
	/// </summary>
	public static Logger CreateLogger(string file, LogDetail detail, LoggingLevelSwitch? level = null)
	{
		level ??= Level; // (tests: their own)
		Follow(detail, level);
		var configuration = new LoggerConfiguration()
			.MinimumLevel.ControlledBy(level)
			.Enrich.FromLogContext()
			.Enrich.With<ThreadEnricher>();
		var formatter = new RedactingLogFormatter(() => level.MinimumLevel <= LogEventLevel.Debug); // Nixie 1.2.0: no token in the log
		return (detail.Current.Detailed
			? configuration.WriteTo.File(formatter, file, LogEventLevel.Verbose, rollingInterval: RollingInterval.Day,
				fileSizeLimitBytes: DetailedFileBytes, rollOnFileSizeLimit: true, retainedFileCountLimit: DetailedFilesKept)
			: configuration.WriteTo.File(formatter, file, LogEventLevel.Debug, rollingInterval: RollingInterval.Day)).CreateLogger();
	}
}
