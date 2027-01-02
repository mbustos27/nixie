using System.Net;
using FluentFin.Core.Mpv;
using FluentFin.Mpv;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.15 (stream <c>frames</c>): the hidden second libmpv core. The options and the header list are pure checks. The live
/// check opens a real core against a local server that counts requests and returns the frames; it runs only when libmpv is
/// next to the test build and <c>NIXIE_FRAMES_MEDIA</c> names a video file (otherwise it returns at once).
/// </summary>
[Collection(AloneCollection.Name)]
public sealed class FrameReaderTests
{
	[Fact]
	public void TheReaderCore_HasNoWindow_NoAudio_NoSubtitles_SoftwareDecoding_AndAtMost128KiBAhead()
	{
		var o = MpvFrameReader.Options().ToDictionary(x => x.Name, x => x.Value);
		Assert.Equal("null", o["vo"]);
		Assert.Equal("null", o["ao"]);
		Assert.Equal("no", o["aid"]);
		Assert.Equal("no", o["sid"]);
		Assert.Equal("no", o["hwdec"]);
		Assert.Equal("no", o["hr-seek"]); // keyframes only
		Assert.Equal("131072", o["demuxer-max-bytes"]);
		Assert.Equal("0", o["demuxer-max-back-bytes"]);
		Assert.Equal("0", o["demuxer-readahead-secs"]);
		Assert.Equal("no", o["ytdl"]);
		Assert.Equal("no", o["config"]);
		Assert.Contains("w=320", o["vf"]);
		Assert.DoesNotContain(MpvFrameReader.Options(), x => x.Value.Contains("://") || x.Name.Contains("ipc", StringComparison.Ordinal));
	}

	[Fact]
	public void TheReaderCopiesTheMainCoresTlsSettings_AndNothingElseOfItsNetwork()
	{
		var options = MpvFrameReader.NetworkOptions(new FrameSource(["Authorization: Bearer SECRET"], "ua", false, "no", "C:\\certs\\ca.pem"));
		Assert.Equal([("tls-verify", "no"), ("tls-ca-file", "C:\\certs\\ca.pem")], options);
		Assert.DoesNotContain(options, o => o.Value.Contains("SECRET"));
		Assert.Empty(MpvFrameReader.NetworkOptions(new FrameSource(null, null, false)));
		Assert.Equal([("tls-verify", "yes")], MpvFrameReader.NetworkOptions(new FrameSource(null, null, false, "yes", "")));
		Assert.Empty(MpvFrameReader.NetworkOptions(new FrameSource(null, null, false, "garbage", null)));
	}

	[Fact]
	public void LettingTheCoreGo_DoesNotWaitOnItsSlowTeardown_UnlessAsked()
	{
		var release = new ManualResetEventSlim(); // not disposed: the stand-in teardown thread may still be entering Wait when the test ends (it crashed the test host)
		var started = Environment.TickCount64;
		MpvFrameReader.EndCore(() => release.Wait(TimeSpan.FromSeconds(10)), wait: false); // a read stuck on a slow link
		Assert.True(Environment.TickCount64 - started < 1000, "Release (pause, item change, page leave: the UI thread) must return at once");
		release.Set();
	}

	private sealed class MediaServer : IDisposable
	{
		private readonly HttpListener _listener = new();
		private readonly byte[] _media;
		private readonly Task _loop;
		public int Requests, Refuse;
		public long Bytes;
		public string? LastAuth;
		public string Address { get; }

		/// <summary>1.23.1: with <c>requires</c>, a request that carries it in neither its address nor its Authorization header gets 401.</summary>
		public int WithCredential, WithoutCredential;
		public string ContentType = "video/x-matroska";
		private readonly string? _requires;

		public MediaServer(byte[] media, string? requires = null)
		{
			_requires = requires;
			_media = media;
			var port = Random.Shared.Next(20000, 40000);
			Address = $"http://127.0.0.1:{port}/Videos/a/stream?static=true";
			_listener.Prefixes.Add($"http://127.0.0.1:{port}/");
			_listener.Start();
			_loop = Task.Run(Serve);
		}

