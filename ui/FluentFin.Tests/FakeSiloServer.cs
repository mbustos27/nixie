using System.Diagnostics;
using System.Text.Json.Nodes;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S1): S8's fake server on its silo-native profile, as a test's own process (started here, ended by the Process object
/// that started it): Silo's own address is the listener reached as localhost (<see cref="Native"/>), its Jellyfin layer the same one as
/// 127.0.0.1 (<see cref="Layer"/>). Its accounts are its generated test ones, never printed. Needs <c>FLUENTFIN_MPV_TEST_PYTHON</c>.
/// </summary>
internal sealed class FakeSiloServer : IDisposable
{
	private readonly Process _fake;
	private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

	public string Folder { get; }

	public string Native { get; }

	public string Layer { get; }

	public string User { get; }

	public string Password { get; }

	public FakeSiloServer(string folder)
	{
		Folder = folder;
		var python = Environment.GetEnvironmentVariable("FLUENTFIN_MPV_TEST_PYTHON") is { Length: > 0 } p ? p
			: throw new InvalidOperationException("FLUENTFIN_MPV_TEST_PYTHON names the test Python (the backend's venv)");
		var fakeDir = Path.GetDirectoryName(FindUp(Path.Combine("tools", "ui-harness", "fakeserver", "server.py")))!;
		var media = Directory.CreateDirectory(Path.Combine(folder, "media")).FullName;
		// the media's description only: no request of these tests plays anything
		File.WriteAllText(Path.Combine(media, "media.json"), """{"seconds":600,"silent":true,"source":null,"path":"none","size":0,"duration_ms":600000,"video":{"codec":"h264","width":1280,"height":720,"fps":24,"bitrate":1500000},"audio":[],"subtitles":[]}""");
		var ready = Path.Combine(folder, "ready.json");
		var start = new ProcessStartInfo(python)
		{
			WorkingDirectory = fakeDir,
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		foreach (var arg in new[] { "-B", "server.py", "--out", Path.Combine(folder, "out"), "--media", media, "--profile", "silo-native", "--port", "0", "--ready-file", ready })
		{
			start.ArgumentList.Add(arg);
		}

		_fake = Process.Start(start) ?? throw new InvalidOperationException("the fake server didn't start");
		_fake.OutputDataReceived += (_, _) => { };
		_fake.ErrorDataReceived += (_, _) => { };
		_fake.BeginOutputReadLine();
		_fake.BeginErrorReadLine();
		for (var i = 0; i < 300 && !File.Exists(ready) && !_fake.HasExited; i++)
		{
			Thread.Sleep(100);
		}

		if (!File.Exists(ready))
		{
			Dispose();
			throw new InvalidOperationException("the fake server didn't say it was ready");
		}

		var port = JsonNode.Parse(File.ReadAllText(ready))!["port"]!.GetValue<int>();
		Native = $"http://localhost:{port}";
		Layer = $"http://127.0.0.1:{port}";
		var account = JsonNode.Parse(File.ReadAllText(Path.Combine(fakeDir, "credentials.json")))!;
		(User, Password) = ((string)account["username"]!, (string)account["password"]!);
	}

	/// <summary>The fake's latency rules from now on (regex of a path, then milliseconds, "hang" or "status:NNN"); none: none.</summary>
	public async Task RulesAsync(params (string Path, string Value)[] rules)
	{
		using var answer = await _http.PostAsync(Layer + "/__harness/latency", Body(new { rules = rules.Select(r => new[] { r.Path, r.Value }).ToArray() }));
		answer.EnsureSuccessStatusCode();
		if (answer.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true)
		{
			throw new InvalidOperationException("the fake didn't take the latency rules");
		}
	}

	/// <summary>
	/// An HTTP client for Silo's own address that always reaches this fake: "localhost" can resolve to ::1 first, where another listener
	/// of this PC may answer; this connects to the fake's 127.0.0.1 listener and still says Host: localhost (Silo's own address to it).
	/// </summary>
	public HttpClient NativeClient() => new(new ToThisFake(int.Parse(Native[(Native.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture)))
	{
		Timeout = TimeSpan.FromSeconds(30),
	};

	private sealed class ToThisFake(int port) : DelegatingHandler(new SocketsHttpHandler { AllowAutoRedirect = false })
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (request.RequestUri is { Host: "localhost" } uri)
			{
				request.Headers.Host = $"localhost:{port}";
				request.RequestUri = new UriBuilder(uri) { Host = "127.0.0.1" }.Uri;
			}

			return base.SendAsync(request, cancellationToken);
		}
	}

	public async Task ResetCounterAsync() => (await _http.PostAsync(Native + "/__harness/silo-compat", Body(new { reset = true }))).EnsureSuccessStatusCode();

	// with its length, not chunked (JsonContent's is): the fake reads a body by its Content-Length only
	private static StringContent Body(object value) => new(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Encoding.UTF8, "application/json");

	/// <summary>S8's zero-Jellyfin counter: requests to the layer, calls whose only use is the layer (handoff), Jellyfin paths asked of Silo's own address (probe).</summary>
	public async Task<(int Layer, int Handoff, int Probe, string Paths)> CounterAsync()
	{
		var counts = JsonNode.Parse(await _http.GetStringAsync(Native + "/__harness/silo-compat"))!;
		return ((int)counts["layer"]!, (int)counts["handoff"]!, (int)counts["probe"]!, counts["by_path"]!.ToJsonString());
	}

	public void Dispose()
	{
		try
		{
			_http.PostAsync(Native + "/__harness/shutdown", null).Wait(TimeSpan.FromSeconds(3));
		}
		catch (Exception)
		{
			// ended below
		}

		if (!_fake.WaitForExit(3000))
		{
			_fake.Kill(entireProcessTree: true); // this test's own process, by the object that started it
			_fake.WaitForExit(3000);
		}

		_fake.Dispose();
		_http.Dispose();
	}

	private static string FindUp(string relative)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, relative);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(relative);
	}
}
