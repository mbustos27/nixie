using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.15 (stream <c>frames</c>): the manners of Nixie's own seek-bar frames, on fakes: buckets, the cache cap, which streams
/// may be read, one request at a time, the 150 ms rest, a refusal, and the reader let go on pause and when the switch goes off.
/// </summary>
public sealed class FramePreviewsTests
{
	private const string Direct = "http://qa.test:8096/Videos/abc/stream?static=true&MediaSourceId=abc&ApiKey=SECRET";

	private static long Sec(double s) => TimeSpan.FromSeconds(s).Ticks;

	/// <summary>A delay the test completes by hand: the rest and the idle wait.</summary>
	private sealed class Rests
	{
		private readonly List<(TimeSpan Span, TaskCompletionSource Done)> _all = [];

		public Task Delay(TimeSpan span, CancellationToken cancel)
		{
			var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			cancel.Register(() => tcs.TrySetCanceled(cancel));
			lock (_all)
			{
				_all.Add((span, tcs));
			}

			return tcs.Task;
		}

		/// <summary>Lets every pending rest of 150 ms that was not cancelled pass.</summary>
		public void PassRests()
		{
			lock (_all)
			{
				foreach (var (span, done) in _all.Where(x => x.Span == FramePreviews.Rest))
				{
					done.TrySetResult();
				}
			}
		}

		public List<TimeSpan> WaitedSpans()
		{
			lock (_all)
			{
				return _all.Select(x => x.Span).ToList();
			}
		}

		public int Pending(TimeSpan span)
		{
			lock (_all)
			{
				return _all.Count(x => x.Span == span && !x.Done.Task.IsCompleted);
			}
		}

		public void PassSpan(TimeSpan span)
		{
			lock (_all)
			{
				foreach (var (_, done) in _all.Where(x => x.Span == span))
				{
					done.TrySetResult();
				}
			}
		}

		public void PassIdle()
		{
			lock (_all)
			{
				foreach (var (span, done) in _all.Where(x => x.Span == FramePreviews.IdleRelease))
				{
					done.TrySetResult();
				}
			}
		}
	}

	private sealed class FakeGrabber : IFrameGrabber
	{
		private readonly object _lock = new();
		private int _inFlight;
		public int Calls, MaxInFlight, Releases;
		public List<long> Asked { get; } = [];
		public Exception? Throws { get; set; }
		public TaskCompletionSource<byte[]?>? Hold { get; set; }
		public byte[] Frame { get; set; } = new byte[1000];

		public async Task<byte[]?> GrabAsync(string streamAddress, long positionTicks, CancellationToken cancel)
		{
			var now = Interlocked.Increment(ref _inFlight);
			lock (_lock)
			{
				Calls++;
				Asked.Add(positionTicks);
				MaxInFlight = Math.Max(MaxInFlight, now);
			}

			try
			{
				if (Throws is { } ex)
				{
					throw ex;
				}

				if (Hold is { } hold)
				{
					await hold.Task.WaitAsync(cancel);
				}

				return Frame;
			}
			finally
			{
				Interlocked.Decrement(ref _inFlight);
			}
		}

		public void Release() => Interlocked.Increment(ref Releases);
	}

	private static (FramePreviews P, FakeGrabber G, Rests R, Func<FrameContext> Ctx, Action<FrameContext> Set) Make(FrameContext? start = null)
	{
		var context = start ?? new FrameContext(true, Direct, false, false);
		var g = new FakeGrabber();
		var r = new Rests();
		long tick = 0; // the clock runs 10 s per look: the 2 s gap between reads never applies unless a test sets its own clock
		return (new FramePreviews(g, () => context, null, r.Delay, nowMs: () => Interlocked.Add(ref tick, 10_000)), g, r, () => context, c => context = c);
	}

	private static async Task Settle(Func<bool> done)
	{
		for (var i = 0; i < 200 && !done(); i++)
		{
			await Task.Delay(10);
		}
	}

