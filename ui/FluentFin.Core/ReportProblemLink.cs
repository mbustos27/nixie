using System.Text;

namespace FluentFin.Core;

/// <summary>
/// Nixie 1.15: the "Report a problem" link opens the bug form with the facts Nixie already knows filled in (version,
/// Windows version, Glass). Nothing private goes in it: no server address, user name, token, PC name or path; the page
/// is public (AGENTS.md section 5). The field ids are those of .github/ISSUE_TEMPLATE/bug.yml; a dropdown's value must
/// match one of its options exactly or GitHub leaves it empty.
/// </summary>
public static class ReportProblemLink
{
	public const string Template = "bug.yml";

	/// <summary>The form with the version, Windows and Glass filled in; <paramref name="baseUrl"/> is the new-issue address.</summary>
	public static string Build(string baseUrl, string appVersion, Version? windows, string? glassName)
	{
		var sb = new StringBuilder(baseUrl);
		sb.Append("?template=").Append(Template);
		Add(sb, "version", appVersion);
		Add(sb, "windows", WindowsName(windows));
		if (glassName is "Automatic" or "Full" or "Reduced" or "Solid")
		{
			Add(sb, "glass", glassName);
		}

		return sb.ToString();
	}

	/// <summary>"Windows 11 (build 26100)", "Windows 10 (build 19045)", or null when the version isn't known.</summary>
	public static string? WindowsName(Version? v)
	{
		if (v is null || v.Major < 10)
		{
			return null;
		}

		return $"Windows {(v.Build >= 22000 ? 11 : 10)} (build {v.Build})";
	}

	private static void Add(StringBuilder sb, string key, string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			sb.Append('&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
		}
	}
}
