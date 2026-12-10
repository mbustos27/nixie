using FluentFin.Core.Settings;
using FluentFin.Core.Updates;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (clear): the update notice's ways to wait. "Remind me tomorrow" hides it for a day and brings the same version back;
/// "Skip this version" (was "Dismiss") says what it does; a ready update offers "Install when I close" for that update alone, and then
/// says it installs as Nixie closes. Stored releases and a clock only: no network.
/// </summary>
public sealed class ClearUpdateNoticeTests
{
	private const string Repo = "https://github.com/mbustos27/nixie";

	private static ReleaseInfo Stored(string version) => new(version, $"{Repo}/releases/tag/v{version}", "notes", $"Nixie-{version}-win-x64.msi",
		$"{Repo}/releases/download/v{version}/Nixie-{version}-win-x64.msi", $"{Repo}/releases/download/v{version}/Nixie-{version}-win-x64.msi.sha256");

	private sealed class Offline : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			throw new HttpRequestException("offline");
	}

	private static (UpdateCoordinator coordinator, Func<string> state, Action<TimeSpan> wait) Coordinator(string version = "1.13.1")
	{
		var now = new DateTimeOffset(2026, 12, 9, 13, 0, 0, TimeSpan.Zero);
		var current = new UpdateState(now.AddMinutes(-5), Stored(version), LastAttempt: now.AddMinutes(-5)).ToJson();
		var settings = new Mock<ISettings>();
		settings.SetupGet(s => s.CheckForUpdates).Returns(true);
		settings.SetupGet(s => s.UpdateState).Returns(() => current);
		settings.SetupSet(s => s.UpdateState = It.IsAny<string>()).Callback<string>(v => current = v);
		var coordinator = new UpdateCoordinator(settings.Object, new UpdateChecker(new HttpClient(new Offline()), "1.13.0"), () => now, "1.13.0");
		return (coordinator, () => current, span => now += span);
	}

	[Fact]
	public async Task RemindMeTomorrow_HidesTheNotice_ForADay_ThenTheSameVersionComesBack()
	{
		var (coordinator, state, wait) = Coordinator();
		await coordinator.TickAsync();
		Assert.Equal("1.13.1", coordinator.Notice!.Version);
		var changes = 0;
		coordinator.NoticeChanged += () => changes++;

		coordinator.RemindTomorrow();

		Assert.Null(coordinator.Notice);
		Assert.Equal(1, changes);
		Assert.Equal("1.13.1", UpdateState.Parse(state()).RemindVersion);
		Assert.False(coordinator.IsDismissed("1.13.1"));   // not skipped: an installed copy still downloads it

		// the minute timer's ticks keep it hidden for the day, across a restart too (it's in the saved state)
		wait(TimeSpan.FromHours(23.9));
		await coordinator.TickAsync();
		Assert.Null(coordinator.Notice);

		wait(TimeSpan.FromHours(0.2));
		await coordinator.TickAsync();
		Assert.Equal("1.13.1", coordinator.Notice!.Version);
	}

	[Fact]
	public async Task RemindMeTomorrow_HoldsOnlyThatVersion_ANewerOneShowsAtOnce()
	{
		var (coordinator, state, wait) = Coordinator();
		await coordinator.TickAsync();
		coordinator.RemindTomorrow();
		Assert.Null(coordinator.Notice);

		// a check finds 1.13.2 an hour later: it is offered, the reminder was for 1.13.1
		var saved = UpdateState.Parse(state());
		var fresh = new Mock<ISettings>();
		var current = (saved with { Release = Stored("1.13.2") }).ToJson();
		fresh.SetupGet(s => s.CheckForUpdates).Returns(true);
		fresh.SetupGet(s => s.UpdateState).Returns(() => current);
		fresh.SetupSet(s => s.UpdateState = It.IsAny<string>()).Callback<string>(v => current = v);
		var now = new DateTimeOffset(2026, 12, 9, 14, 0, 0, TimeSpan.Zero);
		var next = new UpdateCoordinator(fresh.Object, new UpdateChecker(new HttpClient(new Offline()), "1.13.0"), () => now, "1.13.0");
		await next.TickAsync();
		Assert.Equal("1.13.2", next.Notice!.Version);
	}

	/// <summary>A request that waits for the test, then fails as offline.</summary>
	private sealed class Held : HttpMessageHandler
	{
		public TaskCompletionSource Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Sent.TrySetResult();
			await Answer.Task.WaitAsync(cancellationToken);
			throw new HttpRequestException("offline");
		}
	}

	[Fact]
	public async Task APressDuringACheck_IsKept_WhenTheCheckSavesItsAnswer()
	{
		// review of 1.13 clear (Minor 3): the check saved the copy of the state it read before asking, so Remind me tomorrow or
		// Install when I close pressed while it was on its way was lost when the answer came
		var now = new DateTimeOffset(2026, 12, 9, 13, 0, 0, TimeSpan.Zero);
		var current = new UpdateState(now.AddDays(-2), Stored("1.13.1"), LastAttempt: now.AddDays(-2)).ToJson();
		var settings = new Mock<ISettings>();
		settings.SetupGet(s => s.CheckForUpdates).Returns(true);
		settings.SetupGet(s => s.UpdateState).Returns(() => current);
		settings.SetupSet(s => s.UpdateState = It.IsAny<string>()).Callback<string>(v => current = v);
		var held = new Held();
		var coordinator = new UpdateCoordinator(settings.Object, new UpdateChecker(new HttpClient(held), "1.13.0"), () => now, "1.13.0");

		var tick = coordinator.TickAsync();
		await held.Sent.Task.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal("1.13.1", coordinator.Notice!.Version);
		coordinator.InstallOnClose("1.13.1");
		coordinator.RemindTomorrow();

		held.Answer.SetResult();
		await tick.WaitAsync(TimeSpan.FromSeconds(10));

		var saved = UpdateState.Parse(current);
		Assert.Equal(("1.13.1", "1.13.1"), (saved.RemindVersion, saved.InstallOnCloseVersion));
		Assert.Equal(now, saved.LastAttempt);   // and the check's own fact is saved too
		Assert.Null(coordinator.Notice);        // the reminder holds: the answer does not bring the notice back
	}

	[Fact]
	public async Task RemindMeTomorrow_WithNoNotice_ChangesNothing()
	{
		var (coordinator, state, _) = Coordinator();
		var before = state();
		coordinator.RemindTomorrow();   // nothing shown yet
		Assert.Equal(before, state());
		await coordinator.TickAsync();
		Assert.NotNull(coordinator.Notice);
	}

	[Fact]
	public async Task InstallWhenIClose_IsThatVersionOnly_AndSaysSo()
	{
		var (coordinator, _, _) = Coordinator();
		await coordinator.TickAsync();
		var changes = 0;
		coordinator.NoticeChanged += () => changes++;

		Assert.False(coordinator.InstallsOnClose("1.13.1"));
		coordinator.InstallOnClose("1.13.1");
		Assert.True(coordinator.InstallsOnClose("1.13.1"));
		Assert.False(coordinator.InstallsOnClose("1.13.2"));
		Assert.False(coordinator.InstallsOnClose(null));
		Assert.Equal(1, changes);   // the notice is drawn again (its words change)
		Assert.NotNull(coordinator.Notice);   // still shown: Restart to update is still on offer

		coordinator.InstallOnClose(null);   // nothing to name: nothing kept
		Assert.True(coordinator.InstallsOnClose("1.13.1"));
	}

	[Fact]
	public void TheNotice_OffersWaysToWait_InWordsThatSayWhatTheyDo()
	{
		var release = Stored("1.13.1") with { MsiSize = 190_000_000 };
		var available = UpdateView.ForNotice(new UpdateStatus(UpdatePhase.Available, release, CanSelfUpdate: true))!;
		Assert.Equal(UpdateAction.Download, available.Primary);
		Assert.Equal([UpdateAction.ReleaseNotes, UpdateAction.RemindTomorrow, UpdateAction.Dismiss], available.Others);
		Assert.Equal("Remind me tomorrow", UpdateView.Label(UpdateAction.RemindTomorrow));
		Assert.Equal("Skip this version", UpdateView.Label(UpdateAction.Dismiss));
		Assert.NotNull(UpdateView.Tip(UpdateAction.Dismiss));
		Assert.NotNull(UpdateView.Tip(UpdateAction.RemindTomorrow));

		// a portable copy too: its release page, then the same two
		var portable = UpdateView.ForNotice(new UpdateStatus(UpdatePhase.Available, release, CanSelfUpdate: false))!;
		Assert.Equal([UpdateAction.ReleaseNotes, UpdateAction.RemindTomorrow, UpdateAction.Dismiss], portable.Others);

		// ready: Install when I close takes Remind me tomorrow's place (it is a later of its own)
		var ready = UpdateView.ForNotice(new UpdateStatus(UpdatePhase.Ready, release, CanSelfUpdate: true))!;
		Assert.Equal(UpdateAction.RestartToUpdate, ready.Primary);
		Assert.Equal([UpdateAction.InstallOnClose, UpdateAction.ReleaseNotes, UpdateAction.Dismiss], ready.Others);
		Assert.Equal("Install when I close", UpdateView.Label(UpdateAction.InstallOnClose));
		Assert.Equal("Nixie closes, installs it and opens again where you were.", ready.Detail);

		// once chosen (or with Settings' switch on): said, and no button
		var chosen = UpdateView.ForNotice(new UpdateStatus(UpdatePhase.Ready, release, CanSelfUpdate: true), installsOnClose: true)!;
		Assert.DoesNotContain(UpdateAction.InstallOnClose, chosen.Others);
		Assert.Equal([UpdateAction.ReleaseNotes, UpdateAction.RemindTomorrow, UpdateAction.Dismiss], chosen.Others);
		Assert.Equal("It installs when you close Nixie, or now with Restart to update.", chosen.Detail);

		// Settings keeps its own switch: none of the notice's ways to wait
		var settings = UpdateView.ForSettings(new UpdateStatus(UpdatePhase.Ready, release, CanSelfUpdate: true), DateTimeOffset.UtcNow, TimeZoneInfo.Utc);
		Assert.Equal([UpdateAction.ReleaseNotes], settings.Others);

		// "Updated to" closes with Dismiss, which no longer skips anything
		var pending = new PendingInstall("1.13.1", "1.13.0", DateTimeOffset.UtcNow, $"{Repo}/releases/tag/v1.13.1", "notes", true);
		var updated = UpdateView.ForNotice(new UpdateStatus(UpdatePhase.UpToDate, JustUpdated: pending))!;
		Assert.Equal([UpdateAction.Close], updated.Others);
		Assert.Equal("Dismiss", UpdateView.Label(UpdateAction.Close));
	}

	[Fact]
	public void TheSavedState_KeepsTheReminder_AndOlderFilesStillRead()
	{
		var at = new DateTimeOffset(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);
		var state = new UpdateState(RemindVersion: "1.13.1", RemindAfter: at, InstallOnCloseVersion: "1.13.1");
		var back = UpdateState.Parse(state.ToJson());
		Assert.Equal("1.13.1", back.RemindVersion);
		Assert.Equal(at, back.RemindAfter);
		Assert.Equal("1.13.1", back.InstallOnCloseVersion);

		// a 1.12 file has none of them
		var old = UpdateState.Parse("""{"LastCheck":"2026-12-08T10:00:00+00:00","Dismissed":"1.12.4"}""");
		Assert.Equal("1.12.4", old.Dismissed);
		Assert.Null(old.RemindVersion);
		Assert.Null(old.InstallOnCloseVersion);
	}
}
