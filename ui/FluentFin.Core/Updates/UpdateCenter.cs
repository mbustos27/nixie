namespace FluentFin.Core.Updates;

/// <summary>Nixie 1.5: where an update is, step by step (the notice and Settings show the same one).</summary>
public enum UpdatePhase
{
	/// <summary>Nothing found this run (the last check's time, if any, is in <see cref="UpdateStatus.CheckedAt"/>).</summary>
	Idle,

	/// <summary>Check now is asking GitHub.</summary>
	Checking,

	/// <summary>This is the latest version.</summary>
	UpToDate,

	/// <summary>Check now could not ask (offline, GitHub refused, rate-limited).</summary>
	CheckFailed,

	/// <summary>A newer version: not downloading (a portable copy, a release without an installer, a metered connection, or cancelled).</summary>
	Available,

	/// <summary>The installer is downloading (<see cref="UpdateStatus.Progress"/>).</summary>
	Downloading,

	/// <summary>The whole file is checked against its .sha256.</summary>
	Verifying,

	/// <summary>Checked and ready: "Restart to update".</summary>
	Ready,

	/// <summary>Handed to the installer: Nixie is closing.</summary>
	Installing,

	/// <summary>The download failed (<see cref="UpdateStatus.Error"/>).</summary>
	DownloadFailed,

	/// <summary>The install handed over before this start did not happen (<see cref="UpdateStatus.Error"/>).</summary>
	InstallFailed,

	/// <summary>
	/// Review m8: the installer finished with "restart required" (files were in use): Windows completes it at its restart, and
	/// the same install is not offered again meanwhile.
	/// </summary>
	RestartPending,
}

/// <param name="CanSelfUpdate">This copy was installed by the MSI: it downloads and installs; a portable copy shows the release page.</param>
/// <param name="JustUpdated">This start is the version an install brought: "Updated to 1.x · What's new" (its notes).</param>
public sealed record UpdateStatus(UpdatePhase Phase, ReleaseInfo? Release = null, DownloadProgress? Progress = null, string? Error = null,
	DateTimeOffset? CheckedAt = null, DateTimeOffset? RetryAfter = null, bool CanSelfUpdate = false, PendingInstall? JustUpdated = null);

/// <summary>
/// Nixie 1.5: the updater's one state for the app (the owner, 2026-11-20: "download progress time and other things otherwise now
/// you just click check update and wait"). It follows the <see cref="UpdateCoordinator"/>'s checks and, on an installed copy,
/// downloads a newer release as soon as one is found (not on a metered connection, nor after the user cancelled it this run),
/// with its progress, then checks it, and says Ready; a portable copy says Available with the release page. Each step is a
/// <see cref="Status"/>, raised through <see cref="Changed"/> (on any thread). Installing is the app's (<see cref="BeginInstall"/>).
/// </summary>
public sealed class UpdateCenter
{
	private readonly UpdateCoordinator _coordinator;
	private readonly UpdateDownloader _downloader;
	private readonly string _currentVersion;
	private readonly Func<bool> _metered;
	private readonly Func<DateTimeOffset> _clock;
	private readonly object _lock = new();
	private UpdateStatus _status;
	private CancellationTokenSource? _download;
	private Task? _downloadTask;
	private string? _cancelledVersion;

	/// <summary>Review m5: Restart to update found its installer gone: install once the new download is ready.</summary>
	private volatile bool _installWhenReady;

	/// <summary>Review m5: the download Restart to update had to make again is ready: the install can go on.</summary>
	public event Action? ReadyToInstall;

	/// <summary>Review m5: Restart to update waits for its installer's download.</summary>
	public bool WaitingToInstall => _installWhenReady;