	[Fact]
	public void Buckets_StartAtTheirTime_AndTimesBeforeZeroAreInTheFirst()
	{
		var cache = new FrameCache(Sec(10), 1000);
		Assert.Equal(0, cache.BucketOf(Sec(9.9)));
		Assert.Equal(Sec(10), cache.BucketOf(Sec(10)));
		Assert.Equal(Sec(120), cache.BucketOf(Sec(125)));
		Assert.Equal(0, cache.BucketOf(-5));
	}

	[Fact]
	public void Cache_KeepsOneFramePerBucket_DropsTheOldestUsedAtTheCap_AndRefusesAFrameBiggerThanTheCap()
	{
		var cache = new FrameCache(Sec(10), 3000);
		Assert.True(cache.Put(Sec(1), new byte[1000]));
		Assert.True(cache.Put(Sec(11), new byte[1000]));
		Assert.True(cache.Put(Sec(21), new byte[1000]));
		Assert.NotNull(cache.Get(Sec(2))); // the first is now the most recently used
		Assert.True(cache.Put(Sec(31), new byte[1000]));
		Assert.Equal(3, cache.Count);
		Assert.Null(cache.Get(Sec(12))); // the oldest used went
		Assert.NotNull(cache.Get(Sec(5)));
		Assert.True(cache.Put(Sec(3), new byte[500])); // replaces the first bucket's frame
		Assert.Equal(2500, cache.Bytes);
		Assert.False(cache.Put(Sec(50), new byte[3001]));
		Assert.False(cache.Put(Sec(50), []));
		cache.Clear();
		Assert.Equal(0, cache.Bytes);
	}

	[Theory]
	[InlineData("http://qa.test:8096/Videos/abc/stream?static=true&ApiKey=x", true)]
	[InlineData("https://qa.test/Videos/abc/stream.mkv?static=true", true)]
	[InlineData("http://qa.test/api/play/abc/original?st=tok", false)] // a Silo plan: its stream's 0 is the plan's offset (the bug hunt's M4): off until the QA server says what a hover costs
	[InlineData("https://silo.test/api/v1/playback/s1/original_http?st=tok", false)]
	[InlineData(@"file:///C:/media/a.mkv", true)]
	[InlineData("http://qa.test:8096/Videos/abc/main.m3u8?x=1", false)]
	[InlineData("http://qa.test:8096/Videos/abc/hls1/main/0.ts", false)]
	[InlineData("http://qa.test:8096/Videos/abc/stream?MediaSourceId=abc", false)] // not static: a transcode
	[InlineData("http://qa.test/api/play/abc/remux?st=tok", false)]
	[InlineData("rtsp://qa.test/x", false)]
	[InlineData("not an address", false)]
	[InlineData("", false)]
	[InlineData(null, false)]
	public void OnlyDirectPlayMayBeReadASecondTime(string? address, bool expected) => Assert.Equal(expected, FrameStreamRules.IsDirectPlay(address));

