using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>
/// Opt-in (NIXIE_ROWFOCUS_PEER=&lt;an empty folder&gt;, NIXIE_INBOX_RELAY=&lt;a relay on this PC&gt;): the friends behind
/// tools\ui-harness\offscreen\then-122-rowfocus.ps1, until it writes "stop" there. Lists of real shape for the keyboard: four
/// people asking at once (Ava, Ben, Cleo, Dev: whoever's link is put in app-link.txt), and Robin, whose link is in robin.txt,
/// who says yes to whoever asks and then sends three suggestions. Does nothing otherwise.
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
		var askers = new List<(FriendInbox Inbox, SocialStore Social)>();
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

				if (!suggested && robin.Inbox.Recipients().FirstOrDefault() is { } app)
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

				if (!asked && File.Exists(link))
				{
					var theirs = await File.ReadAllTextAsync(link);
					foreach (var (inbox, _) in askers)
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
			foreach (var (inbox, _) in askers)
			{
				await inbox.DisposeAsync();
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