	public UpdateCenter(UpdateCoordinator coordinator, UpdateDownloader downloader, string currentVersion, bool canSelfUpdate, Func<bool>? metered = null,
		Func<DateTimeOffset>? clock = null, UpdateState? stored = null)
	{
		_coordinator = coordinator;
		_downloader = downloader;
		InHand = downloader.Downloaded;
		_currentVersion = currentVersion;
		_metered = metered ?? (() => false);
		_clock = clock ?? (() => DateTimeOffset.UtcNow);
		CanSelfUpdate = canSelfUpdate;
		var known = stored?.Release is { } r && UpdateVersion.IsNewer(r.Version, currentVersion) ? r.Validated() : null;
		_status = new UpdateStatus(known is null ? UpdatePhase.Idle : UpdatePhase.Available, known, CheckedAt: stored?.LastCheck, CanSelfUpdate: canSelfUpdate);
		coordinator.Checked += OnChecked;
	}

	public bool CanSelfUpdate { get; }

	public UpdateCoordinator Coordinator => _coordinator;

	public UpdateDownloader Downloader => _downloader;

	public UpdateStatus Status
	{
		get
		{
			lock (_lock)
			{
				return _status;
			}
		}
	}

	/// <summary>A new <see cref="Status"/> (from any thread).</summary>
	public event Action<UpdateStatus>? Changed;

	private void Set(Func<UpdateStatus, UpdateStatus> change)
	{
		UpdateStatus next;
		lock (_lock)
		{
			next = change(_status);
			if (next == _status)
			{
				return;
			}

			_status = next;
		}

		Changed?.Invoke(next);
	}

	/// <summary>Whether this release can be downloaded and installed here.</summary>
	private bool Installable(ReleaseInfo release) => CanSelfUpdate && release.HasInstaller;

	/// <summary>
	/// At the start: what the install handed over before it became (Updated: the notes; Failed: why, with the installer kept for
	/// Retry), and an installer downloaded in an earlier run is Ready again without downloading it.
	/// </summary>
	public void Restore(UpdateAftermath aftermath)
	{
		if (aftermath.Kind == AftermathKind.Updated)
		{
			Set(s => s with { JustUpdated = aftermath.Pending });
		}

		var release = Status.Release;
		if (release is null || !Installable(release))
		{
			return;
		}

		// review M1: a failed install is remembered beside its installer, so no later start offers it as ready (and Install
		// when I close Nixie never runs it again quietly) until the user retries or a newer version comes
		if (aftermath.Kind == AftermathKind.Failed && aftermath.Pending?.Version == release.Version)
		{
			WriteMark(release, MarkFailed, aftermath.Reason);
		}

		// review m8: "restart required" is remembered too: not offered again until Windows restarts (which finishes it)
		if (aftermath.Kind == AftermathKind.RestartNeeded && aftermath.Pending?.Version == release.Version)
		{
			WriteMark(release, MarkRestart, aftermath.Reason);
		}

		// 1.21.1 (U1's review): the installer in hand is checked off the start path. Checking it hashes the whole file (about
		// 190 MB), and since U1 this runs at every start with an update waiting, not only after an install. Until the check ends
		// the update stays Available: nothing can install it (Restart to update and Install when I close both need Ready)
		lock (_lock)
		{
			var shown = _status.Phase;
			_restored = Task.Run(() => RestoreInHand(release, shown));
		}
	}

	private Task _restored = Task.CompletedTask;

	/// <summary>
	/// The check of the installer in hand that the last <see cref="Restore"/> began (done when none is under way). The start
	/// never waits for it.
	/// </summary>
	public Task Restored
	{
		get
		{
			lock (_lock)
			{
				return _restored;
			}
		}
	}

	/// <summary>The checked installer on disk for a release (<see cref="UpdateDownloader.Downloaded"/>: it hashes the whole file).</summary>
	internal Func<ReleaseInfo, string?> InHand { get; set; }

