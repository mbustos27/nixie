using FluentFin.Core.Contracts.Services;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Sockets;

namespace FluentFin.Core.Social.Punch;

/// <summary>What was learned about this PC's addresses: the candidates to offer, the public IPv4 address a STUN server saw (with that server, so the mapping can be checked again later), and a plain-words problem when there is one.</summary>
public sealed record Gathered(List<IPEndPoint> Candidates, IPEndPoint? PublicV4, IPEndPoint? Server, string? Problem, TimeSpan Took)
{
	/// <summary>True when no STUN server answered, so only this PC's own network addresses are known.</summary>
	public bool NoPublic => PublicV4 is null && !Candidates.Any(c => c.AddressFamily == AddressFamily.InterNetworkV6 && CandidateRules.IsGlobalV6(c.Address));
}

/// <summary>
/// Nixie 1.20 (hole punching): the settings and the steps around a direct link: whether it is on, which STUN servers to ask, finding this PC's
/// candidates, and making the two ends of a link. Nothing here contacts anyone while <see cref="Enabled"/> is false.
/// </summary>
public sealed class PunchService(Func<bool> enabled, Func<string> servers)
{
	/// <summary>The service on the person's settings (Settings > Other devices > Direct link).</summary>
	public static PunchService FromSettings(FluentFin.Core.Contracts.Services.ILocalSettingsService settings) =>
		new(() => settings.ReadSetting(FluentFin.Core.Settings.SettingKeys.DirectLink), () => settings.ReadSetting(FluentFin.Core.Settings.SettingKeys.StunServers));

	public bool Enabled => enabled();

	public string ServersText => servers();

	/// <summary>Tests: offer 127.0.0.1 addresses and accept them in codes.</summary>
	internal bool AllowLoopback { get; set; }

	/// <summary>Tests: a made-up network under the sockets.</summary>
	internal Func<IUdpPort>? PortFactory { get; set; }

	internal PunchTiming? HostTiming { get; set; }

	internal PunchTiming? GuestTiming { get; set; }

	internal TimeSpan StunWithin { get; set; } = TimeSpan.FromSeconds(4);

	/// <summary>Tests: what the host's mapping refresh looks like.</summary>
	internal TimeProvider Time { get; set; } = TimeProvider.System;

	/// <summary>Where durations go (a detailed log): how long the address lookup, the test and the punch took. Never an address.</summary>
	public Microsoft.Extensions.Logging.ILogger? Log { get; set; }

	/// <summary>How long the last gathering took (for the detailed log).</summary>
	public TimeSpan LastGatherTook { get; private set; }

	public PunchSocket OpenSocket() => new(PortFactory?.Invoke());

	/// <summary>
	/// Asks the STUN servers (all at once, within a few seconds) what this socket's public address is, and adds this PC's own addresses.
	/// Never throws: a problem is in <see cref="Gathered.Problem"/>.
	/// </summary>
	public async Task<Gathered> GatherAsync(PunchSocket socket, CancellationToken cancel)
	{
		var clock = Stopwatch.StartNew();
		var (good, _) = StunServers.Parse(servers());
		if (good.Count == 0)
		{
			return new Gathered(Local(socket), null, null, PunchText.NoServers, clock.Elapsed);
		}

		var asked = await AskAllAsync(socket, good, StunWithin, cancel).ConfigureAwait(false);
		var v4 = asked.FirstOrDefault(a => a.Mapped.AddressFamily == AddressFamily.InterNetwork);
		var v6 = asked.FirstOrDefault(a => a.Mapped.AddressFamily == AddressFamily.InterNetworkV6);
		var all = new List<IPEndPoint>();
		if (v4.Mapped is not null)
		{
			all.Add(v4.Mapped);
		}

		if (v6.Mapped is not null && CandidateRules.IsGlobalV6(v6.Mapped.Address))
		{
			all.Add(v6.Mapped);
		}

		all.AddRange(Local(socket));
		var keep = all.Distinct().Take(CandidateRules.Max).ToList();
		LastGatherTook = clock.Elapsed;
		Log?.LogDebug("[direct link] address lookup took {Ms} ms: {Servers} STUN answers, {Count} candidates", (long)clock.Elapsed.TotalMilliseconds, asked.Count, keep.Count);
		return new Gathered(keep, v4.Mapped, v4.Server, null, clock.Elapsed);
	}

