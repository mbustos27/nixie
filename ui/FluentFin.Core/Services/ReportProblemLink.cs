using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentFin.Core.Settings;
using FluentFin.Core.Updates;

namespace FluentFin.Core.Services;

/// <summary>How this copy of Nixie was put on the PC: the bug form's "How you run Nixie".</summary>
public enum InstallKind
{
	Unknown,
	Installer,
	Portable,
	Source,
}

/// <summary>Whether Windows is in dark, light or a high-contrast color mode: the bug form's "Dark, light or high contrast".</summary>
public enum ColorMode
{
	Unknown,
	Dark,
	Light,
	HighContrast,
}

/// <summary>
/// What the report's link says about this copy. Never the server's address, a user name or a token: the only server facts are its
/// kind and its version number (<see cref="ReportProblemLink.SafeVersion"/> drops anything else).
/// </summary>
/// <param name="Version">Nixie's version ("1.15.0").</param>
/// <param name="ThemeId">The layout theme's id ("DriveIn", "Cinematic", "Editorial", "Classic"); null or unknown leaves the field empty.</param>
/// <param name="Colors">Windows' color mode.</param>
/// <param name="Glass">Settings > Appearance > Glass, as chosen (not as it resolves).</param>
/// <param name="OsBuild">Windows' build number (26200), 0 when not known.</param>
/// <param name="ServerVersion">The server's version number only, null when not known.</param>
/// <param name="IsSilo">The signed-in server is Silo (the field then says "Silo" and its build).</param>
/// <param name="Install">How Nixie was installed.</param>
public sealed record ReportFacts(
	string Version,
	string? ThemeId,
	ColorMode Colors,
	GlassChoice Glass,
	int OsBuild,
	string? ServerVersion,
	bool IsSilo,
	InstallKind Install);

/// <summary>
/// Nixie 1.15 (report, R1): Settings > About > Report a problem opens the repository's bug form (<c>.github\ISSUE_TEMPLATE\bug.yml</c>)
/// with its fields already filled from the link. A dropdown's value is the form's option text exactly (GitHub drops a value that
/// isn't an option: <c>ReportProblemLinkTests</c> reads them from bug.yml itself). The link is built from <see cref="UpdateSource.Repository"/>,
/// so it follows a rename. Nixie sends nothing: the person reads the form and submits it in their browser.
/// </summary>
public static partial class ReportProblemLink
{
	/// <summary>The form's file name: <c>?template=bug.yml</c>.</summary>
	public const string Template = "bug.yml";

	/// <summary>The bug form with nothing filled in (also where a copy whose facts can't be read goes).</summary>
	public static string BlankUrl { get; } = $"{UpdateSource.RepositoryUrl}/issues/new?template={Template}";

	/// <summary>The form's dropdown for <paramref name="id"/>: the option text for a layout theme id, or null when none matches.</summary>
	public static string? ThemeOption(string? themeId) => themeId?.Trim().ToLowerInvariant() switch
	{
		"drivein" => "Drive-in",
		"cinematic" => "Cinematic",
		"editorial" => "Editorial",
		"classic" => "Classic",
		_ => null,
	};

	public static string? ColorsOption(ColorMode mode) => mode switch
	{
		ColorMode.Dark => "Dark",
		ColorMode.Light => "Light",
		ColorMode.HighContrast => "A high-contrast theme",
		_ => null,
	};

	public static string GlassOption(GlassChoice glass) => glass switch
	{
		GlassChoice.Full => "Full",
		GlassChoice.Reduced => "Reduced",
		GlassChoice.Solid => "Solid",
		_ => "Automatic",
	};

	public static string? InstallOption(InstallKind kind) => kind switch
	{
		InstallKind.Installer => "Installer (.msi)",
		InstallKind.Portable => "Portable (.zip)",
		InstallKind.Source => "Built from source",
		_ => null,
	};

	/// <summary>The kind of install: a dev build is "from source", else the MSI's folder says installer, anything else portable.</summary>
	public static InstallKind InstallOf(bool isReleasePackage, bool isMsiInstall) =>
		!isReleasePackage ? InstallKind.Source : isMsiInstall ? InstallKind.Installer : InstallKind.Portable;

	/// <summary>"Windows 11 24H2" from a build number; a build this table doesn't know says "Windows 11, build N" (10 below 22000).</summary>
	public static string? WindowsText(int build) => build switch
	{
		<= 0 => null,
		19045 => "Windows 10 22H2",
		>= 22000 and < 22621 => "Windows 11 21H2",
		>= 22621 and < 22631 => "Windows 11 22H2",
		>= 22631 and < 26100 => "Windows 11 23H2",
		>= 26100 and < 26200 => "Windows 11 24H2",
		>= 26200 and < 26300 => "Windows 11 25H2",
		>= 22000 => string.Create(CultureInfo.InvariantCulture, $"Windows 11, build {build}"),
		_ => string.Create(CultureInfo.InvariantCulture, $"Windows 10, build {build}"),
	};

	/// <summary>
	/// A version number or a build name and nothing that could be an address, a name or a token: letters, digits and <c>. - + _</c>, at most
	/// 40 characters, and no run of 4 dotted numbers that reads as an IPv4 address. Null for anything else.
	/// </summary>
	public static string? SafeVersion(string? text)
	{
		var value = text?.Trim();
		if (string.IsNullOrEmpty(value) || value.Length > 40 || !VersionShape().IsMatch(value) || IpShape().IsMatch(value) || !value.Any(char.IsDigit))
		{
			return null;
		}

		return value;
	}

	/// <summary>The form's "Jellyfin server version" text: the number; for Silo "Silo" and its build when known.</summary>
	public static string? ServerField(string? serverVersion, bool isSilo)
	{
		var version = SafeVersion(serverVersion);
		return isSilo ? (version is null ? "Silo" : $"Silo {version}") : version;
	}

	/// <summary>The link: the bug form with every fact this copy knows filled in. The facts that aren't known are left out, not guessed.</summary>
	public static string Build(ReportFacts facts)
	{
		ArgumentNullException.ThrowIfNull(facts);
		var fields = new List<(string Name, string? Value)>
		{
			("version", SafeVersion(facts.Version)),
			("theme", ThemeOption(facts.ThemeId)),
			("colors", ColorsOption(facts.Colors)),
			("glass", GlassOption(facts.Glass)),
			("windows", WindowsText(facts.OsBuild)),
			("jellyfin", ServerField(facts.ServerVersion, facts.IsSilo)),
			("install", InstallOption(facts.Install)),
		};

		var url = new StringBuilder(BlankUrl);
		foreach (var (name, value) in fields)
		{
			if (!string.IsNullOrEmpty(value))
			{
				url.Append('&').Append(name).Append('=').Append(Uri.EscapeDataString(value));
			}
		}

		return url.ToString();
	}

	[GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+\-]*$")]
	private static partial Regex VersionShape();

	[GeneratedRegex(@"(^|[^0-9])\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}($|[^0-9])")]
	private static partial Regex IpShape();
}
