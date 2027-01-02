using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.25.3: the log says how the last run ended, and when the network went and came back.</summary>
public sealed class RunAndNetworkLogTests : IDisposable
{
	private sealed class Clock : TimeProvider
	{
		public long Seconds { get; set; }

		public override long TimestampFrequency => 1;

		public override long GetTimestamp() => Seconds;
	}

	private static readonly DateTimeOffset Now = new(2027, 1, 1, 20, 0, 0, TimeSpan.Zero);
	private readonly string _folder = Directory.CreateTempSubdirectory("nixie-run-").FullName;
	private readonly CoreListLogger<LastRun> _log = new();

	public void Dispose() => Directory.Delete(_folder, recursive: true);

	private LastRun Begin(int process, int minutesAgo = 0, params int[] alive) =>
		LastRun.Begin(_folder, _log, process, Now.AddMinutes(-minutesAgo), Now, (id, _) => alive.Contains(id));

	[Fact]
	public void TheFirstRun_SaysNothing()
	{
		Begin(1);
		Assert.Empty(_log.Entries);
	}

	[Fact]
	public void ARunThatDidNotClose_IsSaidOnce()
	{
		Begin(1, minutesAgo: 90);
		Begin(2);
		var line = Assert.Single(_log.Entries);
		Assert.Equal(LogLevel.Warning, line.Level);
		Assert.Contains("ended without closing", line.Message, StringComparison.Ordinal);
		Assert.Contains("90 min before", line.Message, StringComparison.Ordinal);
		Begin(3, 0, 2); // 2 still runs, 1 was said
		Assert.Single(_log.Entries);
		Assert.Equal(2, Directory.GetFiles(_folder).Length);
	}

	[Fact]
	public void ARunThatClosed_SaysHow_AndTheFirstReasonStays()
	{
		var run = Begin(1, minutesAgo: 90);
		run.Ending("closed as Windows ended the session");
		run.Ending("closed");
		Begin(1); // Windows gave the same id again
		var line = Assert.Single(_log.Entries);
		Assert.Equal(LogLevel.Information, line.Level);
		Assert.Contains("before this one: closed as Windows ended the session,", line.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ADamagedFile_IsDropped()
	{
		File.WriteAllText(Path.Combine(_folder, "run-7.txt"), "?");
		File.WriteAllText(Path.Combine(_folder, "run-x.txt"), "1\nrunning");
		Begin(1);
		Assert.Empty(_log.Entries);
		Assert.Single(Directory.GetFiles(_folder));
	}

	[Fact]
	public void TheNetwork_IsSaidOnceEachWay()
	{
		var time = new Clock();
		var network = new NetworkLog(_log, time);
		network.Changed(true);
		network.Changed(false);
		network.Changed(false);
		time.Seconds += 12;
		network.Changed(true);
		network.Changed(true);
		Assert.Equal(["[network] lost", "[network] back after 12 s"], _log.Entries.Select(x => x.Message));
	}
}
