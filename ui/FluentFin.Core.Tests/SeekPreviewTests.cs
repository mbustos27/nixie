using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.15 (bar): what the seek bar's preview shows: the server's tile, Nixie's frame, or the time alone.</summary>
public sealed class SeekPreviewTests
{
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private const string Tiles = """{"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1": {"320": {"Width": 320, "Height": 180, "TileWidth": 10, "TileHeight": 10, "ThumbnailCount": 60, "Interval": 10000}}}""";

	private sealed class FakeFrames : IFramePreviews
	{
	public event Action<long>? FrameReady { add { } remove { } }
	public string? OffReason => null;
	public byte[]? Cached(long ticks) => null;
	public void Hover(long ticks) { }
	public void Leave() { }
	public void Release() { }
	public void Reset() { }
	public void Dispose() { }

		public int Asked;
		public bool Throw;
		public TaskCompletionSource<byte[]?> Answer = new();
		public CancellationToken LastCancel;

		public Task<byte[]?> FrameAtAsync(long ticks, CancellationToken cancel)
		{
			Asked++;
			LastCancel = cancel;
			return Throw ? throw new InvalidOperationException("reader failed") : Answer.Task;
		}
	}

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private static async Task<MpvControlsViewModel> Controls(bool serverTiles, FakeFrames? frames, bool on)
	{
		var vm = new MpvControlsViewModel((_, _) => Task.CompletedTask)
		{
			FramePreviews = frames,
			MakeFramePreviews = on,
			TrickplayOf = id => Task.FromResult(serverTiles ? TrickplayTiles.Parse(Tiles, id) : null),
			TrickplaySheetAt = (id, width, sheet) => new Uri($"https://jf.example/Videos/{id}/Trickplay/{width}/{sheet}.jpg"),
		};
		vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""{"itemId": "{{Item}}", "name": "Pilot", "type": "Episode", "duration": 600}""")));
		await Task.Yield();
		return vm;
	}

	[Fact]
	public async Task The_servers_tiles_win_and_Nixie_asks_for_nothing()
	{
		var frames = new FakeFrames();
		var vm = await Controls(serverTiles: true, frames, on: true);
		Assert.Equal(SeekPreviewKind.ServerTile, vm.PreviewKindAt(Ticks(25)));
		Assert.Null(await vm.FrameAtAsync(Ticks(25), CancellationToken.None));
		Assert.Equal(0, frames.Asked);
	}

	[Fact]
	public async Task Without_tiles_the_switch_on_and_a_reader_give_Nixies_frame()
	{
		var frames = new FakeFrames();
		var vm = await Controls(serverTiles: false, frames, on: true);
		Assert.Equal(SeekPreviewKind.NixieFrame, vm.PreviewKindAt(Ticks(25)));
		frames.Answer.SetResult([1, 2, 3]);
		Assert.Equal([1, 2, 3], await vm.FrameAtAsync(Ticks(25), CancellationToken.None));
		Assert.Equal(1, frames.Asked);
	}

	[Fact]
	public async Task The_switch_off_or_no_reader_is_the_time_alone_and_asks_nothing()
	{
		var frames = new FakeFrames();
		var off = await Controls(serverTiles: false, frames, on: false);
		Assert.Equal(SeekPreviewKind.TimeOnly, off.PreviewKindAt(Ticks(25)));
		Assert.Null(await off.FrameAtAsync(Ticks(25), CancellationToken.None));
		Assert.Equal(0, frames.Asked);

		var none = await Controls(serverTiles: false, frames: null, on: true);
		Assert.Equal(SeekPreviewKind.TimeOnly, none.PreviewKindAt(Ticks(25)));
		Assert.Null(await none.FrameAtAsync(Ticks(25), CancellationToken.None));
	}

	[Fact]
	public async Task A_reader_that_fails_or_is_cancelled_is_the_time_alone()
	{
		var frames = new FakeFrames { Throw = true };
		var vm = await Controls(serverTiles: false, frames, on: true);
		Assert.Null(await vm.FrameAtAsync(Ticks(25), CancellationToken.None));

		frames.Throw = false;
		using var cancel = new CancellationTokenSource();
		var pending = vm.FrameAtAsync(Ticks(30), cancel.Token);
		frames.Answer.SetCanceled(cancel.Token);
		Assert.Null(await pending);
	}

	[Fact]
	public void The_switch_is_off_until_turned_on_and_has_its_own_key()
	{
		Assert.False(SettingKeys.MakeFramePreviews.Default.Value);
		Assert.Equal("MakeFramePreviews", SettingKeys.MakeFramePreviews.Name);
	}
}
