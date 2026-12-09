using System.Reactive.Linq;
using System.Xml.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// devlogs (2026-12-06, the owner: "very detailed logs on our dev environment", then "my version of nixie should have more logs"):
/// the one decision of a run's log level, for every input. Every test hands its own environment in: a NIXIE_LOG_LEVEL set on this
/// PC (the owner's has one) never reaches them.
/// </summary>
public sealed class NixieLogLevelTests
{
	private static Func<string, string?> Env(params (string Name, string Value)[] set) =>
		name => set.FirstOrDefault(x => x.Name == name).Value;

	private static readonly Func<string, string?> NoEnv = Env();

	[Fact]
	public void AReleaseShapedRun_NoDataDir_NoVariable_NoSwitch_IsInformation_AsBefore()
	{
		var choice = NixieLogLevel.For(NoEnv, debugBuild: false, dataDir: false, switchOn: false);

		Assert.Equal(LogLevel.Information, choice.Level);
		Assert.False(choice.Detailed);
		Assert.False(choice.SetByEnvironment);
		Assert.Equal("an installed run", choice.Why);
		Assert.Null(choice.BackendLevel); // no --log-level: the backend's command line as before
		Assert.Equal("warn", choice.MpvLevel); // the in-process mpv asks for what it asked for before
	}

	[Theory]
	[InlineData(true, false, false, "a dev build")]
	[InlineData(false, true, false, "data dir: set")]
	[InlineData(false, false, true, "the Detailed logs switch")]
	[InlineData(true, true, false, "a dev build")]
	[InlineData(true, false, true, "the Detailed logs switch")]
	[InlineData(false, true, true, "the Detailed logs switch")]
	[InlineData(true, true, true, "the Detailed logs switch")]
	public void ADevBuild_ADataDir_OrTheSwitch_IsDebug(bool debugBuild, bool dataDir, bool switchOn, string why)
	{
		var choice = NixieLogLevel.For(NoEnv, debugBuild, dataDir, switchOn);

		Assert.Equal(LogLevel.Debug, choice.Level);
		Assert.True(choice.Detailed);
		Assert.Equal(why, choice.Why);
		Assert.Equal("debug", choice.BackendLevel);
		Assert.Equal("v", choice.MpvLevel);
	}

	[Theory]
	[InlineData("debug", LogLevel.Debug, "debug", "v")]
	[InlineData("DEBUG ", LogLevel.Debug, "debug", "v")]
	[InlineData("verbose", LogLevel.Trace, "verbose", "v")] // never mpv's debug: FFmpeg writes request headers there
	[InlineData("Verbose", LogLevel.Trace, "verbose", "v")]
	[InlineData("trace", LogLevel.Trace, "verbose", "v")]
	public void TheVariable_InAnyBuild_ARelease_Too(string value, LogLevel level, string backend, string mpv)
	{
		foreach (var (debugBuild, dataDir, switchOn) in new[] { (false, false, false), (true, true, true), (false, false, true) })
		{
			var choice = NixieLogLevel.For(Env(("NIXIE_LOG_LEVEL", value)), debugBuild, dataDir, switchOn);

			Assert.Equal(level, choice.Level);
			Assert.True(choice.SetByEnvironment);
			Assert.StartsWith("NIXIE_LOG_LEVEL=", choice.Why, StringComparison.Ordinal);
			Assert.Equal(backend, choice.BackendLevel);
			Assert.Equal(mpv, choice.MpvLevel);
		}
	}

	[Fact]
	public void TheVariableSetToInfo_KeepsEvenADevRun_InTheInstalledFormat()
	{
		var choice = NixieLogLevel.For(Env(("NIXIE_LOG_LEVEL", "info")), debugBuild: true, dataDir: true, switchOn: true);

		Assert.Equal(LogLevel.Information, choice.Level);
		Assert.True(choice.SetByEnvironment);
		Assert.Null(choice.BackendLevel);
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("loud")]
	[InlineData("1")]
	public void AnythingElseInTheVariable_CountsAsNotSet(string value)
	{
		Assert.Equal(LogLevel.Information, NixieLogLevel.For(Env(("NIXIE_LOG_LEVEL", value)), false, false, false).Level);
		Assert.Equal("a dev build", NixieLogLevel.For(Env(("NIXIE_LOG_LEVEL", value)), true, false, false).Why);
		Assert.False(NixieLogLevel.For(Env(("NIXIE_LOG_LEVEL", value)), false, false, false).SetByEnvironment);
	}