	// 1.23.1: mpv's `path` is the file's name (no token, 1.23) and mpv is handed no header (1.23.1), so the reader takes the
	// address mpv opens (`stream-open-filename`), and only when it is that name plus credential parameters
	[Theory]
	[InlineData("http://qa.test/Videos/a/stream?static=true&MediaSourceId=s1", "http://qa.test/Videos/a/stream?static=true&MediaSourceId=s1&ApiKey=SECRET", true)]
	[InlineData("http://qa.test/Videos/a/stream?static=true&Tag=x+y", "http://qa.test/Videos/a/stream?static=true&api_key=SECRET&Tag=x+y", true)]
	[InlineData("http://qa.test/Videos/a/stream", "http://qa.test/Videos/a/stream?Api%4Bey=SECRET", true)]
	[InlineData("http://qa.test/Videos/a/stream?a=1#t=5", "http://qa.test/Videos/a/stream?a=1&APIKEY=SECRET#t=5", true)]
	[InlineData("http://qa.test/Videos/a/stream?static=true", "http://qa.test/Videos/a/stream?static=true", true)] // no hook, or a server with no token in the address
	[InlineData("http://qa.test/api/play/a/original", "http://qa.test/api/play/a/original?st=tok", true)] // Silo's signed reference is out of the name since 1.23
	// 1.23.1: the play's id is out of the name with the token (a Silo server's Jellyfin layer takes it alone for the stream), so a
	// static address that carries both is still the name plus credentials, and the previews get theirs
	[InlineData("http://qa.test/Videos/a/stream?static=true&MediaSourceId=s1", "http://qa.test/Videos/a/stream?static=true&MediaSourceId=s1&ApiKey=SECRET&PlaySessionId=p1", true)]
	[InlineData("http://qa.test/Videos/a/stream?static=true", "http://qa.test/Videos/a/stream?static=true&playsessionid=p1", true)]
	// (a name that still shows the play's id is not the name the backend makes now: the reader keeps to the name)
	[InlineData("http://qa.test/Videos/a/stream?static=true&PlaySessionId=p1", "http://qa.test/Videos/a/stream?static=true&ApiKey=SECRET&PlaySessionId=p1", false)]
	[InlineData("http://qa.test/Videos/a/stream?static=true", "http://qa.test/Videos/a/stream?static=true&access_token=SECRET&X-Emby-Token=S2&sig=S3", true)] // every spelling the backend hides
	[InlineData("http://qa.test/Videos/a/stream?static=true", "http://qa.test/Videos/a/stream?static=true&Signature=S&refresh_token=R&x-profile-token=P&AccessToken=A", true)]
	[InlineData("https://video.test/watch?v=1", "https://cdn.test/videoplayback?static=true&sig=x", false)] // another hook's address: not read
	[InlineData("http://qa.test/Videos/a/stream?static=true", "http://other.test/Videos/a/stream?static=true&ApiKey=SECRET", false)]
	[InlineData("http://qa.test/Videos/a/stream?static=true", "http://qa.test/Videos/a/stream?static=true&ApiKey=SECRET&more=1", false)]
	[InlineData("http://qa.test/Videos/a/stream?static=true", @"C:\media\a.mkv", false)]
	[InlineData("http://qa.test/Videos/a/stream?static=true", "", false)]
	[InlineData("http://qa.test/Videos/a/stream?static=true", null, false)]
	[InlineData(null, "http://qa.test/Videos/a/stream?static=true&ApiKey=SECRET", false)]
	public void TheReaderOpensWhatMpvOpens_OnlyWhenItIsTheNamePlusTheToken(string? name, string? opened, bool takesOpened) =>
		Assert.Equal(takesOpened ? opened : name, FrameStreamRules.OpenedAddress(name, opened));

