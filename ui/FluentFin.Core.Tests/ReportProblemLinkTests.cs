using System.Web;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Updates;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.15 (report, R1): the bug form's link. Every dropdown value is checked against bug.yml itself.</summary>
public class ReportProblemLinkTests
{
	private static readonly ReportFacts s_all = new("1.15.0", "DriveIn", ColorMode.HighContrast, GlassChoice.Reduced, 26100, "10.11.3", false, InstallKind.Portable);

	/// <summary>The form's dropdowns: id → option texts, read from .github\ISSUE_TEMPLATE\bug.yml.</summary>
	private static Dictionary<string, List<string>> FormOptions()
	{
		var path = Path.Combine(Path.GetFullPath(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "..")), ".github", "ISSUE_TEMPLATE", "bug.yml");
		var result = new Dictionary<string, List<string>>();
		string? id = null;
		var inOptions = false;
		foreach (var raw in File.ReadAllLines(path))
		{
			var line = raw.TrimEnd();
			var t = line.TrimStart();
			if (t.StartsWith("id: "))
			{
				id = t[4..].Trim();
				inOptions = false;
			}
			else if (t == "options:")
			{
				inOptions = true;
				result[id!] = [];
			}
			else if (inOptions && t.StartsWith("- "))
			{
				result[id!].Add(t[2..].Trim());
			}
			else if (inOptions && t.Length > 0)
			{
				inOptions = false;
			}
		}

