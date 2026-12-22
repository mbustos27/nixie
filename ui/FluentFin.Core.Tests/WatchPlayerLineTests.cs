using System.Net;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21.1: what the player says of a watch party, its end included.</summary>
[Collection("DirectLinkStatics")]
public sealed class WatchPlayerLineTests
{
	[Fact]
	public async Task The_player_says_why_a_party_ended()
	{
		using var host = new WatchTogetherSession(timer: false);
		using var guest = new WatchTogetherSession(timer: false);
		var said = new System.Collections.Concurrent.ConcurrentQueue<string>();
		using var line = new WatchPlayerLine(guest, said.Enqueue);
		Assert.Null(await guest.JoinAsync(host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback), "Alex"));
		host.Leave(null);
		await WatchRelayTests.Until(() => !guest.IsActive);
		await WatchRelayTests.Until(() => said.Contains("The watch party ended: the host's connection closed."));
		Assert.Equal("The watch party ended: the host's connection closed.", said.Last());
	}

	[Fact]
	public void It_is_said_once_and_not_after_the_player_is_left()
	{
		using var session = new WatchTogetherSession(timer: false);
		var said = new List<string>();
		var line = new WatchPlayerLine(session, said.Add);
		session.Leave("never began");
		Assert.Empty(said);
		session.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		session.Leave("The watch party ended because the PC went to sleep.");
		session.Leave("again");
		Assert.Equal(["Waiting for a friend to join…", "The watch party ended because the PC went to sleep."], said);
		session.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		session.Leave(""); // a try that failed: the invite screen says why
		line.Dispose();
		session.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		Assert.Equal(3, said.Count);
	}
}
