using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): the bridge's server calls (docs/BRIDGE.md §7): <c>connect.server.kind</c>, the <c>server_call</c> event and the
/// <c>server_result</c> command, as the C# types build and read them. A Jellyfin connect is exactly as before (no kind); a Silo one sends no
/// token at all. The ops and error codes are the document's own.
/// </summary>
public sealed partial class BridgeServerCallTests
{
	private static BridgeIdentity Identity(string? kind) => new("http://srv:8096", "server-1", "Home", "aaaaaaaa000000000000000000000001", "alice", "secret-token-123",
		"device-1", "PC", "Nixie", "1.11.0", kind);

	[Fact]
	public void AJellyfinConnect_IsAsBefore_WithNoKind()
	{
		var window = BridgeWindow.Embedded(1311242);
		var before = new BridgeIdentity("http://srv:8096", "server-1", "Home", "aaaaaaaa000000000000000000000001", "alice", "secret-token-123", "device-1", "PC", "Nixie", "1.11.0");
		var connect = BridgeCommands.Connect(before, window);
		Assert.Equal(BridgeCommands.Connect(Identity(null), window).ToJsonString(), connect.ToJsonString());
		Assert.False(connect["server"]!.AsObject().ContainsKey("kind"));
		Assert.Equal("secret-token-123", connect["accessToken"]!.GetValue<string>());
		Assert.Equal("""{"url":"http://srv:8096","id":"server-1","name":"Home"}""", connect["server"]!.ToJsonString());

		// a Jellyfin kind named outright is still a Jellyfin connect, with its token
		var named = BridgeCommands.Connect(Identity(Bridge.ServerKinds.Jellyfin), window);
		Assert.Equal("jellyfin", named["server"]!["kind"]!.GetValue<string>());
		Assert.Equal("secret-token-123", named["accessToken"]!.GetValue<string>());
	}

	[Fact]
	public void ASiloConnect_NamesItsKind_AndCarriesNoToken()
	{
		var connect = BridgeCommands.Connect(Identity(Bridge.ServerKinds.Silo), BridgeWindow.Attached("fluentfin-mpv-1"));
		Assert.Equal("silo", connect["server"]!["kind"]!.GetValue<string>());
		Assert.False(connect.ContainsKey("accessToken"));
		Assert.DoesNotContain("secret-token-123", connect.ToJsonString(), StringComparison.Ordinal);
	}

	[Theory]
	// the review's Major: the token goes only with no kind or exactly "jellyfin"; any other kind (a typo, a later one) gets none
	[InlineData(null, true)]
	[InlineData("jellyfin", true)]
	[InlineData("silo", false)]
	[InlineData("Silo", false)]
	[InlineData("SILO", false)]
	[InlineData("Jellyfin", false)]
	[InlineData("", false)]
	[InlineData("plex", false)]
	public void TheToken_GoesOnlyToAJellyfinConnect(string? kind, bool withToken)
	{
		var connect = BridgeCommands.Connect(Identity(kind), BridgeWindow.Standalone);
		Assert.Equal(withToken, connect.ContainsKey("accessToken"));
		Assert.Equal(withToken, connect.ToJsonString().Contains("secret-token-123", StringComparison.Ordinal));
		Assert.Equal(withToken, BridgeCommands.IsJellyfinKind(kind));
	}

	[Theory]
	// the review's Major: no credential ever goes to the backend in a result
	[InlineData("""{"AccessToken":"abc"}""")]
	[InlineData("""{"User":{"Policy":{},"access_token":"abc"}}""")]
	[InlineData("""{"MediaSources":[{"TranscodingUrl":"/api/v2/stream/s-1?st=x&token=abc"}]}""")]
	[InlineData("""{"MediaSources":[{"Path":"http://silo/x?ApiKey=abc"}]}""")]
	[InlineData("""{"MediaSources":[{"NixieSilo":{"headers":{"Authorization":"Bearer abc"}}}]}""")]
	[InlineData("""{"MediaSources":[{"NixieSilo":{"headers":{"X-Profile-Token":"abc"}}}]}""")]
	[InlineData("""{"MediaSources":[{"RequiredHttpHeaders":{"X-Emby-Token":"abc"}}]}""")]
	[InlineData("""[{"refresh_token":"abc"}]""")]
	public void AResultCarryingACredential_IsNeverBuilt(string json)
	{
		var result = JsonNode.Parse(json);
		Assert.True(BridgeCommands.CarriesCredential(result));
		Assert.Throws<ArgumentException>(() => BridgeCommands.ServerResult(3, result));
	}

	[Theory]
	// a stream's own signed reference is how Silo authorises media without the session's token: it goes
	[InlineData("""{"MediaSources":[{"TranscodingUrl":"http://127.0.0.1:8290/api/v2/stream/s-1?st=abc","NixieSilo":{"headers":{"X-Stream-Hint":"v"}}}]}""")]
	[InlineData("""{"Id":"02c00103db0400000000000000000000","Name":"Token Ring","Overview":"a token= of love","AccessTokenless":true}""")]
	[InlineData("""{"Token":""}""")]
	[InlineData("null")]
	public void AResultWithoutACredential_IsBuilt(string json)
	{
		var result = JsonNode.Parse(json);
		Assert.False(BridgeCommands.CarriesCredential(result));
		Assert.Equal(true, BridgeCommands.ServerResult(3, result)["ok"]!.GetValue<bool>());
	}

