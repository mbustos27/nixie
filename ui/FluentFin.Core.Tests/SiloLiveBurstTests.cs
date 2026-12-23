using System.Collections.Concurrent;
using System.Reactive.Subjects;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;

namespace FluentFin.Core.Tests;

/// <summary>
/// 124 (the owner's log: 939 lines of an unknown catalog frame in a day, 575 in one hour): Silo's <c>catalog</c> /
/// <c>metadata.updated</c> is a known kind (<see cref="SiloLive"/>): gathered, one quiet reload once the frames go quiet and at least one
/// a minute while they keep coming, no request, one count an hour in the log. And a quiet reload asked for inside the window of the
/// one before is no longer lost: one more goes out when the window ends. The frames are given to the sign-in's listener directly, on
/// a clock the test moves (the socket itself never connects here).
/// </summary>
public sealed class SiloLiveBurstTests : IDisposable
{
	private static readonly Guid User = Guid.Parse("5a1f0000-0000-4000-8000-00000000000b");

	private readonly Subject<IOutboundWebSocketMessage> _stream = new();
	private readonly ConcurrentQueue<IOutboundWebSocketMessage> _messages = new();
	private readonly CoreListLogger<SiloLive> _log = new();
	private readonly TestClock _clock = new();
	private readonly QuietHost _host = new();
	private readonly SiloLive _live;
	private ISiloEventsListener _listener = null!;

	public SiloLiveBurstTests()
	{
		_stream.Subscribe(_messages.Enqueue);
		var target = new SiloLiveTarget("key", _host.SiloUrl, "prof-a", User);
		_live = new SiloLive(_stream, _log)
		{
			TargetNow = () => target,
			HostOf = _ => _host,
			Now = () => _clock.Now,
			Delay = _clock.Delay,
		};
		_live.CreateSocket = (host, listener) =>
		{
			_listener = listener;
			return new SiloEventsSocket(host, listener, _log); // its first read never answers: it waits, and is stopped with the test
		};
		_live.Reconcile();
		Assert.NotNull(_listener);
	}

	public void Dispose()
	{
		_live.Dispose();
		_host.Dispose();
	}

	private int CatalogReloads => _messages.OfType<LibraryChangedMessage>().Count(x => x.Data is { ItemsAdded.Count: 0, ItemsRemoved.Count: 0, ItemsUpdated.Count: 0 });

	private int MetadataLines => _log.Entries.Count(x => x.Message.Contains("metadata.updated", StringComparison.Ordinal));

	private void Frame(string name, string data = """{"library_id":"3"}""") =>
		_listener.OnFrame(SiloEventFrame.Parse(Encoding.UTF8.GetBytes($$"""{"type":"event","channel":"catalog","event":"{{name}}","data":{{data}}}"""), out _)!);

	[Fact]
	public void SixHundredMetadataFrames_OverAnHour_AreAtMostSixtyReloads_NoRequest_AndOneLogLine()
	{
		var start = _clock.Now;
		for (var i = 0; i < 600; i++)
		{
			_clock.AdvanceTo(start + TimeSpan.FromSeconds(6 * i)); // one every 6 s: never quiet for 10 s
			Frame(SiloLive.MetadataUpdated);
		}

		Assert.InRange(CatalogReloads, 50, 60); // at least one a minute while they keep coming, never one a frame
		Assert.Equal(0, _host.Reads);
		Assert.Equal(1, MetadataLines); // the first; the count comes once an hour
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("doesn't know", StringComparison.Ordinal));

		// the burst ends: the last frames get their reload too (within 10 s of the last, or the minute's), then nothing
		var before = CatalogReloads;
		_clock.AdvanceTo(start + TimeSpan.FromSeconds(6 * 599 + 11));
		Assert.Equal(before + 1, CatalogReloads);
		_clock.AdvanceTo(start + TimeSpan.FromMinutes(75));
		Assert.Equal(before + 1, CatalogReloads);

