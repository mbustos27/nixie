using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using FluentFin.Core.Mpv;
using Microsoft.Extensions.Logging;

namespace FluentFin.Mpv;

/// <summary>What the main core says about the stream it is playing (read on the grab's own thread, never logged).</summary>
/// <param name="Headers">The request headers the main core sends (the backend's), null when none.</param>
/// <param name="UserAgent">The main core's user agent, null when default.</param>
/// <param name="Stalled">The main stream is waiting for its cache: it comes first, no frame now.</param>
/// <param name="TlsVerify">The main core's <c>tls-verify</c> ("yes"/"no"), null when not read: a server with a self-signed certificate opens only if the reader asks the same.</param>
/// <param name="TlsCaFile">The main core's <c>tls-ca-file</c>, null or empty when none.</param>
internal readonly record struct FrameSource(IReadOnlyList<string>? Headers, string? UserAgent, bool Stalled, string? TlsVerify = null, string? TlsCaFile = null);

/// <summary>
/// Nixie 1.15 (stream <c>frames</c>, F1 + F2): the hidden second libmpv core that makes seek-bar frames when the server has
/// none. It is made like <see cref="MpvInProcessCore"/> but has no window and no output: <c>vo=null</c>, no audio, no
/// subtitles, software decoding, at most 128 KiB read ahead, keyframe seeks only, one frame scaled to about 320 px. It opens
/// the playing item's own address exactly as the main core got it (the headers read from the main core, so the token stays in
/// memory and never reaches argv, an environment variable or a log line) and is let go by <see cref="Release"/>.
/// One grab at a time. Opened on the first grab, destroyed by <see cref="Release"/> and <see cref="Dispose"/>.
/// </summary>
internal sealed unsafe partial class MpvFrameReader(ILogger logger, Func<FrameSource?> main, string? scratchDir = null) : IFrameGrabber, IDisposable
{
	/// <summary>The width of a made frame; the height follows the picture.</summary>
	public const int FrameWidth = 320;

	/// <summary>How long a load or a seek may take before the grab gives up (not a refusal).</summary>
	public static readonly TimeSpan GrabTimeout = TimeSpan.FromSeconds(8);

	private const int EventEndFile = 7, EventFileLoaded = 8, EventPlaybackRestart = 21;
	private const int EndFileError = 4;
	private const int NodeString = 1, NodeArray = 7;