		private async Task Serve()
		{
			while (_listener.IsListening)
			{
				HttpListenerContext c;
				try
				{
					c = await _listener.GetContextAsync();
				}
				catch
				{
					return;
				}

				Interlocked.Increment(ref Requests);
				LastAuth = c.Request.Headers["Authorization"];				if (Volatile.Read(ref Refuse) != 0)
				{
					c.Response.StatusCode = 429;
					c.Response.Close();
					continue;
				}

				if (_requires is not null)
				{
					if ((c.Request.RawUrl ?? "").Contains(_requires, StringComparison.Ordinal) || (LastAuth ?? "").Contains(_requires, StringComparison.Ordinal))
					{
						Interlocked.Increment(ref WithCredential);
					}
					else
					{
						Interlocked.Increment(ref WithoutCredential);
						c.Response.StatusCode = 401;
						c.Response.Close();
						continue;
					}
				}

				long from = 0, to = _media.Length - 1;
				if (c.Request.Headers["Range"] is { } range && range.StartsWith("bytes=", StringComparison.Ordinal))
				{
					var parts = range[6..].Split('-');
					from = long.Parse(parts[0]);
					to = parts[1].Length > 0 ? Math.Min(long.Parse(parts[1]), _media.Length - 1) : _media.Length - 1;
					c.Response.StatusCode = 206;
					c.Response.AddHeader("Content-Range", $"bytes {from}-{to}/{_media.Length}");
				}

				c.Response.AddHeader("Accept-Ranges", "bytes");
				c.Response.ContentType = ContentType;
				c.Response.ContentLength64 = to - from + 1;
				try
				{
					if (c.Request.HttpMethod != "HEAD")
					{
						for (var at = from; at <= to; at += 65536)
						{
							var n = (int)Math.Min(65536, to - at + 1);
							await c.Response.OutputStream.WriteAsync(_media.AsMemory((int)at, n)); // throws once the reader hangs up
							Interlocked.Add(ref Bytes, n);
							await c.Response.OutputStream.FlushAsync();
							await Task.Delay(8); // paced like a real link, so a reader that has enough hangs up before the file is sent
						}
					}

					c.Response.Close();
				}
				catch
				{
					// the reader closed its connection early: it reads only what it needs
				}
			}
		}

		public void Dispose()
		{
			_listener.Close();
			_loop.Wait(2000);
		}
	}

	[Fact]
	public async Task LiveReader_MakesSmallJpegFrames_SendsTheHeadersIntact_ReadsLittle_AndAskesNoMoreAfterARefusal()
	{
		var media = Environment.GetEnvironmentVariable("NIXIE_FRAMES_MEDIA");
		if (string.IsNullOrEmpty(media) || !File.Exists(media) || !File.Exists(Libmpv.InstalledPath))
		{
			return; // opt-in: needs libmpv beside the build and a video file
		}

		var bytes = File.ReadAllBytes(media);
		using var server = new MediaServer(bytes);
		const string Auth = "MediaBrowser Client=\"Nixie\", Token=\"SECRET-TOKEN\"";
		using var reader = new MpvFrameReader(NullLogger.Instance, () => new FrameSource(["Authorization: " + Auth], null, false));

		var first = await reader.GrabAsync(server.Address, TimeSpan.FromSeconds(20).Ticks, CancellationToken.None);
		Assert.NotNull(first);
		Assert.True(first!.Length > 500 && first[0] == 0xFF && first[1] == 0xD8, "a JPEG");
		Assert.Equal(Auth, server.LastAuth); // the comma inside the value survived
		var second = await reader.GrabAsync(server.Address, TimeSpan.FromSeconds(40).Ticks, CancellationToken.None);
		Assert.NotNull(second);
		Assert.NotEqual(first.Length, second!.Length);
		Assert.True(server.Bytes < bytes.Length / 2, $"read {server.Bytes} of {bytes.Length} bytes");

		reader.Release();
		var third = await reader.GrabAsync(server.Address, TimeSpan.FromSeconds(10).Ticks, CancellationToken.None); // opens again
		Assert.NotNull(third);

		reader.Release();
		Volatile.Write(ref server.Refuse, 1);
		await Assert.ThrowsAsync<FrameRefusedException>(() => reader.GrabAsync(server.Address, TimeSpan.FromSeconds(30).Ticks, CancellationToken.None));
	}

	/// <summary>A few seconds of uncompressed video (YUV4MPEG2, every frame a keyframe) made here: no file, no encoder.</summary>
	private static byte[] Clip(int frames = 200)
	{
		const int W = 160, H = 120;
		using var clip = new MemoryStream();
		clip.Write("YUV4MPEG2 W160 H120 F10:1 Ip A1:1 C420jpeg\n"u8);
		var picture = new byte[W * H * 3 / 2];
		for (var f = 0; f < frames; f++)
		{
			for (var i = 0; i < W * H; i++)
			{
				picture[i] = (byte)(16 + ((i % W) + (i / W) + f * 3) % 200);
			}

			Array.Fill(picture, (byte)(64 + f % 128), W * H, W * H / 2);
			clip.Write("FRAME\n"u8);
			clip.Write(picture);
		}

		return clip.ToArray();
	}

	/// <summary>The main core's JSON IPC, as the backend speaks it: one command, its answer (events in between are passed over).</summary>
	private sealed class Ipc(string pipe) : IDisposable
	{
		private readonly System.IO.Pipes.NamedPipeClientStream _pipe = new(".", pipe, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
		private StreamReader? _read;
		private int _id;

		public async Task<System.Text.Json.JsonElement?> Ask(params object[] command)
		{
			using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			if (_read is null)
			{
				await _pipe.ConnectAsync(limit.Token);
				_read = new StreamReader(_pipe, new System.Text.UTF8Encoding(false));
			}

			var id = ++_id;
			await _pipe.WriteAsync(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { command, request_id = id }) + "\n"), limit.Token);
			while (await _read.ReadLineAsync(limit.Token) is { } line)
			{
				using var answer = System.Text.Json.JsonDocument.Parse(line);
				if (answer.RootElement.TryGetProperty("request_id", out var got) && got.GetInt32() == id)
				{
					return answer.RootElement.TryGetProperty("data", out var data) ? data.Clone() : null;
				}
			}

