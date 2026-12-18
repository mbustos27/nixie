using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Settings;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.16 (optimization, stage 0b): after a play ends and nothing plays for <see cref="MpvPrewarm.IdleRelease"/>, the backend (and with
/// it the mpv inside Nixie, about 100 MB) is shut down and started ahead again; a play that begins first, a pre-warm that never played,
/// and an open player page keep it.
/// </summary>
public sealed class MpvIdleReleaseTests
{
	private static readonly BridgeIdentity Alice = new("http://jf:8096", "srv", "Home", "aaaa", "alice", "token-alice-123", "dev", "PC", "FluentFin", "1.0");

	private readonly RecordingBackend _backend = new();
	private readonly Mock<ISettings> _settings = new();
	private readonly ListLogger<MpvPrewarm> _log = new();

	private MpvPrewarm Make(TimeSpan release, Func<bool>? playerOpen = null)
	{
		_settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Mpv);
		var prewarm = new MpvPrewarm(_backend, _settings.Object, _log) { Delay = TimeSpan.Zero, Identity = () => Alice, IdleRelease = release };
		if (playerOpen is not null)
		{
			prewarm.PlayerOpen = playerOpen;
		}

		prewarm.SignedIn();
		prewarm.ItemPageOpened();
		return prewarm;
	}

	private void State(string state) => _backend.EventSubject.OnNext(new BridgeEvent("state", JsonNode.Parse($$"""{"state":"{{state}}"}""")));

	private static async Task Until(Func<bool> condition)
	{
		for (var i = 0; i < 200 && !condition(); i++)
		{
			await Task.Delay(25);
		}
	}

	[Fact]
	public async Task AfterAPlayEnds_AndNothingPlaysForTheWhile_TheBackendIsShutDownAndStartedAheadAgain()
	{
		var prewarm = Make(TimeSpan.FromMilliseconds(150));
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Single(_backend.Prewarmed);

		State("playing");
		State("idle");
		await Until(() => _backend.Shutdowns == 1);
		await Task.Delay(300);

		Assert.Equal(1, _backend.Shutdowns);
		Assert.Single(_backend.Prewarmed); // not started with Home: the next item page starts it ahead
		prewarm.ItemPageOpened();
		await Until(() => _backend.Prewarmed.Count == 2);
		Assert.Equal(2, _backend.Prewarmed.Count);
		Assert.Contains(_log.Messages, x => x.Contains("[memory] nothing played", StringComparison.Ordinal));
	}

	[Fact]
	public async Task APlayThatBeginsFirst_KeepsTheBackend()
	{
		var prewarm = Make(TimeSpan.FromMilliseconds(400));
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(10));

		State("playing");
		State("idle");
		await Task.Delay(100);
		State("opening"); // the next episode
		await Task.Delay(700);

		Assert.Equal(0, _backend.Shutdowns);
	}

	[Fact]
	public async Task APrewarmThatNeverPlayed_IsNotShutDown()
	{
		var prewarm = Make(TimeSpan.FromMilliseconds(100));
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(10));

		State("idle");
		await Task.Delay(500);

		Assert.Equal(0, _backend.Shutdowns);
	}

	[Fact]
	public async Task WhileAPlayerPageIsOpen_NothingIsShutDown()
	{
		var open = true;
		var prewarm = Make(TimeSpan.FromMilliseconds(100), () => open);
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(10));

		State("playing");
		State("idle");
		await Task.Delay(600);

		Assert.Equal(0, _backend.Shutdowns);
		open = false; // cleans up the wait (it re-checks every 30 s; the test ends first)
	}
}