	/// <summary>
	/// 1.23.1 (the redirect fix's review, m1): the reader's list of credential parameters is the backend's, read here from both
	/// sources. The reader knew only ApiKey and api_key while the backend's name leaves out fourteen: a server whose address
	/// carried the token as access_token got a name the reader could not match to what mpv opened, and its seek-bar frames
	/// were asked for with no credential.
	/// </summary>
	[Fact]
	public void TheReadersCredentialParameters_AreTheBackendsNamesOwn()
	{
		var root = new DirectoryInfo(AppContext.BaseDirectory);
		while (root is not null && !File.Exists(Path.Combine(root.FullName, "backend", "jellyfin_mpv_shim", "open_name.py")))
		{
			root = root.Parent;
		}

		Assert.NotNull(root);
		var python = File.ReadAllText(Path.Combine(root.FullName, "backend", "jellyfin_mpv_shim", "open_name.py"));
		static string[] SetOf(string source, string name)
		{
			var set = System.Text.RegularExpressions.Regex.Match(source, name + @" = frozenset\(\{(?<keys>[^}]*)\}\)", System.Text.RegularExpressions.RegexOptions.Singleline);
			Assert.True(set.Success, name + " is not a frozenset literal in open_name.py any more: read it the new way here");
			return [.. System.Text.RegularExpressions.Regex.Matches(set.Groups["keys"].Value, "\"(?<key>[^\"]+)\"").Select(m => m.Groups["key"].Value)];
		}

		Assert.Contains("HIDDEN_KEYS = TOKEN_KEYS | SIGNED_KEYS", python);
		var backend = SetOf(python, "TOKEN_KEYS").Concat(SetOf(python, "SIGNED_KEYS")).Order(StringComparer.Ordinal).ToArray();
		Assert.True(backend.Length >= 14, $"{backend.Length} keys read from open_name.py");
		Assert.Equal(backend, FrameStreamRules.HiddenKeys.Order(StringComparer.Ordinal).ToArray());
		Assert.All(FrameStreamRules.HiddenKeys, key => Assert.Equal(key.ToLowerInvariant(), key)); // matched lower case, as the backend does
		var source = File.ReadAllText(Path.Combine(root.FullName, "ui", "FluentFin.Core", "Mpv", "FramePreviews.cs"));
		Assert.Contains("!HiddenKeys.Contains(key)", source); // and WithoutToken reads that list, no other
	}

