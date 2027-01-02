using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Locks;
using FluentFin.Core.Social.Relay;

namespace FluentFin.Core.Tests;

/// <summary>
/// Opt-in (NIXIE_WATCH_PEER=&lt;an empty folder&gt;, NIXIE_INBOX_RELAY=&lt;a relay on this PC&gt;): one friend, Sam, with an inbox, a watch party and the
/// one-click flow of their own (Direct link off, so every party meets in the relay's room), for tools\ui-harness\offscreen\then-123-watchflow.ps1,
/// until it writes "stop" there. Sam asks whoever's link is put in app-link.txt. Then Sam does what the files say, in order: cmd-N.txt holds one of
/// invite (with a film of the harness's library), invite-plain, invite-hand (a direct invite made the older way), join (the invite that waits),
/// notnow, leave, direct-on, direct-off; done-N.txt gets what came of it. Every
/// line Sam's party says is added to lines.txt, and state.txt has the newest state. Does nothing otherwise.
/// </summary>
public sealed class WatchHarnessPeer
{
	[Fact]
	public async Task BeSamWhenAsked()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_WATCH_PEER") is not { Length: > 0 } folder)
		{
			return;
		}

		var relay = Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!;
		Assert.True(new Uri(relay).IsLoopback);
		var own = Path.Combine(folder, "Sam");
		var settings = new FriendInboxAppTests.Memory();
		settings.SaveSetting(SettingKeys.FriendInboxRelay, relay);
		var social = new SocialStore(Path.Combine(own, "social.json"), b => b, b => b);
		social.Identity("Sam").Dispose();
		await using var inbox = new FriendInbox(settings, social, new FileInboxStore(Path.Combine(own, FileInboxStore.FileName), b => b, b => b), FriendInbox.ClaimFile(own));
		await inbox.SetEnabledAsync(true);
		Assert.NotNull(inbox.Book);
		using var session = new WatchTogetherSession { Relay = WatchRelay.FromInbox(inbox, settings), Player = new WatchRelayTests.FakePlayer() };
		using var flow = new WatchFlow(session, social, inbox);
		using var locks = new WatchLocks(new FileLockStore(Path.Combine(own, FileLockStore.FileName)), inbox, () => "sam"); // 1.26
		locks.Start();
		var gate = new object();
		void Note()
		{
			lock (gate)
			{
				File.AppendAllLines(Path.Combine(folder, "lines.txt"), [session.Status]);
				File.WriteAllText(Path.Combine(folder, "state.txt"), $"{session.IsActive}|{session.IsConnected}|{session.IsRelayed}|{flow.Pending is not null}");
			}
		}

		session.Changed += Note;
		flow.Changed += Note;
		flow.Said += line =>
		{
			lock (gate)
			{
				File.AppendAllLines(Path.Combine(folder, "lines.txt"), [line]);
			}
		};
		Note();
		var link = Path.Combine(folder, "app-link.txt");
		var (asked, next) = (false, 1);
		for (var i = 0; i < 9000 && !File.Exists(Path.Combine(folder, "stop")); i++)
		{
			await Task.Delay(200);
			if (!asked && File.Exists(link))
			{
				asked = (await inbox.AcceptAsync(inbox.Ask(await File.ReadAllTextAsync(link)))).Added;
			}

			var cmd = Path.Combine(folder, $"cmd-{next}.txt");
			if (!File.Exists(cmd))
			{
				continue;
			}

			string verb;
			try
			{
				verb = (await File.ReadAllTextAsync(cmd)).Trim();
			}
			catch (IOException)
			{
				continue; // still being written
			}

			var app = inbox.Recipients().FirstOrDefault();
			var result = verb switch
			{
				"invite" when app is not null => await flow.InviteAsync(app, new WatchTitleRef(false, "tmdb:15429541")) ?? "ok",
				"invite-plain" when app is not null => await flow.InviteAsync(app) ?? "ok",
				"invite-hand" when app is not null => await InviteByHand(session, social, inbox, app),
				"join" => await Join(flow),
				"notnow" => NotNow(flow),
				"leave" => Leave(session),
				"direct-on" => Direct(session, true),
				"lock-ask" when app is not null => locks.Ask(app, new PackTitle(PackTitle.Movie, "Electric Ravenmoor", Tmdb: "15429541"), null).Text, // 1.26
				"lock-end" when locks.Live is [var held, ..] => locks.AskToEnd(held).Text,
				"lock-state" => locks.Live is [var held, ..] ? held.State.ToString() : "none",
				"direct-off" => Direct(session, false),
				_ => "not done",
			};
			await File.WriteAllTextAsync(Path.Combine(folder, $"done-{next}.txt"), result);
			next++;
		}
	}

	private static async Task<string> Join(WatchFlow flow)
	{
		for (var i = 0; i < 150 && flow.Pending is null; i++)
		{
			await Task.Delay(200);
		}

		return flow.Pending is null ? "no invite came" : await flow.JoinAsync() ?? "ok";
	}

	/// <summary>
	/// A direct invite made the older way ("Connect another way", Make a direct invite, Send through the inbox), after direct-on: it has no one-click
	/// mark, so a friend whose Direct link is off can't join it and is told so.
	/// </summary>
	private static async Task<string> InviteByHand(WatchTogetherSession session, SocialStore social, FriendInbox inbox, InboxAddress app)
	{
		using var me = social.Identity("Sam");
		if (await session.HostPunchAsync(me.Name, me) is { } error)
		{
			return error;
		}

		return session.InviteCode is { } code && inbox.TrySendWatch(app, code) == true ? "ok" : "not sent";
	}

	private static string NotNow(WatchFlow flow)
	{
		flow.NotNow();
		return "ok";
	}

	/// <summary>Sam's Direct link, on or off. On: real sockets on this PC, and a STUN list nobody answers (TEST-NET), so the candidates are this PC's own addresses.</summary>
	private static string Direct(WatchTogetherSession session, bool on)
	{
		session.Punch = on ? new FluentFin.Core.Social.Punch.PunchService(() => true, () => "192.0.2.1:3478") { StunWithin = TimeSpan.FromSeconds(2) } : null;
		return "ok";
	}

	private static string Leave(WatchTogetherSession session)
	{
		session.Leave(null);
		return "ok";
	}
}
