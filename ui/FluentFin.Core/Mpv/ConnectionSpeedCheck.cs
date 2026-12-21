using System.Diagnostics;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.16.x (Silo, "connection check"): what a speed check says. <see cref="BitsPerSecond"/> is the steady rate over the probes
/// that counted (the first, which pays for connecting and slow start, is left out when there are more); <see cref="Suggested"/> is
/// the highest quality cap that fits with <see cref="ConnectionSpeedCheck.Headroom"/> to spare, or Original when the link beats every cap.
/// </summary>
public sealed record ConnectionSpeedResult(long BitsPerSecond, int ProbesUsed, QualityChoice Suggested)
{
	/// <summary>"42.5 Mbps", "850 kbps".</summary>
	public string Label => ConnectionSpeedCheck.Rate(BitsPerSecond);
}

/// <summary>One timed read: how many bytes came and how long they took.</summary>
public readonly record struct SpeedSample(long Bytes, TimeSpan Elapsed);

/// <summary>
/// Nixie 1.16.x (Silo, "connection check"; Silo's own apps have one): measures the link to the server and suggests a quality cap.
/// The math and the choice are here with no network in them, so they are tested without a server; <see cref="MeasureAsync"/> times a
/// caller's reads (a bounded read of something the signed-in server already serves), so it asks the server for nothing new and a
/// Silo or Jellyfin server alike can be measured. Nothing is saved and Nixie never moves a quality setting by itself: the result is
/// shown, and the user picks.
/// </summary>
public static class ConnectionSpeedCheck
{
	/// <summary>The share of the measured rate a suggested cap may use: video is bursty, and the link is shared with the rest of the house.</summary>
	public const double Headroom = 0.7;

	/// <summary>A probe shorter than this says little (a read that came from a cache); it is not counted.</summary>
	public static readonly TimeSpan MinProbe = TimeSpan.FromMilliseconds(40);

	/// <summary>The check gives up after this many probes, or when the time is used up.</summary>
	public const int MaxProbes = 4;

	/// <summary>The rate of one probe in bits per second; 0 when it carried nothing or took no time.</summary>
	public static long Rate(SpeedSample sample) =>
		sample.Bytes <= 0 || sample.Elapsed <= TimeSpan.Zero ? 0 : (long)(sample.Bytes * 8 / sample.Elapsed.TotalSeconds);

	/// <summary>
	/// The steady rate of <paramref name="samples"/>: probes under <see cref="MinProbe"/> or with no bytes are dropped, the first of
	/// the rest is dropped too when another remains (it pays for the connection), and the median of what is left is the answer, so
	/// one stalled or one cached probe doesn't move it. 0 when nothing counted.
	/// </summary>
	public static (long BitsPerSecond, int Used) Steady(IEnumerable<SpeedSample> samples)
	{
		ArgumentNullException.ThrowIfNull(samples);
		var counted = samples.Where(s => s.Bytes > 0 && s.Elapsed >= MinProbe).ToList();
		if (counted.Count > 1)
		{
			counted.RemoveAt(0);
		}

		if (counted.Count == 0)
		{
			return (0, 0);
		}

		var rates = counted.Select(Rate).Order().ToList();
		var mid = rates.Count / 2;
		var median = rates.Count % 2 == 1 ? rates[mid] : (rates[mid - 1] + rates[mid]) / 2;
		return (median, counted.Count);
	}

	/// <summary>
	/// The highest cap of <see cref="QualityChoices.Caps"/> at or under <see cref="Headroom"/> of the rate; Original when even the
	/// highest fits (nothing to cap), and the lowest cap when none does (Auto would leave the choice to a link that can't carry it).
	/// No rate (0) suggests Auto: nothing was learned.
	/// </summary>
	public static QualityChoice Suggest(long bitsPerSecond)
	{
		if (bitsPerSecond <= 0)
		{
			return QualityChoice.Auto;
		}

		var usable = bitsPerSecond * Headroom;
		var caps = QualityChoices.Caps;
		if (usable >= caps.Max(c => c.Bitrate))
		{
			return QualityChoice.Original;
		}

		var fit = caps.Where(c => c.Bitrate <= usable).OrderByDescending(c => c.Bitrate).FirstOrDefault();
		return new QualityChoice((fit ?? caps.OrderBy(c => c.Bitrate).First()).Bitrate);
	}

	/// <summary>The result for a set of probes.</summary>
	public static ConnectionSpeedResult Result(IEnumerable<SpeedSample> samples)
	{
		var (rate, used) = Steady(samples);
		return new ConnectionSpeedResult(rate, used, Suggest(rate));
	}

	/// <summary>"42.5 Mbps" from 10 Mbps up to one decimal, "850 kbps" under 1 Mbps; Mbps as Nixie's quality labels write it.</summary>
	public static string Rate(long bitsPerSecond)
	{
		if (bitsPerSecond < 1_000_000)
		{
			return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bitsPerSecond / 1000} kbps");
		}

		var mbps = bitsPerSecond / 1_000_000d;
		return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{mbps:0.#} Mbps");
	}

	/// <summary>
	/// Times up to <see cref="MaxProbes"/> calls of <paramref name="probe"/> (each reads some bytes and returns how many came) and
	/// answers with <see cref="Result"/>. Stops early when <paramref name="budget"/> is used up. A probe that throws (the server
	/// refused, the link dropped) ends the check with what was measured; a cancellation is passed on. The clock is injectable for tests.
	/// </summary>
	public static async Task<ConnectionSpeedResult> MeasureAsync(Func<CancellationToken, Task<long>> probe, TimeSpan budget, CancellationToken cancellationToken = default, Func<TimeSpan>? clock = null)
	{
		ArgumentNullException.ThrowIfNull(probe);
		var started = Stopwatch.StartNew();
		TimeSpan Now() => clock?.Invoke() ?? started.Elapsed;
		var begin = Now();
		var samples = new List<SpeedSample>();
		while (samples.Count < MaxProbes && Now() - begin < budget)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var from = Now();
			long bytes;
			try
			{
				bytes = await probe(cancellationToken);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
			{
				break;
			}

			samples.Add(new SpeedSample(bytes, Now() - from));
		}

		return Result(samples);
	}
}