	[Fact]
	public async Task TheAddressWithItsToken_IsInNoLogLine_MadeOrRefused()
	{
		var log = new CoreListLogger<FramePreviews>();
		var context = new FrameContext(true, FrameStreamRules.OpenedAddress("http://qa.test:8096/Videos/abc/stream?static=true&MediaSourceId=abc", Direct), false, false);
		Assert.Equal(Direct, context.StreamAddress);
		var g = new FakeGrabber();
		var r = new Rests();
		long tick = 0;
		var p = new FramePreviews(g, () => context, log, r.Delay, nowMs: () => Interlocked.Add(ref tick, 10_000));
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => p.FramesMade == 1);
		g.Throws = new InvalidOperationException("a read failed");
		p.Hover(Sec(200));
		r.PassRests();
		await Settle(() => g.Calls == 2);
		g.Throws = new FrameRefusedException("the server did not open the stream for a preview");
		p.Hover(Sec(300));
		r.PassRests();
		await Settle(() => p.OffReason is not null);
		p.Reset();
		Assert.True(log.Entries.Count >= 3, $"{log.Entries.Count} lines");
		Assert.All(log.Entries, e =>
		{
			var line = e.Message + " " + e.Exception;
			Assert.DoesNotContain("SECRET", line);
			Assert.DoesNotContain("qa.test", line);
			Assert.DoesNotContain("ApiKey", line, StringComparison.OrdinalIgnoreCase);
		});
	}

	[Fact]
	public async Task AHoverBurst_MakesNoRequestBeforeTheRest_ThenExactlyOne_ForTheLastPosition()
	{
		var (p, g, r, _, _) = Make();
		var ready = new List<long>();
		p.FrameReady += ready.Add;
		for (var i = 1; i <= 30; i++)
		{
			p.Hover(Sec(i * 7));
		}

		await Task.Delay(50);
		Assert.Equal(0, g.Calls); // the pointer has not rested
		Assert.Equal(1, r.Pending(FramePreviews.Rest)); // only the last hover still waits; the 29 before it were replaced
		r.PassRests();
		await Settle(() => ready.Count == 1);
		Assert.Equal(1, g.Calls);
		Assert.Equal(Sec(210), g.Asked[0]);
		Assert.Equal([Sec(210)], ready);
		Assert.NotNull(p.Cached(Sec(215)));
	}

	[Fact]
	public async Task OneRequestAtATime_AMovedPointerCancelsTheOneInFlight_AndTheNextWaitsForIt()
	{
		var (p, g, r, _, _) = Make();
		g.Hold = new TaskCompletionSource<byte[]?>();
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => g.Calls == 1);
		p.Hover(Sec(500));
		r.PassRests();
		await Task.Delay(50);
		g.Hold.SetResult(new byte[10]);
		await Settle(() => g.Calls == 2);
		Assert.Equal(1, g.MaxInFlight);
	}

	[Fact]
	public async Task PointerLeavingBeforeTheRest_MakesNoRequest()
	{
		var (p, g, r, _, _) = Make();
		p.Hover(Sec(100));
		p.Leave();
		r.PassRests();
		await Task.Delay(80);
		Assert.Equal(0, g.Calls);
	}

	[Theory]
	[InlineData("switch")]
	[InlineData("server")]
	[InlineData("hls")]
	[InlineData("transcode")]
	[InlineData("busy")]
	[InlineData("noaddress")]
	public async Task NothingIsRequested_WhenNotAllowed(string why)
	{
		var ctx = why switch
		{
			"switch" => new FrameContext(false, Direct, false, false),
			"server" => new FrameContext(true, Direct, true, false),
			"hls" => new FrameContext(true, "http://qa.test/Videos/abc/main.m3u8", false, false),
			"transcode" => new FrameContext(true, "http://qa.test/Videos/abc/stream?MediaSourceId=abc", false, false),
			"busy" => new FrameContext(true, Direct, false, true),
			_ => new FrameContext(true, null, false, false),
		};
		var (p, g, r, _, _) = Make(ctx);
		p.Hover(Sec(100));
		r.PassRests();
		await Task.Delay(80);
		Assert.Equal(0, g.Calls);
		Assert.Equal(0, r.Pending(FramePreviews.Rest)); // not even a rest is waited for
		Assert.NotNull(p.OffReason);
	}

	[Fact]
	public async Task AFrameAlreadyKept_IsNotRequestedAgain()
	{
		var (p, g, r, _, _) = Make();
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => g.Calls == 1);
		await Settle(() => p.Cached(Sec(100)) is not null);
		p.Hover(Sec(104)); // the same bucket
		r.PassRests();
		await Task.Delay(80);
		Assert.Equal(1, g.Calls);
	}

	[Fact]
	public async Task ARefusal_TurnsFramesOffForThePlay_ReleasesTheReader_AndTheNextPlayStartsAgain()
	{
		var (p, g, r, _, _) = Make();
		g.Throws = new FrameRefusedException("429");
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => p.OffReason == "429" && g.Releases >= 1); // the reason is set just before the reader is let go
		Assert.Equal("429", p.OffReason);
		Assert.True(g.Releases >= 1);
		g.Throws = null;
		p.Hover(Sec(300));
		r.PassRests();
		await Task.Delay(80);
		Assert.Equal(1, g.Calls); // nothing more is asked
		p.Reset();
		Assert.Null(p.OffReason);
		p.Hover(Sec(300));
		r.PassRests();
		await Settle(() => g.Calls == 2);
		Assert.Equal(2, g.Calls);
	}

	[Fact]
	public async Task ASecondRead_WaitsOutTheGap_SoASlowScrubCannotHitTheServerMoreThanOncePerTwoSeconds()
	{
		var g = new FakeGrabber();
		var r = new Rests();
		var context = new FrameContext(true, Direct, false, false);
		long now = 100_000; // the clock stands still: the second hover comes at once
		using var p = new FramePreviews(g, () => context, null, r.Delay, nowMs: () => Interlocked.Read(ref now));
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => g.Calls == 1);
		await Task.Delay(30);
		p.Hover(Sec(300));
		r.PassRests();
		await Task.Delay(100);
		Assert.Equal(1, g.Calls); // rested, but not 2 s since the last read began: it waits
		Assert.Equal(1, r.Pending(FramePreviews.MinGap));
		Interlocked.Add(ref now, 2000);
		r.PassSpan(r.WaitedSpans().Single(x => x > TimeSpan.Zero && x <= FramePreviews.MinGap && x != FramePreviews.Rest));
		await Settle(() => g.Calls == 2);
		Assert.Equal(2, g.Calls);
	}

	[Fact]
	public async Task ReadsThatAreCancelledOverAndOver_TurnPreviewsOffForThePlay()
	{
		var (p, g, r, _, _) = Make();
		g.Hold = new TaskCompletionSource<byte[]?>(); // the server never answers in time: every newer hover drops the read
		for (var i = 0; i <= FramePreviews.MaxCancelled; i++)
		{
			p.Hover(Sec(100 + i * 30));
			r.PassRests();
			await Settle(() => g.Calls == i + 1 || p.OffReason is not null);
		}

		p.Hover(Sec(900));
		await Settle(() => p.OffReason is not null);
		Assert.Equal("previews are not keeping up", p.OffReason);
		Assert.True(g.Calls <= FramePreviews.MaxCancelled + 1);
	}

	[Fact]
	public async Task ThreeFramesThatCouldNotBeMade_TurnFramesOff()
	{
		var (p, g, r, _, _) = Make();
		g.Frame = [];
		for (var i = 0; i < FramePreviews.MaxFailures; i++)
		{
			p.Hover(Sec(100 + i * 20));
			r.PassRests();
			await Settle(() => g.Calls == i + 1);
			await Task.Delay(30);
		}

		Assert.Equal("no frames could be made", p.OffReason);
	}

	[Fact]
	public async Task FailuresFarApart_DoNotAddUpToTurnFramesOffForThePlay()
	{
		var g = new FakeGrabber { Frame = [] };
		var r = new Rests();
		long tick = 0, extra = 0;
		using var p = new FramePreviews(g, () => new FrameContext(true, Direct, false, false), null, r.Delay, nowMs: () => Interlocked.Add(ref tick, 10_000) + Interlocked.Read(ref extra));
		for (var i = 0; i < FramePreviews.MaxFailures; i++)
		{
			if (i == FramePreviews.MaxFailures - 1)
			{
				Interlocked.Add(ref extra, (long)FramePreviews.FailureMemory.TotalMilliseconds * 2); // a long quiet spell: the earlier blips are over
			}

			p.Hover(Sec(100 + i * 20));
			r.PassRests();
			await Settle(() => g.Calls == i + 1);
			await Task.Delay(30);
		}

		Assert.Null(p.OffReason);
	}

	[Fact]
	public async Task TheSwitchTurnedOff_WhileAFrameIsBeingMade_DropsIt()
	{
		var (p, g, r, _, set) = Make();
		g.Hold = new TaskCompletionSource<byte[]?>();
		var made = 0;
		p.FrameReady += _ => made++;
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => g.Calls == 1);
		set(new FrameContext(false, Direct, false, false));
		p.Release(); // what the controls do when the switch changes
		g.Hold.TrySetResult(new byte[10]);
		await Task.Delay(80);
		Assert.Equal(0, made);
		Assert.Null(p.Cached(Sec(100)));
		Assert.True(g.Releases >= 1);
	}

	[Fact]
	public async Task AFrameMadeForThePlayBefore_IsDroppedAfterReset()
	{
		var (p, g, r, _, _) = Make();
		g.Hold = new TaskCompletionSource<byte[]?>();
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => g.Calls == 1);
		p.Reset();
		g.Hold.TrySetResult(new byte[10]);
		await Task.Delay(80);
		Assert.Null(p.Cached(Sec(100)));
	}

	[Fact]
	public async Task TheReaderIsLetGoWhenIdle_ButNeverUnderAFrameInFlight()
	{
		var (p, g, r, _, _) = Make();
		p.Hover(Sec(100));
		r.PassRests();
		await Settle(() => p.Cached(Sec(100)) is not null);
		await Settle(() => r.Pending(FramePreviews.IdleRelease) > 0);
		var before = g.Releases;
		r.PassIdle();
		await Settle(() => g.Releases > before);
		Assert.True(g.Releases > before);
	}

	[Fact]
	public async Task FrameAtAsync_GivesTheFrame_ReplacesAnOlderAsk_AndACancelledAskSendsNothing()
	{
		var (p, g, r, _, _) = Make();
		var first = p.FrameAtAsync(Sec(100), CancellationToken.None);
		var second = p.FrameAtAsync(Sec(200), CancellationToken.None); // the pointer moved on
		Assert.Null(await first);
		r.PassRests();
		Assert.NotNull(await second.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal([Sec(200)], g.Asked);

		using var left = new CancellationTokenSource();
		var third = p.FrameAtAsync(Sec(400), left.Token);
		left.Cancel(); // the pointer left before the rest was over
		Assert.Null(await third);
		r.PassRests();
		await Task.Delay(80);
		Assert.Equal(1, g.Calls);

		var kept = await p.FrameAtAsync(Sec(205), CancellationToken.None); // same bucket: from the cache, no request
		Assert.NotNull(kept);
		Assert.Equal(1, g.Calls);
	}

	[Fact]
	public async Task FrameAtAsync_IsNull_WhenOffRefusedOrNotAllowed_WithoutWaitingForTheRest()
	{
		var (p, g, r, _, set) = Make(new FrameContext(true, Direct, true, false)); // the server has previews
		Assert.Null(await p.FrameAtAsync(Sec(100), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
		set(new FrameContext(true, Direct, false, false));
		g.Throws = new FrameRefusedException("403");
		var ask = p.FrameAtAsync(Sec(100), CancellationToken.None);
		r.PassRests();
		Assert.Null(await ask.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal("403", p.OffReason);
		Assert.Null(await p.FrameAtAsync(Sec(300), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal(1, g.Calls);
	}

	[Fact]
	public async Task Controls_ReleaseTheReaderOnPause_Minimize_AndTheSwitchOff_AndTheBarGetsTheFrame()
	{
		var (p, g, r, _, _) = Make();
		var vm = new MpvControlsViewModel((_, _) => Task.CompletedTask) { FramePreviews = p, MakeFramePreviews = true, IsOpening = false };
		vm.PlayingStreamAddress = () => Direct;
		Assert.True(vm.FrameContextNow().Enabled);
		Assert.Equal(Direct, vm.FrameContextNow().StreamAddress);
		Assert.Equal(SeekPreviewKind.NixieFrame, vm.PreviewKindAt(Sec(100)));

		var ask = vm.FrameAtAsync(Sec(100), CancellationToken.None);
		r.PassRests();
		Assert.NotNull(await ask.WaitAsync(TimeSpan.FromSeconds(5)));

		var releases = g.Releases;
		vm.IsPaused = true;
		Assert.Equal(releases + 1, g.Releases);
		vm.ReleaseFrames(); // minimize, standby
		Assert.Equal(releases + 2, g.Releases);
		vm.MakeFramePreviews = true; // still on: nothing
		Assert.Equal(releases + 2, g.Releases);
		vm.MakeFramePreviews = false;
		Assert.Equal(releases + 3, g.Releases);
		Assert.Null(await vm.FrameAtAsync(Sec(900), CancellationToken.None)); // the switch off asks nothing
		Assert.Equal(1, g.Calls);
	}

	[Fact]
	public void Controls_WithNoFrameMaker_DoNothing()
	{
		var vm = new MpvControlsViewModel((_, _) => Task.CompletedTask);
		vm.ReleaseFrames();
		vm.ResetFrames();
		vm.IsPaused = true;
		vm.MakeFramePreviews = false;
		Assert.False(vm.FrameContextNow().Enabled);
		Assert.Equal(SeekPreviewKind.TimeOnly, vm.PreviewKindAt(Sec(5)));
	}
}