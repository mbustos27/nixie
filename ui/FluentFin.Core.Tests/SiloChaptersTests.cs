using System.Text.Json;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.18 (Silo first): a Silo version's chapters reach the player's chapters (Drive-in's bulbs, Editorial's column, the bar's menu).</summary>
public sealed class SiloChaptersTests
{
	private static JsonElement Version(string chapters) => JsonDocument.Parse($"{{\"chapters\": {chapters}}}").RootElement;

	[Fact]
	public void SilosChapters_ComeInOrder_WithTheirNames_AndBecomeThePlayersChapters()
	{
		var v = Version("""
			[{"index":2,"title":"The Lamp Room","start_seconds":600.5,"end_seconds":900,"source":"embedded"},
			 {"index":0,"title":"Opening","start_seconds":0,"end_seconds":600.5,"source":"embedded"},
			 {"index":1,"title":"","start_seconds":300,"end_seconds":600.5,"source":"embedded"},
			 {"index":3,"title":"No start"},
			 {"index":4,"title":"Negative","start_seconds":-5}]
			""");

		var chapters = PlayerChapters.From(SiloCatalogMap.Chapters(v), 0);

		Assert.Equal(["0:00  Opening", "5:00  Chapter 2", "10:00  The Lamp Room"], chapters.Select(c => c.Label));
		Assert.Equal(TimeSpan.FromSeconds(600.5).Ticks, chapters[2].StartTicks);
	}

	[Fact]
	public void ASilosVersionWithNoChapters_OrNullOnes_GivesNone()
	{
		Assert.Empty(SiloCatalogMap.Chapters(Version("[]")));
		Assert.Empty(SiloCatalogMap.Chapters(JsonDocument.Parse("{}").RootElement));
		Assert.Empty(SiloCatalogMap.Chapters(Version("null")));
	}
}
