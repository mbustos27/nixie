using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.WhatsNew;

/// <summary>Nixie 1.21: whose poster stands for a title in the calendar and in On your other devices.</summary>
public static class Posters
{
	/// <summary>The title itself; for an episode its show, as an episode's own picture is a still.</summary>
	public static BaseItemDto Of(BaseItemDto item) => item is not { Type: BaseItemDto_Type.Episode, SeriesId: { } series } ? item : new()
	{
		Id = series,
		Name = item.SeriesName,
		Type = BaseItemDto_Type.Series,
		ImageTags = item.SeriesPrimaryImageTag is { Length: > 0 } tag ? new() { AdditionalData = new Dictionary<string, object> { ["Primary"] = tag } } : null,
	};
}
