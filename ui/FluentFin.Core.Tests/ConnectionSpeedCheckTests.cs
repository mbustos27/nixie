using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.16.x (Silo, connection check): the rate of probes, the suggested cap, and the timed run.</summary>
public sealed class ConnectionSpeedCheckTests
{
	private static SpeedSample Mbps(double mbps, double seconds = 1) =>
		new((long)(mbps * 1_000_000 / 8 * seconds), TimeSpan.FromSeconds(seconds));

	[Fact]
	public void A_probe_rate_is_bits_per_second() => Assert.Equal(8_000_000, ConnectionSpeedCheck.Rate(new SpeedSample(1_000_000, TimeSpan.FromSeconds(1))));

	[Theory]
	[InlineData(0, 1000)]
	[InlineData(1000, 0)]
	[InlineData(-5, 1000)]
	public void An_empty_or_instant_probe_is_zero(long bytes, int ms) =>
		Assert.Equal(0, ConnectionSpeedCheck.Rate(new SpeedSample(bytes, TimeSpan.FromMilliseconds(ms))));

	[Fact]
	public void The_first_probe_is_left_out_and_the_median_of_the_rest_is_the_answer()
	{
		// the first pays for connecting; 50, 40 and 1000 follow: the median is 50, not the 1000 outlier or the 3 of the first
		var (rate, used) = ConnectionSpeedCheck.Steady([Mbps(3), Mbps(50), Mbps(40), Mbps(1000)]);
		Assert.Equal(3, used);
		Assert.Equal((double)50_000_000, (double)rate, 5000.0);
	}

	[Fact]
	public void One_probe_alone_is_used_as_it_is()
	{
		var (rate, used) = ConnectionSpeedCheck.Steady([Mbps(20)]);
		Assert.Equal(1, used);
		Assert.Equal((double)20_000_000, (double)rate, 5000.0);
	}

	[Fact]
	public void An_even_count_takes_the_middle_two()
	{
		var (rate, used) = ConnectionSpeedCheck.Steady([Mbps(1), Mbps(10), Mbps(20)]);
		Assert.Equal(2, used);
		Assert.Equal((double)15_000_000, (double)rate, 5000.0);
	}

	[Fact]
	public void Probes_too_short_or_empty_are_not_counted()
	{
		var cached = new SpeedSample(5_000_000, TimeSpan.FromMilliseconds(5)); // a cache answered
		var (rate, used) = ConnectionSpeedCheck.Steady([cached, new SpeedSample(0, TimeSpan.FromSeconds(1))]);
		Assert.Equal((0, 0), (rate, used));
	}

	[Theory]
	[InlineData(0, null, false)]            // nothing learned: Auto
	[InlineData(500_000_000, null, true)]   // beats every cap: Original
	[InlineData(100_000_000, 60_000_000L, false)] // 70 Mbps usable: the 60 cap
	[InlineData(12_000_000, 8_000_000L, false)]   // 8.4 usable: 8
	[InlineData(5_000_000, 3_000_000L, false)]    // 3.5 usable: 3
	[InlineData(500_000, 720_000L, false)]        // too slow for any: the lowest cap
	public void The_suggestion_fits_with_headroom(long link, long? cap, bool original)
	{
		var choice = ConnectionSpeedCheck.Suggest(link);
		if (cap is long expected)
		{
			Assert.Equal(expected, choice.Bitrate);
		}
		else
		{
			Assert.Equal(original, choice.IsOriginal);
			Assert.Equal(!original, choice.IsAuto);
		}
	}

	[Fact]
	public void No_suggested_cap_is_over_the_headroom_when_one_fits()
	{
		for (long link = 1_000_000; link <= 200_000_000; link += 997_000)
		{
			var choice = ConnectionSpeedCheck.Suggest(link);
			if (choice.IsCap && choice.Bitrate > 720_000)
			{
				Assert.True(choice.Bitrate <= link * ConnectionSpeedCheck.Headroom, $"{choice.Bitrate} over {link}");
			}
		}
	}

	[Theory]
	[InlineData(850_000, "850 kbps")]
	[InlineData(42_500_000, "42.5 Mbps")]
	[InlineData(8_000_000, "8 Mbps")]
	public void The_rate_reads_like_the_quality_labels(long bps, string label) => Assert.Equal(label, ConnectionSpeedCheck.Rate(bps));

	[Fact]
	public async Task A_run_times_each_probe_and_suggests()
	{
		var now = TimeSpan.Zero;
		var calls = 0;
		// every probe: 5 MB in 1 s of the fake clock = 40 Mbps
		var result = await ConnectionSpeedCheck.MeasureAsync(_ =>
		{
			calls++;
			now += TimeSpan.FromSeconds(1);
			return Task.FromResult(5_000_000L);
		}, TimeSpan.FromSeconds(30), clock: () => now);

		Assert.Equal(ConnectionSpeedCheck.MaxProbes, calls);
		Assert.Equal(ConnectionSpeedCheck.MaxProbes - 1, result.ProbesUsed);
		Assert.Equal((double)40_000_000, (double)result.BitsPerSecond, 5000.0);
		Assert.Equal(20_000_000, result.Suggested.Bitrate); // 28 Mbps usable
		Assert.Equal("40 Mbps", result.Label);
	}

	[Fact]
	public async Task A_run_stops_when_its_time_is_used_up()
	{
		var now = TimeSpan.Zero;
		var calls = 0;
		await ConnectionSpeedCheck.MeasureAsync(_ =>
		{
			calls++;
			now += TimeSpan.FromSeconds(4);
			return Task.FromResult(1_000_000L);
		}, TimeSpan.FromSeconds(6), clock: () => now);
		Assert.Equal(2, calls);
	}

	[Fact]
	public async Task A_failed_probe_ends_the_run_with_what_was_measured()
	{
		var now = TimeSpan.Zero;
		var calls = 0;
		var result = await ConnectionSpeedCheck.MeasureAsync(_ =>
		{
			calls++;
			now += TimeSpan.FromSeconds(1);
			return calls < 3 ? Task.FromResult(2_500_000L) : throw new HttpRequestException("refused");
		}, TimeSpan.FromSeconds(30), clock: () => now);

		Assert.Equal(3, calls);
		Assert.Equal(1, result.ProbesUsed);
		Assert.Equal((double)20_000_000, (double)result.BitsPerSecond, 5000.0);
	}

	[Fact]
	public async Task A_run_with_no_good_probe_says_nothing_learned()
	{
		var result = await ConnectionSpeedCheck.MeasureAsync(_ => throw new HttpRequestException("down"), TimeSpan.FromSeconds(5));
		Assert.Equal(0, result.BitsPerSecond);
		Assert.True(result.Suggested.IsAuto);
	}

	[Fact]
	public async Task A_cancellation_is_passed_on()
	{
		using var cts = new CancellationTokenSource();
		await cts.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			ConnectionSpeedCheck.MeasureAsync(_ => Task.FromResult(1L), TimeSpan.FromSeconds(5), cts.Token));
	}
}
