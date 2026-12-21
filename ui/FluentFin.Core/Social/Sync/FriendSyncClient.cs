using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Sync;

/// <summary>One sealed value read from this PC's box, and how much longer the relay keeps it (by the relay's own clock).</summary>
public sealed record SlotRow(long Id, string Body, TimeSpan Left);

public sealed record SlotPage(IReadOnlyList<SlotRow> Slots, bool More);

/// <summary>Nixie 1.21 (friend sync): the relay's slot calls (tools/friend-inbox/src/friends/slots.js), signed and sent the way <see cref="InboxClient"/> does.</summary>
public sealed class FriendSyncClient(InboxClient relay, InboxIdentity me)
{
	/// <summary>The slot's name on the relay: the kind, id and recipient under this device's own secret, so the relay can't tell a watchlist from a presence.</summary>
	public static string Tag(InboxIdentity me, ValueKind kind, string id, InboxAddress to) =>
		Convert.ToHexString(HMACSHA256.HashData(me.ExportSeed(), Encoding.UTF8.GetBytes($"nixie-slot|{kind}|{id}|{to.BoxHash}")), 0, 16).ToLowerInvariant();

	/// <summary>Lets the owner of box <paramref name="writer"/> write to this PC's box.</summary>
	public Task<InboxCall<bool>> GrantAsync(string writer, CancellationToken ct = default) => DoAsync(HttpMethod.Put, $"/grant/{me.Me.BoxHash}/{writer}", ct);

	/// <summary>Takes that back; the relay deletes what they left here.</summary>
	public Task<InboxCall<bool>> RevokeAsync(string writer, CancellationToken ct = default) => DoAsync(HttpMethod.Delete, $"/grant/{me.Me.BoxHash}/{writer}", ct);

	public Task<InboxCall<bool>> WriteAsync(string box, string tag, TimeSpan keep, string sealedText, CancellationToken ct = default) =>
		DoAsync(HttpMethod.Put, $"/slot/{box}/{tag}/{(int)keep.TotalSeconds}", ct, sealedText);

	public Task<InboxCall<bool>> TakeBackAsync(string box, string tag, CancellationToken ct = default) => DoAsync(HttpMethod.Delete, $"/slot/{box}/{tag}", ct);

	/// <summary>Empties this device's own box: who was let in, what they left, and waiting packs.</summary>
	public Task<InboxCall<bool>> WipeAsync(CancellationToken ct = default) => DoAsync(HttpMethod.Delete, $"/me/{me.Me.BoxHash}", ct);

	public async Task<InboxCall<SlotPage>> ReadAsync(long since, CancellationToken ct = default)
	{
		using var request = relay.Make(HttpMethod.Get, $"/slot/{me.Me.BoxHash}?since={since}");
		return await relay.SendAsync(request, body =>
		{
			using var doc = JsonDocument.Parse(body);
			var now = doc.RootElement.GetProperty("now").GetInt64();
			return new SlotPage([.. doc.RootElement.GetProperty("slots").EnumerateArray().Take(InboxClient.MaxRows).Select(s =>
				new SlotRow(s.GetProperty("id").GetInt64(), s.GetProperty("body").GetString() ?? "", LeftOf(s.GetProperty("expires").GetInt64(), now)))],
				doc.RootElement.GetProperty("more").GetBoolean());
		}, ct);
	}

	private async Task<InboxCall<bool>> DoAsync(HttpMethod method, string path, CancellationToken ct, string? body = null)
	{
		using var request = relay.Make(method, path, body is null ? null : Encoding.ASCII.GetBytes(body));
		return await relay.SendAsync(request, _ => true, ct);
	}

	/// <summary>At most the 30 days a slot can last, whatever the relay says.</summary>
	private static TimeSpan LeftOf(long expires, long now) => TimeSpan.FromMilliseconds(Math.Clamp((double)expires - now, 0, FriendSync.Keep.TotalMilliseconds));
}
