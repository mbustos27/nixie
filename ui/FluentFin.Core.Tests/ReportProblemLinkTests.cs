namespace FluentFin.Core.Tests;

/// <summary>1.15: Report a problem opens the bug form with the version, Windows and Glass filled in, and nothing private.</summary>
public sealed class ReportProblemLinkTests
{
	private const string Base = "https://github.com/mbustos27/nixie/issues/new";

	[Fact]
	public void Build_FillsVersionWindowsAndGlass()
	{
		var url = ReportProblemLink.Build(Base, "1.15.0", new Version(10, 0, 26100), "Reduced");
		Assert.Equal(Base + "?template=bug.yml&version=1.15.0&windows=Windows%2011%20%28build%2026100%29&glass=Reduced", url);
	}

	[Theory]
	[InlineData(19045, "Windows 10 (build 19045)")]
	[InlineData(22000, "Windows 11 (build 22000)")]
	public void WindowsName_TellsTenFromEleven(int build, string expected) =>
		Assert.Equal(expected, ReportProblemLink.WindowsName(new Version(10, 0, build)));

	[Fact]
	public void Build_LeavesOutWhatItDoesNotKnow()
	{
		var url = ReportProblemLink.Build(Base, "1.15.0", null, "Pink");
		Assert.Equal(Base + "?template=bug.yml&version=1.15.0", url);
	}

	[Fact]
	public void Build_CarriesNothingPrivate()
	{
		var url = ReportProblemLink.Build(Base, "1.15.0", Environment.OSVersion.Version, "Full");
		Assert.DoesNotContain(Environment.MachineName, url, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain(Environment.UserName, url, StringComparison.OrdinalIgnoreCase);
	}
}
