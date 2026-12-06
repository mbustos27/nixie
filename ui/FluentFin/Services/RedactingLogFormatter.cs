using FluentFin.Core.Mpv;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Display;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.2.0 (admin, review fix): the log file's lines with every access token masked (BridgeRedaction: ?api_key= /
/// ApiKey= / access_token= in a URL, Token="…" in an Authorization header, quoted "AccessToken" values). A failed request's
/// exception names its URL, and some URLs carry the token: none reaches the file.
/// devlogs (2026-12-06): in a detailed run (<paramref name="detailed"/> true at the line's writing) each line ends with where it
/// came from, the class's short name and the managed thread, <c> {JellyfinClient t7}</c>: at the end, so the harness's readers,
/// which match the time, the level and the message's start, read every line as before (and strip it, <c>tools\README.md</c>).
/// An installed run's lines are exactly as before.
/// </summary>
public sealed class RedactingLogFormatter(Func<bool>? detailed = null) : ITextFormatter
{
	/// <summary>Serilog's file sink default.</summary>
	public const string Template = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}";

	/// <summary>devlogs: a detailed run's line: <see cref="Template"/> with <c> {Class tN}</c> after the message.</summary>
	public const string DetailedTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj} {{{" + OriginProperty + ":l}}}{NewLine}{Exception}";

	/// <summary>devlogs: the property <see cref="DetailedTemplate"/> writes: "JellyfinClient t7".</summary>
	public const string OriginProperty = "NixieOrigin";

	/// <summary>devlogs: the managed thread a line was logged on (<see cref="ThreadEnricher"/>).</summary>
	public const string ThreadProperty = "NixieThread";

	private readonly MessageTemplateTextFormatter _inner = new(Template);
	private readonly MessageTemplateTextFormatter _detailed = new(DetailedTemplate);

	public void Format(LogEvent logEvent, TextWriter output)
	{
		using var line = new StringWriter();
		if (detailed?.Invoke() == true)
		{
			logEvent.AddOrUpdateProperty(new LogEventProperty(OriginProperty, new ScalarValue(Origin(logEvent))));
			_detailed.Format(logEvent, line);
		}
		else
		{
			_inner.Format(logEvent, line);
		}

		output.Write(BridgeRedaction.Redact(line.ToString()));
	}

	/// <summary>devlogs: "JellyfinClient t7": the source's short name ("-" for none) and the thread it was logged on.</summary>
	internal static string Origin(LogEvent logEvent)
	{
		var source = logEvent.Properties.TryGetValue("SourceContext", out var context) && context is ScalarValue { Value: string name } ? ShortName(name) : "-";
		var thread = logEvent.Properties.TryGetValue(ThreadProperty, out var id) && id is ScalarValue { Value: int t } ? t : Environment.CurrentManagedThreadId;
		return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{source} t{thread}");
	}

	/// <summary>A category's class name without its namespace or generic arguments ("FluentFin.Core.Services.JellyfinClient" → "JellyfinClient").</summary>
	internal static string ShortName(string category)
	{
		var name = category;
		var generic = name.IndexOfAny(['<', '`', '[']);
		if (generic > 0)
		{
			name = name[..generic];
		}

		var dot = name.LastIndexOfAny(['.', '+']);
		name = dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : name;
		// only letters, digits, _ and -, so a reader can always drop the suffix (` \{[\w.-]+ t\d+\}$`, tools\README.md)
		return name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-') ? name : "-";
	}
}

/// <summary>devlogs: notes the managed thread each line is logged on (the file sink may format it later, elsewhere).</summary>
public sealed class ThreadEnricher : ILogEventEnricher
{
	public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) =>
		logEvent.AddPropertyIfAbsent(new LogEventProperty(RedactingLogFormatter.ThreadProperty, new ScalarValue(Environment.CurrentManagedThreadId)));
}
