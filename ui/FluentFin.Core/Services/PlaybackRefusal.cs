namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.9.1 (silo): a PlaybackInfo the server refuses and says why (Silo: a 4xx whose body is <c>PlaybackUnavailable</c> or
/// <c>NoCompatibleStream</c>, jellycompat-api.md 452-475, 1067). The generated client's exception carries no body, so
/// <see cref="AnswerWatch"/> (under every request) reads it for the call that <see cref="Begin"/>-ed, which then tells a refusal
/// (nothing to play) from any other 4xx (a 401 ends the session: it still throws).
/// </summary>
public sealed class PlaybackRefusal
{
	private static readonly AsyncLocal<PlaybackRefusal?> s_current = new();

	/// <summary>True when the server's answer named a reason nothing can play.</summary>
	public bool Named { get; private set; }

	/// <summary>Begins watching for the calling async method and what it awaits.</summary>
	public static PlaybackRefusal Begin() => s_current.Value = new PlaybackRefusal();

	internal static async Task Look(HttpRequestMessage request, HttpResponseMessage response)
	{
		if (s_current.Value is not { } watching || (int)response.StatusCode is < 400 or > 499 || response.Content is null
			|| request.RequestUri?.AbsolutePath.TrimEnd('/').EndsWith("/PlaybackInfo", StringComparison.OrdinalIgnoreCase) != true)
		{
			return;
		}

		try
		{
			await response.Content.LoadIntoBufferAsync(16 * 1024); // buffered: the client still reads it
			var body = await response.Content.ReadAsStringAsync();
			watching.Named = body.Contains("PlaybackUnavailable", StringComparison.Ordinal) || body.Contains("NoCompatibleStream", StringComparison.Ordinal);
		}
		catch (Exception)
		{
			// a body that cannot be read names nothing
		}
	}
}
