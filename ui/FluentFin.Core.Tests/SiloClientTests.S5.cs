namespace FluentFin.Core.Tests;

/// <summary>1.11 (silo, S5): the playback members made native (SiloClient.Playback.cs); <see cref="SiloClientTests"/> holds them to the table.</summary>
public sealed partial class SiloClientTests
{
	private static readonly string[] NativeS5 =
		["GetMediaUrl", "GetStreamUrl", "GetTrickplayImage", "Playing", "Progress", "Stop(PlaybackStopInfo)", "Stop()", "GetMediaSegments"];
}
