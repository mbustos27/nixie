using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.10 (silo, B3): the player page on a Silo server (a kept native session) reads Silo's markers of the version playing and
/// hands them to the backend (<c>set_markers</c>), without holding the play up; on a real Jellyfin it reads nothing of the kind and
/// sends nothing new (its media segments path is the backend's, as before).
/// </summary>
public sealed partial class VideoPlayerViewModelMpvTests
{
	private static readonly Guid SiloUser = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

	private SiloMarkers Silo(bool isSilo, List<string> reads) => new(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
	{
		Has = _ => isSilo,
		BudgetOf = _ => SiloBudget.Fresh(),
		Get = (_, path, _) =>
		{
			lock (reads)
			{
				reads.Add(path);
			}

			return Task.FromResult(JsonDocument.Parse("""{"file_id":"15","intro":{"start_seconds":12,"end_seconds":52,"source":"detected"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}"""));
		},
	};

	private VideoPlayerViewModel CreateViewModel(SiloMarkers silo) => new(
		_client.Object,
		new TrickplayViewModel(_client.Object),
		_pageLog,
		_webSocket,
		_navigation.Object,
		_settings.Object,
		Mock.Of<ITaskBarProgress>(),
		_playback,
		TestHomeCache.Unused(),
		silo);

	private BaseItemDto SiloEpisode() => new()
	{
		Id = Guid.NewGuid(),
		Name = "Pilot",
		Type = BaseItemDto_Type.Movie,
		RunTimeTicks = TimeSpan.FromMinutes(24).Ticks,
		MediaSources = [new MediaSourceInfo { Id = "0300000000000000000000000000000f", Path = "/silo/15.mkv" }],
	};

	private void State(VideoPlayerViewModel vm, Guid itemId, string? mediaSourceId) =>
		vm.OnMpvEvent(vm.MpvGeneration, new BridgeEvent("state", new JsonObject { ["state"] = "playing", ["itemId"] = itemId.ToString("N"), ["mediaSourceId"] = mediaSourceId }));

	[Fact]
	public async Task OnASiloServer_TheVersionPlaying_GetsSilosMarkers_HandedToTheBackend_Once()
	{
		var item = SiloEpisode();
		_client.Setup(x => x.GetItem(item.Id!.Value)).ReturnsAsync(item);
		_client.SetupGet(x => x.UserId).Returns(SiloUser);
		var reads = new List<string>();
		var vm = CreateViewModel(Silo(isSilo: true, reads));

		await vm.OnNavigatedTo(item);
		State(vm, item.Id!.Value, "0300000000000000000000000000000f");
		State(vm, item.Id!.Value, "0300000000000000000000000000000f"); // the next sample: nothing more
		var sent = await WaitFor(() => _backend.AllCommands.Contains(Bridge.Commands.SetMarkers));

		Assert.True(sent, string.Join(", ", _backend.AllCommands));
		var args = _backend.Args(Bridge.Commands.SetMarkers);
		Assert.Equal($$"""{"itemId":"{{item.Id!.Value:N}}","mediaSourceId":"0300000000000000000000000000000f","markers":[{"type":"Intro","startTicks":{{TimeSpan.FromSeconds(12).Ticks}},"endTicks":{{TimeSpan.FromSeconds(52).Ticks}},"by":"found"}]}""", args.ToJsonString());
		Assert.Equal(["/api/v2/markers/files/15"], reads);
		Assert.Single(_backend.AllCommands, x => x == Bridge.Commands.SetMarkers);
		// the play went first: the read never held it up
		Assert.True(Array.IndexOf(_backend.AllCommands, "play") < Array.IndexOf(_backend.AllCommands, Bridge.Commands.SetMarkers));
	}

	[Fact]
	public async Task OnARealJellyfin_NoMarkersAreRead_AndNothingNewIsSent()
	{
		var item = SiloEpisode();
		item.MediaSources = [new MediaSourceInfo { Id = "src", Path = "/media/shows/pilot.mkv" }];
		_client.Setup(x => x.GetItem(item.Id!.Value)).ReturnsAsync(item);
		_client.SetupGet(x => x.UserId).Returns(SiloUser);
		var reads = new List<string>();
		var vm = CreateViewModel(Silo(isSilo: false, reads));

		await vm.OnNavigatedTo(item);
		State(vm, item.Id!.Value, "src");
		await Task.Delay(300);

		Assert.Empty(reads);
		Assert.DoesNotContain(Bridge.Commands.SetMarkers, _backend.AllCommands);
	}

	private static async Task<bool> WaitFor(Func<bool> done)
	{
		var until = DateTime.UtcNow.AddSeconds(5);
		while (!done() && DateTime.UtcNow < until)
		{
			await Task.Delay(20);
		}

		return done();
	}
}
