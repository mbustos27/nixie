using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.17 (memory limiter): the budget's arithmetic, the decision to trim, and the setting.</summary>
public sealed class MemoryBudgetTests : IDisposable
{
	private const long GB = 1L << 30;
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		if (Directory.Exists(_root))
		{
			Directory.Delete(_root, true);
		}
	}

	[Theory]
	[InlineData(0, 512)] // unreadable
	[InlineData(2, 512)]
	[InlineData(4, 512)]
	[InlineData(8, 1024)]
	[InlineData(12, 1536)]
	[InlineData(16, 2048)]
	[InlineData(64, 2048)] // capped
	public void Auto_IsAnEighthOfThePcsMemory_From512To2048(long gigabytes, int expectedMb) =>
		Assert.Equal(expectedMb, MemoryBudget.BudgetMb(MemoryBudget.Auto, gigabytes * GB));

	[Fact]
	public void TheFixedChoices_IgnoreThePc_OffIsNoLimit_AnUnknownKeyReadsAsAuto()
	{
		Assert.Equal(512, MemoryBudget.BudgetMb(MemoryBudget.Low, 64 * GB));
		Assert.Equal(1024, MemoryBudget.BudgetMb(MemoryBudget.Balanced, GB));
		Assert.Equal(2048, MemoryBudget.BudgetMb(MemoryBudget.Generous, GB));
		Assert.Null(MemoryBudget.BudgetMb(MemoryBudget.Off, 8 * GB));
		Assert.Equal(1024, MemoryBudget.BudgetMb("nonsense", 8 * GB));
		Assert.Equal(1024, MemoryBudget.BudgetMb(null, 8 * GB));
	}

	[Theory]
	[InlineData(400, TrimAction.None)] // under 512 MB
	[InlineData(512, TrimAction.None)] // at the budget is not over it
	[InlineData(600, TrimAction.Collect)]
	[InlineData(4000, TrimAction.Collect)] // far over: still only a collection (the working set is emptied for a minimized app or a PC short of memory, never under a user's hands)
	public void Decide_OverTheBudgetOnlyCollects(long usedMb, TrimAction expected) =>
		Assert.Equal(expected, MemoryBudget.Decide(usedMb << 20, 512, playerOpen: false, systemLow: false));

	[Fact]
	public void Decide_NeverTrimsWhilePlayerIsOpen_NotEvenForALowSystem()
	{
		Assert.Equal(TrimAction.None, MemoryBudget.Decide(4000L << 20, 512, playerOpen: true, systemLow: false));
		Assert.Equal(TrimAction.None, MemoryBudget.Decide(100L << 20, 512, playerOpen: true, systemLow: true));
	}

	[Fact]
	public void Decide_ALowSystemTrimsEvenUnderTheBudget_ButNoLimitNeverTrims()
	{
		Assert.Equal(TrimAction.CollectAndEmpty, MemoryBudget.Decide(100L << 20, 512, playerOpen: false, systemLow: true));
		// No limit: the low-memory signal staying on must not empty the working set every 30 s
		for (var tick = 0; tick < 5; tick++)
		{
			Assert.Equal(TrimAction.None, MemoryBudget.Decide(100L << 20, null, playerOpen: false, systemLow: true));
		}
	}

	[Fact]
	public void Decide_NoLimitAndAHealthySystemNeverTrims() =>
		Assert.Equal(TrimAction.None, MemoryBudget.Decide(9000L << 20, null, playerOpen: false, systemLow: false));

	[Fact]
	public void NextSpacing_DoublesWhileStillOver_UpToTheCap_AndResetsWhenUnder()
	{
		Assert.Equal(60, MemoryBudget.NextSpacing(30, stillOver: true, baseSeconds: 30, maxSeconds: 600));
		Assert.Equal(120, MemoryBudget.NextSpacing(60, true, 30, 600));
		Assert.Equal(600, MemoryBudget.NextSpacing(400, true, 30, 600));
		Assert.Equal(30, MemoryBudget.NextSpacing(600, stillOver: false, baseSeconds: 30, maxSeconds: 600));
	}

	private static readonly DateTime s_start = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void WindowsStayingLowOnMemory_TrimsLessAndLessOften_NotEvery30Seconds()
	{
		var pace = new BudgetPace(30, 600);
		var trims = 0;
		for (var second = 0; second < 3600; second += 15) // the app's tick, for an hour; Nixie itself is well under its limit
		{
			var now = s_start.AddSeconds(second);
			if (pace.Due(now, 1024))
			{
				Assert.Equal(TrimAction.CollectAndEmpty, MemoryBudget.Decide(100L << 20, 1024, playerOpen: false, systemLow: true));
				pace.Trimmed(now, MemoryBudget.Unsettled(60L << 20, 1024, systemLowAfter: true));
				trims++;
			}
		}

		Assert.InRange(trims, 5, 12); // it was 120
		Assert.False(MemoryBudget.Unsettled(60L << 20, 1024, systemLowAfter: false)); // Windows has room again: the short pause
		Assert.True(MemoryBudget.Unsettled(2L << 30, 1024, systemLowAfter: false));
	}

	[Fact]
	public void WindowsShortAgainAMomentAfterEachTrim_StillWaitsLonger_AndFiveMinutesOfRoomStartOver()
	{
		var pace = new BudgetPace(30, 600);
		var trims = 0;
		var now = s_start;
		for (var second = 0; second < 3600; second += 15) // each trim gives Windows room for one tick, then it is short again
		{
			now = s_start.AddSeconds(second);
			var low = second % 30 == 0;
			pace.Saw(now, low);
			if (!pace.Due(now, 1024))
			{
				continue;
			}

			if (low)
			{
				pace.Trimmed(now, unsettled: false, low: true);
				trims++;
			}
			else
			{
				pace.Fine();
			}
		}

		Assert.InRange(trims, 5, 12); // it was 120
		var last = now.AddSeconds(-15);
		pace.Saw(last.AddMinutes(4), false);
		pace.Fine();
		Assert.Equal(600, pace.Spacing);
		pace.Saw(last.AddMinutes(5), false);
		Assert.Equal(30, pace.Spacing);
	}

	[Fact]
	public void AChangedLimit_IsLookedAtAtOnce_NotAfterTheOldLimitsPause()
	{
		var pace = new BudgetPace(30, 600);
		var now = s_start;
		for (var i = 0; i < 6; i++) // a limit it can't get under: the pause grows to 10 minutes
		{
			now = now.AddSeconds(600);
			Assert.True(pace.Due(now, 1024));
			pace.Trimmed(now, unsettled: true);
		}

		Assert.Equal(600, pace.Spacing);
		Assert.False(pace.Due(now.AddSeconds(15), 1024));
		Assert.True(pace.Due(now.AddSeconds(15), 512)); // Settings, Low: the next tick, not in 10 minutes
		pace.Trimmed(now.AddSeconds(15), unsettled: false);
		Assert.False(pace.Due(now.AddSeconds(30), 512));
		Assert.False(pace.Due(now.AddSeconds(60), null)); // No limit: never
		Assert.True(pace.Due(now.AddSeconds(75), 512));
	}

	[Fact]
	public void TheMeasurementOverride_AppliesOnlyToADevBuild_AndOnlyInRange()
	{
		Assert.Equal(300, MemoryBudget.Resolve(MemoryBudget.Off, 8 * GB, "300", isRelease: false));
		Assert.Equal(1024, MemoryBudget.Resolve(MemoryBudget.Auto, 8 * GB, "300", isRelease: true)); // a release package ignores it
		Assert.Equal(1024, MemoryBudget.Resolve(MemoryBudget.Auto, 8 * GB, "5", isRelease: false));
		Assert.Equal(1024, MemoryBudget.Resolve(MemoryBudget.Auto, 8 * GB, "lots", isRelease: false));
		Assert.Equal(1024, MemoryBudget.Resolve(MemoryBudget.Auto, 8 * GB, null, isRelease: false));
	}

	[Fact]
	public void Command_IsTheBridgesArgs()
	{
		Assert.Equal("""{"mb":1024,"cacheMb":150}""", MemoryBudget.Command(1024).ToJsonString());
		Assert.Equal("""{"mb":null,"cacheMb":150}""", MemoryBudget.Command(null).ToJsonString());
		Assert.Equal("""{"mb":null,"cacheMb":75}""", MemoryBudget.Command(null, MemoryBudget.CacheMb(MemoryBudget.CacheSmall)).ToJsonString());
	}

	[Fact]
	public void TheVideoBuffer_IsStandardUntilChosen_SurvivesARestart_AnUnknownKeyReadsAsStandard()
	{
		var settings = new Settings.Settings(new LocalSettingsService(new KnownFolders(_root)));
		var card = new MemoryLimitSettings(settings, physicalBytes: () => 16 * GB, usedBytes: () => 300L << 20);
		Assert.Equal(MemoryBudget.CacheStandard, card.SelectedCache.Key);
		Assert.Equal(150, MemoryBudget.CacheMb(settings.PlayerCache));
		card.SelectedCache = MemoryBudget.CacheChoices.Single(x => x.Key == MemoryBudget.CacheSmall);
		var reloaded = new Settings.Settings(new LocalSettingsService(new KnownFolders(_root)));
		Assert.Equal(75, MemoryBudget.CacheMb(reloaded.PlayerCache));
		Assert.Contains("Applies to the next video", card.CacheDetail);
		Assert.Equal(150, MemoryBudget.CacheMb("bogus"));
	}

	[WindowsFact(NeedsWindows.Kernel32)]
	public void TheProcessReaders_GiveNumbersForThisProcess()
	{
		Assert.InRange(ProcessMemory.PrivateWorkingSetBytes(), 1L << 20, 64 * GB);
		Assert.True(ProcessMemory.PhysicalBytes() > 0);
		_ = ProcessMemory.SystemLow(); // never throws
	}

	[Fact]
	public void TheSetting_IsAutoUntilChosen_Survives_AndTheDetailNamesTheLimitAndTheUse()
	{
		var settings = new Settings.Settings(new LocalSettingsService(new KnownFolders(_root)));
		var card = new MemoryLimitSettings(settings, physicalBytes: () => 16 * GB, usedBytes: () => 300L << 20);
		Assert.Equal(MemoryBudget.Auto, card.Selected.Key);
		Assert.Contains("The limit on this PC is 2,048 MB.", card.Detail);
		Assert.Contains("about 300 MB now", card.Detail);

		card.Selected = MemoryBudget.Choices.Single(x => x.Key == MemoryBudget.Low);
		var reloaded = new Settings.Settings(new LocalSettingsService(new KnownFolders(_root)));
		Assert.Equal(MemoryBudget.Low, reloaded.MemoryLimit);
		Assert.Contains("The limit on this PC is 512 MB.", card.Detail);

		card.Selected = MemoryBudget.Choices.Single(x => x.Key == MemoryBudget.Off);
		Assert.Contains("There is no limit.", card.Detail);
	}
}