	[Fact]
	public void TheOldSeaglassPrefix_IsReadToo_AndNixiesWins()
	{
		Assert.Equal(LogLevel.Debug, NixieLogLevel.For(Env(("SEAGLASS_LOG_LEVEL", "debug")), false, false, false).Level);
		Assert.Equal(LogLevel.Trace, NixieLogLevel.For(Env(("SEAGLASS_LOG_LEVEL", "debug"), ("NIXIE_LOG_LEVEL", "verbose")), false, false, false).Level);
	}

	// ---- mpv's levels in the log

	[Theory]
	[InlineData("fatal", LogLevel.Error)]
	[InlineData("error", LogLevel.Error)]
	[InlineData("warn", LogLevel.Warning)]
	[InlineData("info", LogLevel.Information)]
	[InlineData("status", LogLevel.Information)]
	[InlineData("v", LogLevel.Debug)]
	[InlineData("debug", LogLevel.Debug)]
	[InlineData("trace", LogLevel.Trace)]
	public void InADetailedRun_MpvsLevels_MapToTheLogs(string mpv, LogLevel expected) => Assert.Equal(expected, NixieLogLevel.OfMpv(mpv, detailed: true));

	[Theory]
	[InlineData("fatal")]
	[InlineData("error")]
	[InlineData("warn")]
	public void InAnInstalledRun_MpvsMessages_AreWarnings_AsBefore(string mpv) => Assert.Equal(LogLevel.Warning, NixieLogLevel.OfMpv(mpv, detailed: false));

	[Theory]
	[InlineData("v", "vo/gpu-next", "frame 123 presented", true)]
	[InlineData("debug", "vo/gpu-next/libplacebo", "pass 2", true)]
	[InlineData("v", "cplayer", "Run command: script-message, flags=64, args=[args=\"mpvtk-scene\", \"{...}\"]", true)]
	[InlineData("warn", "vo/gpu-next", "a real failure", false)]
	[InlineData("error", "vo/gpu-next", "a real failure", false)]
	[InlineData("v", "cplayer", "Run command: loadfile", false)]
	[InlineData("v", "ffmpeg", "Opening the stream", false)]
	public void MpvsPerFrameChatter_IsLeftOut_BelowInfo(string level, string prefix, string text, bool noise) =>
		Assert.Equal(noise, NixieLogLevel.IsMpvNoise(level, prefix, text));

	// ---- the switch, read before the settings service exists