	private readonly object _state = new();
	private readonly SemaphoreSlim _one = new(1, 1);
	private readonly string _dir = scratchDir ?? Path.Combine(Path.GetTempPath(), "NixieFrames-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
	private nint _ctx;
	private string? _loaded;
	private int _epoch; // bumped by Release: a grab that sees it change ends and lets its core go
	private bool _busy, _disposed;
	private int _frames;

	/// <summary>The options the reader's core is made with, in order. Pure, so it can be checked without a core.</summary>
	public static List<(string Name, string Value)> Options() =>
	[
		("config", "no"),
		("load-scripts", "no"),
		("load-osd-console", "no"),
		("load-stats-overlay", "no"),
		("ytdl", "no"),
		("terminal", "no"),
		("input-default-bindings", "no"),
		("input-vo-keyboard", "no"),
		("osc", "no"),
		("idle", "yes"),
		("pause", "yes"),
		("keep-open", "always"),
		("vo", "null"),
		("ao", "null"),
		("aid", "no"),
		("sid", "no"),
		("hwdec", "no"),
		("vd-lavc-threads", "2"),
		("hr-seek", "no"),
		("cache", "no"),
		("demuxer-max-bytes", "131072"),
		("demuxer-max-back-bytes", "0"),
		("demuxer-readahead-secs", "0"),
		("network-timeout", "6"),
		("vf", $"scale=w={FrameWidth}:h=-2"),
		("screenshot-format", "jpeg"),
		("screenshot-jpeg-quality", "72"),
	];

	/// <summary>
	/// What the reader's core takes from the main core's network settings (never a header or a token): <c>tls-verify</c> and
	/// <c>tls-ca-file</c>. Without them a server the main core opens with relaxed or custom TLS would fail the reader's open, and
	/// that reads as a refusal: previews silently off for the play.
	/// </summary>
	public static List<(string Name, string Value)> NetworkOptions(FrameSource source)
	{
		var list = new List<(string, string)>();
		if (source.TlsVerify is "yes" or "no")
		{
			list.Add(("tls-verify", source.TlsVerify));
		}

		if (!string.IsNullOrWhiteSpace(source.TlsCaFile))
		{
			list.Add(("tls-ca-file", source.TlsCaFile));
		}

		return list;
	}

	/// <summary>
	/// The address the main core plays from, null when none or the core is gone. Never logged, never shown: it may hold the
	/// access token. 1.23.1: <c>path</c> is the file's name, without the token, and the main core is handed no header, so the
	/// address it opens (<c>stream-open-filename</c>) is read too (<see cref="FrameStreamRules.OpenedAddress"/>).
	/// </summary>
	public static string? PathOf(MpvInProcessCore core)
	{
		try
		{
			// UseCtx: the core cannot be destroyed under the read (a use after free is not a thing a catch can catch)
			return core.UseCtx(ctx => FrameStreamRules.OpenedAddress(
				mpv_get_property_string(ctx, "path") is var p && p != 0 ? TakeString(p) : null,
				mpv_get_property_string(ctx, "stream-open-filename") is var o && o != 0 ? TakeString(o) : null), null);
		}
		catch
		{
			return null;
		}
	}

	/// <summary>Reads the stream facts from the main core (null when it is gone). Never throws.</summary>
	public static FrameSource? SourceFrom(MpvInProcessCore core)
	{
		try
		{
			return core.UseCtx(ctx =>
			{
				var headers = ReadStringList(ctx, "http-header-fields");
				var ua = mpv_get_property_string(ctx, "user-agent") is var p && p != 0 ? TakeString(p) : null;
				var stalled = mpv_get_property_string(ctx, "paused-for-cache") is var s && s != 0 && TakeString(s) == "yes";
				var tlsVerify = mpv_get_property_string(ctx, "tls-verify") is var v && v != 0 ? TakeString(v) : null;
				var tlsCa = mpv_get_property_string(ctx, "tls-ca-file") is var c && c != 0 ? TakeString(c) : null;
				return (FrameSource?)new FrameSource(headers is { Count: > 0 } ? headers : null, string.IsNullOrWhiteSpace(ua) ? null : ua, stalled, tlsVerify, tlsCa);
			}, null);
		}
		catch
		{
			return null;
		}
	}

	public Task<byte[]?> GrabAsync(string streamAddress, long positionTicks, CancellationToken cancel) =>
		Task.Run(() => Grab(streamAddress, positionTicks, cancel), cancel);

	public void Release() => Release(wait: false);

	/// <summary>Lets the core go. <paramref name="wait"/>: only at the end of the app (Dispose); a pause, an item change or a page leave must not wait on mpv's network teardown (up to 3 s on the UI thread).</summary>
	private void Release(bool wait)
	{
		nint ctx;
		lock (_state)
		{
			_epoch++;
			if (_busy || _ctx == 0)
			{
				return; // a grab in flight sees the epoch change and lets the core go itself
			}

			ctx = _ctx;
			_ctx = 0;
			_loaded = null;
		}

		Destroy(ctx, wait);
	}

	public void Dispose()
	{
		lock (_state)
		{
			_disposed = true;
		}

		Release(wait: true);
		try
		{
			if (Directory.Exists(_dir))
			{
				Directory.Delete(_dir, true);
			}
		}
		catch (IOException)
		{
		}
	}

	private byte[]? Grab(string address, long ticks, CancellationToken cancel)
	{
		_one.Wait(cancel);
		int epoch;
		lock (_state)
		{
			if (_disposed)
			{
				_one.Release();
				return null;
			}

			_busy = true;
			epoch = _epoch;
		}

		try
		{
			if (main() is not { } source || source.Stalled)
			{
				return null;
			}

			bool Stopped() => cancel.IsCancellationRequested || Volatile.Read(ref _epoch) != epoch;
			var ctx = EnsureCore(address, source);
			if (ctx == 0 || Stopped())
			{
				return null;
			}

			var seconds = Math.Max(0, ticks / (double)TimeSpan.TicksPerSecond).ToString("F3", CultureInfo.InvariantCulture);
			if (_loaded != address)
			{
				_loaded = null;
				if (Command(ctx, "loadfile", address, "replace", "-1", "start=" + seconds) < 0)
				{
					return null;
				}

				var loaded = WaitFor(ctx, EventFileLoaded, Stopped);
				if (loaded < 0)
				{
					throw new FrameRefusedException("the server did not open the stream for a preview");
				}

				if (loaded == 0)
				{
					return null;
				}

				_loaded = address;
			}
			else if (Command(ctx, "seek", seconds, "absolute+keyframes") < 0)
			{
				return null;
			}

			var restarted = WaitFor(ctx, EventPlaybackRestart, Stopped);
			if (restarted < 0)
			{
				throw new FrameRefusedException("the server stopped the stream for a preview");
			}

			if (restarted == 0 || Stopped())
			{
				return null;
			}

			Directory.CreateDirectory(_dir);
			var file = Path.Combine(_dir, "f" + Interlocked.Increment(ref _frames).ToString(CultureInfo.InvariantCulture) + ".jpg");
			try
			{
				return Command(ctx, "screenshot-to-file", file, "video") >= 0 && File.Exists(file) ? File.ReadAllBytes(file) : null;
			}
			finally
			{
				try
				{
					File.Delete(file);
				}
				catch (IOException)
				{
				}
			}
		}
		finally
		{
			nint toDestroy = 0;
			lock (_state)
			{
				_busy = false;
				if ((_epoch != epoch || _disposed) && _ctx != 0)
				{
					toDestroy = _ctx;
					_ctx = 0;
					_loaded = null;
				}
			}

			_one.Release();
			if (toDestroy != 0)
			{
				Destroy(toDestroy, wait: false);
			}
		}
	}

	private nint EnsureCore(string address, FrameSource source)
	{
		if (_ctx != 0)
		{
			return _ctx;
		}

		var ctx = Libmpv.mpv_create();
		if (ctx == 0)
		{
			return 0;
		}

		foreach (var (name, value) in Options())
		{
			var rc = Libmpv.mpv_set_option_string(ctx, name, value);
			if (rc < 0)
			{
				logger.LogDebug("Frame reader option {Name} was refused: {Error}", name, Libmpv.Error(rc)); // never the value
			}
		}

		foreach (var (name, value) in NetworkOptions(source))
		{
			Libmpv.mpv_set_option_string(ctx, name, value);
		}

		if (source.Headers is { } headers)
		{
			SetStringList(ctx, "http-header-fields", headers);
		}

		if (source.UserAgent is { } ua)
		{
			Libmpv.mpv_set_option_string(ctx, "user-agent", ua);
		}

		if (Libmpv.mpv_initialize(ctx) < 0)
		{
			Libmpv.mpv_terminate_destroy(ctx);
			return 0;
		}

		lock (_state)
		{
			_ctx = ctx;
		}

		logger.LogDebug("Frame reader opened");
		return ctx;
	}

	/// <summary>1 when the event came, 0 on a timeout or when told to stop, -1 when the stream ended with an error first.</summary>
	private static int WaitFor(nint ctx, int wanted, Func<bool> stopped)
	{
		var until = DateTime.UtcNow + GrabTimeout;
		while (DateTime.UtcNow < until && !stopped())
		{
			var e = Libmpv.mpv_wait_event(ctx, 0.1);
			if (e == null || e->EventId == Libmpv.EventIdNone)
			{
				continue;
			}

			if (e->EventId == wanted)
			{
				return 1;
			}

			if (e->EventId == EventEndFile && e->Data != 0 && *(int*)e->Data == EndFileError)
			{
				return -1;
			}

			if (e->EventId == Libmpv.EventIdShutdown)
			{
				return 0;
			}
		}

		return 0;
	}

	private static void Destroy(nint ctx, bool wait) => EndCore(() => Libmpv.mpv_terminate_destroy(ctx), wait);

	/// <summary>Runs the core's teardown on its own thread; waits (up to 3 s) only when asked.</summary>
	internal static void EndCore(Action end, bool wait)
	{
		var done = new Thread(() => end()) { IsBackground = true, Name = "mpv frame reader end" };
		done.Start();
		if (wait)
		{
			done.Join(TimeSpan.FromSeconds(3));
		}
	}

	private static string? TakeString(nint p)
	{
		try
		{
			return Marshal.PtrToStringUTF8(p);
		}
		finally
		{
			Libmpv.mpv_free(p);
		}
	}

	private static List<string>? ReadStringList(nint ctx, string name)
	{
		var node = new Node();
		if (Libmpv.mpv_get_property(ctx, name, FormatNode, &node) < 0)
		{
			return null;
		}

		try
		{
			if (node.Format != NodeArray || node.Ptr == 0)
			{
				return null;
			}

			var list = (NodeList*)node.Ptr;
			var items = new List<string>(list->Num);
			for (var i = 0; i < list->Num; i++)
			{
				var item = (Node*)list->Values + i;
				if (item->Format == NodeString && Marshal.PtrToStringUTF8(item->Ptr) is { } text)
				{
					items.Add(text);
				}
			}

			return items;
		}
		finally
		{
			mpv_free_node_contents(&node);
		}
	}

	private const int FormatNode = 6;

	[StructLayout(LayoutKind.Explicit, Size = 16)]
	private struct Node
	{
		[FieldOffset(0)]
		public nint Ptr;

		[FieldOffset(8)]
		public int Format;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct NodeList
	{
		public int Num;
		public nint Values;
		public nint Keys;
	}

	[LibraryImport(Libmpv.Dll)]
	private static partial void mpv_free_node_contents(Node* node);

	[LibraryImport(Libmpv.Dll, StringMarshalling = StringMarshalling.Utf8)]
	private static partial nint mpv_get_property_string(nint ctx, string name);

	[LibraryImport(Libmpv.Dll)]
	private static partial int mpv_command(nint ctx, nint* args);

	/// <summary>Runs a command (synchronously: only on the reader's own grab thread). A negative number is mpv's error.</summary>
	private static int Command(nint ctx, params string[] args)
	{
		var strings = new nint[args.Length + 1];
		try
		{
			for (var i = 0; i < args.Length; i++)
			{
				strings[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
			}

			fixed (nint* p = strings)
			{
				return mpv_command(ctx, p);
			}
		}
		finally
		{
			foreach (var s in strings)
			{
				if (s != 0)
				{
					Marshal.FreeCoTaskMem(s);
				}
			}
		}
	}

	[LibraryImport(Libmpv.Dll, StringMarshalling = StringMarshalling.Utf8)]
	private static partial int mpv_set_option(nint ctx, string name, int format, void* data);

	/// <summary>
	/// Sets a list-of-strings option from a node, so a comma inside an item (an Authorization header's own) stays in it.
	/// What the main core's list gave is what the reader's core gets.
	/// </summary>
	private static void SetStringList(nint ctx, string name, IReadOnlyList<string> items)
	{
		var strings = new nint[items.Count];
		var values = (Node*)Marshal.AllocCoTaskMem(Math.Max(1, items.Count) * sizeof(Node));
		var list = (NodeList*)Marshal.AllocCoTaskMem(sizeof(NodeList));
		try
		{
			for (var i = 0; i < items.Count; i++)
			{
				strings[i] = Marshal.StringToCoTaskMemUTF8(items[i]);
				values[i] = new Node { Ptr = strings[i], Format = NodeString };
			}

			*list = new NodeList { Num = items.Count, Values = (nint)values, Keys = 0 };
			var node = new Node { Ptr = (nint)list, Format = NodeArray };
			mpv_set_option(ctx, name, FormatNode, &node);
		}
		finally
		{
			foreach (var s in strings)
			{
				if (s != 0)
				{
					Marshal.FreeCoTaskMem(s);
				}
			}

			Marshal.FreeCoTaskMem((nint)values);
			Marshal.FreeCoTaskMem((nint)list);
		}
	}
}