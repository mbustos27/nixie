using System.Net;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21: Settings &gt; Playback's connection-speed check: what it shows, that nothing changes by itself, and what it reads.</summary>
[Collection(TimedAloneCollection.Name)] // a read over 250 ms counts as slow: not beside a hundred other classes
public sealed class ConnectionSpeedViewModelTests
{
	private readonly Mock<ISettings> _settings = new();
	private readonly PlayerQualitySettings _quality;

	public ConnectionSpeedViewModelTests()
	{
		_settings.SetupProperty(x => x.QualityAtHome, QualityChoice.Auto);
		_settings.SetupProperty(x => x.QualityAway, QualityChoice.Auto);
		_quality = new PlayerQualitySettings(_settings.Object);
	}

	private sealed class Probe(Func<long, Action<int>, CancellationToken, Task> read) : IConnectionProbe
	{
		public Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken) => read(bytes, came, cancellationToken);
	}

	private static ConnectionSpeedResult Result(long bits) => new(bits, 3, ConnectionSpeedCheck.Suggest(bits));

	[Fact]
	public void TheSuggestion_ChangesNothing_UntilItsPlaceIsChosen()
	{
		var vm = new ConnectionSpeedViewModel(_quality, () => null);
		vm.Show(Result(20_000_000));

		Assert.Equal("About 20 Mbps", vm.ResultTitle);
		Assert.True(vm.HasSuggestion);
		Assert.Contains(vm.Suggested!.Name, vm.ResultDetail, StringComparison.Ordinal);
		Assert.Equal((QualityChoice.Auto, QualityChoice.Auto), (_settings.Object.QualityAtHome, _settings.Object.QualityAway));

		vm.UseAwayCommand.Execute(null);
		Assert.Equal((QualityChoice.Auto, vm.Suggested.Choice), (_settings.Object.QualityAtHome, _settings.Object.QualityAway));
		Assert.Equal((true, false), (vm.UseAtHomeCommand.CanExecute(null), vm.UseAwayCommand.CanExecute(null)));
		Assert.Equal($"Quality away from home is now {vm.Suggested.Name}.", vm.ResultDetail);

		vm.UseAtHomeCommand.Execute(null);
		Assert.Equal(vm.Suggested.Choice, _settings.Object.QualityAtHome);
	}

	[Fact]
	public void AQualityPickedInItsOwnBox_AfterUseAway_ShowsTheSuggestionAgain_ToUseAgain()
	{
		var vm = new ConnectionSpeedViewModel(_quality, () => null);
		vm.Show(Result(1_000_000_000));
		var suggestion = vm.ResultDetail;
		vm.UseAwayCommand.Execute(null);
		Assert.Equal("Quality away from home is now Original.", vm.ResultDetail);
		Assert.False(vm.UseAwayCommand.CanExecute(null));

		_quality.SelectedAway = PlayerQualitySettings.Choices[^1];
		Assert.Equal(suggestion, vm.ResultDetail);
		Assert.True(vm.UseAwayCommand.CanExecute(null));
	}

	[Fact]
	public void ARateThatCanReadLow_SaysSo_UnlessEveryQualityFitsAnyway()
	{
		var vm = new ConnectionSpeedViewModel(_quality, () => null);
		vm.Show(Result(20_000_000), canReadLow: true);
		Assert.EndsWith("a fast connection can be faster than this.", vm.ResultDetail, StringComparison.Ordinal);
		vm.Show(Result(20_000_000));
		Assert.EndsWith("Choose where to use it.", vm.ResultDetail, StringComparison.Ordinal);
		vm.Show(Result(1_000_000_000), canReadLow: true);
		Assert.EndsWith("Choose where to use it.", vm.ResultDetail, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ACheck_ReadsTheServer_AndShowsItsRate()
	{
		var vm = new ConnectionSpeedViewModel(_quality, () => new Probe(async (_, came, ct) =>
		{
			await Task.Delay(300, ct);
			came(1_000_000);
		}));
		var check = vm.CheckCommand.ExecuteAsync(null);
		Assert.Equal((true, "Cancel"), (vm.IsChecking, vm.ButtonText));
		await check;
		Assert.Equal((false, "Check speed", true, true), (vm.IsChecking, vm.ButtonText, vm.HasResult, vm.HasSuggestion));
		Assert.Equal(QualityChoice.Auto, _settings.Object.QualityAtHome);
	}

	[Fact]
	public async Task Cancel_EndsTheRead_AndShowsNothing()
	{
		var ended = false;
		var vm = new ConnectionSpeedViewModel(_quality, () => new Probe(async (_, _, ct) =>
		{
			try
			{
				await Task.Delay(Timeout.Infinite, ct);
			}
			finally
			{
				ended = true;
			}
		}));
		var check = vm.CheckCommand.ExecuteAsync(null);
		Assert.True(vm.CheckCommand.CanExecute(null));
		await vm.CheckCommand.ExecuteAsync(null); // the same button, now Cancel
		await check.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal((true, false, false), (ended, vm.HasResult, vm.IsChecking));
	}

	[Fact]
	public async Task AServerThatCantBeRead_IsSaid_WithNothingSuggested()
	{
		foreach (var probe in new Func<IConnectionProbe?>[] { () => null, () => new Probe((_, _, _) => throw new HttpRequestException("no")) })
		{
			var vm = new ConnectionSpeedViewModel(_quality, probe);
			await vm.CheckCommand.ExecuteAsync(null);
			Assert.Equal(("Couldn't measure the connection", true, false), (vm.ResultTitle, vm.HasResult, vm.HasSuggestion));
			Assert.DoesNotContain("your server", vm.ResultDetail, StringComparison.OrdinalIgnoreCase);
		}
	}

	/// <summary>1.21.1: finding what to read (up to eight questions on Silo) came on top of the 12 seconds.</summary>
	[Fact]
	public async Task TheWholeCheck_KeepsToItsTime_FindingWhatToReadIncluded()
	{
		var reads = 0;
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var check = ConnectionProbe.MeasureAsync(new SlowToPrepare(async (_, came, ct) =>
		{
			reads++;
			came(50_000);
			await Task.Delay(Timeout.Infinite, ct);
		}), TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(60));

		var result = await check.WaitAsync(TimeSpan.FromSeconds(20));

		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3.5), $"{clock.Elapsed}"); // a read alone may take 4 s
		Assert.Equal(1, reads);
		Assert.True(result.BitsPerSecond > 0); // what was found in time is read
	}

	/// <summary>1.21.1: a slow server that works: cut before it had found anything to read, the check failed.</summary>
	[Theory]
	[InlineData(0.8, true)]
	[InlineData(60, false)] // it finds nothing at all: said, within the time
	public async Task ASlowServer_WithNothingFoundYet_GetsLonger(double finds, bool measured)
	{
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var result = await ConnectionProbe.MeasureAsync(new FindsLate(TimeSpan.FromSeconds(finds)), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(0.2), TimeSpan.FromSeconds(2))
			.WaitAsync(TimeSpan.FromSeconds(30));
		Assert.Equal(measured, result.BitsPerSecond > 0);
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed}");
	}

	/// <summary>As Silo's: nothing to read until it is found, and reading then throws.</summary>
	private sealed class FindsLate(TimeSpan after) : IConnectionProbe
	{
		public bool HasSomethingToRead { get; private set; }

		public async Task PrepareForSpeedAsync(CancellationToken cancellationToken)
		{
			await Task.Delay(after, cancellationToken);
			HasSomethingToRead = true;
		}

		public async Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken)
		{
			if (!HasSomethingToRead)
			{
				throw new HttpRequestException("nothing to measure with");
			}

			await Task.Delay(60, cancellationToken);
			came(500_000);
		}
	}

	private sealed class SlowToPrepare(Func<long, Action<int>, CancellationToken, Task> read) : IConnectionProbe
	{
		public Task PrepareForSpeedAsync(CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);

		public Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken) => read(bytes, came, cancellationToken);
	}

	[Fact]
	public async Task AFastLink_GetsLargerReads_WithinTheMost()
	{
		List<long> asked = [];
		await ConnectionProbe.MeasureAsync(new Probe(async (bytes, came, ct) =>
		{
			asked.Add(bytes);
			await Task.Delay(10, ct);
			came((int)bytes);
		}));
		Assert.Equal([1L << 20, 4L << 20, 16L << 20, 32L << 20], asked); // 53 MB in all: what the card says
	}
}
