namespace FluentFin.Core.Tests;

/// <summary>1.11 (silo, S4): Home's rows, the user-data writes and the collections list made native (SiloClient.Home.cs); <see cref="SiloClientTests"/> holds them to the table.</summary>
public sealed partial class SiloClientTests
{
	private static readonly string[] NativeS4 =
		["GetContinueWatching", "GetNextUp()", "GetNextUp(BaseItemDto)", "GetLatestItems", "ResetProgress", "SetResumePosition", "SetIsFavorite", "SetPlayed",
		 "SetUserData", "SetPlace", "GetItemCollections", "GetBoxSets", "GetUserDataAsync", "MarkPlayedAsync"];
}
