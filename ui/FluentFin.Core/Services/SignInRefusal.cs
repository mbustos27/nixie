namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.9.1 (leftovers): a sign-in the server refuses with 401 and says why. Silo refuses an account that holds a temporary
/// password with a 401 and a message to sign in to Silo first (jellycompat-api.md 843-846); the generated client's exception carries
/// no body, so it read as a wrong password and a saved password was forgotten. <see cref="AnswerWatch"/> reads the body for the call
/// that <see cref="Begin"/>-ed (the same way as <see cref="PlaybackRefusal"/>).
/// </summary>
public sealed class SignInRefusal
{
	private static readonly AsyncLocal<SignInRefusal?> s_current = new();

	/// <summary>True when the 401's body says the account has to set a new password (in Silo) before it can sign in.</summary>
	public bool PasswordChangeNeeded { get; private set; }

	/// <summary>Begins watching for the calling async method and what it awaits.</summary>
	public static SignInRefusal Begin() => s_current.Value = new SignInRefusal();

	/// <summary>Whether a refusal's body asks for a password change: the temporary password's words, or its code.</summary>
	public static bool SaysPasswordChange(string? body) =>
		body is { Length: > 0 }
		&& (body.Contains("temporary password", StringComparison.OrdinalIgnoreCase)
			|| body.Contains("sign in to silo first", StringComparison.OrdinalIgnoreCase)
			|| body.Contains("password_change_required", StringComparison.OrdinalIgnoreCase));

	/// <summary>The call is over: nothing of it stays in the async flow (a later request is not read for it).</summary>
	public static void End() => s_current.Value = null;

	internal const long MostBody = 16 * 1024;

	internal static async Task Look(HttpRequestMessage request, HttpResponseMessage response)
	{
		if (s_current.Value is not { } watching || response.StatusCode != System.Net.HttpStatusCode.Unauthorized || response.Content is null
			|| response.Content.Headers.ContentLength is not (>= 0 and <= MostBody) // a chunked or unknown-length body is not consumed here; a big one is not a sign-in's words
			|| request.RequestUri?.AbsolutePath.TrimEnd('/').EndsWith("/Users/AuthenticateByName", StringComparison.OrdinalIgnoreCase) != true)
		{
			return;
		}

		try
		{
			await response.Content.LoadIntoBufferAsync(MostBody); // buffered: the client still reads it
			watching.PasswordChangeNeeded = SaysPasswordChange(await response.Content.ReadAsStringAsync());
		}
		catch (Exception)
		{
			// a body that cannot be read says nothing
		}
	}
}
