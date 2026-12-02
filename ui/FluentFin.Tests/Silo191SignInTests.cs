using FluentFin.Core.Services;
using FluentFin.Services;
using Microsoft.Kiota.Abstractions;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.9.1 (silo, audit-desktop.md section 4, item 5): a locked sign-in name (429 with Retry-After: 15 minutes) and a server
/// too busy to check a password (503) said "answered with an error (429). Check that this is the address of the Jellyfin server
/// you use." The words now say what happened and what to do. From the contract, not yet a live Silo.
/// </summary>
public sealed class Silo191SignInTests
{
	private const string Url = "https://silo.example";

	private static ApiException Busy(int status, string? retryAfter = null) =>
		new("The server returned an unexpected status code")
		{
			ResponseStatusCode = status,
			ResponseHeaders = retryAfter is null ? new Dictionary<string, IEnumerable<string>>() : new Dictionary<string, IEnumerable<string>> { ["Retry-After"] = [retryAfter] },
		};

	[Fact]
	public void ALockedName_SaysHowLong_InMinutes()
	{
		var text = JellyfinAuthenticationService.DescribeFailure(Busy(429, "900"), Url);

		Assert.Equal("Too many sign-in attempts just now. Try again in about 15 minutes.", text);
	}

	[Theory]
	[InlineData("30", "Too many sign-in attempts just now. Try again in about 30 seconds.")]
	[InlineData("90", "Too many sign-in attempts just now. Try again in about 2 minutes.")]
	[InlineData(null, "Too many sign-in attempts just now. Wait a few minutes, then try again.")]
	public void ATooManyAnswer_SaysTheWaitItCanKnow(string? retryAfter, string expected) =>
		Assert.Equal(expected, JellyfinAuthenticationService.DescribeFailure(Busy(429, retryAfter), Url));

	[Fact]
	public void ABusyServer_SaysSo_AndNotThatTheAddressIsWrong()
	{
		var text = JellyfinAuthenticationService.DescribeFailure(Busy(503, "1"), Url);

		Assert.Equal("The server is busy right now. Try again in a moment.", text);
		Assert.DoesNotContain("address", text, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("your server", text, StringComparison.OrdinalIgnoreCase);
		// a 503 that asked for no wait is as it was (a server starting up)
		Assert.Contains("it may be starting up", JellyfinAuthenticationService.DescribeFailure(Busy(503), Url), StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("TooManyRequests", "Too many sign-in attempts just now. Wait a few minutes, then try again.")]
	[InlineData("ServiceUnavailable", "The server is busy right now. Try again in a moment.")]
	public void KiotasTooManyRetries_AfterBusyAnswers_IsSaidTheSameWay(string status, string expected)
	{
		// what the client throws once its own three retries of a busy answer are spent: no ApiException, no header
		var ex = new InvalidOperationException($"Too many retries performed. More than 3 retries encountered while sending the request. (HTTP request failed with status code: {status}.)");

		Assert.Equal(expected, JellyfinAuthenticationService.DescribeFailure(ex, Url));
	}

	[Fact]
	public void OnTheServerPage_ThePauseIsNotAboutSigningIn_AndOtherAnswersAreAsBefore()
	{
		Assert.Equal("The server asked this app to slow down. Try again in about 15 minutes.", JellyfinAuthenticationService.DescribeFailure(Busy(429, "900"), Url, serverPage: true));
		Assert.Contains("Wrong username or password", JellyfinAuthenticationService.DescribeFailure(Busy(401), Url), StringComparison.Ordinal);
		Assert.Contains("answered with an error (500)", JellyfinAuthenticationService.DescribeFailure(Busy(500), Url), StringComparison.Ordinal);
		Assert.Contains("answered with an error (404)", JellyfinAuthenticationService.DescribeFailure(Busy(404), Url), StringComparison.Ordinal);
	}
}
