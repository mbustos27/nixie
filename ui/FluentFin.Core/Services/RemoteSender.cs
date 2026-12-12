using System.Security.Cryptography;
using System.Text;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.14.5 (remote): who sent a remote command, and whether this app takes it. Jellyfin up to 10.11 sends any account's
/// Play, Playstate and GeneralCommand to any session without checking who owns it (advisory GHSA-4vx8-xhc9-qg6x, fixed in 12.0),
/// so the app checks the sender itself (briefs\remote-sessions-plan.md, section 5 item 0):
/// <list type="bullet">
/// <item>a command whose <c>ControllingUserId</c> names another account is dropped, on every server;</item>
/// <item>a command with no known sender is dropped on servers below 12, which never checked who may send it. A
/// <c>DisplayMessage</c> never has a known sender there: 10.11's <c>/Message</c> carries an id that is not the sender's
/// (checked live, the plan's section 2);</item>
/// <item>the signed-in account's own phone or web app keeps working: its commands carry this account's id.</item>
/// </list>
/// Everything else the socket brings (library changes, SyncPlay, keep-alives) is not a remote command and passes untouched.
/// </summary>
public static class RemoteSender
{
	/// <summary>The first Jellyfin major version that checks who may control a session.</summary>
	public const int ChecksOwnershipFromMajor = 12;

	public enum Verdict
	{
		/// <summary>Not a remote command, or one this account sent (or a 12+ server vouched for).</summary>
		Take,
		/// <summary>A command whose sender is another account: dropped on every server.</summary>
		FromAnotherAccount,
		/// <summary>A command with no known sender on a server below 12: dropped.</summary>
		UnknownSender,
		/// <summary>A command with no known sender, and the server's version is not known yet: ask it, then judge again.</summary>
		NeedsServerVersion,
	}

	/// <summary>Whether <paramref name="message"/> is a remote command, and if so its sender's id as sent (null when it names none).</summary>
	public static bool IsRemoteCommand(IOutboundWebSocketMessage message, out string? sender, out bool isDisplayMessage)
	{
		isDisplayMessage = false;
		switch (message)
		{
			case PlayMessage play:
				sender = play.Data?.ControllingUserId?.ToString();
				return true;
			case PlaystateMessage playstate:
				sender = playstate.Data?.ControllingUserId?.ToString();
				return true;
			case GeneralCommandMessage general:
				sender = general.Data?.ControllingUserId?.ToString();
				isDisplayMessage = general.Data?.Name == GeneralCommand_Name.DisplayMessage;
				return true;
			default:
				sender = null;
				return false;
		}
	}

	/// <summary>
	/// What to do with <paramref name="message"/> for the signed-in account <paramref name="me"/>. <paramref name="serverMajor"/> is the
	/// server's major version, null while it is not known (see <see cref="Verdict.NeedsServerVersion"/>).
	/// </summary>
	public static Verdict Judge(IOutboundWebSocketMessage message, Guid me, int? serverMajor)
	{
		if (!IsRemoteCommand(message, out var sent, out var isDisplayMessage))
		{
			return Verdict.Take;
		}

		var sender = Parse(sent);
		if (sender is { } someone && someone != me)
		{
			return Verdict.FromAnotherAccount;
		}

		// this account's own command; a message's id can't be trusted (below 12 it is not the sender's), so it counts as no sender
		if (sender is not null && !isDisplayMessage)
		{
			return Verdict.Take;
		}

		return serverMajor switch
		{
			null => Verdict.NeedsServerVersion,
			>= ChecksOwnershipFromMajor => Verdict.Take,
			_ => Verdict.UnknownSender,
		};
	}

	/// <summary>The sender's id, or null when the message names none (missing, empty, or all zeros).</summary>
	public static Guid? Parse(string? sent) => Guid.TryParse(sent, out var id) && id != Guid.Empty ? id : null;

	/// <summary>The major version from a Jellyfin version text ("10.11.11", "12.0.0-rc1"), null when there is none.</summary>
	public static int? MajorOf(string? version)
	{
		var first = version?.Split('.', 2)[0];
		return int.TryParse(first, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var major) ? major : null;
	}

	/// <summary>The command's kind for a log line ("Playstate:Pause"), with no names or ids.</summary>
	public static string Describe(IOutboundWebSocketMessage message) => message switch
	{
		PlayMessage play => $"Play:{play.Data?.PlayCommand}",
		PlaystateMessage playstate => $"Playstate:{playstate.Data?.Command}",
		GeneralCommandMessage general => $"GeneralCommand:{general.Data?.Name}",
		_ => message.GetType().Name,
	};

	/// <summary>A short, one-way tag of a sender for a log line (6 hex digits of its SHA-256), so a log never holds an account's id.</summary>
	public static string ShortHash(string? sent)
	{
		if (Parse(sent) is not { } id)
		{
			return "none";
		}

		var hash = SHA256.HashData(Encoding.ASCII.GetBytes(id.ToString("N")));
		return Convert.ToHexStringLower(hash.AsSpan(0, 3));
	}
}
