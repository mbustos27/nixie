using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15: one frame per time bucket, kept in memory for the play up to a byte cap (oldest used goes first). Pure.
/// Not thread-safe by itself: <see cref="FramePreviews"/> holds its lock around it.
/// </summary>
public sealed class FrameCache(long bucketTicks, long capBytes)
{
	private readonly Dictionary<long, LinkedListNode<(long Bucket, byte[] Frame)>> _byBucket = [];
	private readonly LinkedList<(long Bucket, byte[] Frame)> _order = new(); // first = most recently used

	public long BucketTicks { get; } = bucketTicks > 0 ? bucketTicks : throw new ArgumentOutOfRangeException(nameof(bucketTicks));

	public long Bytes { get; private set; }

	public int Count => _byBucket.Count;

	/// <summary>The start (ticks) of the bucket holding <paramref name="ticks"/>; times before 0 are in the first bucket.</summary>
	public long BucketOf(long ticks) => Math.Max(0, ticks) / BucketTicks * BucketTicks;

	public byte[]? Get(long ticks)
	{
		if (!_byBucket.TryGetValue(BucketOf(ticks), out var node))
		{
			return null;
		}

		_order.Remove(node);
		_order.AddFirst(node);
		return node.Value.Frame;
	}

	/// <summary>Keeps the frame for the bucket of <paramref name="ticks"/>. A frame bigger than the whole cap is not kept (false).</summary>
	public bool Put(long ticks, byte[] frame)
	{
		if (frame.Length == 0 || frame.Length > capBytes)
		{
			return false;
		}

		var bucket = BucketOf(ticks);
		if (_byBucket.Remove(bucket, out var old))
		{
			_order.Remove(old);
			Bytes -= old.Value.Frame.Length;
		}

		_byBucket[bucket] = _order.AddFirst((bucket, frame));
		Bytes += frame.Length;
		while (Bytes > capBytes && _order.Last is { } last)
		{
			_order.RemoveLast();
			_byBucket.Remove(last.Value.Bucket);
			Bytes -= last.Value.Frame.Length;
		}

		return true;
	}

	public void Clear()
	{
		_byBucket.Clear();
		_order.Clear();
		Bytes = 0;
	}
}

