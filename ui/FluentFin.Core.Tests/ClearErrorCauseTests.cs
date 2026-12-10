using System.Net.Sockets;
using FluentFin.Core.ViewModels;
using Microsoft.Kiota.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (clear, pass 2: "errors that name the cause"): the saved sign-in at the app's start that throws said "Couldn't sign in to
/// the server. Try again" whatever happened. It names the cause when it is known, in this PC's words (rule 11).
/// </summary>
public sealed class ClearErrorCauseTests
{
	private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

	public static TheoryData<string, Exception, bool, string> Causes => new()
	{
		{ "Home server", new TaskCanceledException(), true,
			"Home server didn't answer within 10 seconds, so Nixie couldn't sign in. Check this PC's connection, then try again." },
		{ "Home server", new HttpRequestException("x", new TimeoutException()), false,
			"Home server didn't answer within 10 seconds, so Nixie couldn't sign in. Check this PC's connection, then try again." },
		{ "Home server", new HttpRequestException("x", new SocketException((int)SocketError.ConnectionRefused)), false,
			"Nixie couldn't reach Home server to sign in. Check this PC's connection, then try again." },
		{ "", new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound)), false,
			"Nixie couldn't reach the server to sign in. Check this PC's connection, then try again." },
		{ "Home server", new ApiException("x") { ResponseStatusCode = 503 }, false,
			"Home server had a problem answering, so Nixie couldn't sign in. Try again; if it keeps happening, its owner may need to know." },
		{ "Home server", new ApiException("x") { ResponseStatusCode = 403 }, false,
			"Home server doesn't let your account in just now. Only the server's owner can change that." },
		{ "Home server", new InvalidOperationException("a bug of Nixie's"), false,
			"Couldn't sign in to Home server. Try again; if it keeps happening, the app's log has the details." },
	};

	[Theory]
	[MemberData(nameof(Causes))]
	public void TheStartSignIn_NamesItsCause_WhenItIsKnown(string name, Exception ex, bool timedOut, string said)
	{
		Assert.Equal(said, LoadMessages.StartSignInFailed(ex, timedOut, name, Limit));
		Assert.DoesNotContain("your server", said, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("Jellyfin", said, StringComparison.Ordinal);   // a Silo server's start says the same
	}

	[Fact]
	public void TheAppsStart_UsesIt()
	{
		var handler = ClearPaths.Text("FluentFin", "Activation", "DefaultActivationHandler.cs");
		Assert.Contains("problem = Core.ViewModels.LoadMessages.StartSignInFailed(ex, bound.IsCancellationRequested, name, SignInTimeout);", handler, StringComparison.Ordinal);
	}

	// ---- the empty rows' line (HomeViewModel.Watching.cs), where each theme's Home would show the rows

	[Theory]
	[InlineData("Views", "HomePage.xaml")]
	[InlineData("Themes", "DriveIn", "Views", "DriveInHomePage.xaml")]
	[InlineData("Themes", "Cinematic", "Views", "CinematicHomePage.xaml")]
	[InlineData("Themes", "Editorial", "Views", "EditorialHomePage.xaml")]
	public void EveryThemesHome_ShowsTheEmptyRowsLine(params string[] path)
	{
		var page = ClearPaths.Text(["FluentFin", .. path]);
		Assert.Contains("x:Name=\"WatchingNote\"", page, StringComparison.Ordinal);
		Assert.Contains("Text=\"{x:Bind ViewModel.WatchingNote, Mode=OneWay}\"", page, StringComparison.Ordinal);
		Assert.Contains("Visibility=\"{x:Bind ViewModel.HasWatchingNote, Mode=OneWay}\"", page, StringComparison.Ordinal);
	}
}
