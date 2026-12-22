using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Search;

/// <summary>
/// 1.21.1 (R1): a client's answer for a kind it did not ask the server for (the server has no search for it, search is
/// switched off there, or the request was held back): no matches, and no request went out. It is not a failure (null),
/// and it is not a search that worked either: a failed search used to say "No results. Check the spelling" because two
/// of Silo's six kinds answered an empty success without asking anything, so "every kind failed" was never true.
/// Anything that only reads the items sees an empty answer.
/// </summary>
public sealed class NotSearched : BaseItemDtoQueryResult
{
	public NotSearched()
	{
		Items = [];
		TotalRecordCount = 0;
		StartIndex = 0;
	}
}
