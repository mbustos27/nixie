using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social): "Suggest to a friend" on a film's or show's menu. It signs a one-title suggestion on this PC and copies it; the user
/// pastes it to a friend in their own chat. Nothing is sent by Nixie, and nothing in it names a server.
/// </summary>
public static class FriendSuggest
{
	public const string MenuText = "Suggest to a friend";

	public const string MenuDetail = "Copies a suggestion you can paste to a friend. They read it on their Friends page.";

	/// <summary>The menu's line: with the friend inbox on and somebody to send to, it is sent (1.21).</summary>
	public static string DetailNow => Inbox.FriendInbox.App?.Recipients().Count > 0 ? "Sends it to a friend, or copies it to paste." : MenuDetail;

	/// <summary>The title for a pack, by the ids every server shares; null for anything but a film or show with at least one id.</summary>
	public static PackTitle? TitleOf(BaseItemDto? dto)
	{
		var kind = dto?.Type switch
		{
			BaseItemDto_Type.Movie => PackTitle.Movie,
			BaseItemDto_Type.Series => PackTitle.Show,
			_ => null,
		};
		if (kind is null || string.IsNullOrWhiteSpace(dto?.Name))
		{
			return null;
		}

		var title = new PackTitle(kind, SuggestionPack.CleanTitle(dto.Name) is { Length: > 0 } name ? name : dto.Name!, dto.ProductionYear,
			Id(dto, "Tmdb"), Id(dto, "Imdb"), Id(dto, "Tvdb"));
		return title.HasId ? title : null;
	}

	private static string? Id(BaseItemDto dto, string key) => IndexEntry.ProviderId(dto, key) is { Length: > 0 and <= 20 } id && id.All(c => char.IsAsciiLetterOrDigit(c)) ? id : null;

	/// <summary>The text to copy for the title, and what to tell the user. The text is null when nothing can be copied.</summary>
	public static (string? Text, string Message) Make(BaseItemDto? dto, SocialStore store, DateTimeOffset now, string? note = null)
	{
		if (TitleOf(dto) is not { } title)
		{
			return (null, "This one can't be suggested: it has no shared ids.");
		}

		using var me = store.Identity(FriendsViewModel.DefaultName);
		var pack = SuggestionPack.Create([title], note, now);
		return (pack.Encode(me), $"Copied a suggestion for {title.Name}. Paste it to a friend.");
	}

	/// <summary>Makes the suggestion, hands the text to <paramref name="copy"/>, and says what happened in the window's notice.</summary>
	public static void Run(BaseItemDto? dto, SocialStore store, Action<string> copy, TimeProvider? time = null, string? note = null)
	{
		string? text;
		string message;
		try
		{
			(text, message) = Make(dto, store, (time ?? TimeProvider.System).GetUtcNow(), note);
		}
		catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
		{
			ItemUserData.Say("Nixie couldn't use this PC's friend key, so nothing was copied. Open Friends to check your code.");
			return;
		}

		if (text is not null)
		{
			try
			{
				copy(text);
			}
			catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
			{
				message = "Nixie couldn't use the clipboard, so nothing was copied. Try again.";
			}
		}

		ItemUserData.Say(message);
	}
}
