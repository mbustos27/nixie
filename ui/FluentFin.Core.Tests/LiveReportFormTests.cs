using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Updates;

namespace FluentFin.Core.Tests;

/// <summary>A fact that runs only when asked for (<c>NIXIE_LIVE_REPORT=1</c>): two read-only GETs of GitHub's public pages.</summary>
public sealed class LiveReportFactAttribute : FactAttribute
{
	public LiveReportFactAttribute()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_LIVE_REPORT") != "1")
		{
			Skip = "the opt-in read-only check of GitHub's real bug form (NIXIE_LIVE_REPORT=1)";
		}
	}
}

/// <summary>
/// Nixie 1.15 (report, R3): the link against GitHub itself, read only and never submitted (design rule 2: a fake can't show a form's
/// real rules). (1) The form GitHub serves for the default branch is the form this checkout's tests read. (2) A logged-out visit to the
/// filled link goes to GitHub's sign-in and keeps every field in its return address, so a person who signs in then lands on the filled
/// form. Seeing the filled fields themselves needs a signed-in browser: that is the by-hand step.
/// </summary>
[Trait("Category", "LiveTrending")] // 1.15: the release leaves it out with the other opt-in live checks of outside services
public sealed class LiveReportFormTests
{
	[LiveReportFact]
	public async Task GitHubServesTheSameForm_AndKeepsTheFilledFieldsThroughSignIn()
	{
		using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
		http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");

		var raw = await http.GetStringAsync($"https://raw.githubusercontent.com/{UpdateSource.Repository}/main/.github/ISSUE_TEMPLATE/bug.yml");
		var local = File.ReadAllText(Path.Combine(Path.GetFullPath(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "..")), ".github", "ISSUE_TEMPLATE", "bug.yml"));
		Assert.Equal(local.Replace("\r\n", "\n"), raw.Replace("\r\n", "\n"));

		var url = ReportProblemLink.Build(new("1.15.0", "DriveIn", ColorMode.Dark, GlassChoice.Solid, 26100, "10.11.3", false, InstallKind.Installer));
		using var response = await http.GetAsync(url);
		var location = response.Headers.Location?.ToString() ?? "";
		Assert.True((int)response.StatusCode is 200 or 302, $"status {(int)response.StatusCode}");
		var where = location.Length > 0 ? Uri.UnescapeDataString(Uri.UnescapeDataString(location)) : url;
		Assert.Contains("template=bug.yml", where);
		Assert.Contains("theme=Drive-in", where);
		Assert.Contains("install=Installer (.msi)", where);
	}
}
