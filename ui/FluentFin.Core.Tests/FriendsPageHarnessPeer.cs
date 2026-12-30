using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>
/// Opt-in (NIXIE_FRIENDS_PEER=&lt;an empty folder&gt;, NIXIE_INBOX_RELAY=&lt;a relay on this PC&gt;): five friends that do what
/// tools\ui-harness\offscreen\then-124-friends.ps1 tells them, until it writes "stop" there. An order is a file, "Robin.watch.txt", with what it
/// needs in it; it goes once it is done. Everyone says yes to whoever asks, and what each is shown of the app is in "Robin-sees.txt".
/// What their list with the app holds is in "Robin-list.txt": where it stands and the titles' names. Orders: list and unlist (kind|name|tmdb), leave,
/// ask (the app's link), online, away, watch and suggest (kind|name|tmdb|season|episode or note), and rest (nothing plays).
/// Does nothing otherwise.
/// </summary>
public sealed class FriendsPageHarnessPeer
{
	public static readonly string[] Names = ["Robin", "Ava", "Ben", "Cleo", "Dev"];

	private sealed record Friend(string Name, FriendInbox Inbox, SocialStore Social, FriendPresence Status);

	[Fact]
	public async Task DoWhatThePagesScriptSays()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_FRIENDS_PEER") is not { Length: > 0 } folder)
		{
			return;
		}

		Assert.True(new Uri(Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!).IsLoopback);
		var friends = new List<Friend>();
		foreach (var name in Names)
		{
			friends.Add(await Make(folder, name));
		}

		await File.WriteAllTextAsync(Path.Combine(folder, "ready.txt"), string.Join(",", Names));
		var seen = new Dictionary<string, string>();
		try
		{
			for (var i = 0; i < 6000 && !File.Exists(Path.Combine(folder, "stop")); i++)
			{
				await Task.Delay(200);
				foreach (var friend in friends)
				{
					foreach (var asking in friend.Inbox.Book!.Asking())
					{
						await friend.Inbox.AcceptAsync(asking);
					}

					if (friend.Inbox.Recipients().FirstOrDefault() is { } app)
					{
						var status = friend.Status.Of(app);
						var line = status.Known ? $"{status.Presence.State}|{status.Presence.What?.Title.Name}" : "nothing";
						var ours = friend.Status.ListWith(app);
						var list = $"{ours.State}|{string.Join(",", ours.Titles.Select(t => t.Title.Name).Order(StringComparer.Ordinal))}";
						if (seen.GetValueOrDefault(friend.Name + " list") != list)
						{
							seen[friend.Name + " list"] = list;
							await File.WriteAllTextAsync(Path.Combine(folder, $"{friend.Name}-list.txt"), list);
						}

						if (seen.GetValueOrDefault(friend.Name) != line)
						{
							seen[friend.Name] = line;
							await File.WriteAllTextAsync(Path.Combine(folder, $"{friend.Name}-sees.txt"), line);
						}
					}

					foreach (var order in Directory.GetFiles(folder, $"{friend.Name}.*.txt"))
					{
						await Do(friend, Path.GetFileName(order).Split('.')[1], (await File.ReadAllTextAsync(order)).Trim());
						File.Delete(order);
					}
				}
			}
		}
		finally
		{
			foreach (var friend in friends)
			{
				await friend.Status.DisposeAsync();
				await friend.Inbox.DisposeAsync();
			}
		}
	}

	private static async Task Do(Friend friend, string order, string what)
	{
		var parts = what.Split('|');
		if (order == "ask")
		{
			await friend.Inbox.AcceptAsync(friend.Inbox.Ask(what));
			return;
		}

		var app = friend.Inbox.Recipients().First();
		switch (order)
		{
			case "online":
				await friend.Status.ShareAsync(app, ShareLevel.Watching);
				friend.Status.Active(true);
				break;
			case "away":
				await friend.Status.ShareAsync(app, ShareLevel.Watching);
				friend.Status.Active(false); // away two seconds later (AwayIn)
				break;
			case "watch":
				await friend.Status.ShareAsync(app, ShareLevel.Watching);
				var title = new WatchedTitle(new PackTitle(parts[0], parts[1], Tmdb: parts[2]), Number(parts, 3), Number(parts, 4));
				friend.Status.Playing(what, false, () => Task.FromResult<WatchedTitle?>(title));
				break;
			case "rest":
				friend.Status.Playing(null, false, null);
				break;
			case "list":
				await friend.Status.AddToListAsync(app, new PackTitle(parts[0], parts[1], Tmdb: parts[2]));
				break;
			case "unlist":
				await friend.Status.RemoveFromListAsync(app, new PackTitle(parts[0], parts[1], Tmdb: parts[2]));
				break;
			case "leave":
				await friend.Status.LeaveListAsync(app);
				break;
			case "suggest":
				friend.Inbox.Suggest(app, SuggestionPack.Create([new PackTitle(parts[0], parts[1], Tmdb: parts[2])], parts[3], DateTimeOffset.UtcNow));
				break;
		}
	}

	private static int? Number(string[] parts, int at) => at < parts.Length && int.TryParse(parts[at], out var number) ? number : null;

	private static async Task<Friend> Make(string folder, string name)
	{
		var own = Path.Combine(folder, name);
		var settings = new FriendInboxAppTests.Memory();
		settings.SaveSetting(SettingKeys.FriendInboxRelay, Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!);
		settings.SaveSetting(SettingKeys.FriendStatus, true);
		var social = new SocialStore(Path.Combine(own, "social.json"), b => b, b => b);
		social.Identity(name).Dispose();
		var inbox = new FriendInbox(settings, social, new FileInboxStore(Path.Combine(own, FileInboxStore.FileName), b => b, b => b), FriendInbox.ClaimFile(own));
		// five of them from one address, as RowFocusHarnessPeer's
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
		return new Friend(name, inbox, social, status);
	}
}
