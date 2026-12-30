using System.Text.Json;
using System.Text.Json.Nodes;

namespace FluentFin.Core.Social;

/// <summary>Where the side that follows is with the leader's title.</summary>
public enum PartyPlace
{
	/// <summary>Not watching it: nothing open, or left.</summary>
	None,

	/// <summary>Finding, starting or loading it, or its stream has run dry.</summary>
	Loading,

	/// <summary>Watching it.</summary>
	Watching,

	/// <summary>It isn't in this library, or not shown to this profile (which of the two is never said).</summary>
	Missing,

	/// <summary>Watching something else, and asked whether to switch.</summary>
	Asked,
}

/// <summary>
/// After 1.23.11 (docs/WATCH-TOGETHER.md, "Both sides"): "this is me", from either side, every few seconds and at each change. It says that this Nixie
/// knows the messages of this file, and, from the side that follows, where it is. An older Nixie ignores it.
/// </summary>
/// <param name="Epoch">Which lead this is about (<see cref="LinkState.Epoch"/>).</param>
/// <param name="Drift">How far this player is from the leader's (negative: behind); zero when not in step.</param>
public sealed record LinkMe(int Version, PartyPlace Place, long Epoch, TimeSpan Drift);

/// <summary>
/// The side that follows paused, played or moved the video itself: what it asks of the leader, whose player does it and whose next state says so
/// (<see cref="LinkState.Ack"/>). Sent again until that comes; the number only rises, so a copy does nothing.
/// </summary>
public sealed record LinkDo(long Number, long Epoch, bool? Paused, long? PositionTicks, long AtTicks);

/// <summary>The two messages above, written and read. Everything read is type-checked and range-checked, as in <see cref="LinkWire"/>.</summary>
public static class LinkWords
{
	/// <summary>What this Nixie speaks. 1.19 to 1.23.11 say nothing of a version.</summary>
	public const int Version = 2;

	/// <summary>The most any counter of these messages may be: far above any real one, and safe to add to.</summary>
	public const long MaxCount = 1_000_000_000;

	private static readonly TimeSpan MaxDrift = TimeSpan.FromMinutes(10);

	private static readonly (PartyPlace Place, string Word)[] Places =
		[(PartyPlace.None, "none"), (PartyPlace.Loading, "load"), (PartyPlace.Watching, "on"), (PartyPlace.Missing, "miss"), (PartyPlace.Asked, "ask")];

	public static string Me(LinkMe me) => new JsonObject
	{
		["t"] = "me",
		["v"] = me.Version,
		["w"] = Places.First(p => p.Place == me.Place).Word,
		["e"] = me.Epoch,
		["d"] = (long)me.Drift.TotalMilliseconds,
	}.ToJsonString();

	public static LinkMe? ReadMe(JsonElement body)
	{
		if (!LinkWire.TryLong(body, "v", out var version) || version is < 1 or > 1000 || !LinkWire.TryLong(body, "e", out var epoch) || !IsCount(epoch))
		{
			return null;
		}

		var word = LinkWire.Str(body, "w");
		var place = Places.FirstOrDefault(p => p.Word == word).Place; // a word of a newer Nixie: not watching
		var drift = LinkWire.TryLong(body, "d", out var ms) && Math.Abs((double)ms) <= MaxDrift.TotalMilliseconds ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
		return new LinkMe((int)version, place, epoch, drift);
	}

	public static string Do(LinkDo ask)
	{
		var json = new JsonObject { ["t"] = "do", ["n"] = ask.Number, ["e"] = ask.Epoch, ["at"] = ask.AtTicks };
		if (ask.Paused is { } paused)
		{
			json["paused"] = paused;
		}

		if (ask.PositionTicks is { } position)
		{
			json["pos"] = position;
		}

		return json.ToJsonString();
	}

	public static LinkDo? ReadDo(JsonElement body)
	{
		if (!LinkWire.TryLong(body, "n", out var number) || number < 1 || !IsCount(number) || !LinkWire.TryLong(body, "e", out var epoch) || !IsCount(epoch)
			|| !LinkWire.TryLong(body, "at", out var at) || !LinkWire.IsClock(at))
		{
			return null;
		}

		bool? paused = body.TryGetProperty("paused", out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : null;
		long? position = LinkWire.TryLong(body, "pos", out var pos) && pos is >= 0 and <= LinkWire.MaxPositionTicks ? pos : null;
		return paused is null && position is null ? null : new LinkDo(number, epoch, paused, position, at);
	}

	internal static bool IsCount(long value) => value is >= 0 and <= MaxCount;
}
