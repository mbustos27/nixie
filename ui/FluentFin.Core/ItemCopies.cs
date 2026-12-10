using System.Text.Json;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Serialization.Json;

namespace FluentFin.Core;

/// <summary>
/// Nixie 1.13 (the review of the qol stream, Minor 5): a full copy of a server record (every field, as ContinueWatching.WithPosition
/// makes one), for a page that shows it otherwise than the server sent it without changing the record other pages keep.
/// </summary>
public static class ItemCopies
{
	public static BaseItemDto Of(BaseItemDto item) =>
		Copy(item, BaseItemDto.CreateFromDiscriminatorValue) ?? new BaseItemDto { Id = item.Id, Name = item.Name, Type = item.Type };

	public static UserItemDataDto? Of(UserItemDataDto? data) => data is null ? null : Copy(data, UserItemDataDto.CreateFromDiscriminatorValue);

	private static T? Copy<T>(T value, ParsableFactory<T> factory)
		where T : IParsable
	{
		using var writer = new JsonSerializationWriter();
		writer.WriteObjectValue(null, value);
		using var document = JsonDocument.Parse(writer.GetSerializedContent());
		return new JsonParseNode(document.RootElement).GetObjectValue(factory);
	}
}
