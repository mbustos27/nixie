using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11.1 (the Major left by 1.11): two windows of one copy share one settings file, and each writes its whole server list from its
/// own memory. After window A refreshed the native Silo session (the refresh token rotates: the old one is spent) and saved the new pair,
/// window B's next save, for any reason, wrote its older pair back over it, so the next start's refresh was refused and the viewer had to
/// sign in again. Each "window" here is its own <see cref="LocalSettingsService"/>, <see cref="Settings.Settings"/> and
/// <see cref="SiloSessions"/> on one real settings file, with the real protection (DPAPI and the file's entropy).
/// </summary>
public sealed class SiloTwoWindowsSaveTests : IDisposable
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Main = SiloIds.ProfileUser("acct-1", "p-main");
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-twowindows-" + Guid.NewGuid().ToString("N"));
	private readonly FakeNativeSilo _silo = new();
	private readonly string _scope = "nixie-test-" + Guid.NewGuid().ToString("N");
	private DateTimeOffset _now = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);

	public SiloTwoWindowsSaveTests()
	{
		// what the first sign-in left: the saved server with its native entry (refresh-1)
		var first = Window(signIn: false);
		var kept = SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 1000) { AccountId = "acct-1" }, "p-main", null, null, _now) with { PrimaryName = "Main" };
		// a list of its own: a missing setting's default is one shared instance (SettingKeys.Servers), which a test must never fill
		first.Settings.Servers = [new SavedServer { Id = "srv", LocalUrl = Silo, SiloUrl = Silo, LastUser = "qa", Users = [first.Sessions.SavedNative("qa", kept)] }];
		first.Settings.SaveServerDetails();
	}

	public void Dispose() => TestFolder.Delete(_root);

	private sealed record Win(LocalSettingsService Local, Settings.Settings Settings, SiloSessions Sessions);

	private Win Window(bool signIn = true)
	{
		var local = new LocalSettingsService(new KnownFolders(_root));
		var settings = new Settings.Settings(local);
		var sessions = new SiloSessions(settings, local, null, new CoreListLogger<SiloSessions>())
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			Now = () => _now,
			CrossWindowScope = _scope,
		};
		if (signIn)
		{
			sessions.UseNative(Silo, Main, sessions.ReadSaved(settings.Servers[0].Users[0])!, "qa", remembered: true);
		}

		return new Win(local, settings, sessions);
	}

	private SiloKept? OnDisk() => Window(signIn: false) is var next ? next.Sessions.ReadSaved(next.Settings.Servers[0].Users[0]) : null;

	private async Task RefreshIn(Win window)
	{
		using var _ = await window.Sessions.SendAsync(HomeCache.FileKey(Silo, Main), HttpMethod.Get, "/api/v2/catalog");
	}

	[WindowsFact(NeedsWindows.TwoWindows)]
	public async Task ASecondWindowsSave_AfterTheFirstRefreshed_KeepsTheNewPair_AndTheNextStartSignsInWithIt()
	{
		var a = Window();
		var b = Window();
		_now = _now.AddSeconds(810); // due in both windows
		await RefreshIn(a);
		Assert.Equal(1, _silo.Refreshes);
		Assert.Equal("refresh-2", OnDisk()!.RefreshToken);

		// window B saves its server list for its own reason (a sign-in's bookkeeping, a server's name): its memory still has refresh-1
		b.Settings.Servers[0].LastSignIn = _now;
		b.Settings.SaveServerDetails();
		Assert.Equal("refresh-2", OnDisk()!.RefreshToken);

		// and any other setting B saves writes the whole file, the server list too
		b.Local.SaveSetting("Volume", 7);
		Assert.Equal("refresh-2", OnDisk()!.RefreshToken);
		Assert.Equal(_now, Window(signIn: false).Settings.Servers[0].LastSignIn); // B's own change is kept

		// the next start: its refresh goes with the newest refresh token, and Silo takes it
		var next = Window(signIn: false);
		_now = _now.AddSeconds(810);
		var resumed = await next.Sessions.ResumeAsync(next.Settings.Servers[0], next.Settings.Servers[0].Users[0]);
		Assert.Equal("access-3", resumed.Session.AccessToken);
		Assert.Equal(2, _silo.Refreshes);
	}

	// 1.11.1, the review's Minor 1: "newer" by the refresh count, not the PC's clock
	[WindowsFact(NeedsWindows.TwoWindows)]
	public async Task AClockPutBack_BetweenTwoRefreshes_NeverLetsTheSpentPairWin()
	{
		var a = Window();
		var b = Window();
		_now = _now.AddSeconds(810);
		await RefreshIn(a); // refresh-2, issued at 20:13:30
		_now = _now.AddHours(-1); // Windows corrects the clock back an hour
		_silo.Live.Remove("access-2"); // Silo stops taking the token: the next read refreshes (a 401) at 19:13:30
		await RefreshIn(a);
		Assert.Equal(2, _silo.Refreshes);
		Assert.Equal(("refresh-3", 2L), (OnDisk()!.RefreshToken, OnDisk()!.Rotation)); // its own save kept it, though issued "earlier"

		b.Settings.SaveServerDetails(); // the other window's stale save
		b.Local.SaveSetting("Volume", 4);
		Assert.Equal("refresh-3", OnDisk()!.RefreshToken);

		var next = Window(signIn: false);
		_now = _now.AddHours(1);
		var resumed = await next.Sessions.ResumeAsync(next.Settings.Servers[0], next.Settings.Servers[0].Users[0]);
		Assert.Equal("access-4", resumed.Session.AccessToken); // the next start refreshed with refresh-3, and Silo took it
		Assert.Equal(3L, resumed.Session.Rotation);
	}

	[WindowsFact(NeedsWindows.TwoWindows)]
	public async Task ASecondWindowsProfileSwitch_AfterTheFirstRefreshed_KeepsItsProfile_WithTheNewPair()
	{
		var a = Window();
		var b = Window();
		_now = _now.AddSeconds(810);
		await RefreshIn(a);

		// B switches to the Kid profile: it saves the entry with its own (older) pair and the new profile
		await b.Sessions.SwitchProfileAsync(HomeCache.FileKey(Silo, Main), Kid, new SiloProfile("p-kid", "Kid", false, false), "pin-proof");
		var saved = OnDisk()!;
		Assert.Equal(("refresh-2", "access-2"), (saved.RefreshToken, saved.AccessToken)); // A's pair
		Assert.Equal(("p-kid", "pin-proof"), (saved.ProfileId, saved.ProfileToken)); // B's choice
	}

	[WindowsFact(NeedsWindows.TwoWindows)]
	public async Task TheFirstWindowsLaterSave_NeverTakesBackAnOlderPair_AndANewSignInElsewhereWins()
	{
		var a = Window();
		var b = Window();
		_now = _now.AddSeconds(810);
		await RefreshIn(b); // B refreshes first now
		Assert.Equal("refresh-2", OnDisk()!.RefreshToken);

		_now = _now.AddSeconds(5);
		await RefreshIn(a); // A's refresh reads B's pair from the file under the lock: not due, so nothing is sent
		Assert.Equal(1, _silo.Refreshes);
		a.Settings.SaveServerDetails();
		Assert.Equal("refresh-2", OnDisk()!.RefreshToken);

		// a newer pair in memory is the one written (B's own refresh, later than what the file has)
		_now = _now.AddSeconds(810);
		await RefreshIn(b);
		Assert.Equal("refresh-3", OnDisk()!.RefreshToken);
		a.Local.SaveSetting("Volume", 3);
		Assert.Equal("refresh-3", OnDisk()!.RefreshToken);
	}

	[WindowsFact(NeedsWindows.TwoWindows)]
	public void ASaveWaitsForAnotherWindowsWrite_AndMergesWhatItWrote()
	{
		var a = Window();
		var b = Window();
		var newer = a.Sessions.ReadSaved(a.Settings.Servers[0].Users[0])! with { AccessToken = "access-9", RefreshToken = "refresh-9", AccessIssued = _now.AddMinutes(30) };

		// the other window holds the settings file's lock (its own read, merge and write): B's save waits for it. A mutex is its thread's,
		// so this test stays on one thread while it holds it
		using var held = new Mutex(false, b.Local.FileLockName);
		Task saving;
		var taken = false;
		try
		{
			taken = held.WaitOne(TimeSpan.FromSeconds(5));
			Assert.True(taken);
			saving = Task.Factory.StartNew(() => b.Settings.SaveServerDetails(), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
			Assert.False(saving.Wait(TimeSpan.FromMilliseconds(300)));

			// meanwhile that window wrote a newer pair (by hand here: the file as it would be after its write)
			var file = Path.Combine(_root, KnownFolders.SettingsFileName);
			var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
			root["Servers"]![0]!["Users"]![0]!["Silo"] = Convert.ToBase64String(a.Sessions.SavedNative("qa", newer).Silo);
			File.WriteAllText(file, root.ToJsonString());
		}
		finally
		{
			if (taken)
			{
				held.ReleaseMutex();
			}
		}

		Assert.True(saving.Wait(TimeSpan.FromSeconds(10)));
		Assert.Equal("refresh-9", OnDisk()!.RefreshToken);
	}

	// 1.11.1, the review's Minor 6: the refresh's read of the other window's pair waits for that window's write, never meets it half-way
	[WindowsFact(NeedsWindows.TwoWindows)]
	public void TheReadOfTheSavedPair_WaitsForAnotherWindowsWrite()
	{
		var b = Window(signIn: false);
		using var held = new Mutex(false, b.Local.FileLockName);
		Task<System.Text.Json.Nodes.JsonNode?> reading;
		var taken = false;
		try
		{
			taken = held.WaitOne(TimeSpan.FromSeconds(5));
			Assert.True(taken);
			reading = Task.Factory.StartNew(() => b.Local.ReadSettingFromDisk("Servers"), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
			Assert.False(reading.Wait(TimeSpan.FromMilliseconds(300))); // the other window is writing
		}
		finally
		{
			if (taken)
			{
				held.ReleaseMutex();
			}
		}

		Assert.True(reading.Wait(TimeSpan.FromSeconds(10)));
		Assert.Equal("srv", (string)reading.Result![0]!["Id"]!);
	}

	[WindowsFact(NeedsWindows.TwoWindows)]
	public void WithNoSiloPairs_ASaveIsAsBefore_AndAnUnreadablePairOnDiskNeverReplacesMine()
	{
		var a = Window(signIn: false);
		var file = Path.Combine(_root, KnownFolders.SettingsFileName);
		var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
		root["Servers"]![0]!["Users"]![0]!["Silo"] = Convert.ToBase64String([1, 2, 3, 4]); // not a pair this PC can read
		File.WriteAllText(file, root.ToJsonString());

		a.Settings.SaveServerDetails();
		Assert.Equal("refresh-1", OnDisk()!.RefreshToken);

		// a Jellyfin-only list (no Silo entry) saves as it always did
		a.Settings.Servers = [new SavedServer { Id = "jf", LocalUrl = "http://jf.test:8096", Users = [new SavedUser { Username = "alice" }] }];
		a.Settings.SaveServerDetails();
		Assert.Equal("jf", Window(signIn: false).Settings.Servers.Single().Id);
	}
}
