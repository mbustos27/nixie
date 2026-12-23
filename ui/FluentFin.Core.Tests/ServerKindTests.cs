using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.9.1 (silo): the stand-in paths tell a Silo server (jellycompat-api.md 495-500); a real Jellyfin's do not.</summary>
[Collection(SessionInfoCollection.Name)] // (signs in through SiloFake.SignIn, which sets SessionInfo's statics: one at a time with the other tests that do, or its token turns up in theirs)
public sealed class ServerKindTests
{
	[Fact]
	public void StandInPaths_AreSilo_RealPathsAndNothingAreNot()
	{
		Assert.True(ServerKind.LooksLikeSilo(new BaseItemDto { Path = "/silo/4.mkv" }));
		Assert.True(ServerKind.LooksLikeSilo(new BaseItemDto { MediaSources = [new MediaSourceInfo { Path = "/silo/12.mp4" }] }));
		Assert.False(ServerKind.LooksLikeSilo(new BaseItemDto { Path = "/media/Movies/A Film (2001)/A Film.mkv", MediaSources = [new MediaSourceInfo { Path = "/media/Movies/A Film.mkv" }] }));
		Assert.False(ServerKind.LooksLikeSilo(new BaseItemDto()));
		Assert.False(ServerKind.LooksLikeSilo(new BaseItemDto { Path = "/silo" }));
		Assert.False(ServerKind.LooksLikeSilo(null));
	}

	[Fact]
	public async Task ADetailRead_OfASiloItem_IsNoted_Once()
	{
		ServerKind.ForgetAll();
		using var server = new FakeJellyfin();
		var log = new CoreListLogger<JellyfinClient>();
		var client = await SiloFake.SignIn(server, log);
		var id = Guid.Parse("ffffffff-0000-0000-0000-000000000191");
		server.Respond($"/Items/{id}", 200, $$"""{"Id":"{{id:N}}","Type":"Movie","Name":"A","Path":"/silo/4.mkv","MediaSources":[{"Id":"abc","Path":"/silo/4.mkv"}]}""");

		await client.GetItem(id);
		await client.GetItem(id);

		Assert.True(ServerKind.IsSilo(server.BaseUrl));
		Assert.False(ServerKind.IsSilo("http://another-server:8096"), "per server");
		Assert.Single(log.Entries, x => x.Message.Contains("looks like a Silo server", StringComparison.Ordinal));
		ServerKind.Forget(server.BaseUrl);
		Assert.False(ServerKind.IsSilo(server.BaseUrl));
		ServerKind.ForgetAll();
	}
}
