using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S6): the backend's <c>connect</c> follows the sign-in's kind (docs/BRIDGE.md §7): a native Silo sign-in connects it as
/// <c>silo</c> holding no token at all (none is needed); a Jellyfin one is exactly as before, its token required.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class BridgeSiloIdentityTests
{
	[Fact]
	public void ANativeSiloSignIn_ConnectsAsSilo_WithNoToken_AndJellyfinAsBefore()
	{
		var saved = (SessionInfo.BaseUrl, SessionInfo.CurrentUser, SessionInfo.AccessToken, SessionInfo.ServerId);
		try
		{
			SessionInfo.BaseUrl = "http://127.0.0.1:8290";
			SessionInfo.ServerId = "srv";
			SessionInfo.CurrentUser = new UserDto { Id = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), Name = "alice" };
			SessionInfo.AccessToken = "silo-session-token-abc";
			using (SessionInfo.KindForTests(ServerSessionKind.Silo))
			{
				var identity = MpvIdentity.FromSession(null)!;
				Assert.Equal(Bridge.ServerKinds.Silo, identity.ServerKind);
				Assert.Equal("", identity.AccessToken);
				var connect = BridgeCommands.Connect(identity, BridgeWindow.Attached("fluentfin-mpv-1"));
				Assert.DoesNotContain("silo-session-token-abc", connect.ToJsonString(), StringComparison.Ordinal);
				Assert.Equal("silo", connect["server"]!["kind"]!.GetValue<string>());

				SessionInfo.AccessToken = null;
				Assert.NotNull(MpvIdentity.FromSession(null)); // no token is needed on Silo
			}

			using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
			{
				SessionInfo.AccessToken = "jf-token-123456";
				var identity = MpvIdentity.FromSession(null)!;
				Assert.Null(identity.ServerKind);
				Assert.Equal("jf-token-123456", identity.AccessToken);
				Assert.False(BridgeCommands.Connect(identity, BridgeWindow.Attached("fluentfin-mpv-1"))["server"]!.AsObject().ContainsKey("kind"));

				SessionInfo.AccessToken = null;
				Assert.Null(MpvIdentity.FromSession(null)); // a Jellyfin connect still needs its token
			}
		}
		finally
		{
			(SessionInfo.BaseUrl, SessionInfo.CurrentUser, SessionInfo.AccessToken, SessionInfo.ServerId) = saved;
		}
	}
}
