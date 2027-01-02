using System.Net.NetworkInformation;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core;

/// <summary>
/// Nixie 1.25.3: the network lost and back, each once in the log; before, only what followed from it was. Windows' own word for it, which
/// stays "connected" while any adapter is up (a virtual one too), so a server out of reach on a working network isn't told here.
/// </summary>
public sealed class NetworkLog(ILogger log, TimeProvider time)
{
	private static NetworkLog? s_app;
	private readonly Lock _lock = new();
	private long? _lostAt;

	/// <summary>Listens for the app's life.</summary>
	public static void Start(ILogger log)
	{
		if (Interlocked.CompareExchange(ref s_app, new NetworkLog(log, TimeProvider.System), null) is null)
		{
			NetworkChange.NetworkAvailabilityChanged += (_, e) => s_app.Changed(e.IsAvailable);
		}
	}

	internal void Changed(bool available)
	{
		lock (_lock)
		{
			if (!available && _lostAt is null)
			{
				_lostAt = time.GetTimestamp();
				log.LogWarning("[network] lost");
			}
			else if (available && _lostAt is { } since)
			{
				_lostAt = null;
				log.LogInformation("[network] back after {Seconds} s", (int)time.GetElapsedTime(since).TotalSeconds);
			}
		}
	}
}
