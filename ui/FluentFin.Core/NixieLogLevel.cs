using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core;

/// <summary>
/// devlogs (2026-12-06, the owner: "very detailed logs on our dev environment", then "my version of nixie should have more
/// logs"): this run's log level and why. The one decision; App applies it to Serilog and Microsoft.Extensions.Logging, the
/// launcher to the backend (<c>--log-level</c>) and the in-process mpv to what it asks mpv for.
/// </summary>
/// <param name="Level">Information (an installed run), Debug (a detailed run) or Trace (<c>NIXIE_LOG_LEVEL=verbose</c>).</param>
/// <param name="Why">Why, in a few words for the run's header: never a path, a server or a name.</param>
/// <param name="SetByEnvironment">The level comes from <c>NIXIE_LOG_LEVEL</c>, which the switch in Settings can't change.</param>
public sealed record LogLevelChoice(LogLevel Level, string Why, bool SetByEnvironment = false)
{
	/// <summary>A detailed run: Debug lines, where each line came from, the backend at DEBUG and mpv at "v".</summary>
	public bool Detailed => Level <= LogLevel.Debug;

	/// <summary>The backend's <c>--log-level</c> (docs/BRIDGE.md §1): null for an installed run, which passes none.</summary>
	public string? BackendLevel => Level switch
	{
		<= LogLevel.Trace => "verbose",
		LogLevel.Debug => "debug",
		_ => null,
	};

	/// <summary>
	/// What the in-process mpv asks mpv for (<c>mpv_request_log_messages</c>): "warn" as before, or "v" in a detailed run, Verbose
	/// too: never "debug", where FFmpeg writes each request's headers (a Silo plan's stream headers among them; the review's Major).
	/// </summary>
	public string MpvLevel => Level <= LogLevel.Debug ? "v" : "warn";
}

/// <summary>devlogs: <see cref="LogLevelChoice"/>'s decision, the switch read before the settings service exists, and mpv's levels.</summary>
public static class NixieLogLevel
{
	/// <summary>The variable, without its prefix (read as <c>NIXIE_LOG_LEVEL</c> through <see cref="AppIdentity.ReadEnvironment"/>).</summary>
	public const string VariableName = "LOG_LEVEL";

	/// <summary>The variable's full name.</summary>
	public const string Variable = AppIdentity.EnvironmentPrefix + VariableName;

	/// <summary>
	/// This run's level. <c>NIXIE_LOG_LEVEL</c> decides when it is set (in every build, a release too): <c>verbose</c> (or
	/// <c>trace</c>) is Trace, <c>debug</c> is Debug, <c>info</c> is Information (a dev run in the installed run's format);
	/// anything else counts as not set. Then the Settings switch (<paramref name="switchOn"/>), a dev build
	/// (<paramref name="debugBuild"/>) and a data folder of its own (<paramref name="dataDir"/>: <c>--data-dir</c> or
	/// <c>FLUENTFIN_MPV_DATA_DIR</c>, the harness's and the test copies') are Debug. An installed run with none of them is
	/// Information, as before. <paramref name="environment"/> stands for <see cref="Environment.GetEnvironmentVariable(string)"/>.
	/// </summary>
	public static LogLevelChoice For(Func<string, string?> environment, bool debugBuild, bool dataDir, bool switchOn)
	{
		switch (AppIdentity.ReadEnvironment(VariableName, environment)?.Trim().ToLowerInvariant())
		{
			case "verbose" or "trace":
				return new(LogLevel.Trace, $"{Variable}=verbose", SetByEnvironment: true);
			case "debug":
				return new(LogLevel.Debug, $"{Variable}=debug", SetByEnvironment: true);
			case "info" or "information":
				return new(LogLevel.Information, $"{Variable}=info", SetByEnvironment: true);
		}

		if (switchOn)
		{
			return new(LogLevel.Debug, "the Detailed logs switch");
		}

		if (debugBuild)
		{
			return new(LogLevel.Debug, "a dev build");
		}

		return dataDir ? new(LogLevel.Debug, "data dir: set") : new(LogLevel.Information, "an installed run");
	}

