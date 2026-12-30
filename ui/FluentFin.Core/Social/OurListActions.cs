using FluentFin.Core.Services;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social;

/// <summary>"Add to our list" in a title's menu: with one friend it adds at once; with more, the menu asks whose list.</summary>
public static class OurListActions
{
	public const string MenuText = "Add to our list";

	public const string CouldNotRead = "Nixie couldn't read this title from the server, so it wasn't added. Try again in a moment.";

	/// <summary>The friends a list can be kept with now, by name; empty while Friends is off, and the menu then offers nothing.</summary>
	public static IReadOnlyList<ItemMenuChoice> Friends(FriendPresence? lists, FriendInbox? inbox) =>
		lists is null || inbox is null ? [] : [.. inbox.Recipients().Where(lists.CanList).Select(f => new ItemMenuChoice(f.Id, f.Name))];

	/// <summary>The menu line's detail: what the first title of a list does.</summary>
	public static string DetailFor(IReadOnlyList<ItemMenuChoice> friends) =>
		friends is [var one] ? $"The list you keep with {one.Name}. The first title asks {one.Name} to keep it with you." : "The list you keep with a friend. The first title asks them to keep it with you.";

	/// <summary>Adds a title and gives what to say: what became of the title, and of the list when this began it, joined it or asks for it again.</summary>
	public static async Task<string> AddAsync(FriendPresence lists, InboxAddress friend, PackTitle title)
	{
		var added = await lists.AddToListAsync(friend, title).ConfigureAwait(false);
		var said = (added.Title, added.List) switch
		{
			(null, _) => "",
			(OurListAdd.NoId, _) => NoIdText(title.Name),
			(OurListAdd.Added, OurListBegan.Asked) => $"Added {title.Name}. {friend.Name} is asked once whether to keep the list with you.",
			(OurListAdd.Added, OurListBegan.Joined) => $"Added {title.Name}. You and {friend.Name} keep this list together now.",
			(OurListAdd.Added, _) => $"Added {title.Name} to your list with {friend.Name}.",
			(var there, OurListBegan.Asked) => $"{Not(there)} {friend.Name} is asked again whether to keep the list with you.",
			(var there, OurListBegan.Joined) => $"You and {friend.Name} keep this list together now. {Not(there)}",
			(var there, _) => Not(there),
		};
		return $"{said} {added.Problem}".Trim();

		string Not(OurListAdd? why) => why is OurListAdd.Full ? $"Our list is full, so {title.Name} wasn't added: {SharedList.MaxTitles} titles at most. Remove one first." : $"{title.Name} is already on our list.";
	}

	private static string NoIdText(string? name) => $"{name} can't go on our list: it has no public id a friend's Nixie could find it by.";

	/// <summary>The menu's command: reads the title's shared ids when the card came without them, adds it, and says so in the window's notice.</summary>
	public static async Task RunAsync(BaseItemDto? dto, string? friendId, FriendPresence? lists, FriendInbox? inbox, Func<Guid, Task<BaseItemDto?>> getItem)
	{
		if (lists is null || inbox?.Recipients().Where(f => friendId is null || f.Id == friendId).ToList() is not [var friend, ..])
		{
			ItemUserData.Say(FriendPresence.ListOffText);
			return;
		}

		if (!await SharedIds.ReadAsync(dto, getItem))
		{
			ItemUserData.Say(CouldNotRead);
			return;
		}

		ItemUserData.Say(FriendSuggest.TitleOf(dto) is { } title ? await AddAsync(lists, friend, title)
			: NoIdText(dto?.Name));
	}
}
