using System.Net;
using System.Text.RegularExpressions;
using FluentFin.Core;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace FluentFin.Tests;

/// <summary>
/// devlogs (2026-12-06, the owner): the app's log at this run's level. Serilog honours the decision (a Debug line is written in a
/// detailed run and dropped in an installed one), a detailed line ends with where it came from, an installed run's line is exactly
/// as before, the switch moves it at once, and a server request's Debug line never carries a token, a query or the server's address.
/// Alone: these set Serilog's and the request line's static loggers.
/// </summary>
[Collection(FluentFin.Tests.Mpv.AloneCollection.Name)]
public sealed partial class DetailedLogTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "FluentFinTests", "devlogs-" + Guid.NewGuid().ToString("N"));
	private readonly Serilog.ILogger _savedLogger = Serilog.Log.Logger;
	private readonly Microsoft.Extensions.Logging.ILogger _savedRequestLog = ServerRequestLog.Log;

	public DetailedLogTests() => Directory.CreateDirectory(_folder);

	public void Dispose()
	{
		ServerRequestLog.Log = _savedRequestLog;
		(Serilog.Log.Logger as IDisposable)?.Dispose();
		Serilog.Log.Logger = _savedLogger;
		try
		{
			Directory.Delete(_folder, true);
		}
		catch (IOException)
		{
			// a file the sink still held: the temp folder keeps it
		}
	}

	private static Func<string, string?> NoEnv => _ => null;

	/// <summary>Today's line, exactly: the time, the level, the message, nothing after it.</summary>
	[GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} [+-]\d\d:\d\d \[(INF|DBG|WRN|ERR|VRB)\] (.*)$")]
	private static partial Regex Line();

	/// <summary>The detailed run's ending: " {Class tN}".</summary>
	[GeneratedRegex(@" \{[\w.-]+ t\d+\}$")]
	private static partial Regex Origin();

	// the app's log made as App makes it, behind Microsoft.Extensions.Logging as App's host has it (NixieLogging.OnlyNixiesLog)
	private (ILoggerFactory Factory, ServiceProvider Services, string File) MakeLog(LogDetail detail, LoggingLevelSwitch level,
		long fileBytes = NixieLogging.FileBytes)
	{
		var file = Path.Combine(_folder, "log.txt");
		Serilog.Log.Logger = NixieLogging.CreateLogger(file, detail, level, fileBytes);
		var services = new ServiceCollection().AddLogging(NixieLogging.OnlyNixiesLog).BuildServiceProvider();
		return (services.GetRequiredService<ILoggerFactory>(), services, file);
	}

	private string[] Lines()
	{
		(Serilog.Log.Logger as IDisposable)?.Dispose(); // flushed and closed
		Serilog.Log.Logger = Serilog.Core.Logger.None;
		return [.. Directory.GetFiles(_folder, "log*.txt").SelectMany(f => File.ReadAllLines(f))];
	}

	[Fact]
	public void ADetailedRun_WritesDebugLines_EachEndingWithItsClassAndThread()
	{
		var (factory, services, _) = MakeLog(new LogDetail(NoEnv, debugBuild: false, dataDir: true, switchOn: false), new LoggingLevelSwitch());
		using (services)
		{
			factory.CreateLogger<DetailedLogTests>().LogDebug("a debug line {N}", 1);
			factory.CreateLogger("FluentFin.Core.Services.JellyfinClient").LogInformation("an info line");
			factory.CreateLogger<DetailedLogTests>().LogTrace("a verbose line");
		}

		var lines = Lines();
		var debug = Assert.Single(lines, l => l.Contains("a debug line 1", StringComparison.Ordinal));
		Assert.Matches(Line(), debug);
		Assert.Contains("[DBG] a debug line 1 {DetailedLogTests t", debug, StringComparison.Ordinal);
		Assert.Matches(Origin(), debug);
		Assert.EndsWith("] an info line {JellyfinClient t" + Environment.CurrentManagedThreadId + "}",
			Assert.Single(lines, l => l.Contains("an info line", StringComparison.Ordinal)), StringComparison.Ordinal);
		Assert.DoesNotContain(lines, l => l.Contains("a verbose line", StringComparison.Ordinal)); // Debug, not Verbose
	}

	[Fact]
	public void NIXIE_LOG_LEVEL_Verbose_WritesTraceToo()
	{
		var (factory, services, _) = MakeLog(new LogDetail(name => name == "NIXIE_LOG_LEVEL" ? "verbose" : null, false, false, false), new LoggingLevelSwitch());
		using (services)
		{
			factory.CreateLogger<DetailedLogTests>().LogTrace("a verbose line");
		}

		Assert.Contains("[VRB] a verbose line {DetailedLogTests t", Assert.Single(Lines()), StringComparison.Ordinal);
	}

	[Fact]
	public void AnInstalledRun_DropsDebug_AndItsLinesAreExactlyAsBefore()
	{
		var (factory, services, _) = MakeLog(LogDetail.Installed, new LoggingLevelSwitch());
		using (services)
		{
			factory.CreateLogger<DetailedLogTests>().LogDebug("a debug line");
			factory.CreateLogger<DetailedLogTests>().LogInformation("an info line");
		}

		var line = Assert.Single(Lines());
		Assert.Matches(Line(), line);
		Assert.EndsWith(" [INF] an info line", line, StringComparison.Ordinal);
		Assert.DoesNotMatch(Origin(), line);
	}

	[Fact]
	public void TheSwitch_MovesTheLog_AtOnce_AndBack()
	{
		var detail = new LogDetail(NoEnv, false, false, switchOn: false);
		var (factory, services, _) = MakeLog(detail, new LoggingLevelSwitch());
		using (services)
		{
			var log = factory.CreateLogger<DetailedLogTests>();
			log.LogDebug("before the switch");
			detail.SwitchTo(true);
			log.LogDebug("after the switch");
			detail.SwitchTo(false);
			log.LogDebug("switched off again");
			log.LogInformation("an info line after");
		}

		var lines = Lines();
		Assert.DoesNotContain(lines, l => l.Contains("before the switch", StringComparison.Ordinal));
		Assert.Matches(Origin(), Assert.Single(lines, l => l.Contains("after the switch", StringComparison.Ordinal)));
		Assert.DoesNotContain(lines, l => l.Contains("switched off again", StringComparison.Ordinal));
		Assert.DoesNotMatch(Origin(), Assert.Single(lines, l => l.Contains("an info line after", StringComparison.Ordinal)));
	}

	[Fact]
	public void AnInstalledRun_TurnedOnMidway_RollsItsFileAtTheLimit_AndLosesNoLine()
	{
		// the review's Minor: an installed run had one file a day with no size roll (Serilog's 1 GB, then every line dropped), so a
		// switch turned on midway wrote past the detailed bound. Every run now rolls at the limit (here 4 KB) and keeps the kept count.
		const long limit = 4096;
		var detail = new LogDetail(NoEnv, debugBuild: false, dataDir: false, switchOn: false); // an installed run
		var (factory, services, _) = MakeLog(detail, new LoggingLevelSwitch(), limit);
		using (services)
		{
			var log = factory.CreateLogger<DetailedLogTests>();
			log.LogInformation("before the switch");
			detail.SwitchTo(true);
			for (var n = 0; n < 200; n++)
			{
				log.LogDebug("a detailed line {N:000} with some words to fill the file up quickly", n);
			}
		}

		var files = Directory.GetFiles(_folder, "log*.txt");
		Assert.True(files.Length >= 4, $"{files.Length} file(s): the log never rolled");
		Assert.All(files, f => Assert.True(new FileInfo(f).Length <= limit + 256, /* Serilog checks before a line, so one line past it */ $"{Path.GetFileName(f)}: {new FileInfo(f).Length} bytes"));
		var lines = Lines();
		Assert.Single(lines, l => l.Contains("a detailed line 199 ", StringComparison.Ordinal)); // the last line written, kept
		Assert.Equal(200, lines.Count(l => l.Contains("a detailed line ", StringComparison.Ordinal)));
	}

	[Fact]
	public void TheFrameworksOwnDebugLines_StayOut_OfADetailedLog()
	{
		var (factory, services, _) = MakeLog(new LogDetail(NoEnv, true, true, true), new LoggingLevelSwitch());
		using (services)
		{
			factory.CreateLogger("System.Net.Http.HttpClient.Default.LogicalHandler").LogTrace("Request Headers: Authorization: MediaBrowser Token=\"x\"");
			factory.CreateLogger("Microsoft.Extensions.Hosting.Internal.Host").LogDebug("Hosting starting");
			factory.CreateLogger("Microsoft.Hosting.Lifetime").LogInformation("Application started");
		}

		var lines = Lines();
		Assert.DoesNotContain(lines, l => l.Contains("Request Headers", StringComparison.Ordinal));
		Assert.DoesNotContain(lines, l => l.Contains("Hosting starting", StringComparison.Ordinal));
		Assert.Single(lines, l => l.Contains("Application started", StringComparison.Ordinal)); // Information, as before
	}

	[Fact]
	public void ADetailedLine_WithAnException_HasItsOriginOnTheMessagesLine_TheExceptionUnder()
	{
		var (factory, services, _) = MakeLog(new LogDetail(NoEnv, true, false, false), new LoggingLevelSwitch());
		using (services)
		{
			factory.CreateLogger<DetailedLogTests>().LogError(new InvalidOperationException("it broke"), "a failure");
		}

		var lines = Lines();
		Assert.Matches(Origin(), lines[0]);
		Assert.Contains("[ERR] a failure {DetailedLogTests t", lines[0], StringComparison.Ordinal);
		Assert.StartsWith("System.InvalidOperationException: it broke", lines[1], StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("FluentFin.Core.Services.JellyfinClient", "JellyfinClient")]
	[InlineData("FluentFin.Mpv.MpvCompositionVideo", "MpvCompositionVideo")]
	[InlineData("FluentFin.Outer.Inner", "Inner")]
	[InlineData("FluentFin.Outer+Inner", "Inner")]
	[InlineData("FluentFin.Things.Cache<FluentFin.Core.Item>", "Cache")]
	[InlineData("FluentFin.Things.Cache`1", "Cache")]
	[InlineData("Outside", "Outside")]
	[InlineData("ServerRequest", "ServerRequest")]
	[InlineData("a name with spaces", "-")]
	[InlineData("Odd.Na{me}", "-")] // a brace or a colon would stop a reader dropping the suffix
	[InlineData("Odd:Name", "-")]
	public void TheOrigin_IsTheClassesShortName(string category, string name) => Assert.Equal(name, RedactingLogFormatter.ShortName(category));

	[Fact]
	public void ALineWithNoSource_SaysADash()
	{
		var logEvent = new LogEvent(DateTimeOffset.Now, LogEventLevel.Information, null, new MessageTemplateParser().Parse("static"), []);
		using var text = new StringWriter();
		new RedactingLogFormatter(() => true).Format(logEvent, text);
		Assert.EndsWith($"[INF] static {{- t{Environment.CurrentManagedThreadId}}}" + Environment.NewLine, text.ToString(), StringComparison.Ordinal);
	}

	// ---- the server requests (privacy: the brief's item 8)

	private sealed class Answering(HttpStatusCode status, string body = "{}") : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body), RequestMessage = request });
	}

	private sealed class Failing : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			throw new HttpRequestException($"No answer from {request.RequestUri}");
	}

	[Fact]
	public async Task AServerRequestsDebugLine_WithATokenInItsAddress_ComesOutRedacted_PathOnly()
	{
		const string token = "0123456789abcdef0123456789abcdef";
		var (factory, services, _) = MakeLog(new LogDetail(NoEnv, true, true, false), new LoggingLevelSwitch());
		using (services)
		{
			ServerRequestLog.Log = factory.CreateLogger("ServerRequest");
			using var http = new HttpClient(new AnswerWatch { InnerHandler = new Answering(HttpStatusCode.OK, "{\"Items\":[]}") });
			using var answer = await http.GetAsync($"http://192.168.1.20:8096/Videos/abc/stream?api_key={token}&static=true");
			using var refused = new HttpClient(new AnswerWatch { InnerHandler = new Answering(HttpStatusCode.Unauthorized) });
			using var no = await refused.GetAsync($"http://192.168.1.20:8096/Users/Me?ApiKey={token}");
			using var failing = new HttpClient(new AnswerWatch { InnerHandler = new Failing() });
			await Assert.ThrowsAsync<HttpRequestException>(() => failing.GetAsync($"https://media.example.org/Items?api_key={token}"));
		}

		var lines = Lines();
		Assert.All(lines, l =>
		{
			Assert.DoesNotContain(token, l, StringComparison.Ordinal);
			Assert.DoesNotContain("192.168.1.20", l, StringComparison.Ordinal);
			Assert.DoesNotContain("example.org", l, StringComparison.Ordinal);
			Assert.DoesNotContain("?", l, StringComparison.Ordinal);
		});
		Assert.Matches(@"\[DBG\] \[http\] GET /Videos/abc/stream 200 in \d+ ms, 12 bytes \{ServerRequest t\d+\}$", Assert.Single(lines, l => l.Contains("/Videos/", StringComparison.Ordinal)));
		Assert.Matches(@"\[DBG\] \[http\] GET /Users/Me 401 in \d+ ms, 2 bytes", Assert.Single(lines, l => l.Contains("/Users/Me", StringComparison.Ordinal)));
		Assert.Matches(@"\[DBG\] \[http\] GET /Items failed in \d+ ms: HttpRequestException", Assert.Single(lines, l => l.Contains("/Items", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task AnInstalledRun_WritesNoRequestLines()
	{
		var (factory, services, _) = MakeLog(LogDetail.Installed, new LoggingLevelSwitch());
		using (services)
		{
			ServerRequestLog.Log = factory.CreateLogger("ServerRequest");
			using var http = new HttpClient(new AnswerWatch { InnerHandler = new Answering(HttpStatusCode.OK) });
			using var answer = await http.GetAsync("http://127.0.0.1:8096/System/Info/Public");
		}

		Assert.Empty(Lines());
	}

	[Fact]
	public void TheBound_OnAPCThatRunsItEveryDay_IsAbout2GB()
	{
		const long backend = 6L * 50 * 1024 * 1024; // mpv-backend.log and its five kept (docs/BRIDGE.md §1)
		Assert.True(NixieLogging.FileBytes * NixieLogging.FilesKept + backend <= 2L * 1024 * 1024 * 1024);
	}

	// ---- the backend's --log-level (docs/BRIDGE.md §1)

	[Fact]
	public void ADetailedRun_PassesTheBackendItsLevel_AnInstalledRunNothing()
	{
		var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\App\backend\fluentfin-mpv-backend.exe" };

		var detailed = MpvBackendCommand.Resolve(null, @"C:\App", @"C:\Data\mpv-backend", @"C:\Data\Logs\mpv-backend.log", dev: false, files.Contains, out _,
			logLevel: new LogDetail(NoEnv, true, false, false).Current.BackendLevel);
		var installed = MpvBackendCommand.Resolve(null, @"C:\App", @"C:\Data\mpv-backend", @"C:\Data\Logs\mpv-backend.log", dev: false, files.Contains, out _,
			logLevel: LogDetail.Installed.Current.BackendLevel);

		Assert.Equal(["--config-dir", @"C:\Data\mpv-backend", "--log-file", @"C:\Data\Logs\mpv-backend.log", "--log-level", "debug"], detailed!.Arguments);
		Assert.Equal(["--config-dir", @"C:\Data\mpv-backend", "--log-file", @"C:\Data\Logs\mpv-backend.log"], installed!.Arguments);
	}

	// ---- the wiring App and the in-process mpv have (read from the code, as Ui173Tests does)

	private static string Code(params string[] parts) => File.ReadAllText(AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts])));

	[Fact]
	public void TheLog_HasNoServerName_AndTheApp_SaysHowARunEnds() // 1.25.3
	{
		Assert.DoesNotContain(Code("ViewModels", "LoginViewModel.cs").Split('\n'), x => x.Contains("Serilog.Log.", StringComparison.Ordinal) && x.Contains("ServerName", StringComparison.Ordinal));
		Assert.DoesNotContain("Serilog.Log.Warning(ex, \"Sign-in", Code("ViewModels", "LoginViewModel.cs"), StringComparison.Ordinal); // an exception's text can hold the address
		Assert.DoesNotContain("Serilog.Log.Warning(ex, \"Quick Connect", Code("ViewModels", "LoginViewModel.cs"), StringComparison.Ordinal);
		var app = Code("App.xaml.cs");
		Assert.Contains("s_run = Core.LastRun.Begin(", app, StringComparison.Ordinal);
		Assert.Contains("ProcessExit += (_, _) => s_run.Ending(", app, StringComparison.Ordinal);
		Assert.Contains("s_run?.Ending(\"closed as Windows", app, StringComparison.Ordinal);
		Assert.Contains("s_run?.Ending(\"ended by an error", app, StringComparison.Ordinal);
		Assert.Contains("Core.NetworkLog.Start(", app, StringComparison.Ordinal);
	}

	[Fact]
	public void TheApp_MakesItsLogAtTheRunsLevel_AndTheInProcessMpvFollowsIt()
	{
		var app = Code("App.xaml.cs");
		Assert.Contains("NixieLogLevel.ReadSwitch(Path.Combine(knownFolders.ApplicationData, Core.KnownFolders.SettingsFileName))", app, StringComparison.Ordinal);
		Assert.Contains("Log.Logger = NixieLogging.CreateLogger(knownFolders.LogFile, logDetail);", app, StringComparison.Ordinal);
		Assert.Contains("services.AddSingleton(logDetail);", app, StringComparison.Ordinal);
		Assert.Contains("{ LogDetail = logDetail }", app, StringComparison.Ordinal);
		Assert.Contains("WriteRunHeader();", app, StringComparison.Ordinal);
		Assert.Contains("Core.Services.ServerRequestLog.Log = ", app, StringComparison.Ordinal);
		Assert.Contains("navigationLog.LogDebug(\"[nav] ", app, StringComparison.Ordinal);
		Assert.Contains("Services.UiTrail.Log = ", app, StringComparison.Ordinal);

		Assert.Contains("MpvInProcessCore.Create(logger, configDirectory, [.. display, (\"d3d11-composition-size\", size), .. ExtraOptions], LogDetail.Current);",
			Code("Mpv", "MpvCompositionVideo.cs"), StringComparison.Ordinal);
		var core = Code("Mpv", "MpvInProcessCore.cs");
		Assert.Contains("Libmpv.mpv_request_log_messages(ctx, log?.MpvLevel ?? \"warn\");", core, StringComparison.Ordinal);
		// 1.12.3 logs: through LogMpvLine (a cancelled start's demuxer echoes at Information: CancelledStartEchoesTests)
		Assert.Contains("LogMpvLine(_logger, Core.Mpv.CancelledStartEchoes.Shared, level, Libmpv.Utf8(m->Prefix), Libmpv.Utf8(m->Text), _detailed);", core, StringComparison.Ordinal);
		Assert.Contains("logger.Log(Core.NixieLogLevel.OfMpv(level, detailed), ", core, StringComparison.Ordinal);
		// the review's Major: each of mpv's lines without a URL's query or a header's value (BridgeRedaction.RedactMpv), the old Redact gone
		Assert.Contains("var line = BridgeRedaction.RedactMpv(text?.TrimEnd() ?? \"\");", core, StringComparison.Ordinal);
		Assert.DoesNotContain("BridgeRedaction.Redact(Libmpv.Utf8(m->Text)", core, StringComparison.Ordinal);
		Assert.Contains("logLevel: logDetail?.Current.BackendLevel", Code("Mpv", "WindowsMpvBackendLauncher.cs"), StringComparison.Ordinal);
	}

	[Fact]
	public void TheInputLines_NeverSayTyping_OrAnAutoRepeat()
	{
		var trail = Code("Services", "UiDispatch.cs");
		Assert.Contains("if (key != Typing && !e.KeyStatus.WasKeyDown)", trail, StringComparison.Ordinal);
		Assert.Contains("PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => Note(\"wheel\")), true);", trail, StringComparison.Ordinal); // the wheel: the trail only
		Assert.Equal("pressed Enter", UiTrail.KeyName(Windows.System.VirtualKey.Enter, inTextEntry: false));
		Assert.Null(UiTrail.KeyName(Windows.System.VirtualKey.A, inTextEntry: false)); // a character key is never named
	}
}
