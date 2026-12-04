using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S1; the owner's b1 test: their Silo's own address answered with Silo's web page, and the sign-in never opened): the
/// server page opens Silo's own sign-in for a page that is clearly Silo's whatever <c>system/info</c> does, gives the Silo check its own
/// time, says a plain retry when that check runs out of time on another page, logs every check's outcome in one line, and takes a saved
/// Silo server's own address straight to that server. On seams, and on S8's fake (a Silo page with a hanging, then a slow system/info).
/// </summary>
public sealed class Silo111ServerPageTests
{
	private const string Silo = "http://silo.test:8290";

	static Silo111ServerPageTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly Mock<ISettings> _settings = new();
	private readonly Mock<INavigationService> _navigation = new();
	private readonly ObservableCollection<SavedServer> _servers = [];

	public Silo111ServerPageTests() => _settings.SetupGet(x => x.Servers).Returns(_servers);

	private SelectServerViewModel Page(IJellyfinAuthenticationService? auth = null, Func<string, CancellationToken, Task<(PublicSystemInfo?, string?)>>? publicInfo = null,
		Func<string, CancellationToken, Task<bool>>? detect = null) =>
		new(_settings.Object, _navigation.Object, TestHomeCache.Unused(), auth ?? Mock.Of<IJellyfinAuthenticationService>())
		{
			NetworkNames = () => [],
			PublicInfo = publicInfo ?? ((_, _) => throw new InvalidOperationException("the address is checked")),
			SiloDetect = detect ?? ((_, _) => throw new InvalidOperationException("Silo's system/info is asked")),
		};

	private static Task<(PublicSystemInfo?, string?)> SiloWebPage()
	{
		JellyfinAuthenticationService.Noting.Value!.SiloPage = true; // what GetPublicInfo notes for a page that is clearly Silo's
		JellyfinAuthenticationService.Noting.Value!.WebPage = true;
		return Task.FromResult<(PublicSystemInfo?, string?)>((null, null));
	}

	private const string WebPageWords = "This address answered with a web page.";

	private static Task<(PublicSystemInfo?, string?)> AnotherWebPage()
	{
		JellyfinAuthenticationService.Noting.Value!.WebPage = true; // what GetPublicInfo notes for any web page
		return Task.FromResult<(PublicSystemInfo?, string?)>((null, WebPageWords));
	}

	[Fact]
	public async Task APageThatIsClearlySilos_OpensSilosSignIn_WithoutWaitingForSystemInfo()
	{
		var vm = Page(publicInfo: (_, _) => SiloWebPage()); // the Silo check would throw: it's not asked

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);