	[Fact]
	public void AFailuresMessage_IsRedacted()
	{
		var failed = BridgeCommands.ServerFailure(9, new BridgeServerError(Bridge.ServerErrors.ServerUnreachable, "GET /api/v2/stream/s-1?st=abc123 failed"));
		Assert.DoesNotContain("abc123", failed.ToJsonString(), StringComparison.Ordinal);
	}

	[Fact]
	public void AServerCall_ReadsAsTheBackendSendsIt()
	{
		const string line = """{"event":"server_call","data":{"callId":12,"op":"get_play_info","args":{"itemId":"02c00103db0400000000000000000000","body":{}},"timeoutMs":20000}}""";
		var node = JsonNode.Parse(line)!;
		var ev = new BridgeEvent(node["event"]!.GetValue<string>(), node["data"]);
		Assert.Equal(Bridge.Events.ServerCall, ev.Name);
		var call = ev.DataAs<BridgeServerCall>()!;
		Assert.Equal(12, call.CallId);
		Assert.Equal(Bridge.ServerOps.GetPlayInfo, call.Op);
		Assert.Equal("02c00103db0400000000000000000000", call.Args!["itemId"]!.GetValue<string>());
		Assert.True(call.IsValid);
		Assert.DoesNotContain("02c00103", call.ToString(), StringComparison.Ordinal); // never the args in a log

		Assert.False((call with { CallId = 0 }).IsValid);
		Assert.False((call with { TimeoutMs = 999 }).IsValid);
		Assert.False((call with { TimeoutMs = 120_001 }).IsValid);
		Assert.False((call with { Op = "" }).IsValid);
	}

	[Fact]
	public void AServerResult_IsBuiltAsDocumented()
	{
		var ok = BridgeCommands.ServerResult(12, new JsonObject { ["MediaSources"] = new JsonArray() });
		Assert.Equal("""{"callId":12,"ok":true,"result":{"MediaSources":[]}}""", ok.ToJsonString());
		Assert.Equal("""{"callId":13,"ok":true,"result":null}""", BridgeCommands.ServerResult(13, null).ToJsonString());

		var busy = BridgeCommands.ServerFailure(14, new BridgeServerError(Bridge.ServerErrors.Busy, Status: 429, RetryAfterMs: 5000));
		Assert.Equal("""{"callId":14,"ok":false,"error":{"code":"busy","status":429,"retryAfterMs":5000}}""", busy.ToJsonString());
		Assert.Equal("""{"callId":15,"ok":false,"error":{"code":"unknown_op"}}""", BridgeCommands.ServerFailure(15, new BridgeServerError(Bridge.ServerErrors.UnknownOp)).ToJsonString());

		Assert.True(JsonSerializer.Deserialize<BridgeServerResultAck>("""{"accepted":true}""", Bridge.JsonOptions)!.Accepted);
		Assert.False(JsonSerializer.Deserialize<BridgeServerResultAck>("""{"accepted":false}""", Bridge.JsonOptions)!.Accepted);
	}

	[Fact]
	public void TheHello_SaysWhetherTheBackendTakesSilo()
	{
		var old = JsonSerializer.Deserialize<BridgeHello>("""{"protocol":1,"backend":"jellyfin-mpv-shim","version":"2.9","bridge":"1"}""", Bridge.JsonOptions)!;
		Assert.True(old.Accepts(Bridge.ServerKinds.Jellyfin));
		Assert.False(old.Accepts(Bridge.ServerKinds.Silo)); // an older backend is never connected as Silo

		var now = JsonSerializer.Deserialize<BridgeHello>("""{"protocol":1,"backend":"jellyfin-mpv-shim","version":"2.9","bridge":"1","serverKinds":["jellyfin","silo"]}""", Bridge.JsonOptions)!;
		Assert.True(now.Accepts(Bridge.ServerKinds.Silo));
		Assert.False(now.Accepts("plex"));
	}

	// ---- the document's own lists ----

	private static string Section7()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var path = Path.Combine(dir.FullName, "docs", "BRIDGE.md");
			if (File.Exists(path))
			{
				var text = File.ReadAllText(path);
				var start = text.IndexOf("## 7. Server calls", StringComparison.Ordinal);
				Assert.True(start >= 0, "BRIDGE.md has no §7");
				return text[start..];
			}
		}

		throw new FileNotFoundException("docs/BRIDGE.md");
	}

	[GeneratedRegex(@"^\| `([a-z_]+)` \|", RegexOptions.Multiline)]
	private static partial Regex FirstCell();

	private static List<string> TableAfter(string text, string heading)
	{
		var at = text.IndexOf(heading, StringComparison.Ordinal);
		Assert.True(at >= 0, heading);
		var next = text.IndexOf("\n### ", at + heading.Length, StringComparison.Ordinal);
		var section = next < 0 ? text[at..] : text[at..next];
		return [.. FirstCell().Matches(section).Select(m => m.Groups[1].Value)];
	}

	[Fact]
	public void TheOps_AreTheDocuments()
	{
		Assert.Equal(TableAfter(Section7(), "### Ops").Order(StringComparer.Ordinal), Bridge.ServerOps.All.Order(StringComparer.Ordinal));
	}

	[Fact]
	public void TheErrorCodes_AreTheDocuments()
	{
		var documented = TableAfter(Section7(), "### Errors");
		var ours = Bridge.ServerErrors.FromUi.Concat([Bridge.ServerErrors.Timeout, Bridge.ServerErrors.Retired]);
		Assert.Equal(documented.Order(StringComparer.Ordinal), ours.Order(StringComparer.Ordinal));
	}
}