	[Fact]
	public void TheSwitch_IsReadFromTheSettingsFile_FalseWhenMissingOrUnreadable()
	{
		var folder = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		try
		{
			var file = Path.Combine(folder, KnownFolders.SettingsFileName);
			Assert.False(NixieLogLevel.ReadSwitch(file));
			File.WriteAllText(file, "{ \"DetailedLogs\": true }");
			Assert.True(NixieLogLevel.ReadSwitch(file));
			File.WriteAllText(file, "{ \"DetailedLogs\": false }");
			Assert.False(NixieLogLevel.ReadSwitch(file));
			File.WriteAllText(file, "{ \"DetailedLogs\": \"yes\" }");
			Assert.False(NixieLogLevel.ReadSwitch(file));
			File.WriteAllText(file, "{ not json");
			Assert.False(NixieLogLevel.ReadSwitch(file));
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Fact]
	public void LogDetail_TheSwitch_ChangesTheLevel_AndSaysSoOnce()
	{
		var detail = new LogDetail(NoEnv, debugBuild: false, dataDir: false, switchOn: false);
		var heard = new List<LogLevelChoice>();
		detail.Changed += heard.Add;

		detail.SwitchTo(true);
		detail.SwitchTo(true);

		Assert.Equal(LogLevel.Debug, detail.Current.Level);
		Assert.Single(heard);

		detail.SwitchTo(false); // the way out
		Assert.Equal(LogLevel.Information, detail.Current.Level);
		Assert.Equal(2, heard.Count);
	}

	[Fact]
	public void LogDetail_TheVariableDecides_TheSwitchChangesNothing()
	{
		var detail = new LogDetail(Env(("NIXIE_LOG_LEVEL", "debug")), debugBuild: false, dataDir: false, switchOn: false);
		var heard = 0;
		detail.Changed += _ => heard++;

		detail.SwitchTo(true);
		detail.SwitchTo(false);

		Assert.Equal(LogLevel.Debug, detail.Current.Level);
		Assert.Equal(0, heard);
	}

	[Fact]
	public void LogDetail_ATestCopy_StaysDetailed_WithTheSwitchOff()
	{
		var detail = new LogDetail(NoEnv, debugBuild: false, dataDir: true, switchOn: true);
		detail.SwitchTo(false);

		Assert.True(detail.Current.Detailed);
		Assert.True(detail.DetailedAnyway);
	}

	// ---- the run's header

	[Fact]
	public void TheRunHeader_SaysWhatRan_AndNeverAPathAServerOrAName()
	{
		var line = RunHeader.Line("1.12.2", debugBuild: false, releasePackage: true, NixieLogLevel.For(Env(("NIXIE_LOG_LEVEL", "debug")), false, true, false),
			dataDir: true, new Version(10, 0, 26200, 7462), "2560x1440 at 150%", "Cinematic", "Dark, glass Automatic");

		Assert.Equal("[run] Nixie 1.12.2, Release build (release package); log level Debug (NIXIE_LOG_LEVEL=debug); data dir: set; Windows 10.0.26200; display 2560x1440 at 150%; layout theme Cinematic; app theme Dark, glass Automatic", line);
		Assert.DoesNotContain(":\\", line, StringComparison.Ordinal);
		Assert.DoesNotContain("Users", line, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("http", line, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("log level Information (an installed run); data dir: default",
			RunHeader.Line("1.12.2", false, true, NixieLogLevel.For(NoEnv, false, false, false), false, new Version(10, 0, 22631), "1920x1080 at 100%", "Classic", "Light, glass Automatic"), StringComparison.Ordinal);
	}

	// ---- the server-request line's path

	[Theory]
	[InlineData("http://192.168.1.20:8096/Videos/abc/stream?api_key=0123456789abcdef&static=true", "/Videos/abc/stream")]
	[InlineData("https://media.example.org/jf/Users/Me", "/jf/Users/Me")]
	[InlineData("/api/v2/library/items?cursor=abc&st=signed", "/api/v2/library/items")]
	[InlineData("/api/v2/account/me#x", "/api/v2/account/me")]
	[InlineData(null, "/")]
	public void TheRequestLine_HasThePath_NeverTheHostOrTheQuery(string? address, string path) => Assert.Equal(path, ServerRequestLog.PathOf(address));

	[Fact]
	public void TheRequestLine_IsNotTimed_WhenTheLogIsNotDetailed()
	{
		// a log that isn't detailed (the default until the app sets one) costs nothing per request
		Assert.Equal(0, ServerRequestLog.Start());
	}
}

/// <summary>devlogs: Settings &gt; About, "Detailed logs": what it says, that it is kept across a restart, and that the variable wins.</summary>
[Collection(SessionInfoCollection.Name)]
public sealed class DetailedLogsSwitchTests : IDisposable
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
	private static readonly XNamespace Toolkit = "using:CommunityToolkit.WinUI.Controls";

	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));

	static DetailedLogsSwitchTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public void Dispose()
	{
		if (Directory.Exists(_root))
		{
			Directory.Delete(_root, true);
		}
	}

	private string SettingsFile => Path.Combine(_root, KnownFolders.SettingsFileName);

	private (SettingsViewModel Page, Mock<IMpvBackend> Backend) Open(LogDetail detail)
	{
		var backend = new Mock<IMpvBackend>();
		backend.SetupGet(x => x.StatusChanged).Returns(Observable.Never<MpvBackendStatus>());
		backend.SetupGet(x => x.Status).Returns(new MpvBackendStatus(MpvBackendState.Running));
		var page = new SettingsViewModel(new Settings.Settings(new LocalSettingsService(new KnownFolders(_root))), backend.Object, Mock.Of<IJellyfinClient>(), null!,
			logDetail: detail);
		return (page, backend);
	}

	private static Func<string, string?> NoEnv => _ => null;

	[Fact]
	public void OffByDefault_TurnedOn_ItIsKeptAcrossARestart_AndTheNextRunIsDetailed()
	{
		var detail = new LogDetail(NoEnv, debugBuild: false, dataDir: false, switchOn: NixieLogLevel.ReadSwitch(SettingsFile));
		var (page, backend) = Open(detail);
		Assert.False(page.DetailedLogs);
		Assert.True(page.DetailedLogsChangeable);
		Assert.Equal(SettingsViewModel.DetailedLogsText, page.DetailedLogsDescription);

		page.DetailedLogs = true;

		Assert.True(page.DetailedLogs);
		Assert.Equal(LogLevel.Debug, detail.Current.Level); // the app's log at once
		Assert.True(page.BackendRestarted.Wait(TimeSpan.FromSeconds(5)));
		backend.Verify(x => x.ShutdownAsync(), Times.Once); // an idle player starts again with it

		// a restart: the switch read before the settings service, then the page
		var next = new LogDetail(NoEnv, debugBuild: false, dataDir: false, switchOn: NixieLogLevel.ReadSwitch(SettingsFile));
		Assert.Equal(LogLevel.Debug, next.Current.Level);
		Assert.Equal("the Detailed logs switch", next.Current.Why);
		Assert.True(Open(next).Page.DetailedLogs);

		// and the way out, kept too
		var (again, _) = Open(next);
		again.DetailedLogs = false;
		Assert.Equal(LogLevel.Information, next.Current.Level);
		Assert.False(new LogDetail(NoEnv, false, false, NixieLogLevel.ReadSwitch(SettingsFile)).Current.Detailed);
	}

