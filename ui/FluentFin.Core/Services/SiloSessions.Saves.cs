using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11.1 (the Major 1.11 left): two windows of one copy each write their whole server list from their own memory, so after one window
/// refreshed the native session (the refresh token rotates: the old one is spent) and saved the new pair, the other window's next save, for any
/// reason, wrote its older pair back, and the next start had to sign in again. So every write of the settings file (each window's, under the
/// file's own lock: <see cref="LocalSettingsService"/>) first reads the file and keeps, for each saved native entry, the newer of the two token
/// pairs, judged by when its access token was issued (each refresh sets it). Only the tokens are taken over: this window's profile and every
/// other field it saved stay its own. Nothing is logged here, and no token leaves the protected form except in memory.
/// </summary>
public sealed partial class SiloSessions
{
	/// <summary>Whether a server list (the settings' <c>Servers</c>) holds any kept native session: only then is the file read before a write.</summary>
	internal static bool HoldsPairs(JsonNode? servers) =>
		servers is JsonArray list && list.OfType<JsonObject>().Any(s => s["Users"] is JsonArray users && users.OfType<JsonObject>().Any(u => Text(u, "Silo") is { Length: > 0 }));

	/// <summary>
	/// <paramref name="mine"/> (the server list about to be written) with, for each saved native entry, the newer token pair of its own and the
	/// one <paramref name="disk"/> (the file as it is now) holds for the same server and user; null when <paramref name="mine"/> has nothing
	/// older (written as it is). Never throws: an entry that can't be read on either side stays as <paramref name="mine"/> has it.
	/// </summary>
	internal static JsonNode? KeepNewerPairs(JsonNode? mine, JsonNode? disk, Func<byte[], string> unprotect, Func<string, byte[]> protect)
	{
		if (mine is not JsonArray servers || disk is not JsonArray onDisk)
		{
			return null;
		}

		JsonArray? merged = null;
		for (var i = 0; i < servers.Count; i++)
		{
			if (servers[i] is not JsonObject server || server["Users"] is not JsonArray users
				|| onDisk.OfType<JsonObject>().FirstOrDefault(x => SameServerNode(x, server)) is not { } diskServer || diskServer["Users"] is not JsonArray diskUsers)
			{
				continue;
			}

			for (var j = 0; j < users.Count; j++)
			{
				if (users[j] is not JsonObject user || Text(user, "Silo") is not { Length: > 0 } blob || Text(user, "Username") is not { } name
					|| diskUsers.OfType<JsonObject>().FirstOrDefault(x => SavedSignIns.SameUserName(Text(x, "Username"), name) && Text(x, "Silo") is { Length: > 0 }) is not { } other
					|| Text(other, "Silo") is not { } otherBlob || otherBlob == blob)
				{
					continue;
				}

				if (Newer(blob, otherBlob, unprotect, protect) is { } kept)
				{
					merged ??= (JsonArray)servers.DeepClone();
					merged[i]!["Users"]![j]!["Silo"] = kept;
				}
			}
		}

		return merged;
	}

	// the entry to write when the file's pair is newer than mine (base64, as the settings keep a byte array); null to keep mine
	private static string? Newer(string mine, string disk, Func<byte[], string> unprotect, Func<string, byte[]> protect)
	{
		if (Unblob(disk, unprotect) is not { } theirs)
		{
			return null; // the file's can't be read here: mine stays
		}

		if (Unblob(mine, unprotect) is not { } own)
		{
			return disk; // mine can't be read (it never could sign in): the file's
		}

		if (own.AccessToken == theirs.AccessToken && own.RefreshToken == theirs.RefreshToken || !IsNewer(theirs, own))
		{
			return null; // the same pair (mine's profile stays), or mine is as new
		}

		if (own.AccountId is { } a && theirs.AccountId is { } b && a != b)
		{
			return disk; // another account's newer sign-in under this name: the file's, whole
		}

		var taken = own with
		{
			AccessToken = theirs.AccessToken,
			RefreshToken = theirs.RefreshToken,
			AccessExpires = theirs.AccessExpires,
			AccessIssued = theirs.AccessIssued,
			Rotation = theirs.Rotation,
			Lineage = theirs.Lineage,
			AccountId = own.AccountId ?? theirs.AccountId,
			ServerId = own.ServerId ?? theirs.ServerId,
		};
		return Convert.ToBase64String(protect(JsonSerializer.Serialize(taken, s_json)));
	}

	/// <summary>
	/// 1.11.1 (the review's Minor 1): whether <paramref name="candidate"/> is a newer pair than <paramref name="than"/>. Within one sign-in (the
	/// same <see cref="SiloKept.Lineage"/>, or both kept by 1.11.0), by how many refreshes each has had, whatever this PC's clock did (a clock put
	/// back made a later refresh look older); otherwise, or with the same count, by when each access token was issued.
	/// </summary>
	internal static bool IsNewer(SiloKept candidate, SiloKept than)
	{
		if (candidate.Lineage == than.Lineage && candidate.Rotation != than.Rotation)
		{
			return candidate.Rotation > than.Rotation;
		}

		return (candidate.AccessIssued ?? DateTimeOffset.MinValue) > (than.AccessIssued ?? DateTimeOffset.MinValue);
	}

	private static SiloKept? Unblob(string base64, Func<byte[], string> unprotect)
	{
		try
		{
			return JsonSerializer.Deserialize<SiloKept>(unprotect(Convert.FromBase64String(base64)), s_json) is { AccessToken.Length: > 0, ProfileId.Length: > 0, SiloUrl.Length: > 0 } kept ? kept : null;
		}
		catch (Exception ex) when (ex is FormatException or JsonException or System.Security.Cryptography.CryptographicException or NotSupportedException or ArgumentException)
		{
			return null;
		}
	}

	// the same saved server in both lists: by its id when both have one, else by an address they share
	private static bool SameServerNode(JsonObject a, JsonObject b) =>
		Text(a, "Id") is { Length: > 0 } x && Text(b, "Id") is { Length: > 0 } y
			? string.Equals(x, y, StringComparison.OrdinalIgnoreCase)
			: SameUrl(Text(a, "SiloUrl"), Text(b, "SiloUrl")) || SameUrl(Text(a, "LocalUrl"), Text(b, "LocalUrl")) || SameUrl(Text(a, "PublicUrl"), Text(b, "PublicUrl"));
}
