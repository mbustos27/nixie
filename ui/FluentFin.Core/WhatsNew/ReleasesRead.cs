using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.WhatsNew;

/// <summary>Nixie 1.21 (calendar): the dated titles the server gave. <paramref name="Whole"/> false: one of the reads failed, so there may be more.</summary>
public sealed record ReleasesRead(IReadOnlyList<BaseItemDto> Items, bool Whole);
