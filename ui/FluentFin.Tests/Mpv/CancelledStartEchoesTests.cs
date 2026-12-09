using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Mpv;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.12.3 (logs): Back while a video starts sends <c>stop</c>, which cuts the stream mpv is opening, and the demuxer
/// complains ("corrupted STTS atom", "avformat_open_input() failed"), logged at WRN as if the file were broken. After a stop
/// that cancelled a start, until the next start or <see cref="CancelledStartEchoes.Window"/>, those lines are Information
/// and say what they are; a load that fails with no stop, and mpv's own player lines, keep their level.
/// </summary>
public sealed class CancelledStartEchoesTests
{
	private const string Item = "0123456789abcdef0123456789abcdef";
	private static readonly BridgeIdentity Alice = new("http://jf:8096", "srv", "Home", "aaaa", "alice", "token-alice-123", "dev", "PC", "FluentFin", "1.0");

	private readonly ManualTime _time = new();
	private readonly CancelledStartEchoes _echoes;
	private readonly RecordingBackend _backend = new();
	private readonly ListLogger<MpvPlaybackService> _serviceLog = new();
	private readonly MpvPlaybackService _service;

	public CancelledStartEchoesTests()
	{
		_echoes = new CancelledStartEchoes(_time);
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns(Alice.ServerUrl);
		_service = new MpvPlaybackService(_backend, client.Object, _serviceLog) { Echoes = _echoes };
	}

	private sealed class ManualTime : TimeProvider
	{
		private long _ticks;
		public override long TimestampFrequency => TimeSpan.TicksPerSecond;
		public override long GetTimestamp() => 1_000_000 + Interlocked.Read(ref _ticks);
		public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
	}

	private void State(string state) => _backend.EventSubject.OnNext(new BridgeEvent(Bridge.Events.State, new JsonObject { ["state"] = state, ["itemId"] = Item }));

	private async Task<long> PlayAsync()
	{
		var generation = _service.Begin("a test's page");
		Assert.True(await _service.PlayAsync(generation, Alice, new BridgePlayRequest([Item])));
		return generation;
	}

	private string? Loud() => _echoes.NoteFor("error", "ffmpeg/demuxer");

	// ---- the window

	[Fact]
	public void NothingIsAnEcho_WithoutACancelledStart()
	{
		Assert.Null(_echoes.NoteFor("error", "lavf"));
		Assert.Null(_echoes.NoteFor("warn", "ffmpeg/demuxer"));
	}

	[Theory]
	[InlineData("error", "ffmpeg/demuxer")]
	[InlineData("error", "lavf")]
	[InlineData("warn", "mkv")]
	[InlineData("fatal", "demux")]
	[InlineData("warn", "ffmpeg")]
	[InlineData("error", "stream")]
	[InlineData("warn", "demux/mkv")]
	[InlineData("warn", "cache")]
	[InlineData("error", "file")]
	[InlineData("error", "curl")]
	public void TheDemuxersLoudLines_AfterACancel_AreItsEchoes(string level, string prefix)
	{
		_echoes.Cancelled();

		Assert.Equal(CancelledStartEchoes.Note, _echoes.NoteFor(level, prefix));
	}

	[Theory]
	[InlineData("error", "cplayer")]
	[InlineData("error", "vo/gpu-next")]
	[InlineData("error", "ao/wasapi")]
	[InlineData("warn", "osd/libass")]
	[InlineData("info", "lavf")]
	[InlineData("v", "ffmpeg/demuxer")]
	[InlineData("error", null)]
	[InlineData("error", "")]
	[InlineData("error", "lavfi")]
	[InlineData("error", "streamer")]
	public void ThePlayersOwnLines_AndQuietOnes_AreNot(string level, string? prefix)
	{
		_echoes.Cancelled();

		Assert.Null(_echoes.NoteFor(level, prefix));
	}

	[Fact]
	public void TheWindow_EndsAfterItsTime_OrAtTheNextStart()
	{
		_echoes.Cancelled();
		_time.Advance(CancelledStartEchoes.Window - TimeSpan.FromMilliseconds(100));
		Assert.NotNull(Loud());
		_time.Advance(TimeSpan.FromMilliseconds(100));
		Assert.Null(Loud());

		_echoes.Cancelled();
		_echoes.Starting();
		Assert.Null(Loud());
	}