			return null;
		}

		public void Dispose() => _pipe.Dispose();
	}

	/// <summary>
	/// 1.23.1 (the mpv redirect/token fix): mpv's <c>path</c> is the playing file's name, without the access token, and mpv is
	/// handed no Authorization header. The reader took its address from <c>path</c> and its headers from mpv, so with both it
	/// asked the server with no credential at all: 401 on a server that wants one, and no seek-bar frames. Here: the real
	/// libmpv as the main core, the backend's real <c>open_name.lua</c> loaded over the core's pipe as the backend loads it,
	/// and a server on this machine that refuses a request without the token.
	/// </summary>
	[VendoredLibmpvFact]
	public async Task LiveReader_AsksWithTheCredential_WhenTheMainCoresNameHasNoToken_AndNoLogLineHasIt()
	{
		const string Token = "frame-reader-token-5d0c2f71";
		using var server = new MediaServer(Clip(), requires: Token) { ContentType = "application/octet-stream" };
		var name = server.Address + "&MediaSourceId=s1";
		var real = name + "&ApiKey=" + Token;
		var log = new ListLogger<FrameReaderTests>();
		using var core = MpvInProcessCore.Create(log, null,
			[("vo", "null"), ("ao", "null"), ("force-window", "no"), ("hwdec", "no"), ("pause", "yes"), ("ytdl", "no"), ("network-timeout", "5")],
			new FluentFin.Core.LogLevelChoice(Microsoft.Extensions.Logging.LogLevel.Debug, "test")); // a detailed run: mpv's lines at v
		core.Start();
		using var ipc = new Ipc(core.Pipe);

		// the backend's half (open_name.py): the script, the address handed to it and acknowledged, then the NAME loaded
		await ipc.Ask("load-script", Path.Combine(Path.GetDirectoryName(FlyleafEngineTests.RepoRoot)!, "backend", "jellyfin_mpv_shim", "open_name.lua"));
		var acknowledged = false;
		for (var i = 0; i < 50 && !acknowledged; i++)
		{
			await ipc.Ask("script-message-to", "open_name", "open-name", "t-1", name, real);
			await Task.Delay(100);
			acknowledged = (await ipc.Ask("get_property", "user-data/fluentfin/open-name"))?.ToString() == "t-1";
		}

		Assert.True(acknowledged, "open_name.lua answered (this libmpv has Lua)");
		await ipc.Ask("loadfile", name);
		var playing = false;
		for (var i = 0; i < 200 && !playing; i++)
		{
			await Task.Delay(100);
			playing = (await ipc.Ask("get_property", "time-pos")) is { ValueKind: System.Text.Json.JsonValueKind.Number };
		}

		Assert.True(playing, $"the main core plays the file ({server.WithoutCredential} requests refused)");
		Assert.Equal(name, (await ipc.Ask("get_property", "path"))?.ToString()); // what mpv's pages print: no token
		Assert.Equal(0, server.WithoutCredential);
		Assert.Null(MpvFrameReader.SourceFrom(core)?.Headers); // and mpv was handed no header

		// the UI's half, as VideoPlayerPage.Frames wires it
		var address = MpvFrameReader.PathOf(core);
		Assert.NotNull(address);
		Assert.True(FrameStreamRules.IsDirectPlay(address));
		using var reader = new MpvFrameReader(log, () => MpvFrameReader.SourceFrom(core));
		var before = Volatile.Read(ref server.WithCredential);
		byte[]? frame = null;
		string? refused = null;
		try
		{
			frame = await reader.GrabAsync(address!, TimeSpan.FromSeconds(8).Ticks, CancellationToken.None);
		}
		catch (FrameRefusedException e)
		{
			refused = e.Message;
		}

		Assert.True(server.WithoutCredential == 0, $"the reader asked the server {server.WithoutCredential} time(s) with no credential (401); the grab said: {refused ?? "nothing"}");
		Assert.True(Volatile.Read(ref server.WithCredential) > before, "the reader's own request carried the credential");
		Assert.Null(refused);
		Assert.NotNull(frame);
		Assert.True(frame!.Length > 500 && frame[0] == 0xFF && frame[1] == 0xD8, "a JPEG");

		// the address is in memory only: no log line of the main core's (detailed) or the reader's has the token
		reader.Release();
		Assert.True(log.Messages.Count > 5, $"the detailed log has mpv's lines ({log.Messages.Count})");
		Assert.DoesNotContain(log.Messages, m => m.Contains(Token, StringComparison.Ordinal));
	}

	[Fact]
	public async Task LiveReader_AStalledMainStream_MakesNoRequestAtAll()
	{
		if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NIXIE_FRAMES_MEDIA")) || !File.Exists(Libmpv.InstalledPath))
		{
			return;
		}

		using var server = new MediaServer([1, 2, 3]);
		using var reader = new MpvFrameReader(NullLogger.Instance, () => new FrameSource(null, null, true));
		Assert.Null(await reader.GrabAsync(server.Address, 0, CancellationToken.None));
		Assert.Equal(0, server.Requests);
	}
}
