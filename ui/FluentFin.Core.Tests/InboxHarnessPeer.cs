using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>
/// Opt-in (NIXIE_INBOX_PEER=&lt;an empty folder&gt;, NIXIE_INBOX_RELAY=&lt;a relay on this PC&gt;): two friends with an inbox of their own, for
/// tools\ui-harness\offscreen\then-121-inbox.ps1, until it writes "stop" there. Robin's link is in robin.txt (then the key); Robin says yes to whoever asks and
/// suggests two films of the harness's fake library. Casey asks whoever's link is put in app-link.txt, answers a suggestion by writing its title to
/// casey-got.txt, and sends a watch invite back. Does nothing otherwise.
/// </summary>
public sealed class InboxHarnessPeer
{
	[Fact]
	public async Task BeFriendsWhenAsked()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_INBOX_PEER") is not { Length: > 0 } folder)
		{
			return;
		}

		Assert.True(new Uri(Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!).IsLoopback);
		var robin = await Friend(folder, "Robin");
		var casey = await Friend(folder, "Casey");
		await using var one = robin.Inbox;
		await using var two = casey.Inbox;
		var link = Path.Combine(folder, "app-link.txt");
		var (suggested, asked, invited) = (false, false, false);
		await File.WriteAllLinesAsync(Path.Combine(folder, "robin.txt"), [FriendLink.ToNixieLink(robin.Inbox.Book!.Me.Me), robin.Inbox.Book.Me.Me.Fingerprint]);
		for (var i = 0; i < 6000 && !File.Exists(Path.Combine(folder, "stop")); i++)
		{
			await Task.Delay(200);
			foreach (var asking in robin.Inbox.Book!.Asking())
			{
				await Task.Delay(4000); // as a person would: "Added Robin" is read before Robin's yes brings more
				await robin.Inbox.AcceptAsync(asking);
			}

			if (!suggested && robin.Inbox.Recipients().FirstOrDefault() is { } app)
			{
				robin.Inbox.Suggest(app, SuggestionPack.Create([new PackTitle(PackTitle.Movie, "Electric Ravenmoor", Tmdb: "15429541"), new PackTitle(PackTitle.Movie, "Island of Ashford", Tmdb: "3551737")], "Watch these two.", DateTimeOffset.UtcNow));
				suggested = true;
			}

			if (!asked && File.Exists(link))
			{
				asked = (await casey.Inbox.AcceptAsync(casey.Inbox.Ask(await File.ReadAllTextAsync(link)))).Added;
			}

			if (!invited && casey.Social.Inbox().FirstOrDefault() is { } got)
			{
				await File.WriteAllTextAsync(Path.Combine(folder, "casey-got.txt"), $"{got.Pack.Titles[0].Name}|{got.Pack.Note}");
				using var me = casey.Social.Identity("Casey");
				casey.Inbox.SendWatch(casey.Inbox.Recipients().Single(), WatchInvite.Create("127.0.0.1", 47820, "Casey", DateTimeOffset.UtcNow).Signed(me).ToCode());
				invited = true;
			}
		}
	}

	private static async Task<(FriendInbox Inbox, SocialStore Social)> Friend(string folder, string name)
	{
		var own = Path.Combine(folder, name);
		var settings = new FriendInboxAppTests.Memory();
		settings.SaveSetting(SettingKeys.FriendInboxRelay, Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!);
		var social = new SocialStore(Path.Combine(own, "social.json"), b => b, b => b);
		social.Identity(name).Dispose();
		var inbox = new FriendInbox(settings, social, new FileInboxStore(Path.Combine(own, FileInboxStore.FileName), b => b, b => b), FriendInbox.ClaimFile(own));
		await inbox.SetEnabledAsync(true);
		Assert.NotNull(inbox.Book);
		return (inbox, social);
	}
}