	/// <summary>
	/// The Detailed logs switch as saved in <paramref name="settingsFile"/> (<see cref="Settings.SettingKeys.DetailedLogs"/>), read
	/// before the app's settings service exists (the log is made first). False when the file is missing or unreadable.
	/// </summary>
	public static bool ReadSwitch(string settingsFile)
	{
		try
		{
			return File.Exists(settingsFile)
				&& JsonNode.Parse(File.ReadAllText(settingsFile)) is JsonObject root
				&& root.TryGetPropertyValue(Settings.SettingKeys.DetailedLogs.Name, out var node)
				&& node is JsonValue value && value.TryGetValue<bool>(out var on) && on;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
		{
			return false;
		}
	}

	/// <summary>
	/// mpv's per-frame chatter, left out below info as the backend leaves it out (<c>player.py</c>, <c>_is_mpv_noise</c>): gpu-next's
	/// per-frame lines and the renderer's scene pushes. Warnings and errors always pass.
	/// </summary>
	public static bool IsMpvNoise(string? mpvLevel, string? prefix, string? text) =>
		mpvLevel is not ("fatal" or "error" or "warn" or "info")
		&& (prefix?.StartsWith("vo/gpu-next", StringComparison.Ordinal) == true
			|| (prefix == "cplayer" && text?.StartsWith("Run command: script-message", StringComparison.Ordinal) == true
				&& (text.Contains("mpvtk-scene", StringComparison.Ordinal) || text.Contains("mpvtk-metrics", StringComparison.Ordinal))));

	/// <summary>
	/// The log level of one of mpv's messages (the in-process mpv's): in a detailed run v and debug are Debug, info Information,
	/// warn Warning, error and fatal Error. An installed run asks only for warn and up, and logs them as Warning, as before.
	/// </summary>
	public static LogLevel OfMpv(string? mpvLevel, bool detailed)
	{
		if (!detailed)
		{
			return LogLevel.Warning;
		}

		return mpvLevel switch
		{
			"fatal" or "error" => LogLevel.Error,
			"warn" => LogLevel.Warning,
			"info" or "status" => LogLevel.Information,
			"trace" => LogLevel.Trace,
			_ => LogLevel.Debug, // v, debug
		};
	}
}

/// <summary>
/// devlogs: this run's <see cref="LogLevelChoice"/>, live: made at the start, before the log, and changed by the Settings switch
/// (<see cref="SwitchTo"/>). The UI's log follows at once (<see cref="Changed"/>); the backend and the in-process mpv read it
/// when they next start.
/// </summary>
public sealed class LogDetail
{
	private readonly Func<string, string?> _environment;
	private readonly bool _debugBuild;
	private readonly bool _dataDir;

	public LogDetail(Func<string, string?> environment, bool debugBuild, bool dataDir, bool switchOn)
	{
		_environment = environment;
		_debugBuild = debugBuild;
		_dataDir = dataDir;
		SwitchOn = switchOn;
		Current = NixieLogLevel.For(environment, debugBuild, dataDir, switchOn);
	}

	/// <summary>An installed run's (tests, and a host with no log of its own).</summary>
	public static LogDetail Installed { get; } = new(_ => null, debugBuild: false, dataDir: false, switchOn: false);

	/// <summary>This run's choice now.</summary>
	public LogLevelChoice Current { get; private set; }

	/// <summary>The saved switch as this run last heard it.</summary>
	public bool SwitchOn { get; private set; }

	/// <summary>A dev build or a data folder of its own: detailed whatever the switch says (unless the variable says otherwise).</summary>
	public bool DetailedAnyway => _debugBuild || _dataDir;

	/// <summary>The choice changed (the switch); raised on the caller's thread.</summary>
	public event Action<LogLevelChoice>? Changed;

	/// <summary>The Settings switch turned on or off: the choice again, and <see cref="Changed"/> when its level differs.</summary>
	public void SwitchTo(bool on)
	{
		SwitchOn = on;
		var previous = Current;
		Current = NixieLogLevel.For(_environment, _debugBuild, _dataDir, on);
		if (Current.Level != previous.Level)
		{
			Changed?.Invoke(Current);
		}
	}
}

/// <summary>
/// devlogs: the one line each start writes first (<c>[run] ...</c>): what ran and how its log was chosen, for a log read later
/// with nothing else to go on. Never a path, a server address or a name: "data dir: set", not the folder.
/// </summary>
public static class RunHeader
{
	/// <summary>The line's text (logged at Information, so an installed run's log has it too).</summary>
	public static string Line(string version, bool debugBuild, bool releasePackage, LogLevelChoice choice, bool dataDir, Version windows,
		string display, string layoutTheme, string appTheme) =>
		string.Create(System.Globalization.CultureInfo.InvariantCulture,
			$"[run] {AppIdentity.Name} {version}, {(debugBuild ? "Debug" : "Release")} build{(releasePackage ? " (release package)" : "")}; log level {Name(choice.Level)} ({choice.Why}); data dir: {(dataDir ? "set" : "default")}; Windows {windows.Major}.{windows.Minor}.{windows.Build}; display {display}; layout theme {layoutTheme}; app theme {appTheme}");

	/// <summary>A level as the header says it.</summary>
	public static string Name(LogLevel level) => level switch
	{
		<= LogLevel.Trace => "Verbose",
		LogLevel.Debug => "Debug",
		_ => "Information",
	};
}
