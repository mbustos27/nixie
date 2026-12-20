using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

public sealed class ReportFactsWaitTests
{
	[Fact]
	public async Task AServerThatNeverAnswers_HoldsTheFormBackOnlyForTheLimit_EvenIfItIgnoresCancellation()
	{
		var started = Environment.TickCount64;
		var answer = await ReportFactsWait.WithinAsync<string>(_ => new TaskCompletionSource<string?>().Task, TimeSpan.FromMilliseconds(200));
		Assert.Null(answer);
		Assert.InRange(Environment.TickCount64 - started, 150, 2000);
	}

	[Fact]
	public async Task AnAnswerInTimeIsUsed_AndAFailureIsNone()
	{
		Assert.Equal("12.4.0", await ReportFactsWait.WithinAsync<string>(_ => Task.FromResult<string?>("12.4.0"), TimeSpan.FromSeconds(5)));
		Assert.Null(await ReportFactsWait.WithinAsync<string>(_ => Task.FromException<string?>(new HttpRequestException("down")), TimeSpan.FromSeconds(5)));
		Assert.Null(await ReportFactsWait.WithinAsync<string>(_ => throw new InvalidOperationException(), TimeSpan.FromSeconds(5)));
	}

	[Fact]
	public void TheSettingsCard_WaitsThroughTheLimit_AndIgnoresASecondClickWhileOneRuns()
	{
		var code = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Views/SettingsPage.xaml.cs"));
		Assert.Contains("ReportFactsWait.WithinAsync<string>", code);
		Assert.DoesNotContain("FromSeconds(4)", code);
		Assert.Contains("if (_reportOpening)", code);
		Assert.Contains("ReportProblemCard.IsEnabled = false;", code);
		Assert.Contains("ReportProblemCard.IsEnabled = true;", code); // the way out: the card comes back whatever happened
	}

	[Fact]
	public void SavingTheLog_ReadsAndScrubsOffTheUiThread_OneAtATime_AndTheCardComesBack()
	{
		var code = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Views/SettingsPage.xaml.cs"));
		Assert.Contains("await Task.Run(() => ReportLog.Save(", code);
		Assert.Contains("if (_logSaving)", code);
		Assert.Contains("SaveReportLogCard.IsEnabled = true;", code);
	}

	[Fact]
	public void TheCardsSayWhatTheyDo_TheFramesSwitchNamesTheSecondConnection_AndNothingIsSaidAboutHiddenSeams()
	{
		var xaml = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Views/SettingsPage.xaml"));
		Assert.Contains("second connection to the server", xaml);
		Assert.Contains("Nixie sends nothing to GitHub", xaml);
		Assert.DoesNotContain("hidden until the frames", xaml);
	}

	[Fact]
	public void TheLimitIsUnderTwoSeconds() => Assert.True(ReportFactsWait.Limit < TimeSpan.FromSeconds(2));
}