	// the step the installer in hand and what is remembered beside it make, shown only while the step shown at the start is
	// still the one on screen (a check, a download or the person's click meanwhile read the same facts themselves)
	private void RestoreInHand(ReleaseInfo release, UpdatePhase shown)
	{
		try
		{
			var step = Remembered(release);
			if (step is null && InHand(release) is not null && !_coordinator.IsDismissed(release.Version))
			{
				// review m2: a dismissed version is not Ready by itself (Install when I close Nixie would install it): Available,
				// and the user's Download makes it Ready at once
				step = (UpdatePhase.Ready, null);
			}

			if (step is { } found)
			{
				Set(s => s.Release?.Version == release.Version && s.Phase == shown ? s with { Phase = found.Phase, Progress = null, Error = found.Error } : s);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// (unreadable just now: the next check reads it again)
		}
	}

	/// <summary>
	/// 1.21.1 (U1): what is remembered beside the release's installer, as the step to show in place of Ready: "restart required"
	/// until Windows restarts (after a restart that left the old version running: "didn't install"), a failed install with its
	/// installer kept for Retry, files the release itself refused. Null when nothing is remembered. Read at the start
	/// (<see cref="Restore"/>) and by every check (<see cref="OnChecked"/>): the check used to say Ready for any installer on
	/// disk before it read a mark, so a failed install was installed again at every close.
	/// </summary>
	private (UpdatePhase Phase, string? Error)? Remembered(ReleaseInfo release)
	{
		var mark = ReadMark(release);
		if (mark is { Kind: MarkRestart } restart)
		{
			// Windows restarted since, and this is still the old version: the install did not finish after all
			if (restart.At is { } at && BootTime() > at)
			{
				WriteMark(release, MarkFailed, "Windows restarted, but the install didn't finish");
				mark = ReadMark(release);
			}
			else
			{
				return (UpdatePhase.RestartPending, restart.Reason);
			}
		}

		if (mark is { Kind: MarkFailed } failed && InHand(release) is not null)
		{
			return (UpdatePhase.InstallFailed, failed.Reason);
		}

		return mark is { Kind: MarkRefused } refused ? (UpdatePhase.DownloadFailed, refused.Reason) : null;
	}

	/// <summary>
	/// 1.21.1 (U1): the start's reading of the install handed over before it, whole and in one place (it was the app's, and the
	/// app skipped <see cref="Restore"/> when nothing was pending, so a failed install was remembered for one start only): reads
	/// the pending install and the helper's result from the updates folder, restores (always: with nothing pending too, so the
	/// marks and an installer from an earlier run are read at every start), then clears the handoff's files unless a helper is
	/// still at work, and the installer once it did its work. Returns what it read, with the pending install and the
	/// installer's exit code for the app's log.
	/// </summary>
	/// <param name="installRunning">A helper is still waiting or installing (<see cref="UpdateHandoff.InstallRunning"/>).</param>
	public UpdateAftermath ReadAftermath(bool installRunning)
	{
		var folder = _downloader.Folder;
		var pending = UpdateHandoff.ReadPending(folder);
		var exit = pending is null ? null : UpdateHandoff.ReadResult(folder);
		var aftermath = UpdateAftermath.Read(pending, exit, _currentVersion, _clock(), installRunning);
		Restore(aftermath);
		if (pending is null)
		{
			return aftermath;
		}

		if (aftermath.Kind != AftermathKind.Installing)
		{
			foreach (var file in new[] { UpdateHandoff.PendingFile, UpdateHandoff.ResultFile, UpdateHandoff.ReopenRequestFile })
			{
				TryDelete(Path.Combine(folder, file));
			}
		}

		if (aftermath.Kind == AftermathKind.Updated)
		{
			try
			{
				// the installer did its work: it is not kept
				foreach (var file in Directory.EnumerateFiles(folder, $"{AppIdentity.Name}-{pending.Version}-win-x64.msi*"))
				{
					TryDelete(file);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
		}

		return aftermath with { Pending = pending, ExitCode = exit };
	}

	private static void TryDelete(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	/// <summary>
	/// 1.21.1 (U1): whether closing Nixie may hand this update to the installer (when the person asked for that): a checked
	/// installer that is Ready and not dismissed. Never a failed install, nor one Windows finishes at its restart.
	/// </summary>
	public bool ReadyToInstallOnClose =>
		Status is { Phase: UpdatePhase.Ready, Release: { } release } && Installable(release) && !_coordinator.IsDismissed(release.Version);

	/// <summary>
	/// Review m2: "Dismiss": the version is neither downloaded nor installed by itself any more (a download on its way stops,
	/// a ready one goes back to Available) until a newer one appears or the user asks (Download, Restart to update in
	/// Settings).
	/// </summary>
	public void Dismissed()
	{
		if (Status.Release is not { } release)
		{
			return;
		}

		_cancelledVersion = release.Version;
		CancelDownload();
		Set(s => s.Release?.Version == release.Version && s.Phase is UpdatePhase.Ready ? s with { Phase = UpdatePhase.Available } : s);
	}

	// ---------- what is remembered about the release in hand, beside its installer (<msi>.state): kind, then the reason

	internal const string MarkFailed = "install-failed";

	/// <summary>Review m4: the release's files refused it (checksum, digest, host): not fetched again by itself.</summary>
	internal const string MarkRefused = "download-refused";

	/// <summary>Review m8: installed with "restart required": Windows finishes it at its restart; not offered again meanwhile.</summary>
	internal const string MarkRestart = "restart-required";

	/// <summary>Review m8: when Windows last started (a restart since the install said "restart required" finished it, or not).</summary>
	internal Func<DateTimeOffset> BootTime { get; set; } = () => DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

	private string MarkFile(ReleaseInfo release) => _downloader.TargetFor(release) + ".state";

	private (string Kind, string? Reason, DateTimeOffset? At)? ReadMark(ReleaseInfo release)
	{
		try
		{
			var path = MarkFile(release);
			if (!File.Exists(path))
			{
				return null;
			}

			var lines = File.ReadAllLines(path);
			DateTimeOffset? at = lines.Length > 2 && DateTimeOffset.TryParse(lines[2], System.Globalization.CultureInfo.InvariantCulture,
				System.Globalization.DateTimeStyles.RoundtripKind, out var when) ? when : null;
			return lines.Length == 0 ? null : (lines[0].Trim(), lines.Length > 1 ? lines[1] : null, at);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private void WriteMark(ReleaseInfo release, string kind, string? reason)
	{
		try
		{
			Directory.CreateDirectory(_downloader.Folder);
			File.WriteAllLines(MarkFile(release), [kind, reason ?? "", _clock().ToString("O", System.Globalization.CultureInfo.InvariantCulture)]);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private void ClearMark(ReleaseInfo release)
	{
		try
		{
			File.Delete(MarkFile(release));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	/// <summary>"What's new" was seen (or dismissed): the notice no longer says "Updated to".</summary>
	public void ForgetJustUpdated() => Set(s => s with { JustUpdated = null });

	/// <summary>
	/// Settings' "Check now": says it's checking, then what it found; a newer release on an installed copy starts downloading
	/// at once (as a found update does).
	/// </summary>
	public async Task<UpdateCheckResult> CheckNowAsync(CancellationToken cancellation = default)
	{
		var before = Status;
		// a download on its way, or one in hand (ready, or failed with Retry): the check goes out, but that step stays on
		// screen (a failed check never hides a Restart to update)
		var busy = before.Phase is UpdatePhase.Downloading or UpdatePhase.Verifying or UpdatePhase.Installing
			or UpdatePhase.Ready or UpdatePhase.DownloadFailed or UpdatePhase.InstallFailed or UpdatePhase.RestartPending;
		// review m3: a known update stays on screen through a check, with its buttons; a failure is said beside it
		var known = before.Phase == UpdatePhase.Available && before.Release is not null;
		busy |= known;
		if (!busy)
		{
			Set(s => s with { Phase = UpdatePhase.Checking, Error = null, RetryAfter = null });
		}

		UpdateCheckResult result;
		try
		{
			result = await _coordinator.CheckNowAsync(cancellation).ConfigureAwait(false);
		}
		catch (Exception) when (!cancellation.IsCancellationRequested)
		{
			result = new UpdateCheckResult(UpdateCheckStatus.Failed, Reason: "the check did not finish");
		}

		// Available and UpToDate were taken in by OnChecked (the coordinator raised Checked), unless the answer was reused
		switch (result.Status)
		{
			case UpdateCheckStatus.Available or UpdateCheckStatus.UpToDate:
				OnChecked(result);
				break;
			case UpdateCheckStatus.RateLimited or UpdateCheckStatus.Failed when known:
				Set(s => s.Phase == UpdatePhase.Available && s.Release?.Version == before.Release!.Version
					? s with { Error = UpdateCheckMessage.For(result, _currentVersion).Text, RetryAfter = result.RetryAfter }
					: s);
				break;
			case UpdateCheckStatus.RateLimited or UpdateCheckStatus.Failed when !busy:
				Set(s => s with
				{
					Phase = s.Phase == UpdatePhase.Checking ? UpdatePhase.CheckFailed : s.Phase,
					Error = UpdateCheckMessage.For(result, _currentVersion).Text,
					RetryAfter = result.RetryAfter,
				});
				break;
		}

		return result;
	}

	/// <summary>What a check found (a timer's, a return's or Check now's). Failures stay silent here: Check now says them.</summary>
	private void OnChecked(UpdateCheckResult result)
	{
		var now = _clock();
		if (result.Status == UpdateCheckStatus.UpToDate)
		{
			Set(s => s.Phase is UpdatePhase.Downloading or UpdatePhase.Verifying or UpdatePhase.Installing or UpdatePhase.RestartPending
				? s with { CheckedAt = now }
				: s with { Phase = UpdatePhase.UpToDate, Release = null, Progress = null, Error = null, CheckedAt = now, RetryAfter = null });
			return;
		}

		// a failure: silent here (a timer's stays silent; Check now, which may share the same request, says why itself)
		if (result.Status != UpdateCheckStatus.Available || result.Release?.Validated() is not { } release)
		{
			return;
		}

		var current = Status;
		var same = current.Release?.Version == release.Version;
		// the steps a re-check of the same version leaves alone (review M1: a failed install stays failed, with Retry)
		if (same && current.Phase is UpdatePhase.Downloading or UpdatePhase.Verifying or UpdatePhase.Ready or UpdatePhase.Installing
			or UpdatePhase.InstallFailed or UpdatePhase.RestartPending)
		{
			Set(s => s with { CheckedAt = now });
			return;
		}

		if (!same)
		{
			CancelDownload();
		}

		// 1.21.1 (U1): what is remembered beside its installer comes before Ready: a failed install stays "didn't install" (with
		// Retry), "restart required" stays so until Windows restarts, and (review m4) a release its own files refused is said
		// again, not fetched again. Ready came first, for any installer on disk, so Install when I close ran a failed install
		// again at every close
		if (Installable(release) && Remembered(release) is { } kept)
		{
			Set(s => s with { Phase = kept.Phase, Release = release, Progress = null, Error = kept.Error, CheckedAt = now, RetryAfter = null });
			return;
		}

		var dismissed = _coordinator.IsDismissed(release.Version);   // review m2: not downloaded, nor Ready, by itself
		if (Installable(release) && !dismissed && InHand(release) is not null)
		{
			Set(s => s with { Phase = UpdatePhase.Ready, Release = release, Progress = null, Error = null, CheckedAt = now, RetryAfter = null });
			return;
		}

		Set(s => s with { Phase = UpdatePhase.Available, Release = release, Progress = null, Error = null, CheckedAt = now, RetryAfter = null });
		// (1.21.1, U1: a failed install whose installer went is not fetched again by itself either: the person's Download does)
		if (Installable(release) && !dismissed && _cancelledVersion != release.Version && !_metered() && ReadMark(release) is not { Kind: MarkFailed })
		{
			StartDownload();
		}
	}

	/// <summary>Whether a found update downloads by itself now: an installed copy, an installer, not cancelled, not metered.</summary>
	public bool DownloadsByItself(ReleaseInfo release) => Installable(release) && !_coordinator.IsDismissed(release.Version) && _cancelledVersion != release.Version && !_metered();

	/// <summary>"Download" or "Retry": downloads the release found (an installed copy only); the same download is never started twice.</summary>
	public Task StartDownload()
	{
		lock (_lock)
		{
			if (_downloadTask is { IsCompleted: false } running)
			{
				if (_download is not { IsCancellationRequested: true })
				{
					return running;
				}

				// U2: the download under way was cancelled (a newer release was found, or Cancel then Download at once) and is
				// still ending. The one asked for starts when it has ended; it was dropped here, and the page said "available"
				// until the next check, hours later
				_wanted = true;
				return _queued ??= running.ContinueWith(
					_ =>
					{
						bool wanted;
						lock (_lock)
						{
							_queued = null;
							(wanted, _wanted) = (_wanted, false);
						}

						return wanted ? StartDownload() : Task.CompletedTask;
					},
					CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
			}

			if (_status.Release is not { } release || !Installable(release))
			{
				return Task.CompletedTask;
			}

			_cancelledVersion = null;
			ClearMark(release);   // Download or Retry: the user asks again (a refused release is fetched once more)
			_download?.Dispose();
			_download = new CancellationTokenSource();
			var token = _download.Token;
			_status = _status with { Phase = UpdatePhase.Downloading, Progress = new DownloadProgress(0, release.MsiSize, null, null), Error = null };
			var started = _status;
			_downloadTask = Task.Run(async () =>
			{
				Changed?.Invoke(started);
				await DownloadAsync(release, token).ConfigureAwait(false);
			});
			return _downloadTask;
		}
	}

	private async Task DownloadAsync(ReleaseInfo release, CancellationToken token)
	{
		var progress = new Progress(p => Set(s => s.Phase == UpdatePhase.Downloading && s.Release?.Version == release.Version ? s with { Progress = p } : s));
		try
		{
			await _downloader.DownloadAsync(release, progress, () => Set(s => s.Release?.Version == release.Version ? s with { Phase = UpdatePhase.Verifying } : s), token)
				.ConfigureAwait(false);
			Set(s => s.Release?.Version == release.Version ? s with { Phase = UpdatePhase.Ready, Progress = null, Error = null } : s);
			if (_installWhenReady && Status is { Phase: UpdatePhase.Ready } ready && ready.Release?.Version == release.Version)
			{
				_installWhenReady = false;
				ReadyToInstall?.Invoke();
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			_installWhenReady = false;
			Set(s => s.Release?.Version == release.Version && s.Phase is UpdatePhase.Downloading or UpdatePhase.Verifying
				? s with { Phase = UpdatePhase.Available, Progress = null } : s);
		}
		catch (UpdateException ex)
		{
			_installWhenReady = false;
			// review m4: a release its own files refuse is not fetched again by itself (every check fetched it twice more)
			if (ex.Integrity)
			{
				WriteMark(release, MarkRefused, ex.Message);
			}

			Set(s => s.Release?.Version == release.Version ? s with { Phase = UpdatePhase.DownloadFailed, Progress = null, Error = ex.Message } : s);
		}
		catch (Exception)
		{
			_installWhenReady = false;
			Set(s => s.Release?.Version == release.Version ? s with { Phase = UpdatePhase.DownloadFailed, Progress = null, Error = "The download stopped." } : s);
		}
	}

	/// <summary>"Cancel": the download stops (its part stays, so a later Download resumes it) and does not start again by itself this run.</summary>
	public void Cancel()
	{
		if (Status.Release is { } release)
		{
			_cancelledVersion = release.Version;
		}

		CancelDownload();
	}

	private void CancelDownload()
	{
		lock (_lock)
		{
			_wanted = false; // (U2: a Download waiting for the cancelled one to end is cancelled too)
			_download?.Cancel();
		}
	}

	private Task? _queued;
	private bool _wanted;

	/// <summary>
	/// "Restart to update": the checked installer, checked once more, and the phase Installing; null (and the phase as it was)
	/// when there is none ready.
	/// </summary>
	public string? BeginInstall()
	{
		if (Status is not { Phase: UpdatePhase.Ready or UpdatePhase.InstallFailed, Release: { } release } || !Installable(release))
		{
			return null;
		}

		var msi = _downloader.Downloaded(release);
		if (msi is null)
		{
			// review m5: the installer went (a cleanup, an antivirus): it is downloaded again, shown as any download, and
			// ReadyToInstall says when the install can go on
			_installWhenReady = true;
			Set(s => s with { Phase = UpdatePhase.Available });
			StartDownload();
			return null;
		}

		ClearMark(release);   // the user retries a failed install: it is no longer remembered as failed
		Set(s => s with { Phase = UpdatePhase.Installing, Error = null });
		return msi;
	}

	/// <summary>
	/// <see cref="UpdateHandoff.InstallSwitch"/>: an installer given on the command line (checked by
	/// <see cref="UpdateHandoff.LocalInstaller"/>) is copied into the updates folder with its checksum and is Ready, as a
	/// download would be. False when this copy cannot install (portable) or the copy fails.
	/// </summary>
	public bool UseLocalInstaller(ReleaseInfo release, string msiPath)
	{
		if (!Installable(release) || release.MsiName is not { } name || release.MsiDigest is not { } hash)
		{
			return false;
		}

		try
		{
			Directory.CreateDirectory(_downloader.Folder);
			var target = _downloader.TargetFor(release);
			if (!string.Equals(Path.GetFullPath(msiPath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
			{
				File.Copy(msiPath, target, overwrite: true);
			}

			File.WriteAllText(target + UpdateDownloader.HashSuffix, $"{hash} *{name}\n");
			if (_downloader.Downloaded(release) is null)
			{
				return false;
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}

		Set(s => s with { Phase = UpdatePhase.Ready, Release = release, Progress = null, Error = null });
		return true;
	}

	/// <summary>The install could not be handed over (the helper did not start): back to Ready, with why.</summary>
	public void InstallNotStarted(string reason) => Set(s => s with { Phase = UpdatePhase.InstallFailed, Error = reason });

	/// <summary>
	/// The updates folder holds only what the release in hand needs (its installer, part and checksum) and the handoff's own
	/// files: installers of other versions go.
	/// </summary>
	public void Tidy()
	{
		try
		{
			var keep = Status.Release is { MsiName: { } name } ? name : null;
			foreach (var file in Directory.EnumerateFiles(_downloader.Folder))
			{
				var fileName = Path.GetFileName(file);
				var ours = fileName is UpdateHandoff.PendingFile or UpdateHandoff.ResultFile or UpdateHandoff.LogFile or UpdateHandoff.PreviousLogFile or UpdateHandoff.HelperName or UpdateHandoff.ReopenRequestFile;
				var current = keep is not null && fileName.StartsWith(keep, StringComparison.OrdinalIgnoreCase);
				if (!ours && !current && (fileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(UpdateDownloader.PartSuffix, StringComparison.OrdinalIgnoreCase)
					|| fileName.EndsWith(UpdateDownloader.HashSuffix, StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".msi.state", StringComparison.OrdinalIgnoreCase)))
				{
					File.Delete(file);
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	/// <summary>A synchronous IProgress: Progress&lt;T&gt; would post to a context that may not be there.</summary>
	private sealed class Progress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
	{
		public void Report(DownloadProgress value) => report(value);
	}
}
