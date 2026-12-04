using System.Text.Json;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S7): createEventsSocketTicket's answer (EventsSocketTicket): a single-use ticket for one handshake of the events
/// socket, offered as the subprotocol <c>silo.ticket.&lt;ticket&gt;</c>, never in an address. Its <see cref="ToString"/> never shows the
/// ticket.
/// </summary>
public sealed record SiloEventsTicket(string Ticket, int ExpiresIn, int MaxConnectionSeconds, string Protocol)
{
	public override string ToString() => $"SiloEventsTicket {{ expires_in: {ExpiresIn}, max_connection_seconds: {MaxConnectionSeconds}, protocol: {Protocol} }}";
}

public sealed partial class SiloApi
{
	/// <summary>
	/// Nixie 1.11 (silo, S7) createEventsSocketTicket: <c>POST /api/v2/events/ws-ticket</c> as the profile (<c>X-Profile-Id</c>, and
	/// <c>X-Profile-Token</c> for a PIN profile): a ticket for one handshake of the events socket, good for about 30 s.
	/// </summary>
	public async Task<SiloEventsTicket> EventsTicketAsync(string token, string? profileId, string? profileToken, CancellationToken ct = default)
	{
		using var body = await SendAsync(HttpMethod.Post, "/api/v2/events/ws-ticket", token, profileId: profileId, profileToken: profileToken, ct: ct);
		var root = body.RootElement;
		return new SiloEventsTicket(Text(root, "ticket") is { Length: > 0 } ticket ? ticket : throw new SiloException(SiloFailure.Malformed, 200),
			Number(root, "expires_in") ?? 30, Number(root, "max_connection_seconds") ?? 0, Text(root, "protocol") ?? "");
	}
}