	// ---- the playback service opens and closes it

	[Fact]
	public async Task Back_WhileItStarts_OpensTheWindow()
	{
		var generation = await PlayAsync();
		State(Bridge.States.Opening);

		await _service.StopAsync(generation, "Back while it started");

		Assert.Equal(CancelledStartEchoes.Note, Loud());
		Assert.Contains(_serviceLog.Messages, m => m.StartsWith("The stop cancels a start", StringComparison.Ordinal));
		Assert.Equal("stop", _backend.Commands[^1]);
	}

	[Fact]
	public async Task Back_BeforeTheBackendSaidAnything_OpensItToo()
	{
		var generation = await PlayAsync();

		await _service.StopAsync(generation, "Back at once");

		Assert.NotNull(Loud());
	}

	[Fact]
	public async Task Back_WhileItPlays_DoesNot()
	{
		var generation = await PlayAsync();
		State(Bridge.States.Opening);
		State(Bridge.States.Playing);

		await _service.StopAsync(generation, "Back while it played");

		Assert.Null(Loud());
		Assert.DoesNotContain(_serviceLog.Messages, m => m.StartsWith("The stop cancels a start", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Back_WhileThePausedItemOrTheNextOneOpens()
	{
		var generation = await PlayAsync();
		State(Bridge.States.Paused);
		State(Bridge.States.Opening); // the next episode opening

		await _service.StopAsync(generation, "Back while the next opened");

		Assert.NotNull(Loud());
	}

	[Fact]
	public async Task TheNextPlay_ClosesIt()
	{
		var generation = await PlayAsync();
		await _service.StopAsync(generation, "Back while it started");
		Assert.NotNull(Loud());

		await PlayAsync();

		Assert.Null(Loud());
	}

	// ---- the in-process mpv's log line

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ADemuxersError_AfterACancelledStart_IsInformation_SayingWhatItIs(bool detailed)
	{
		var log = new ListLogger<MpvPlaybackService>();
		_echoes.Cancelled();

		MpvInProcessCore.LogMpvLine(log, _echoes, "error", "ffmpeg/demuxer", "mov,mp4,m4a,3gp,3g2,mj2: corrupted STTS atom\n", detailed);
		MpvInProcessCore.LogMpvLine(log, _echoes, "error", "lavf", "avformat_open_input() failed", detailed);

		Assert.All(log.Entries, e => Assert.Equal(LogLevel.Information, e.Level));
		Assert.Equal("mpv [ffmpeg/demuxer] error: mov,mp4,m4a,3gp,3g2,mj2: corrupted STTS atom (after a cancelled start: its side effect, not a fault)", log.Entries[0].Message);
	}

	[Theory]
	[InlineData(false, LogLevel.Warning)]
	[InlineData(true, LogLevel.Error)]
	public void ARealLoadFailure_KeepsItsLevel(bool detailed, LogLevel level)
	{
		var log = new ListLogger<MpvPlaybackService>();

		MpvInProcessCore.LogMpvLine(log, _echoes, "error", "lavf", "avformat_open_input() failed", detailed);
		_echoes.Cancelled();
		MpvInProcessCore.LogMpvLine(log, _echoes, "error", "cplayer", "Opening failed or was aborted", detailed);

		Assert.All(log.Entries, e => Assert.Equal(level, e.Level));
		Assert.Equal("mpv [lavf] error: avformat_open_input() failed", log.Entries[0].Message);
	}

	[Fact]
	public void TheLine_IsStillRedacted()
	{
		var log = new ListLogger<MpvPlaybackService>();
		_echoes.Cancelled();

		MpvInProcessCore.LogMpvLine(log, _echoes, "error", "ffmpeg", "https://jf.example:8096/Videos/x/stream?api_key=SECRET1234567890: Input/output error", detailed: false);

		Assert.DoesNotContain("SECRET1234567890", log.Entries[0].Message, StringComparison.Ordinal);
		Assert.Equal(LogLevel.Information, log.Entries[0].Level);
	}
}