	[Fact]
	public void TheVariableOnThisPC_ShowsItOn_AndTheSwitchCantChangeIt()
	{
		var detail = new LogDetail(name => name == "NIXIE_LOG_LEVEL" ? "debug" : null, debugBuild: false, dataDir: false, switchOn: false);
		var (page, backend) = Open(detail);

		Assert.True(page.DetailedLogs);
		Assert.False(page.DetailedLogsChangeable);
		Assert.Equal(SettingsViewModel.DetailedLogsText + " Set on this PC by NIXIE_LOG_LEVEL.", page.DetailedLogsDescription);

		page.DetailedLogs = false;

		Assert.True(page.DetailedLogs);
		Assert.False(NixieLogLevel.ReadSwitch(SettingsFile));
		backend.Verify(x => x.ShutdownAsync(), Times.Never);
	}

	[Theory]
	[InlineData(false, true)] // a test copy (a data folder of its own)
	[InlineData(true, false)] // a dev build (the review's Nit: it said "A test copy" there too)
	[InlineData(true, true)]
	public void ACopyDetailedAnyway_SaysItKeepsTheFullerLogEitherWay_InWordsThatFitIt_AndTheSwitchRestartsNothing(bool debugBuild, bool dataDir)
	{
		var detail = new LogDetail(NoEnv, debugBuild, dataDir, switchOn: false);
		var (page, backend) = Open(detail);

		Assert.Equal(SettingsViewModel.DetailedLogsText + " This copy of Nixie keeps the fuller log either way.", page.DetailedLogsDescription);
		Assert.DoesNotContain("test copy", page.DetailedLogsDescription, StringComparison.OrdinalIgnoreCase);
		page.DetailedLogs = true;
		Assert.True(NixieLogLevel.ReadSwitch(SettingsFile));
		backend.Verify(x => x.ShutdownAsync(), Times.Never); // the level didn't change
	}

	[Fact]
	public void TheWords_AreTheOwners_AndPlain()
	{
		Assert.Equal("Keeps a fuller log on this PC to help track down problems. Nothing is sent anywhere.", SettingsViewModel.DetailedLogsText);
		var words = SettingsViewModel.DetailedLogsText + " Set on this PC by NIXIE_LOG_LEVEL. " + SettingsViewModel.DetailedAnywayText;
		Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("dashboard", words, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("admin", words, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void SettingsAbout_HasTheSwitch_NamedForNarrator_AndBoundBothWays()
	{
		var about = AccountMenuXamlTests.Groups().Single(g => (string?)g.Descendants(Presentation + "TextBlock").First().Attribute("Text") == "About");
		var card = about.Elements(Toolkit + "SettingsCard").Single(c => (string?)c.Attribute(Xaml + "Name") == "DetailedLogsCard");
		Assert.Equal("Detailed logs", (string?)card.Attribute("Header"));
		Assert.Equal("{x:Bind ViewModel.DetailedLogsDescription}", (string?)card.Attribute("Description"));
		var toggle = card.Elements(Presentation + "ToggleSwitch").Single();
		Assert.Equal("Detailed logs", (string?)toggle.Attribute("AutomationProperties.Name"));
		Assert.Equal("{x:Bind ViewModel.DetailedLogs, Mode=TwoWay}", (string?)toggle.Attribute("IsOn"));
		Assert.Equal("{x:Bind ViewModel.DetailedLogsChangeable}", (string?)toggle.Attribute("IsEnabled"));
		// before Report a problem, which a fuller log helps
		var names = about.Elements(Toolkit + "SettingsCard").Select(c => (string?)c.Attribute(Xaml + "Name")).ToList();
		Assert.True(names.IndexOf("DetailedLogsCard") < names.IndexOf("ReportProblemCard"));
	}
}
