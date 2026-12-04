using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S1; the review's Major 4): two windows of the app share one saved native session, and its refresh token is spent
/// at every refresh. So a refresh of a kept session runs under a lock both windows take (named after the saved entry, nothing readable in
/// the name), and first reads the saved pair again from the settings file: when the other window refreshed already, its new pair is taken
/// over (this window's profile stays) and, while it is fresh, nothing is sent; otherwise the refresh goes with the newest refresh token
/// and its pair is saved before the lock is let go. One window's refresh never ends the other's session.
/// </summary>
public sealed partial class SiloSessions
{
	/// <summary>How long a refresh waits for another window's to end before it goes on without the lock (logged).</summary>
	internal TimeSpan CrossWindowWait { get; set; } = TimeSpan.FromSeconds(30);

	/// <summary>Tests: their own lock names, so tests running side by side never share one.</summary>
	internal string CrossWindowScope { get; set; } = "Nixie";

	private string CrossWindowName(string siloUrl, string? savedName) =>
		"Local\\" + CrossWindowScope + ".SiloSession." + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
			siloUrl.Trim().TrimEnd('/').ToLowerInvariant() + "|" + (savedName ?? "").Trim().ToLowerInvariant())))[..32];

	/// <summary>The lock both windows take around a kept session's refresh and its save; null when it can't be had (logged, the refresh goes on).</summary>
	private async Task<IDisposable?> CrossWindowAsync(string siloUrl, string? savedName)
	{
		if (!OperatingSystem.IsWindows())
		{
			return null;
		}

		Semaphore? gate = null;
		try
		{
			gate = new Semaphore(1, 1, CrossWindowName(siloUrl, savedName));
			var wait = CrossWindowWait;
			var held = gate;
			if (await Task.Run(() => held.WaitOne(wait)).ConfigureAwait(false))
			{
				return new Held(gate);
			}

			_logger.LogWarning("[silo] another window held the native session's refresh too long; this one goes on");
			gate.Dispose();
			return null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or PlatformNotSupportedException)
		{
			_logger.LogInformation("[silo] the windows' refresh lock couldn't be had ({Error}); this refresh goes on", ex.GetType().Name);
			gate?.Dispose();
			return null;
		}
	}

	private sealed class Held(Semaphore gate) : IDisposable
	{
		public void Dispose()
		{
			try
			{
				gate.Release();
			}
			catch (SemaphoreFullException)
			{
			}

			gate.Dispose();
		}
	}

	/// <summary>
	/// The saved entry's pair as the settings file holds it now (another window may have refreshed it), when it is not
	/// <paramref name="mine"/>'s: <paramref name="mine"/> with that pair (its profile stays: the pair is the account's). Null when the file
	/// has the same pair, none, or can't be read.
	/// </summary>
	private SiloKept? NewerOnDisk(SavedServer server, SavedUser user, SiloKept mine)
	{
		if (_local?.ReadSettingFromDisk(SettingKeys.Servers.Name) is not JsonArray servers)
		{
			return null;
		}

		foreach (var saved in servers.OfType<JsonObject>())
		{
			if (!IsNodeOf(saved, server) || saved["Users"] is not JsonArray users)
			{
				continue;
			}

			foreach (var entry in users.OfType<JsonObject>())
			{
				if (Text(entry, "Username") is not { } name || !SavedSignIns.SameUserName(name, user.Username) || Text(entry, "Silo") is not { Length: > 0 } blob)
				{
					continue;
				}

				byte[] bytes;
				try
				{
					bytes = Convert.FromBase64String(blob);
				}
				catch (FormatException)
				{
					return null;
				}

				// 1.11.1 (the review's Minor 1): only a newer pair (by its refresh count within the sign-in), and its count and sign-in come with it
				return Read(new SavedUser { Username = name, Silo = bytes }) is { RefreshToken.Length: > 0 } disk && disk.RefreshToken != mine.RefreshToken && IsNewer(disk, mine)
					? mine with { AccessToken = disk.AccessToken, RefreshToken = disk.RefreshToken, AccessExpires = disk.AccessExpires, AccessIssued = disk.AccessIssued, Rotation = disk.Rotation, Lineage = disk.Lineage }
					: null;
			}
		}

		return null;
	}

	// the saved server in the file: by its id when it has one, else by its addresses
	private static bool IsNodeOf(JsonObject node, SavedServer server) =>
		server.Id.Length > 0 ? string.Equals(Text(node, "Id"), server.Id, StringComparison.OrdinalIgnoreCase)
			: SameUrl(Text(node, "SiloUrl"), server.SiloUrl) || SameUrl(Text(node, "LocalUrl"), server.LocalUrl) || SameUrl(Text(node, "PublicUrl"), server.PublicUrl);

	private static string? Text(JsonObject node, string name) =>
		node[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

	/// <summary>The entry in memory holds <paramref name="session"/> (taken over from the file, which has it already): nothing written.</summary>
	private void KeepInMemory(SavedUser user, SiloKept session)
	{
		try
		{
			user.Silo = Protect(JsonSerializer.Serialize(session, s_json));
		}
		catch (Exception ex)
		{
			_logger.LogInformation("[silo] the session taken over from another window couldn't be kept in memory ({Error})", ex.GetType().Name);
		}
	}
}