/// <summary>Which streams Nixie may read a second time: direct play only, never a transcode or an HLS stream. Pure.</summary>
public static class FrameStreamRules
{
	/// <summary>
	/// True for a plain file or a static, whole-file http(s) stream (Jellyfin's <c>static=true</c>, Silo's original file).
	/// False for HLS (<c>.m3u8</c>, <c>/hls</c>), a Jellyfin stream that is not static (a transcode), a progressive remux, or an address that is not one.
	/// </summary>
	public static bool IsDirectPlay(string? address)
	{
		if (string.IsNullOrWhiteSpace(address))
		{
			return false;
		}

		if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
		{
			return false;
		}

		if (uri.IsFile)
		{
			return true;
		}

		if (uri.Scheme is not ("http" or "https"))
		{
			return false;
		}

		var path = uri.AbsolutePath;
		var query = uri.Query;
		if (path.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || path.Contains("/hls", StringComparison.OrdinalIgnoreCase)
			|| path.Contains("remux", StringComparison.OrdinalIgnoreCase) || query.Contains("remux", StringComparison.OrdinalIgnoreCase)
			|| path.Contains("/transcod", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		// Jellyfin: /Videos/{id}/stream is the whole file only with static=true; without it the server transcodes. Only that shape is
		// known to be the whole file in the item's own time. Anything else on the network (a Silo plan: its stream's 0 is the plan's
		// timeline offset, and it may not seek anywhere) is not read by the reader: the bug hunt's M4, kept off until the Silo QA
		// server can say what a hover costs (docs/ROADMAP.md).
		return path.Contains("/Videos/", StringComparison.OrdinalIgnoreCase) && path.Contains("/stream", StringComparison.OrdinalIgnoreCase)
			&& query.Contains("static=true", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// 1.23.1: the address the reader opens. Since 1.23 the main mpv's <c>path</c> is the playing file's NAME, the address
	/// without its access token, and since 1.23.1 mpv is handed no Authorization header; the address it really opens is its
	/// <c>stream-open-filename</c> (backend/docs/open-name.md). A reader given the name asks the server with no credential at all.
	/// <paramref name="opened"/> is taken only when it is <paramref name="name"/> plus token parameters, so an address another
	/// hook wrote there (yt-dlp's, a script of the user's) is never read a second time; otherwise <paramref name="name"/>.
	/// The answer may hold the token: it is never logged or shown.
	/// </summary>
	public static string? OpenedAddress(string? name, string? opened) =>
		!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(opened) && WithoutToken(opened) == name ? opened : name;

	/// <summary>
	/// The query parameters a name is shown without, lower case: the backend's <c>open_name.HIDDEN_KEYS</c> (the access token in
	/// every spelling a server or a proxy takes one by, Silo's signed reference, a signed address's signature, and from 1.23.1 the
	/// play's own id, which a Silo server's Jellyfin-compatible layer takes by itself for a stream). The two lists
	/// are one list: a key the backend hides and this one does not makes <see cref="OpenedAddress"/> take the name for an
	/// address that is not the name plus credentials, and the reader then asks with none (a test reads both and compares).
	/// </summary>
	public static IReadOnlySet<string> HiddenKeys { get; } = new HashSet<string>(StringComparer.Ordinal)
	{
		"apikey", "api_key", "access_token", "accesstoken", "x-emby-token", "x-mediabrowser-token", "x-emby-authorization", "authorization",
		"token", "refresh_token", "x-profile-token", "st", "sig", "signature", "playsessionid",
	};

	/// <summary>
	/// <paramref name="address"/> without its credential parameters (<see cref="HiddenKeys"/>, any case), the rest byte for byte:
	/// the backend's <c>open_name.shown_name</c>, which made the name. An address that is not http(s) is itself.
	/// </summary>
	public static string WithoutToken(string address)
	{
		var scheme = address.IndexOf("://", StringComparison.Ordinal);
		var mark = address.IndexOf('?');
		if (scheme <= 0 || mark < 0 || !(address[..scheme].ToLowerInvariant() is "http" or "https"))
		{
			return address;
		}

		var hash = address.IndexOf('#', mark);
		var parts = (hash < 0 ? address[(mark + 1)..] : address[(mark + 1)..hash]).Split('&');
		var kept = parts.Where(part => Uri.UnescapeDataString(part.Split('=')[0]).ToLowerInvariant() is var key && !HiddenKeys.Contains(key)).ToArray();
		return kept.Length == parts.Length ? address
			: address[..mark] + (kept.Length > 0 ? "?" + string.Join('&', kept) : "") + (hash < 0 ? "" : address[hash..]);
	}
}

/// <summary>
/// Nixie 1.15: the manners of Nixie's own seek-bar frames (the plan's section 3.1), in one place and testable without mpv.
/// One request at a time; none before the pointer has rested <see cref="Rest"/>; none when the item has server previews, the
/// stream is not direct play, the main stream is busy or the switch is off; a refusal turns it off for the play; the
/// reader is released when the play pauses, the window is minimized, standby comes, the switch goes off, or it sits idle.
/// Never logs an address or a title: counts and durations only.
/// </summary>
public sealed class FramePreviews : IFramePreviews
{
	/// <summary>The pointer must rest this long before a request goes out.</summary>
	public static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(150);

	/// <summary>The reader is let go this long after the last frame (it opens again on the next hover).</summary>
	public static readonly TimeSpan IdleRelease = TimeSpan.FromSeconds(10);

	/// <summary>About 10 s per bucket until the plan's P1 says otherwise.</summary>
	public const long DefaultBucketTicks = 10 * TimeSpan.TicksPerSecond;

	/// <summary>About 25 MB until P1 says otherwise.</summary>
	public const long DefaultCapBytes = 25L * 1024 * 1024;

	/// <summary>A failure that is not a refusal (a grab that came back broken) this many times in a row turns it off.</summary>
	public const int MaxFailures = 3;

	/// <summary>At least this long between one read starting and the next (a slow scrub of cancelled loads must not open the stream over and over).</summary>
	public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(2);

	/// <summary>Reads started and cancelled this many times in a row without one frame turn it off for the play ("not keeping up").</summary>
	public const int MaxCancelled = 5;

	private readonly Func<long> _nowMs;
	private long _lastStartMs = long.MinValue;
	private long _lastFailureMs;

	/// <summary>Broken reads further apart than this do not add up to turn previews off for the play (a blip, not a server that can't).</summary>
	public static readonly TimeSpan FailureMemory = TimeSpan.FromSeconds(60);
	private int _cancelledRun;
	private readonly IFrameGrabber _grabber;
	private readonly Func<FrameContext> _context;
	private readonly ILogger? _log;
	private readonly Func<TimeSpan, CancellationToken, Task> _delay;
	private readonly FrameCache _cache;
	private readonly object _lock = new();
	private readonly SemaphoreSlim _gate = new(1, 1); // one request at a time
	private CancellationTokenSource? _hover;
	private CancellationTokenSource? _idle;
	private string? _refused;
	private int _failures;
	private bool _disposed;
	private TaskCompletionSource<byte[]?>? _ask; // the seek bar's newest FrameAtAsync
	private int _generation; // bumped by Reset, so a frame in flight from the play before is dropped
	private int _made, _hits, _refusals;
	private long _bytes;

	public FramePreviews(
		IFrameGrabber grabber,
		Func<FrameContext> context,
		ILogger? log = null,
		Func<TimeSpan, CancellationToken, Task>? delay = null,
		long bucketTicks = DefaultBucketTicks,
		long capBytes = DefaultCapBytes,
		Func<long>? nowMs = null)
	{
		_nowMs = nowMs ?? (() => Environment.TickCount64);
		_grabber = grabber;
		_context = context;
		_log = log;
		_delay = delay ?? Task.Delay;
		_cache = new FrameCache(bucketTicks, capBytes);
	}

	public event Action<long>? FrameReady;

	/// <summary>How many frames this play made (counts only).</summary>
	public int FramesMade => Volatile.Read(ref _made);

	public string? OffReason
	{
		get
		{
			lock (_lock)
			{
				return _refused ?? WhyNot(_context());
			}
		}
	}

	/// <summary>The reason these frames are not allowed for this context, null when they are. Pure.</summary>
	public static string? WhyNot(FrameContext context) =>
		!context.Enabled ? "the switch is off"
		: context.HasServerPreviews ? "the server has previews"
		: !FrameStreamRules.IsDirectPlay(context.StreamAddress) ? "not direct play"
		: context.MainBusy ? "the main stream is busy"
		: null;

	public byte[]? Cached(long ticks)
	{
		lock (_lock)
		{
			var frame = _cache.Get(ticks);
			if (frame is not null)
			{
				_hits++;
			}

			return frame;
		}
	}

	public void Hover(long ticks) => HoverCore(ticks, null);

	public async Task<byte[]?> FrameAtAsync(long ticks, CancellationToken cancel)
	{
		var ask = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
		HoverCore(ticks, ask);
		using var _ = cancel.Register(() =>
		{
			lock (_lock)
			{
				if (ReferenceEquals(_ask, ask))
				{
					_ask = null;
					_hover?.Cancel(); // the pointer left or moved on before the request went out: it does not go
					_hover = null;
				}
			}

			ask.TrySetResult(null);
		});
		return await ask.Task.ConfigureAwait(false);
	}

	private void HoverCore(long ticks, TaskCompletionSource<byte[]?>? ask)
	{
		CancellationToken token;
		int generation;
		lock (_lock)
		{
			_ask?.TrySetResult(null); // replaced by this one
			_ask = ask;
			if (_disposed)
			{
				ask?.TrySetResult(null);
				return;
			}

			_hover?.Cancel();
			_hover = null;
			if (_refused is not null || WhyNot(_context()) is not null)
			{
				ask?.TrySetResult(null);
				return;
			}

			if (_cache.Get(ticks) is { } kept)
			{
				_hits++;
				ask?.TrySetResult(kept);
				return;
			}

			_hover = new CancellationTokenSource();
			token = _hover.Token;
			generation = _generation;
			_idle?.Cancel();
			_idle = null;
		}

		_ = RunAsync(ticks, generation, token, ask);
	}

	public void Leave()
	{
		lock (_lock)
		{
			_hover?.Cancel();
			_hover = null;
		}

		ScheduleIdleRelease();
	}

	public void Release()
	{
		lock (_lock)
		{
			_hover?.Cancel();
			_hover = null;
			_idle?.Cancel();
			_idle = null;
		}

		_grabber.Release();
	}

	public void Reset()
	{
		lock (_lock)
		{
			_generation++;
			_refused = null;
			_failures = 0;
			_cancelledRun = 0;
			_cache.Clear();
			LogCounts();
			_made = _hits = _refusals = 0;
			_bytes = 0;
		}

		Release();
	}

	public void Dispose()
	{
		lock (_lock)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
			_cache.Clear();
		}

		Release();
	}

	private async Task RunAsync(long ticks, int generation, CancellationToken cancel, TaskCompletionSource<byte[]?>? ask)
	{
		var started = false;
		var grabbing = false;
		byte[]? result = null;
		try
		{
			await _delay(Rest, cancel).ConfigureAwait(false); // the pointer must rest
			await _gate.WaitAsync(cancel).ConfigureAwait(false);
			started = true;
			string? address;
			lock (_lock)
			{
				var context = _context();
				if (_disposed || _refused is not null || generation != _generation || WhyNot(context) is not null || _cache.Get(ticks) is not null)
				{
					return;
				}

				address = context.StreamAddress;
			}

			cancel.ThrowIfCancellationRequested();
			long waitMs;
			lock (_lock)
			{
				waitMs = _lastStartMs == long.MinValue ? 0 : (long)MinGap.TotalMilliseconds - (_nowMs() - _lastStartMs);
			}

			if (waitMs > 0)
			{
				await _delay(TimeSpan.FromMilliseconds(waitMs), cancel).ConfigureAwait(false); // the server hears from this reader at most once per MinGap
				cancel.ThrowIfCancellationRequested();
			}

			lock (_lock)
			{
				_lastStartMs = _nowMs();
			}

			grabbing = true;
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var frame = await _grabber.GrabAsync(address!, ticks, cancel).ConfigureAwait(false);
			grabbing = false;
			cancel.ThrowIfCancellationRequested();
			if (frame is null || frame.Length == 0)
			{
				lock (_lock)
				{
					if (NoteFailure())
					{
						_refused = "no frames could be made";
					}
				}

				return;
			}

			long bucket;
			lock (_lock)
			{
				// the switch turned off, the play ended, or the item changed while it was being made: dropped
				if (_disposed || generation != _generation || WhyNot(_context()) is not null)
				{
					return;
				}

				_failures = 0;
				_cancelledRun = 0;
				_cache.Put(ticks, frame);
				result = frame;
				bucket = _cache.BucketOf(ticks);
				_made++;
				_bytes += frame.Length;
			}

			_log?.LogDebug("Frame preview made in {Ms} ms, {Bytes} bytes", clock.ElapsedMilliseconds, frame.Length);
			FrameReady?.Invoke(bucket);
		}
		catch (OperationCanceledException)
		{
			if (grabbing)
			{
				// the read had gone out and was dropped by a newer hover: not a failure, but a run of them means the server is too
				// slow for this scrub, and each one opened the stream again
				lock (_lock)
				{
					if (++_cancelledRun >= MaxCancelled && _refused is null)
					{
						_refused = "previews are not keeping up";
					}
				}
			}
		}
		catch (FrameRefusedException refused)
		{
			lock (_lock)
			{
				_refused = refused.Message;
				_refusals++;
			}

			_log?.LogInformation("Frame previews are off for this play: the read was refused or limited");
			_grabber.Release();
		}
		catch (Exception ex)
		{
			bool off;
			lock (_lock)
			{
				off = NoteFailure();
				if (off)
				{
					_refused = "no frames could be made";
				}
			}

			_log?.LogDebug(ex, "A frame preview failed");
		}
		finally
		{
			ask?.TrySetResult(result);
			if (started)
			{
				_gate.Release();
				ScheduleIdleRelease();
			}
		}
	}

	/// <summary>One broken read, counted (under <c>_lock</c>): true when it is the <see cref="MaxFailures"/>th in a row within <see cref="FailureMemory"/> of each other.</summary>
	private bool NoteFailure()
	{
		var now = _nowMs();
		if (_failures > 0 && now - _lastFailureMs > FailureMemory.TotalMilliseconds)
		{
			_failures = 0; // a network blip an hour ago is not "no frames can be made"
		}

		_lastFailureMs = now;
		return ++_failures >= MaxFailures;
	}

	private void ScheduleIdleRelease()
	{
		CancellationToken token;
		lock (_lock)
		{
			if (_disposed)
			{
				return;
			}

			_idle?.Cancel();
			_idle = new CancellationTokenSource();
			token = _idle.Token;
		}

		_ = Task.Run(async () =>
		{
			try
			{
				await _delay(IdleRelease, token).ConfigureAwait(false);
				await _gate.WaitAsync(token).ConfigureAwait(false); // never under a frame in flight
				try
				{
					token.ThrowIfCancellationRequested();
					_grabber.Release();
				}
				finally
				{
					_gate.Release();
				}
			}
			catch (OperationCanceledException)
			{
			}
		});
	}

	private void LogCounts() =>
		_log?.LogDebug("Frame previews this play: {Made} made, {Hits} cache hits, {Bytes} bytes, {Refusals} refusals", _made, _hits, _bytes, _refusals);
}