		Assert.True(vm.Silo.IsOpen);
		Assert.Equal(Silo, vm.Silo.SiloAddress);
		Assert.False(vm.HasError);
		Assert.False(vm.IsConnecting);
	}

	[Fact]
	public async Task AnotherPage_WhoseSiloCheckRunsOutOfTime_SaysAPlainRetry()
	{
		var vm = Page(publicInfo: (_, _) => AnotherWebPage(),
			detect: async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return true; });
		vm.DetectTimeout = TimeSpan.FromMilliseconds(100);

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);

		Assert.False(vm.Silo.IsOpen);
		Assert.Equal(SelectServerViewModel.SiloTimedOut, vm.ErrorMessage);
		Assert.Equal("Silo didn't answer in time. Try again.", vm.ErrorMessage);
		Assert.False(vm.IsConnecting);
	}

	// the review of b2 (Minor 3): the plain retry only after a web page; any other first answer keeps its own words
	[Fact]
	public async Task NotAWebPage_WhoseSiloCheckRunsOutOfTime_KeepsTheFirstWords()
	{
		const string Refused = "Nothing answered at that address.";
		var vm = Page(publicInfo: (_, _) => Task.FromResult<(PublicSystemInfo?, string?)>((null, Refused)),
			detect: async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return true; });
		vm.DetectTimeout = TimeSpan.FromMilliseconds(100);

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);

		Assert.False(vm.Silo.IsOpen);
		Assert.Equal(Refused, vm.ErrorMessage);
		Assert.False(vm.IsConnecting);
	}

	// the review of b2 (Minor 4): leaving the page ends the address's check and the Silo check; a late answer opens nothing
	[Fact]
	public async Task LeavingThePage_EndsBothChecks_AndALateAnswerOpensNothing_AndThePageShownAgainStillChecks()
	{
		var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var addressToken = CancellationToken.None;
		var vm = Page(publicInfo: async (_, ct) =>
		{
			addressToken = ct;
			asked.SetResult();
			await answer.Task; // answers only after the page was left
			return await SiloWebPage();
		});

		var check = vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);
		await asked.Task;
		await vm.OnNavigatedFrom();
		Assert.True(addressToken.IsCancellationRequested, "the address's check goes on after the page was left");
		answer.SetResult(); // Silo's page, too late
		await check;
		Assert.False(vm.Silo.IsOpen, "a late answer opened Silo's sign-in on a page the user left");
		Assert.False(vm.IsConnecting);

		// shown again: the Silo check, left while it runs
		var detecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var late = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var detectToken = CancellationToken.None;
		vm.PublicInfo = (_, _) => AnotherWebPage();
		vm.SiloDetect = async (_, ct) =>
		{
			detectToken = ct;
			detecting.SetResult();
			return await late.Task; // ignores the cancellation, as a slow request may
		};
		check = vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);
		await detecting.Task;
		await vm.OnNavigatedFrom();
		Assert.True(detectToken.IsCancellationRequested, "the Silo check goes on after the page was left");
		late.SetResult(true); // Silo, too late
		await check;
		Assert.False(vm.Silo.IsOpen, "a late Silo check opened Silo's sign-in on a page the user left");
		Assert.False(vm.HasError);
		Assert.False(vm.IsConnecting);

		// shown again: a check that runs to the end opens the sign-in
		vm.SiloDetect = (_, _) => Task.FromResult(true);
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);
		Assert.True(vm.Silo.IsOpen, vm.ErrorMessage);
	}

	[Fact]
	public async Task AnotherPage_ThatSilosCheckSaysIsntSilo_KeepsItsOwnWords()
	{
		var vm = Page(publicInfo: (_, _) => AnotherWebPage(), detect: (_, _) => Task.FromResult(false));

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);

		Assert.Equal(WebPageWords, vm.ErrorMessage);
		Assert.False(vm.Silo.IsOpen);
	}

	// the owner's b1 test: the address's own answer (and 1.9.1's :8096 probe) used most of the page's 10 s before the Silo check began.
	// The review of b2: wide margins (the address answers 1.2 s inside its time; the two together run 0.5 s past it)
	[Fact]
	public async Task TheSiloCheck_HasItsOwnTime_AfterASlowAddress()
	{
		var vm = Page(
			publicInfo: async (_, _) => { await Task.Delay(300); return await AnotherWebPage(); },
			detect: async (_, ct) => { await Task.Delay(1700, ct); return true; });
		vm.ConnectTimeout = TimeSpan.FromMilliseconds(1500);
		vm.DetectTimeout = TimeSpan.FromSeconds(10);

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);

		Assert.True(vm.Silo.IsOpen, vm.ErrorMessage);
		Assert.False(vm.HasError);
	}

	[Fact]
	public async Task ASavedSiloServersOwnAddress_Typed_GoesStraightToThatServer_WithNoCheck()
	{
		var user = new SavedUser { Username = "qa", Kind = ServerSessionKind.Silo, Silo = [1] };
		var server = new SavedServer { Id = "srv", DisplayName = "Den", LocalUrl = Silo, SiloUrl = Silo, Users = [user], LastUser = "qa" };
		_servers.Add(server);
		var auth = new Mock<IJellyfinAuthenticationService>();
		auth.Setup(x => x.Authenticate(server, user, It.IsAny<CancellationToken>())).ReturnsAsync(true);
		var vm = Page(auth.Object); // the address check and the Silo check would throw: neither is made

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo + "/");

		auth.Verify(x => x.Authenticate(server, user, It.IsAny<CancellationToken>()), Times.Once);
		_navigation.Verify(x => x.NavigateTo("FluentFin.ViewModels.ShellViewModel", null, false), Times.Once);
	}

	// ---- on S8's fake: Silo's own web page, its system/info hanging, then slow

	private sealed class Lines : ILogger
	{
		private readonly List<string> _said = [];

		public List<string> Said
		{
			get
			{
				lock (_said)
				{
					return [.. _said];
				}
			}
		}

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			lock (_said)
			{
				_said.Add(formatter(state, exception));
			}
		}
	}

	[Fact]
	public async Task OnTheFake_SilosOwnPage_WithItsSystemInfoHanging_OpensSilosSignIn_AndAMissingOrSlowSystemInfoIsLoggedInOneLine()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nixie-111-server-page", Guid.NewGuid().ToString("N"));
		using var fake = new FakeSiloServer(folder);
		try
		{
			// the real address check and Silo check of the server page, as the owner's: system/info never answers
			await fake.RulesAsync(("^/api/v2/system/info$", "hang"));
			var auth = new Mock<IJellyfinAuthenticationService>();
			auth.Setup(x => x.SignInToSilo(It.IsAny<SavedServer>(), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>())).ReturnsAsync((string?)null);
			var vm = new SelectServerViewModel(_settings.Object, _navigation.Object, TestHomeCache.Unused(), auth.Object) { NetworkNames = () => [] };
			var clock = System.Diagnostics.Stopwatch.StartNew();

			await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(fake.Native);

			Assert.True(vm.Silo.IsOpen, vm.ErrorMessage);
			Assert.False(vm.HasError);
			Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"{clock.Elapsed}"); // no wait for system/info

			// the review of b2 (Minor 6): once system/info answers, the sign-in that opened goes through (it checks the contract itself)
			await fake.RulesAsync();
			vm.Silo.Username = fake.User;
			vm.Silo.Password = fake.Password;
			await vm.Silo.SignInCommand.ExecuteAsync(null);
			if (vm.Silo.ChoosingProfile)
			{
				vm.Silo.SelectedProfile = vm.Silo.Profiles.First(x => !x.HasPin);
				await vm.Silo.ContinueCommand.ExecuteAsync(null);
			}

			Assert.False(vm.Silo.HasError, vm.Silo.ErrorMessage);
			auth.Verify(x => x.SignInToSilo(It.Is<SavedServer>(s => s.SiloUrl == fake.Native), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Once);
			Assert.False(vm.Silo.IsOpen);

			// a slow system/info: waited for within the check's own time, else said as timed out; one line each, no body
			await fake.RulesAsync(("^/api/v2/system/info$", "1500"));
			var log = new Lines();
			using (var http = fake.NativeClient())
			{
				var api = new SiloApi(http, fake.Native);
				using var ample = new CancellationTokenSource(TimeSpan.FromSeconds(6));
				var slow = System.Diagnostics.Stopwatch.StartNew();
				Assert.NotNull(await api.DetectAsync(ample.Token, log));
				Assert.True(slow.Elapsed >= TimeSpan.FromSeconds(1.2), $"system/info answered in {slow.Elapsed}: the fake's delay didn't apply");
				using var short_ = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
				var quick = System.Diagnostics.Stopwatch.StartNew();
				Exception? thrown = null;
				try
				{
					using var fresh = fake.NativeClient(); // its own connection, as a new check has
					await new SiloApi(fresh, fake.Native).DetectAsync(short_.Token, log);
				}
				catch (Exception ex)
				{
					thrown = ex;
				}

				Assert.True(thrown is OperationCanceledException, $"after {quick.Elapsed}: {thrown?.GetType().Name ?? "none"}; {string.Join(" | ", log.Said)}");
				// each check on its own connection (a new check has one; the fake applies its rules as a request arrives on a new one)
				await fake.RulesAsync(("^/api/v2/system/info$", "status:503"));
				using (var fresh = fake.NativeClient())
				{
					var refused = await new SiloApi(fresh, fake.Native).DetectAsync(default, log);
					Assert.True(refused is null, "503: " + string.Join(" | ", log.Said));
				}

				await fake.RulesAsync();
				using (var fresh = fake.NativeClient())
				{
					var nowhere = await new SiloApi(fresh, fake.Native + "/nowhere").DetectAsync(default, log); // a path the fake has none of
					Assert.True(nowhere is null, "nowhere: " + string.Join(" | ", log.Said));
				}
			}

			Assert.Equal(
				[
					"[silo] Silo's own address check (system/info): Silo (api_major 2)",
					"[silo] Silo's own address check (system/info): timed out",
					"[silo] Silo's own address check (system/info): status 503",
				],
				log.Said.Take(3));
			Assert.Equal(4, log.Said.Count);
			Assert.StartsWith("[silo] Silo's own address check (system/info): ", log.Said[3], StringComparison.Ordinal);
			Assert.DoesNotContain(log.Said, x => x.Contains('{') || x.Contains("localhost", StringComparison.Ordinal) || x.Contains("127.0.0.1", StringComparison.Ordinal));
		}
		finally
		{
			try
			{
				Directory.Delete(folder, true);
			}
			catch (IOException)
			{
			}
		}
	}
	// ---- the review of b2 (Major 1): the Silo check follows one redirect, to the same host only, and takes Silo's shape whatever its label

	/// <summary>A stand-in in front of the fake: one listener of this test's own (127.0.0.1) answering every request with one raw HTTP answer.</summary>
	private sealed class Front : IDisposable
	{
		private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
		private readonly Func<string> _answer;
		private int _asked;

		public Front(Func<string> answer)
		{
			_answer = answer;
			_listener.Start();
			_ = Serve();
		}

		public string Address => $"http://localhost:{((IPEndPoint)_listener.LocalEndpoint).Port}";

		public int Asked => Volatile.Read(ref _asked);

		private async Task Serve()
		{
			while (true)
			{
				TcpClient client;
				try
				{
					client = await _listener.AcceptTcpClientAsync();
				}
				catch (Exception)
				{
					return; // stopped
				}

				_ = Task.Run(async () =>
				{
					using (client)
					{
						var stream = client.GetStream();
						var buffer = new byte[16 * 1024];
						var read = 0;
						while (read < buffer.Length && !Encoding.ASCII.GetString(buffer, 0, read).Contains("\r\n\r\n", StringComparison.Ordinal))
						{
							var n = await stream.ReadAsync(buffer.AsMemory(read));
							if (n == 0)
							{
								return;
							}

							read += n;
						}

						Interlocked.Increment(ref _asked);
						await stream.WriteAsync(Encoding.UTF8.GetBytes(_answer()));
					}
				});
			}
		}

		public void Dispose() => _listener.Stop();
	}

	private static string Redirect(string to) => $"HTTP/1.1 307 Temporary Redirect\r\nLocation: {to}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";

	private static string Ok(string type, string body) =>
		$"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

	private const string Check = "[silo] Silo's own address check (system/info): ";

	[Fact]
	public async Task OnTheFake_TheSiloCheck_FollowsOneRedirectToTheSameHost_NeverAnotherHost_NeverASecond_AndTakesSilosShapeWhateverItsLabel()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nixie-111-server-page", Guid.NewGuid().ToString("N"));
		using var fake = new FakeSiloServer(folder);
		try
		{
			var log = new Lines();
			using var http = fake.NativeClient();
			var info = fake.Native + "/api/v2/system/info";

			// one redirect to the same host (localhost, another port): followed, logged, and where it led is Silo's address
			using (var front = new Front(() => Redirect(info)))
			{
				var api = new SiloApi(http, front.Address);
				Assert.NotNull(await api.DetectAsync(default, log));
				Assert.Equal(Check + "Silo (api_major 2, redirected)", log.Said[^1]);
				Assert.Equal(fake.Native, api.RedirectedTo);
			}

			// to another host (the fake's 127.0.0.1 listener, its Jellyfin layer here): not followed, the layer never asked
			await fake.ResetCounterAsync();
			using (var front = new Front(() => Redirect(fake.Layer + "/api/v2/system/info")))
			{
				Assert.Null(await new SiloApi(http, front.Address).DetectAsync(default, log));
				Assert.Equal(Check + "status 307, redirected to another host or to plain http (not followed)", log.Said[^1]);
			}

			Assert.Equal(0, (await fake.CounterAsync()).Layer);

			// a second redirect: not followed
			using (var second = new Front(() => Redirect(info)))
			using (var first = new Front(() => Redirect(second.Address + "/api/v2/system/info")))
			{
				Assert.Null(await new SiloApi(http, first.Address).DetectAsync(default, log));
				Assert.Equal(Check + "status 307, redirected", log.Said[^1]);
				Assert.Equal(1, second.Asked);
			}

			// Silo's own system/info, labelled text/plain (as a proxy may): still Silo's
			var body = await http.GetStringAsync(info);
			using (var front = new Front(() => Ok("text/plain; charset=utf-8", body)))
			{
				Assert.NotNull(await new SiloApi(http, front.Address).DetectAsync(default, log));
				Assert.Equal(Check + "Silo (api_major 2, not labelled JSON)", log.Said[^1]);
			}

			// JSON of another shape, and a web page: not Silo's, whatever the label
			using (var front = new Front(() => Ok("text/plain", """{"Version":"10.10.7","Id":"x"}""")))
			{
				Assert.Null(await new SiloApi(http, front.Address).DetectAsync(default, log));
				Assert.Equal(Check + "status 200, not Silo's shape", log.Said[^1]);
			}

			using (var front = new Front(() => Ok("text/html", "<!doctype html><html><head><title>Silo</title></head></html>")))
			{
				Assert.Null(await new SiloApi(http, front.Address).DetectAsync(default, log));
				Assert.Equal(Check + "status 200, not JSON", log.Said[^1]);
			}

			Assert.DoesNotContain(log.Said, x => x.Contains("localhost", StringComparison.Ordinal) || x.Contains("127.0.0.1", StringComparison.Ordinal));

			// the server page: Silo's sign-in opens where the one redirect led
			using (var front = new Front(() => Redirect(info)))
			{
				var vm = Page(publicInfo: (_, _) => AnotherWebPage());
				vm.SiloDetect = null; // the real check
				await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(front.Address);
				Assert.True(vm.Silo.IsOpen, vm.ErrorMessage);
				Assert.Equal(fake.Native, vm.Silo.SiloAddress);
			}
		}
		finally
		{
			try
			{
				Directory.Delete(folder, true);
			}
			catch (IOException)
			{
			}
		}
	}

	[Theory]
	[InlineData("http://silo.test:8290/api/v2/system/info", "https://silo.test/api/v2/system/info", true)] // http to https
	[InlineData("http://silo.test:8290/x", "http://SILO.test:9000/x", true)] // the same host, another port
	[InlineData("https://silo.test/x", "https://silo.test:8443/x", true)]
	[InlineData("https://silo.test/x", "http://silo.test/x", false)] // never down to plain http
	[InlineData("http://silo.test/x", "http://other.test/x", false)] // never another host
	[InlineData("http://silo.test/x", "https://user@silo.test/x", false)] // nor an address that carries a user
	public void TheOneRedirect_IsToTheSameHost_AndNeverDownToPlainHttp(string from, string to, bool followed) =>
		Assert.Equal(followed, SiloApi.IsSameHostUpgrade(new Uri(from), new Uri(to)));

	// the review of b2 (Minor 2): a page is Silo's by the whole word in its title or Silo's own asset paths, never "silo" anywhere in it
	[Theory]
	[InlineData("<!doctype html><html><head><title>Silo</title></head><body></body></html>", true)]
	[InlineData("<html><head><title>Silo - Den</title><script src=\"/assets/index-DRKb-dND.js\"></script></head></html>", true)]
	[InlineData("<html><head><title>Home</title><script type=\"module\" src=\"/assets/silo-app.js\"></script></head></html>", true)]
	[InlineData("<html><head><title>Grain silos of the plains</title></head><body>silo</body></html>", false)]
	[InlineData("<html><head><title>Router login</title></head><body>Our silo-free network. Silo</body></html>", false)]
	[InlineData("<html><head><title>Siloam Springs</title><link href=\"/css/silos.css\"></head></html>", false)]
	public void APageIsSilos_ByItsTitleOrItsOwnAssets_NotAWordAnywhere(string head, bool silo) => Assert.Equal(silo, new HtmlAnswer { Head = head }.IsSilo);
}