		// the next frame, past the hour: the count, as one line
		Frame(SiloLive.MetadataUpdated);
		Assert.Equal(2, MetadataLines);
		Assert.Contains(_log.Entries, x => x.Message.Contains("600 metadata.updated frame(s)", StringComparison.Ordinal));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("library_id", StringComparison.Ordinal)); // a kind and a size, never a payload
	}

	[Fact]
	public void OneMetadataFrame_IsOneReload_OnceItHasBeenQuiet()
	{
		var start = _clock.Now;
		Frame(SiloLive.MetadataUpdated);
		_clock.AdvanceTo(start + TimeSpan.FromSeconds(9));
		Assert.Equal(0, CatalogReloads);
		_clock.AdvanceTo(start + TimeSpan.FromSeconds(11));
		Assert.Equal(1, CatalogReloads);
	}

	[Fact]
	public void AChange_OneAndAHalfSecondsAfterAReload_StillLeadsToAReload()
	{
		// the confirmed bug: Reload sent the first and dropped the rest for 2 s, with nothing at the end. Home read its rows after the
		// first; the change at 1.5 s left them marked fresh for up to five minutes
		var start = _clock.Now;
		Frame("catalog.rebuilt"); // a kind this Nixie doesn't know: a quiet reload, at once
		Assert.Equal(1, CatalogReloads);

		_clock.AdvanceTo(start + TimeSpan.FromSeconds(1.5));
		Frame("catalog.rebuilt");
		for (var i = 0; i < 10; i++)
		{
			Frame("catalog.rebuilt"); // a burst inside the window: one reload covers them all
		}

		Assert.Equal(1, CatalogReloads); // not yet: at most one in 2 s
		_clock.AdvanceTo(start + TimeSpan.FromSeconds(2.1));
		Assert.Equal(2, CatalogReloads);
		_clock.AdvanceTo(start + TimeSpan.FromSeconds(30));
		Assert.Equal(2, CatalogReloads);

		Frame("catalog.rebuilt"); // long after: at once again
		Assert.Equal(3, CatalogReloads);
	}

	/// <summary>The test's clock: waits end, in order and on the caller's thread, as it is moved on.</summary>
	private sealed class TestClock
	{
		private readonly List<(DateTimeOffset Due, TaskCompletionSource Done)> _waits = [];

		public DateTimeOffset Now { get; private set; } = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

		public Task Delay(TimeSpan wait, CancellationToken cancellationToken)
		{
			var done = new TaskCompletionSource(); // continuations run where the wait ends: AdvanceTo
			lock (_waits)
			{
				_waits.Add((Now + wait, done));
			}

			cancellationToken.Register(() => done.TrySetCanceled(cancellationToken));
			return done.Task;
		}

		public void AdvanceTo(DateTimeOffset to)
		{
			while (true)
			{
				(DateTimeOffset Due, TaskCompletionSource Done) next;
				lock (_waits)
				{
					var due = _waits.Where(x => x.Due <= to).OrderBy(x => x.Due).ToList();
					if (due.Count == 0)
					{
						break;
					}

					next = due[0];
					_waits.Remove(next);
					if (next.Due > Now)
					{
						Now = next.Due;
					}
				}

				// with the test runner's context on this thread, what waited would go on later, on the thread pool: without it, here
				var context = SynchronizationContext.Current;
				SynchronizationContext.SetSynchronizationContext(null);
				try
				{
					next.Done.TrySetResult();
				}
				finally
				{
					SynchronizationContext.SetSynchronizationContext(context);
				}
			}

			Now = to;
		}
	}

	/// <summary>A sign-in whose Silo never answers: the socket waits on its first read, and nothing here may read anything.</summary>
	private sealed class QuietHost : ISiloEventsHost, IDisposable
	{
		private readonly CancellationTokenSource _closed = new();
		private int _reads;

		public int Reads => Volatile.Read(ref _reads);

		public string SiloUrl => "http://localhost:9";

		public SiloBudget? Budget => null;

		public async Task<JsonDocument> GetAsync(string pathAndQuery, CancellationToken cancellationToken)
		{
			if (!pathAndQuery.StartsWith("/api/v2/events/", StringComparison.Ordinal))
			{
				Interlocked.Increment(ref _reads); // a read of a title or a list: none is expected
			}

			using var both = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closed.Token);
			await Task.Delay(Timeout.Infinite, both.Token);
			throw new OperationCanceledException();
		}

		public async Task<SiloEventsTicket> TicketAsync(CancellationToken cancellationToken)
		{
			using var both = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closed.Token);
			await Task.Delay(Timeout.Infinite, both.Token);
			throw new OperationCanceledException();
		}

		public void Dispose() => _closed.Cancel();
	}
}
