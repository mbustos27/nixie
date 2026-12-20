using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests.Punch;

/// <summary>
/// Nixie 1.20: a change the party raises on a socket's or the timer's thread (a friend joins, a status line moves) must be drawn on the thread that made
/// the screen's model, even when the screen never set <c>Post</c>: WinUI refuses it on any other thread (0x8001010E), which in 1.19.0 ended the party ("the link failed") when a friend joined with the screen open.
/// </summary>
public sealed class PunchScreenThreadTests
{
	private sealed class PumpContext : SynchronizationContext
	{
		private readonly BlockingCollection<(SendOrPostCallback Run, object? State)> _queue = [];

		public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

		public void Complete() => _queue.CompleteAdding();

		public void Pump()
		{
			SetSynchronizationContext(this);
			foreach (var (run, state) in _queue.GetConsumingEnumerable())
			{
				run(state);
			}
		}
	}

	private static SocialStore Store() => new(Path.Combine(Path.GetTempPath(), $"scr-{Guid.NewGuid():N}.json"), b => b, b => b);

	[Fact]
	public async Task AChangeFromAnotherThread_IsDrawnOnTheScreensThread_WithNoPostSet()
	{
		var pump = new PumpContext();
		var ui = new Thread(pump.Pump) { IsBackground = true };
		ui.Start();
		var uiId = 0;
		WatchTogetherSession? session = null;
		WatchTogetherViewModel? vm = null;
		var seen = new ConcurrentBag<int>();
		var made = new TaskCompletionSource();
		pump.Post(_ =>
		{
			uiId = Environment.CurrentManagedThreadId;
			session = new WatchTogetherSession(timer: false);
			vm = new WatchTogetherViewModel(session, Store()); // made on the screen's thread, as the dialog service makes it; Post is never set
			((INotifyPropertyChanged)vm).PropertyChanged += (_, _) => seen.Add(Environment.CurrentManagedThreadId);
			made.SetResult();
		}, null);
		await made.Task;

		await Task.Run(() => session!.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback)); // a thread-pool thread raises Changed
		await Task.Run(() => session!.Leave(null));
		var drained = new TaskCompletionSource();
		pump.Post(_ => drained.SetResult(), null);
		await drained.Task.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.NotEmpty(seen);
		Assert.All(seen, id => Assert.Equal(uiId, id));
		pump.Post(_ => vm!.Dispose(), null);
		pump.Complete();
	}

	[Fact]
	public void OnTheSameThread_TheChangeIsImmediate()
	{
		using var session = new WatchTogetherSession(timer: false);
		using var vm = new WatchTogetherViewModel(session, Store());
		var count = 0;
		((INotifyPropertyChanged)vm).PropertyChanged += (_, _) => count++;
		session.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		Assert.True(count > 0);
		Assert.True(vm.HasInvite);
		session.Leave(null);
	}

	[Fact]
	public void AListenerThatThrows_DoesNotBreakTheParty()
	{
		using var session = new WatchTogetherSession(timer: false);
		session.Changed += () => throw new InvalidOperationException("the screen's thread is not this one");
		session.InviteSpent += () => throw new InvalidOperationException("nor is this");
		var invite = session.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		Assert.StartsWith("NXW1-", invite);
		Assert.True(session.IsActive);
		session.Leave(null);
		Assert.False(session.IsActive);
		Assert.Equal("You left the watch party.", session.Status);
	}
}