	/// <summary>This PC's own addresses with the socket's port (and, in a test, a stand-in).</summary>
	private List<IPEndPoint> Local(PunchSocket socket) => LocalOverride?.Invoke(socket.LocalPort) ?? CandidateRules.Local(socket.LocalPort, socket.HasIPv6);

	/// <summary>Tests: this PC's own addresses, made up.</summary>
	internal Func<int, List<IPEndPoint>>? LocalOverride { get; set; }

	/// <summary>Every STUN server's answer (the address it saw this socket at, and which server told us). Servers are asked at the same time; at most two IPv4 and two IPv6 addresses each.</summary>
	internal async Task<List<(IPEndPoint Server, IPEndPoint Mapped)>> AskAllAsync(PunchSocket socket, IEnumerable<(string Host, int Port)> list, TimeSpan within, CancellationToken cancel)
	{
		var resolved = await Task.WhenAll(list.Select(s => StunServers.ResolveAsync(s, TimeSpan.FromSeconds(3), cancel))).ConfigureAwait(false);
		var targets = resolved.SelectMany(r => r).Where(t => t.AddressFamily == AddressFamily.InterNetwork || socket.HasIPv6).ToList();
		var answers = await Task.WhenAll(targets.Select(async t => (Server: t, Mapped: await socket.AskAsync(t, within, cancel).ConfigureAwait(false)))).ConfigureAwait(false);
		return answers.Where(a => a.Mapped is not null).Select(a => (a.Server, a.Mapped!)).ToList();
	}

	/// <summary>The host's side, step one: the socket and the invite with this PC's candidates. The link waits for the friend's answer.</summary>
	public async Task<(PunchedHostLink? Link, WatchInvite? Invite, string? Notice, string? Error)> StartHostAsync(string hostName, SocialIdentity? signer, CancellationToken cancel)
	{
		var socket = OpenSocket();
		try
		{
			var gathered = await GatherAsync(socket, cancel).ConfigureAwait(false);
			if (cancel.IsCancellationRequested)
			{
				socket.Dispose();
				return (null, null, null, null);
			}

			if (gathered.Problem is not null)
			{
				socket.Dispose();
				return (null, null, null, gathered.Problem);
			}

			if (gathered.Candidates.Count == 0)
			{
				socket.Dispose();
				return (null, null, null, "Nixie couldn't find an address for this PC. Check that it is online, then try again.");
			}

			var invite = WatchInvite.CreatePunch(gathered.Candidates.Select(CandidateRules.Format).ToList(), hostName, Time.GetUtcNow());
			if (signer is not null)
			{
				invite = invite.Signed(signer);
			}

			var link = new PunchedHostLink(socket, invite, Time, HostTiming, gathered.Server, gathered.PublicV4, AllowLoopback);
			return (link, invite, gathered.NoPublic ? PunchText.SameNetworkOnly : null, null);
		}
		catch (Exception)
		{
			socket.Dispose();
			return (null, null, null, "Nixie couldn't set up a direct link on this PC. Try again, or use the same server's Watch together.");
		}
	}

	/// <summary>The friend's side: the socket, its candidates, the answer code to send back, and the link already punching.</summary>
	public async Task<(PunchedGuestLink? Link, string? Answer, string? Notice, string? Error)> StartGuestAsync(WatchInvite invite, string myName, CancellationToken cancel)
	{
		var socket = OpenSocket();
		try
		{
			var gathered = await GatherAsync(socket, cancel).ConfigureAwait(false);
			if (cancel.IsCancellationRequested)
			{
				socket.Dispose();
				return (null, null, null, null);
			}

			if (gathered.Problem is not null)
			{
				socket.Dispose();
				return (null, null, null, gathered.Problem);
			}

			var answer = PunchAnswer.Create(gathered.Candidates.Select(CandidateRules.Format).ToList(), myName);
			var link = new PunchedGuestLink(socket, invite, answer.Nonce, Time, GuestTiming, AllowLoopback);
			link.Start();
			return (link, answer.ToCode(invite.Secret), gathered.NoPublic ? PunchText.SameNetworkOnly : null, null);
		}
		catch (Exception)
		{
			socket.Dispose();
			return (null, null, null, "Nixie couldn't set up a direct link on this PC. Try again, or use the same server's Watch together.");
		}
	}
}

