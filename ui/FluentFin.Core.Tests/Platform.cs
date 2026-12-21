using System.Text;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;

namespace FluentFin.Core.Tests;

/// <summary>
/// Why a test runs on Windows only. Every test that carries one is listed in docs\CORE-TESTS-LINUX.md
/// (<see cref="WindowsOnlyListTests"/> compares the two).
/// </summary>
internal static class NeedsWindows
{
	public const string Dpapi = "needs Windows: DPAPI encrypts what is kept";
	public const string TwoWindows = "needs Windows: DPAPI, and the named locks two windows of the app share";
	public const string PowerShell = "needs Windows: runs a script in Windows PowerShell (powershell.exe)";
	public const string NetFramework = "needs Windows: compiles and runs the update helper with .NET Framework's csc.exe";
	public const string Kernel32 = "needs Windows: calls kernel32.dll";
	public const string NamedEvent = "needs Windows: named events between two windows of the app";
	public const string HeldFile = "needs Windows: a file held open can't be replaced (elsewhere it can)";
	public const string MutexAcl = "needs Windows: a mutex with an access control list";
}

/// <summary>A fact that runs on Windows, as any other, and is skipped elsewhere with its reason. Only for what truly needs Windows.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
	public WindowsFactAttribute(string reason)
	{
		Reason = reason;
		if (!OperatingSystem.IsWindows())
		{
			Skip = reason;
		}
	}

	public string Reason { get; }
}

/// <summary><see cref="WindowsFactAttribute"/> for a theory.</summary>
public sealed class WindowsTheoryAttribute : TheoryAttribute
{
	public WindowsTheoryAttribute(string reason)
	{
		Reason = reason;
		if (!OperatingSystem.IsWindows())
		{
			Skip = reason;
		}
	}

	public string Reason { get; }
}

internal static class TestPaths
{
	/// <summary>A Windows path as this system writes a full path: itself on Windows, "/C:/Users/me/" for <c>C:\Users\me\</c> elsewhere.</summary>
	public static string Native(string windowsPath) =>
		OperatingSystem.IsWindows() || windowsPath.Length == 0 ? windowsPath : "/" + windowsPath.Replace('\\', '/');
}

internal static class TestTokens
{
	/// <summary>
	/// The user's TMDb token over <paramref name="settings"/>: with DPAPI on Windows, as the app keeps it; elsewhere with a stand-in,
	/// for the tests of what a kept token does (how it is kept is <see cref="TmdbTokenTests"/>, on Windows only).
	/// </summary>
	public static TmdbToken For(ILocalSettingsService settings) => OperatingSystem.IsWindows()
		? new TmdbToken(settings)
		: new TmdbToken(settings)
		{
			StandIn = (text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
				bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))])),
		};
}
