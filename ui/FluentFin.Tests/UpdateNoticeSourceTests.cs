namespace FluentFin.Tests;

/// <summary>
/// Seaglass: the update notice is opt-in and can only name this repository. Upstream FluentFin's updater (WindowsUpdateService)
/// downloaded upstream's installer and offered to run it; it is gone, and nothing may bring it back. Read from the sources, since
/// the app cannot run outside WinUI.
/// </summary>
public sealed class UpdateNoticeSourceTests
{
	private static IEnumerable<string> AppSources(string folder) =>
		Directory.EnumerateFiles(Path.Combine(FlyleafEngineTests.RepoRoot, folder), "*.cs", SearchOption.AllDirectories)
			.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

	[Fact]
	public void UpstreamsUpdater_IsGone_AndNothingNamesUpstreamsReleases()
	{
		Assert.False(File.Exists(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "UpdateService.cs")));
		foreach (var file in AppSources("FluentFin").Concat(AppSources("FluentFin.Core")))
		{
			var text = File.ReadAllText(file);
			Assert.DoesNotContain("insomniachi/fluentfin/releases", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("class WindowsUpdateService", text, StringComparison.Ordinal);
		}
	}

	private static string Source(params string[] path) => File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, .. path]));

	[Fact]
	public void TheNoticeIsStartedByTheApp_AndShownByTheShell_AndNotWhileItIsOff()
	{
		var app = Source("FluentFin", "App.xaml.cs");
		Assert.Contains("AddSingleton<UpdateNoticeService>", app);
		Assert.DoesNotContain("AddHostedService<WindowsUpdateService>", app);

		// Nixie 1.5: the shell hosts the notice control and gives it room when it comes and goes
		var shell = Source("FluentFin", "Views", "ShellPage.xaml");
		Assert.Contains("<controls:UpdateNotice x:Name=\"UpdateBar\" OpenChanged=\"OnUpdateBarOpenChanged\" />", shell);
		Assert.Contains("private void OnUpdateBarOpenChanged(object? sender, EventArgs e) => UpdateInsets();", Source("FluentFin", "Views", "ShellPage.xaml.cs"));
		// on Settings, whose Updates group says the same with the same action, the notice steps aside (one Primary per view)
		Assert.Contains("UpdateBar.HiddenHere = e.SourcePageType == typeof(JellyfinSettings.SettingsPage);", Source("FluentFin", "Views", "ShellPage.xaml.cs"));
		Assert.Contains("var open = !_hiddenHere && Shows(status, _updates.Coordinator.Notice);", Source("FluentFin", "Controls", "UpdateNotice.xaml.cs"));

		// the service asks the coordinator, which checks the setting before any request
		var coordinator = Source("FluentFin.Core", "Updates", "UpdateFlow.cs");
		var tick = coordinator[coordinator.IndexOf("public async Task TickAsync", StringComparison.Ordinal)..];
		Assert.True(tick.IndexOf("settings.CheckForUpdates", StringComparison.Ordinal) < tick.IndexOf("SingleAsync(", StringComparison.Ordinal));
		var returned = coordinator[coordinator.IndexOf("public async Task<UpdateCheckResult?> ReturnedAsync", StringComparison.Ordinal)..];
		Assert.True(returned.IndexOf("settings.CheckForUpdates", StringComparison.Ordinal) < returned.IndexOf("SingleAsync(", StringComparison.Ordinal));
	}

	[Fact]
	public void SettingsOffersTheToggle_CheckNow_AndInstallWhenIClose_OffByDefault()
	{
		var page = Source("FluentFin", "Controls", "UpdateSettingsPanel.xaml");
		Assert.Contains("Header=\"Check for updates\"", page);
		Assert.Contains("IsOn=\"{x:Bind CheckForUpdates, Mode=TwoWay}\"", page);
		// Nixie 1.3.1: Check now, and the text says the check is on by default and what it sends; 1.5: how often
		Assert.Contains("Content=\"Check now\"", page);
		Assert.Contains("Nothing is sent but the request for the latest release", page);
		Assert.Contains("every 4 hours, and when you come back to it", page);
		Assert.Contains("On by default.", page);
		Assert.Contains("Header=\"Install when I close Nixie\"", page);
		Assert.False(Core.Settings.SettingKeys.InstallUpdatesOnClose.Default.Value);
		// the status line is a live region and Narrator hears each step
		Assert.Contains("x:Name=\"UpdateStatusTitle\"", page);
		Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", page);
		var code = Source("FluentFin", "Controls", "UpdateSettingsPanel.xaml.cs");
		Assert.Contains("await Updates.Center.CheckNowAsync();", code);
		Assert.Contains("CheckNowButton.IsEnabled = false;", code);
		Assert.Contains("RaiseNotificationEvent", code);
		Assert.Contains("<controls:UpdateSettingsPanel x:Name=\"UpdatesGroup\" />", Source("FluentFin", "Views", "SettingsPage.xaml"));
	}

	// Nixie 1.5: the notice names each step, one row, one Primary; it never installs by itself
	[Fact]
	public void TheNotice_IsOneRow_NamesEachStep_AndNeverInstallsByItself()
	{
		var notice = Source("FluentFin", "Controls", "UpdateNotice.xaml");
		// Nixie 1.13 (clear): "Dismiss" says what it does ("Skip this version"), beside "Remind me tomorrow" and a ready update's
		// "Install when I close"; each button's words and tooltip come from UpdateView (Offer)
		Assert.Contains("Content=\"Skip this version\"", notice);
		Assert.Contains("Content=\"Remind me tomorrow\"", notice);
		Assert.Contains("Content=\"Install when I close\"", notice);
		Assert.Contains("Content=\"Cancel\"", notice);
		Assert.Contains("AutomationProperties.Name=\"Download progress\"", notice);
		Assert.DoesNotContain("<InfoBar", notice);
		// title, detail (trims), progress, then the buttons: Primary, link, Cancel, Dismiss
		Assert.True(notice.IndexOf("x:Name=\"UpdateTitle\"", StringComparison.Ordinal) < notice.IndexOf("x:Name=\"UpdateDetail\"", StringComparison.Ordinal)
			&& notice.IndexOf("x:Name=\"UpdateDetail\"", StringComparison.Ordinal) < notice.IndexOf("x:Name=\"UpdateProgress\"", StringComparison.Ordinal)
			&& notice.IndexOf("x:Name=\"UpdateProgress\"", StringComparison.Ordinal) < notice.IndexOf("x:Name=\"UpdatePrimaryButton\"", StringComparison.Ordinal)
			&& notice.IndexOf("x:Name=\"UpdatePrimaryButton\"", StringComparison.Ordinal) < notice.IndexOf("x:Name=\"UpdateLinkButton\"", StringComparison.Ordinal)
			&& notice.IndexOf("x:Name=\"UpdateLinkButton\"", StringComparison.Ordinal) < notice.IndexOf("x:Name=\"UpdateDismissButton\"", StringComparison.Ordinal));
		Assert.Contains("TextTrimming=\"CharacterEllipsis\"", notice);
		var code = Source("FluentFin", "Controls", "UpdateNotice.xaml.cs");
		Assert.Contains("UpdateView.ForNotice(status, _updates.InstallsOnClose(status.Release?.Version))", code);
		Assert.Contains("Offer(UpdateRemindButton, view, UpdateAction.RemindTomorrow);", code);
		Assert.Contains("Offer(UpdateInstallOnCloseButton, view, UpdateAction.InstallOnClose);", code);
		Assert.Contains("RaiseNotificationEvent", code);
		// installs only from a click: RestartToUpdate from UpdateActions (the buttons), or as Nixie closes with the setting on
		var service = Source("FluentFin", "Services", "UpdateNoticeService.cs");
		var loop = service[service.IndexOf("private async Task RunAsync", StringComparison.Ordinal)..service.IndexOf("public async Task StopAsync", StringComparison.Ordinal)];
		Assert.DoesNotContain("Hand(", loop);
		Assert.DoesNotContain("RestartToUpdate(", loop);
		var stop = service[service.IndexOf("public async Task StopAsync", StringComparison.Ordinal)..];
		// 1.21.1 (U1): the center's own answer (Ready and not dismissed; never a failed install: UpdaterTests drive it)
		Assert.Contains("InstallsOnClose(Center.Status.Release?.Version) && Center.ReadyToInstallOnClose)", stop);
		var aftermath = service[service.IndexOf("private void ReadAftermath()", StringComparison.Ordinal)..];
		aftermath = aftermath[..aftermath.IndexOf("public ResumePlace? Resume", StringComparison.Ordinal)];
		// 1.21.1 (U1): read at every start, before anything returns: nothing pending still restores what is remembered
		Assert.True(aftermath.IndexOf("Center.ReadAftermath(UpdateHandoff.InstallRunning())", StringComparison.Ordinal) is >= 0 and var read
			&& read < aftermath.IndexOf("return;", StringComparison.Ordinal));
		Assert.DoesNotContain("UpdateHandoff.ReadPending(", aftermath);
		// Nixie 1.13 (clear): Settings' switch, or this update's "Install when I close", and only on a copy that installs its own updates
		Assert.Contains("public bool InstallsOnClose(string? version) => Settings.InstallOnClose || (CanSelfUpdate && Coordinator.InstallsOnClose(version));", service);
		Assert.Contains("Hand(reopen: false, quiet: true", stop);
		var actions = Source("FluentFin", "Services", "UpdateActions.cs");
		Assert.Contains("updates.RestartToUpdate(CurrentPlace());", actions);
		// a test run asks the fake server, never GitHub, and turns the check off unless it asks for it
		Assert.Contains("UpdateSource.ApiFor(", service);
		var prepare = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "..", "tools", "ui-harness", "offscreen", "prepare.ps1"));
		Assert.Contains("-NotePropertyName CheckForUpdates -NotePropertyValue $false", prepare);
	}

	/// <summary>Nixie 1.5: the release notes' links open in the browser only on a click, and only http(s) ones.</summary>
	[Fact]
	public void WhatsNew_OpensLinksOnlyOnAClick_AndOnlyWebOnes()
	{
		var actions = Source("FluentFin", "Services", "UpdateActions.cs");
		Assert.Contains("link.Click += (_, _) => OpenLink(url);", actions);
		Assert.Contains("if (ReleaseNotes.SafeLink(url) is { } safe)", actions);
		Assert.DoesNotContain("NavigateUri", actions);
	}

	/// <summary>
	/// Nixie 1.6.1 (bug hunt BH-160-m3): the release notes start with the keyboard on Close in every theme, the session's first
	/// dialog too. The turn to Close was timed (the dialog's first 800 ms), and a session's first dialog focused its first link
	/// later than that in Classic and Drive-in. Now every move no pointer made goes to Close until the user presses a key.
	/// </summary>
	[Fact]
	public void TheNotes_StartOnClose_ByWhatTheUserDid_NotByTheTime()
	{
		var none = Microsoft.UI.Xaml.Input.FocusInputDeviceKind.None;
		var keyboard = Microsoft.UI.Xaml.Input.FocusInputDeviceKind.Keyboard;
		// the dialog's own first focus, however late (it says None, or Keyboard after Enter opened it)
		Assert.True(FluentFin.Services.UpdateActions.TurnsToClose(userPressedAKey: false, none));
		Assert.True(FluentFin.Services.UpdateActions.TurnsToClose(userPressedAKey: false, keyboard));
		// a click goes where it was made, and after a key (Tab) the keyboard goes where it is sent
		foreach (var pointer in new[] { Microsoft.UI.Xaml.Input.FocusInputDeviceKind.Mouse, Microsoft.UI.Xaml.Input.FocusInputDeviceKind.Touch, Microsoft.UI.Xaml.Input.FocusInputDeviceKind.Pen })
		{
			Assert.False(FluentFin.Services.UpdateActions.TurnsToClose(userPressedAKey: false, pointer));
		}

		Assert.False(FluentFin.Services.UpdateActions.TurnsToClose(userPressedAKey: true, keyboard));
		Assert.False(FluentFin.Services.UpdateActions.TurnsToClose(userPressedAKey: true, none));

		var actions = Source("FluentFin", "Services", "UpdateActions.cs").Replace("\r\n", "\n");
		var notes = actions[actions.IndexOf("public static async Task ShowNotesAsync(", StringComparison.Ordinal)..];
		notes = notes[..notes.IndexOf("await dialog.ShowAsync();", StringComparison.Ordinal)];
		Assert.DoesNotContain("Stopwatch", notes);
		Assert.DoesNotContain("ElapsedMilliseconds", notes);
		// the links are no tab stops until a key is pressed (the dialog's own first focus has nothing in the notes to land on), and
		// the first key frees them before its own move
		Assert.Contains("HoldLinks(links, page, held: true);", notes);
		var key = notes[notes.IndexOf("dialog.PreviewKeyDown += (_, args) =>", StringComparison.Ordinal)..];
		key = key[..key.IndexOf("dialog.GettingFocus", StringComparison.Ordinal)];
		Assert.Contains("if (!keyed && !args.KeyStatus.WasKeyDown)", key);
		Assert.Contains("HoldLinks(links, page, held: false);", key);
		Assert.True(notes.IndexOf("HoldLinks(links, page, held: true);", StringComparison.Ordinal) < notes.IndexOf("dialog.PreviewKeyDown", StringComparison.Ordinal));
		var hold = actions[actions.IndexOf("private static void HoldLinks(", StringComparison.Ordinal)..];
		Assert.Contains("link.IsTabStop = !held;", hold);
		Assert.Contains("page.IsTabStop = !held;", hold);
		Assert.Contains("if (TurnsToClose(keyed, args.InputDevice) && FindNamed<Button>(dialog, \"CloseButton\") is { } close", notes);
		Assert.Contains("if (!keyed && FindNamed<Button>(dialog, \"CloseButton\") is { } close && close.FocusState == FocusState.Unfocused)", notes);
	}

	/// <summary>
	/// Nixie 1.12.5: "Restart to update" closes through the window's own clean close, the one the close button runs (the stop
	/// report, the backend, IsClosing for the teardown). It called Window.Close(), which never raises AppWindow.Closing: a film
	/// playing lost its Stopped report and the app crashed on its way out (0xC000027B). The gate's update-restart-playing check
	/// runs it against the fake server; this keeps the two closes one.
	/// </summary>
	[Fact]
	public void RestartToUpdate_ClosesThroughTheWindowsOwnCleanClose()
	{
		static string Body(string code, string head)
		{
			var at = code.IndexOf(head, StringComparison.Ordinal);
			Assert.True(at >= 0, head);
			var body = code[at..];
			return body[..body.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		}

		var service = Source("FluentFin", "Services", "UpdateNoticeService.cs").Replace("\r\n", "\n");
		var restart = Body(service, "private static void CloseForUpdate(");
		Assert.Contains("App.CloseCleanly();", restart);
		Assert.DoesNotContain(".Close()", restart);

		var app = Source("FluentFin", "App.xaml.cs").Replace("\r\n", "\n");
		// the close button (AppWindow.Closing) and Restart to update both start the one close, once (the 1.12.5 merge: 1.12.3's
		// AppCloseOnce, which Restart Manager's ask shares); Restart to update keeps the window's place first, as the close button does
		Assert.Contains("_close.Start(() => CloseAsync(sender))", Body(app, "private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)"));
		var asked = Body(app, "public static void CloseCleanly()");
		Assert.Contains("if (Current is App app && !app._close.IsClosing)", asked);
		Assert.Contains("Services.WindowPlacementKeeper.SaveNow();", asked);
		Assert.Contains("app.CloseForApp();", asked);
		// 1.14.5 (the 1.12.5 close-merge review's Minor): the place is kept before the close starts, not after
		Assert.True(asked.IndexOf("Services.WindowPlacementKeeper.SaveNow();", StringComparison.Ordinal) < asked.IndexOf("app.CloseForApp();", StringComparison.Ordinal),
			"CloseCleanly keeps the window's place before it starts the close");
		Assert.Contains("_close.Start(() => CloseAsync(MainWindow.AppWindow))", Body(app, "private async void CloseForApp()"));
		var clean = Body(app, "private async Task CloseAsync(AppWindow sender)");
		Assert.Contains("IsClosing = true;", clean);
		// the stop report and the backend (its log line, which the gate check reads; the call itself is not named here, see
		// DeviceSlotCollectionTests)
		Assert.Contains("[close] the reports and the backend: done", clean);
		Assert.Contains("MainWindow.Close();", clean);
	}

	/// <summary>
	/// 1.7.5 (the gate's lifecycle run) and 1.8 (its review): a start ends for an install under way only when it is this copy's
	/// (UpdateHandoff.StartEndsForInstall, whose rule FluentFin.Core.Tests' LauncherUpdateHelperTests check): this program
	/// folder's helper, or, from an older helper, the MSI-installed copy (IsMsiInstall, not CanSelfUpdate, which a harness run
	/// pretending to be installed also has) or this data folder's handoff. Before any window, and before the aftermath is read.
	/// </summary>
	[Fact]
	public void AStartEndsOnlyForAnInstallOfThisCopy()
	{
		var service = Source("FluentFin", "Services", "UpdateNoticeService.cs").Replace("\r\n", "\n");
		var start = service[service.IndexOf("public Task StartAsync(CancellationToken cancellationToken)", StringComparison.Ordinal)..];
		start = start[..start.IndexOf("ReadAftermath();", StringComparison.Ordinal)];
		Assert.Contains("if (UpdateHandoff.StartEndsForInstall(_updates, AppContext.BaseDirectory, IsMsiInstall(), out var anotherCopys))", start);
		Assert.DoesNotContain("InstallRunning()", start);
		Assert.DoesNotContain("CanSelfUpdate", start);
		Assert.True(start.IndexOf("StartEndsForInstall(", StringComparison.Ordinal) < start.IndexOf("Environment.Exit(0);", StringComparison.Ordinal));
		Assert.Contains("else if (anotherCopys)", start);
	}
}