public enum NatKind
{
	/// <summary>The same public address and port to both servers: a friend can usually connect.</summary>
	Easy,

	/// <summary>A different port (or address) for each server: the network blocks most direct links.</summary>
	Hard,

	/// <summary>The "public" address is a private or shared one: a carrier network or a VPN.</summary>
	Shared,

	/// <summary>No answer at all.</summary>
	Blocked,

	/// <summary>Only one server answered.</summary>
	OneServer,

	/// <summary>No STUN server could be looked up: this PC may be offline.</summary>
	Offline,

	/// <summary>No STUN server is set.</summary>
	NoServers,
}

/// <summary>What "Test my connection" found, in plain words.</summary>
public sealed record NatReport(NatKind Kind, bool IPv6, IPEndPoint? Public, string Text);

/// <summary>
/// Nixie 1.20 (hole punching): asks two STUN servers from one socket what address and port they see. The same answer from both is an easy NAT (a
/// direct link usually works); a different port for each is a hard one (it usually doesn't); no answer is a network that blocks UDP. The result
/// is said in one plain sentence that tells the person what to do.
/// </summary>
public static class NatCheck
{
	public const string EasyText = "Your network looks fine for direct links. A friend on an ordinary home network should be able to connect; one on a mobile hotspot or a carrier network may not.";
	public const string HardText = "Your network may block direct links. Use the same server's Watch together.";
	public const string HardWithV6Text = "Your network may block direct links over IPv4. A friend who also has IPv6 should still be able to connect; otherwise use the same server's Watch together.";
	public const string SharedText = "This PC looks like it is behind a carrier network or a VPN, which usually blocks direct links. Turn the VPN off and test again, or use the same server's Watch together.";
	public const string BlockedText = "Your network blocks the kind of traffic direct links need. Use the same server's Watch together.";
	public const string OneServerText = "Only one STUN server answered, so Nixie can't tell for sure. A direct link may still work.";
	public const string OfflineText = "Nixie couldn't look up the STUN servers. Check that this PC is online, then test again.";
	public const string NoServersText = PunchText.NoServers;

	public static async Task<NatReport> RunAsync(PunchService service, CancellationToken cancel)
	{
		var (good, _) = StunServers.Parse(service.ServersText);
		if (good.Count == 0)
		{
			return new NatReport(NatKind.NoServers, false, null, NoServersText);
		}

		using var socket = service.OpenSocket();
		var resolved = await Task.WhenAll(good.Select(s => StunServers.ResolveAsync(s, TimeSpan.FromSeconds(3), cancel))).ConfigureAwait(false);
		if (resolved.All(r => r.Count == 0))
		{
			return new NatReport(NatKind.Offline, false, null, OfflineText);
		}

		var answers = await service.AskAllAsync(socket, good, service.StunWithin, cancel).ConfigureAwait(false);
		var v4 = answers.Where(a => a.Mapped.AddressFamily == AddressFamily.InterNetwork).ToList();
		var v6 = answers.Any(a => a.Mapped.AddressFamily == AddressFamily.InterNetworkV6 && CandidateRules.IsGlobalV6(a.Mapped.Address));
		if (answers.Count == 0)
		{
			return new NatReport(NatKind.Blocked, false, null, BlockedText);
		}

		var first = v4.Count > 0 ? v4[0].Mapped : null;
		if (first is not null && CandidateRules.IsPrivateOrShared(first.Address))
		{
			return new NatReport(NatKind.Shared, v6, first, SharedText);
		}

		var servers = v4.Select(a => a.Server.Address).Distinct().Count();
		if (servers < 2)
		{
			return new NatReport(NatKind.OneServer, v6, first, OneServerText);
		}

		return v4.Select(a => a.Mapped).Distinct().Count() == 1
			? new NatReport(NatKind.Easy, v6, first, EasyText)
			: new NatReport(NatKind.Hard, v6, first, v6 ? HardWithV6Text : HardText);
	}
}
