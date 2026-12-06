using System.Collections.Concurrent;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.10 (silo, B0): one request budget per account (a server and user, <see cref="HomeCache.FileKey"/>). Silo's rate limiter charges
/// native and Jellyfin-layer requests to one allowance per account (auth-api.md "Authenticated account allowance": the native API and the
/// Jellyfin-compatible listener share the counter), so Nixie's gentle reads count both together:
/// <list type="bullet">
/// <item>a pause the server asked for (a 429 or 503 with <c>Retry-After</c>) on either side holds the other side's reads too
/// (<see cref="HoldFor"/>, <see cref="WaitAsync"/>): the library index's pages (<see cref="SmartCollections.IndexPages"/>) and the native
/// catalog read (<see cref="SmartCollections.SiloCatalogRead"/>);</item>
/// <item>the requests of both are counted in one hour (<see cref="Count"/>, <see cref="ThisHour"/>), and the native reads stop for the hour
/// once the account's reads pass <see cref="HourlyMost"/> (the session quota: 10,000 an hour by default, refilled from a burst of 30,000).</item>
/// </list>
/// A real Jellyfin server gets one as well; it only ever holds after its own 429s, as the index's pages did before.
/// </summary>
public sealed class SiloBudget
{
	/// <summary>The reads Nixie makes in an hour for one account, native and Jellyfin-layer index reads together, before the native ones wait for the next hour.</summary>
	public const int HourlyMost = 4000;

	private static readonly ConcurrentDictionary<string, SiloBudget> s_all = new(StringComparer.Ordinal);

	private readonly Lock _lock = new();
	private long _holdUntil; // Environment.TickCount64
	private long _hourBegan = long.MinValue;
	private int _thisHour;

	private SiloBudget(string key) => Key = key;

	/// <summary>The account this is for (<see cref="HomeCache.FileKey"/>).</summary>
	public string Key { get; }

	/// <summary>The account's budget (made at the first ask, then kept for the run).</summary>
	public static SiloBudget For(string accountKey) => s_all.GetOrAdd(accountKey, key => new SiloBudget(key));

	/// <summary>The budget of the account <paramref name="client"/> is signed in as (one of its own when it has no address yet).</summary>
	public static SiloBudget ForClient(Contracts.Services.IJellyfinClient client) =>
		string.IsNullOrEmpty(client.BaseUrl) ? Fresh() : For(HomeCache.FileKey(client.BaseUrl, client.UserId));

	/// <summary>Tests: a budget of its own, not the run's shared one.</summary>
	internal static SiloBudget Fresh(string key = "test") => new(key);

	/// <summary>How a wait is waited out (tests shorten it).</summary>
	internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

	/// <summary>Tests: the clock in milliseconds (Environment.TickCount64).</summary>
	internal Func<long> Ticks { get; set; } = () => Environment.TickCount64;

	/// <summary>
	/// 1.12.2: what a pause is held beyond what the server asked. Its start is read from Windows' tick count (about 15.6 ms a step, so up
	/// to a step behind), and the timer that ends a wait fires on the same tick: a read could be sent a few milliseconds before the
	/// server's <c>Retry-After</c> was over (the gate's silo111-burst: 5 ms early). One tick and a little more: never early.
	/// </summary>
	public static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(20);

	/// <summary>A 429 or 503 asked for this pause: no read of this account, on either side, asks before it is over (and <see cref="Slack"/>).</summary>
	public void HoldFor(TimeSpan wait)
	{
		if (wait <= TimeSpan.Zero)
		{
			return;
		}

		var until = Ticks() + (long)Math.Min(wait.TotalMilliseconds, TimeSpan.FromDays(1).TotalMilliseconds) + (long)Slack.TotalMilliseconds; // 1.12.2: Slack
		long now;
		do
		{
			now = Interlocked.Read(ref _holdUntil);
		}
		while (until > now && Interlocked.CompareExchange(ref _holdUntil, until, now) != now);
	}

	/// <summary>What is left of the pause asked for; zero when there is none.</summary>
	public TimeSpan Left => Interlocked.Read(ref _holdUntil) - Ticks() is > 0 and var left ? TimeSpan.FromMilliseconds(left) : TimeSpan.Zero;

	/// <summary>Waits out a pause either side was asked for (none: at once).</summary>
	public Task WaitAsync(CancellationToken cancellationToken = default) =>
		Left is { } left && left > TimeSpan.Zero ? Delay(left, cancellationToken) : Task.CompletedTask;

	/// <summary>One more request of this account (native, or a Jellyfin-layer index read).</summary>
	public void Count()
	{
		lock (_lock)
		{
			Roll();
			_thisHour++;
		}
	}

	/// <summary>The account's requests counted in the hour now.</summary>
	public int ThisHour
	{
		get
		{
			lock (_lock)
			{
				Roll();
				return _thisHour;
			}
		}
	}

	/// <summary>Whether the account's reads this hour are past <see cref="HourlyMost"/>: the native reads wait for the next hour.</summary>
	public bool Spent => ThisHour >= HourlyMost;

	private void Roll()
	{
		var now = Ticks();
		if (_hourBegan == long.MinValue || now - _hourBegan >= 3_600_000 || now < _hourBegan)
		{
			_hourBegan = now;
			_thisHour = 0;
		}
	}
}
