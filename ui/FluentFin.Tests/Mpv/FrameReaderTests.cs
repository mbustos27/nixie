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

		public MediaServer(byte[] media)
		{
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
				c.Response.ContentType = "video/x-matroska";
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
