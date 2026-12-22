using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>
/// Opt-in (NIXIE_ROWFOCUS_PEER=&lt;an empty folder&gt;, NIXIE_INBOX_RELAY=&lt;a relay on this PC&gt;): the friends behind
/// tools\ui-harness\offscreen\then-122-rowfocus.ps1, until it writes "stop" there. Lists of real shape for the keyboard: four
/// people asking at once (Ava, Ben, Cleo, Dev: whoever's link is put in app-link.txt), and Robin, whose link is in robin.txt,
/// who says yes to whoever asks and then sends three suggestions. Does nothing otherwise.
/// <para>
/// Nixie 1.23 (friend status): Robin then shares what plays (a film) with the app, and each of the four shares being online once the app has added
/// them; Ben's Nixie then goes behind, so Ben is away. What Robin is shown of the app goes into robin-sees.txt (and, once the app
/// took it back, robin-sees-off.txt): the app's own choice in a friend's menu, as it arrives at the other end of the real relay.
/// </para>
/// </summary>
public sealed class RowFocusHarnessPeer
{
	public static readonly string[] Askers = ["Ava", "Ben", "Cleo", "Dev"];

	[Fact]
	public async Task FillTheFriendsPagesLists()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_ROWFOCUS_PEER") is not { Length: > 0 } folder)
		{
			return;
		}

		Assert.True(new Uri(Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!).IsLoopback);
		var robin = await Friend(folder, "Robin");
		await using var one = robin.Inbox;
		var askers = new List<(FriendInbox Inbox, SocialStore Social, FriendPresence Status)>();
		var since = new Dictionary<string, int>(); // when the app added each of the four, in steps; -1 once they share
		var (robinShares, robinSaw) = (false, false);
		foreach (var name in Askers)
		{
			askers.Add(await Friend(folder, name));
		}

		var link = Path.Combine(folder, "app-link.txt");
		var (suggested, asked) = (false, false);
		await File.WriteAllLinesAsync(Path.Combine(folder, "robin.txt"), [FriendLink.ToNixieLink(robin.Inbox.Book!.Me.Me), robin.Inbox.Book.Me.Me.Fingerprint]);
		try
		{
			for (var i = 0; i < 6000 && !File.Exists(Path.Combine(folder, "stop")); i++)
			{
				await Task.Delay(200);
				foreach (var asking in robin.Inbox.Book!.Asking())
				{
					await robin.Inbox.AcceptAsync(asking);
				}

				// Robin waits until the script has seen "Added Robin" (added-seen.txt): the first suggestion's own line was said over it within the moment
				if (!suggested && File.Exists(Path.Combine(folder, "added-seen.txt")) && robin.Inbox.Recipients().FirstOrDefault() is { } app)
				{
					// each with an id of its own: titles without ids count as the same titles, and the second and third were dropped as repeats
					foreach (var (title, id, note) in new[] { ("Electric Ravenmoor", "15429541", "First."), ("Island of Ashford", "3551737", "Second."), ("The Silent Harbor", "949", "Third.") })
					{
						robin.Inbox.Suggest(app, SuggestionPack.Create([new PackTitle(PackTitle.Movie, title, Tmdb: id)], note, DateTimeOffset.UtcNow));
						await Task.Delay(2500); // one at a time: the same titles from one friend count once, and three at once arrived as one
					}

					suggested = true;
					await File.WriteAllTextAsync(Path.Combine(folder, "suggested.txt"), "3");
				}

				if (suggested && !robinShares && robin.Inbox.Recipients().FirstOrDefault() is { } watcher)
				{
					robinShares = true;
					await robin.Status.ShareAsync(watcher, ShareLevel.Watching);
					robin.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(new PackTitle(PackTitle.Movie, "Electric Ravenmoor", Tmdb: "15429541"))));
				}

				if (robinShares && robin.Inbox.Recipients().FirstOrDefault() is { } seen && robin.Status.Of(seen) is { Known: true } sees)
				{
					if (sees.Presence.State != PresenceState.Offline && !robinSaw)
					{
						robinSaw = true;
						await File.WriteAllTextAsync(Path.Combine(folder, "robin-sees.txt"), $"{sees.Presence.State}|{sees.Presence.What?.Title.Name}");
					}
					else if (sees.Presence.State == PresenceState.Offline && robinSaw && !File.Exists(Path.Combine(folder, "robin-sees-off.txt")))
					{
						await File.WriteAllTextAsync(Path.Combine(folder, "robin-sees-off.txt"), "Offline");
					}
				}

				foreach (var (inbox, _, status) in askers)
				{
					// a moment after the app said yes, so its Nixie has let this key in (a write turned away is only tried again after ten minutes)
					var me = inbox.Book!.Me.Me;
					if (inbox.Recipients().FirstOrDefault() is { } added && since.TryAdd(me.Id, i) is var _ && since[me.Id] >= 0 && i - since[me.Id] >= 25)
					{
						since[me.Id] = -1;
						await status.ShareAsync(added, ShareLevel.Online);
						if (me.Name == "Ben")
						{
							status.Active(false); // away two seconds later (AwayIn)
						}
					}
				}

				if (!asked && File.Exists(link))
				{
					var theirs = await File.ReadAllTextAsync(link);
					foreach (var (inbox, _, _) in askers)
					{
						await inbox.AcceptAsync(inbox.Ask(theirs));
					}

					asked = true;
					await File.WriteAllTextAsync(Path.Combine(folder, "asked.txt"), string.Join(",", Askers));
				}
			}
		}
		finally
		{
			await robin.Status.DisposeAsync();
			foreach (var (inbox, _, status) in askers)
			{
				await status.DisposeAsync();
				await inbox.DisposeAsync();
			}
		}
	}

	private static async Task<(FriendInbox Inbox, SocialStore Social, FriendPresence Status)> Friend(string folder, string name)
	{
		var own = Path.Combine(folder, name);
		var settings = new FriendInboxAppTests.Memory();
		settings.SaveSetting(SettingKeys.FriendInboxRelay, Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!);
		settings.SaveSetting(SettingKeys.FriendStatus, true); // these friends turned friend status on; the app under test starts with it off
		var social = new SocialStore(Path.Combine(own, "social.json"), b => b, b => b);
		social.Identity(name).Dispose();
		var inbox = new FriendInbox(settings, social, new FileInboxStore(Path.Combine(own, FileInboxStore.FileName), b => b, b => b), FriendInbox.ClaimFile(own));
		// five of them from one address: the relay takes 300 requests a minute from it. The app under test turns friend status on minutes into
		// its script, and until then turns their writes away: they try again every 8 seconds for the whole run, not after 20 seconds, 2 minutes
		// and then every 10
		var status = new FriendPresence(inbox, new FileStatusStore(Path.Combine(own, FileStatusStore.FileName)), settings)
		{
			Every = TimeSpan.FromSeconds(4),
			Gather = TimeSpan.FromMilliseconds(200),
			AwayIn = TimeSpan.FromSeconds(2),
			RetrySooner = [.. Enumerable.Repeat(TimeSpan.FromSeconds(8), 300)],
		};
		status.Start();
		await inbox.SetEnabledAsync(true);
		Assert.NotNull(inbox.Book);
		return (inbox, social, status);
	}
}
