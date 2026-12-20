using System.Net;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Tests.Punch;

/// <summary>A fact that runs only when asked for (<c>NIXIE_LIVE_STUN=1</c>): it asks the two default public STUN servers, which see this PC's IP address.</summary>
public sealed class LiveStunFactAttribute : FactAttribute
{
	public LiveStunFactAttribute()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_LIVE_STUN") != "1")
		{
			Skip = "the opt-in live check of the default STUN servers (NIXIE_LIVE_STUN=1): they see this PC's IP";
		}
	}
}

/// <summary>
/// Nixie 1.20 (hole punching), live: the default STUN servers (Google and Cloudflare) are asked once, from one real socket, as the Test button does. It
/// reads and prints nothing but the kind of network (the addresses are never written down). Next to the fakes, so a change on their side is seen.
/// </summary>
[Trait("Category", "LiveTrending")] // the release build leaves this category out: it asks the internet
public sealed class LiveStunTests
{
	[LiveStunFact]
	public async Task TheDefaultServers_AnswerARealBindingRequest_FromOneSocket()
	{
		var service = new PunchService(() => true, () => StunServers.Default);
		var report = await NatCheck.RunAsync(service, CancellationToken.None);
		var line = $"live STUN: {report.Kind}, IPv6 {report.IPv6}, answer {(report.Public is null ? "none" : "got an address")}";
		Console.WriteLine(line);
		File.WriteAllText(Environment.GetEnvironmentVariable("NIXIE_LIVE_STUN_OUT") ?? Path.Combine(Path.GetTempPath(), "nixie-live-stun.txt"), line);
		Assert.True(report.Kind is NatKind.Easy or NatKind.Hard or NatKind.OneServer or NatKind.Shared, line); // an answer came: a real STUN reply was read
		Assert.NotNull(report.Public);
		Assert.True(CandidateRules.IsUsable(report.Public.Address, report.Public.Port));
	}
}