		return result;
	}

	private static Dictionary<string, string> Query(string url)
	{
		var q = HttpUtility.ParseQueryString(new Uri(url).Query);
		return q.AllKeys.ToDictionary(k => k!, k => q[k]!);
	}

	[Fact]
	public void Link_IsTheReleaseRepositorysBugForm_WithEveryFact()
	{
		var url = ReportProblemLink.Build(s_all);

		Assert.StartsWith($"https://github.com/{UpdateSource.Repository}/issues/new?template=bug.yml&", url);
		Assert.Equal("mbustos27/nixie", UpdateSource.Repository);
		var q = Query(url);
		Assert.Equal("bug.yml", q["template"]);
		Assert.Equal("1.15.0", q["version"]);
		Assert.Equal("Drive-in", q["theme"]);
		Assert.Equal("A high-contrast theme", q["colors"]);
		Assert.Equal("Reduced", q["glass"]);
		Assert.Equal("Windows 11 24H2", q["windows"]);
		Assert.Equal("10.11.3", q["jellyfin"]);
		Assert.Equal("Portable (.zip)", q["install"]);
		Assert.True(url.Length < 600, "the link stays far under the length a browser or GitHub accepts");
	}

	[Fact]
	public void EveryDropdownValue_IsAnOptionOfTheFormItself()
	{
		var options = FormOptions();
		var values = new List<(string Field, string Value)>();
		foreach (var theme in new[] { "DriveIn", "Cinematic", "Editorial", "Classic" })
		{
			values.Add(("theme", ReportProblemLink.ThemeOption(theme)!));
		}

		foreach (var c in new[] { ColorMode.Dark, ColorMode.Light, ColorMode.HighContrast })
		{
			values.Add(("colors", ReportProblemLink.ColorsOption(c)!));
		}

		foreach (var g in Enum.GetValues<GlassChoice>())
		{
			values.Add(("glass", ReportProblemLink.GlassOption(g)));
		}

		foreach (var i in new[] { InstallKind.Installer, InstallKind.Portable, InstallKind.Source })
		{
			values.Add(("install", ReportProblemLink.InstallOption(i)!));
		}

		Assert.Equal(4 + 3 + Enum.GetValues<GlassChoice>().Length + 3, values.Count);
		foreach (var (field, value) in values)
		{
			Assert.True(options.TryGetValue(field, out var list) && list.Contains(value), $"{field}={value} is not an option of bug.yml");
		}

		// the other way: every option the form offers for these fields is one Nixie can fill (except "all of them", which only the person knows)
		Assert.Equal(options["colors"].Order(), new[] { "Dark", "Light", "A high-contrast theme" }.Order());
		Assert.Equal(options["glass"].Order(), Enum.GetValues<GlassChoice>().Select(ReportProblemLink.GlassOption).Order());
		Assert.Equal(options["install"].Order(), new[] { "Installer (.msi)", "Portable (.zip)", "Built from source" }.Order());
		Assert.Equal(options["theme"].Where(o => !o.StartsWith("It happens")).Order(), new[] { "DriveIn", "Cinematic", "Editorial", "Classic" }.Select(ReportProblemLink.ThemeOption).Order());
	}

	[Fact]
	public void UnknownFacts_AreLeftOut_NotGuessed()
	{
		var q = Query(ReportProblemLink.Build(new("1.15.0", null, ColorMode.Unknown, GlassChoice.Automatic, 0, null, false, InstallKind.Unknown)));

		Assert.Equal(new[] { "template", "version", "glass" }.Order(), q.Keys.Order());
		Assert.Equal("Automatic", q["glass"]);
		Assert.Null(ReportProblemLink.ThemeOption("Mystery"));
		Assert.Null(ReportProblemLink.ThemeOption(null));
	}

	[Theory]
	[InlineData(19045, "Windows 10 22H2")]
	[InlineData(22000, "Windows 11 21H2")]
	[InlineData(22621, "Windows 11 22H2")]
	[InlineData(22631, "Windows 11 23H2")]
	[InlineData(26100, "Windows 11 24H2")]
	[InlineData(26200, "Windows 11 25H2")]
	[InlineData(30000, "Windows 11, build 30000")]
	[InlineData(19044, "Windows 10, build 19044")]
	[InlineData(0, null)]
	public void WindowsText_NamesTheBuild(int build, string? expected) => Assert.Equal(expected, ReportProblemLink.WindowsText(build));

	[Theory]
	[InlineData("10.11.3", "10.11.3")]
	[InlineData("2026.12.1+abc", "2026.12.1+abc")]
	[InlineData("  1.2.3  ", "1.2.3")]
	[InlineData("192.168.1.20", null)]
	[InlineData("http://10.0.0.5:8096", null)]
	[InlineData("my-server.example.com/path", null)]
	[InlineData("name with spaces", null)]
	[InlineData("alice@home", null)]
	[InlineData("a?token=zzz", null)]
	[InlineData("", null)]
	[InlineData("abc", null)]
	[InlineData("1.2.3.4.5.6.7.8.9.0.1.2.3.4.5.6.7.8.9.0.1.2.3.4.5.6.7", null)]
	public void SafeVersion_KeepsANumberAndNothingElse(string? text, string? expected) => Assert.Equal(expected, ReportProblemLink.SafeVersion(text));

	[Fact]
	public void ServerField_SaysSilo_AndNeverAnAddress()
	{
		Assert.Equal("Silo", ReportProblemLink.ServerField(null, true));
		Assert.Equal("Silo 0.9.2", ReportProblemLink.ServerField("0.9.2", true));
		Assert.Equal("Silo", ReportProblemLink.ServerField("https://silo.example.com", true));
		Assert.Null(ReportProblemLink.ServerField("https://media.example.com", false));
		Assert.Equal("Silo 0.9.2", Query(ReportProblemLink.Build(s_all with { IsSilo = true, ServerVersion = "0.9.2" }))["jellyfin"]);
	}

	[Fact]
	public void Link_NeverCarriesAnAddressNameOrToken_EvenFromHostileFacts()
	{
		var hostile = s_all with { Version = "1.0&token=SECRET", ServerVersion = "http://192.168.1.9:8096/?api_key=SECRET", ThemeId = "alice@example.com" };
		var url = ReportProblemLink.Build(hostile);

		Assert.DoesNotContain("SECRET", url);
		Assert.DoesNotContain("192.168", url);
		Assert.DoesNotContain("alice", url);
		Assert.DoesNotContain("api_key", url);
		var q = Query(url);
		Assert.False(q.ContainsKey("version") || q.ContainsKey("jellyfin") || q.ContainsKey("theme"));
	}

	[Theory]
	[InlineData(false, false, InstallKind.Source)]
	[InlineData(false, true, InstallKind.Source)]
	[InlineData(true, true, InstallKind.Installer)]
	[InlineData(true, false, InstallKind.Portable)]
	public void InstallOf_ReadsTheRunningCopy(bool release, bool msi, InstallKind expected) => Assert.Equal(expected, ReportProblemLink.InstallOf(release, msi));

	[Fact]
	public void SettingsLink_IsTheBlankForm_AndTheCardsAreWired()
	{
		Assert.Equal(ReportProblemLink.BlankUrl, SettingsViewModel.ReportProblemUrl);
		var code = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Views/SettingsPage.xaml.cs"));
		Assert.Contains("ReportProblemLink.Build(await ReadReportFactsAsync())", code);
		Assert.Contains("OnSaveReportLogClick", File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Views/SettingsPage.xaml")));
	}
}
