using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12 (silo, B5): on a native Silo sign-in, a Nixie collection's "Save as playlist" is "Save as a Silo collection": Silo has no
/// playlists, so the collection, in the order shown, becomes a collection of the profile's own in Silo (<see cref="ISiloCollections"/>),
/// which Silo's own apps show too. It holds films and shows (a show is one title there, not its episodes); episodes are left out and said so.
/// The words never say "Jellyfin" or "your server". A Jellyfin server keeps Save as playlist exactly as before.
/// </summary>
public partial class CollectionViewModel
{
	/// <summary>The button's words on Silo.</summary>
	public const string SaveToSiloWords = "Save as a Silo collection";

	/// <summary>Save goes to Silo's collections (a native Silo sign-in), not the server's playlists.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SaveWords), nameof(SaveTip), nameof(OpenSavedName))]
	public partial bool SavesToSilo { get; private set; }

	/// <summary>The Save button's words and Narrator name: "Save as playlist", or on Silo "Save as a Silo collection".</summary>
	public string SaveWords => SavesToSilo ? SaveToSiloWords : "Save as playlist";

	/// <summary>The Save button's tooltip.</summary>
	// 1.13 (clear): on Jellyfin, that the playlist is the user's alone (CreatePlaylist sends IsPublic false); also Narrator's help text
	public string SaveTip => SavesToSilo ? "Save as a collection of your own in Silo, which Silo's apps show too" : PlaylistTip;

	/// <summary>Nixie 1.13 (clear): the Jellyfin Save's tooltip and help text.</summary>
	public const string PlaylistTip = "Save as a playlist of your own on the server. Only you can see it.";

	/// <summary>The Open link's Narrator name: what it opens.</summary>
	public string OpenSavedName => SavesToSilo ? "Open the collection" : "Open the playlist";

	// a save to Silo that stopped part way: Save again adds the rest to it, never a second collection. Kept on this PC too, beside its id
	// (SavedPlaylists.SiloUnfinished), so it holds after leaving the page and after a restart (1.12 review, Major)
	private Guid? _siloUnfinished;

	/// <summary>What the page says when it opens on a collection whose save to Silo stopped part way.</summary>
	public string SiloUnfinishedText => $"Part of “{Title}” is in your Silo collections. Press {SaveToSiloWords} to add the rest.";

	// LoadNixie's hook: a save left part way (this visit, or kept on this PC) is said when the page opens, and Save adds the rest
	private void SiloOpened(NixieCollection nixie)
	{
		if (!SavesToSilo || !OffersSaveAsPlaylist)
		{
			return;
		}

		_siloUnfinished ??= SavedPlaylists.SiloUnfinished(SavedPlaylists.KeyOf(SessionInfo.ServerId, JellyfinClient.UserId, nixie.Collection.Id));
		if (_siloUnfinished is not null)
		{
			CanSaveAsPlaylist = true;
			PlaylistMessage = SiloUnfinishedText;
		}
	}

	private async Task SaveToSilo(ISiloCollections silo, NixieCollection nixie)
	{
		var ordered = InShownOrder(); // as the cards run (1.12 review, Major: "My rating" too)
		var titles = ordered.Where(SiloCollections.Holds).ToList();
		var episodes = ordered.Count - titles.Count;
		if (titles.Count == 0)
		{
			CanSaveAsPlaylist = false;
			OffersSaveAsPlaylist = false;
			PlaylistMessage = SiloEpisodesOnlyText;
			return;
		}

		CanSaveAsPlaylist = false;
		PlaylistMessage = "Saving to your Silo collections…";
		var key = SavedPlaylists.KeyOf(SessionInfo.ServerId, JellyfinClient.UserId, nixie.Collection.Id);
		var into = _siloUnfinished ?? SavedPlaylists.SiloUnfinished(key);
		if (into is null)
		{
			// saved before (this page left and opened again, another start): that one, not a second copy. An empty one (a save whose answer
			// was lost) is filled instead
			var (before, unknown) = await SiloSavedBefore(silo, Title, key);
			if (unknown)
			{
				// 1.23.9 (the shipped-feature review's 8): it was saved before (its id is kept on this PC) and the list that says
				// whether it is still there couldn't be read: nothing is sent (it made a second copy), and Save stays on
				PlaylistMessage = CouldntCheckText(Title, "Silo collections", SaveToSiloWords);
				CanSaveAsPlaylist = true;
				return;
			}

			if (before is { ChildCount: > 0 })
			{
				SavedPlaylist = before;
				SavedPlaylists.SetSilo(key, before.Id, unfinished: false);
				PlaylistMessage = $"Already in your Silo collections as “{before.Name}”.";
				return;
			}

			into = before?.Id;
		}

		var ids = titles.Take(PlaylistMost).Select(x => x.Id).OfType<Guid>().ToList();
		var saved = await silo.SaveCollectionAsync(Title, ids, into);
		if (saved.Collection is not { } made)
		{
			PlaylistMessage = saved.Code == SiloCollectionSave.NoneFound ? SiloNoneFoundText : SiloRefusal(saved.Status);
			if (into is not null && saved.Status == 404)
			{
				// the one to fill was removed in Silo meanwhile: forgotten, so Save makes a new one (never the same 404 again)
				_siloUnfinished = null;
				SavedPlaylist = null;
				SavedPlaylists.SetSilo(key, null, unfinished: false);
				PlaylistMessage = $"“{Title}” isn't in your Silo collections any more. Press {SaveToSiloWords} to make it again.";
			}

			CanSaveAsPlaylist = true;
			return;
		}

		SavedPlaylists.SetSilo(key, made.Id, saved.Stopped);
		SavedPlaylist = made;
		_siloUnfinished = saved.Stopped ? made.Id : null;
		PlaylistMessage = SiloSavedText(made.Name ?? Title, saved, ids.Count, titles.Count, episodes);
		// the rest can be added; else saved, and a second press makes no second copy. Silo refused the rest (the sign-in ended, the profile may
		// not): not offered now (the page offers it again when it next opens)
		CanSaveAsPlaylist = saved.Stopped && !saved.Refused;
	}

	/// <summary>What Save says when Silo has none of the collection's titles: nothing was made (1.12 review, Minor 2).</summary>
	public static string SiloNoneFoundText => $"Nothing was saved: {LoadMessages.ServerName()} couldn't find any of these titles.";

	/// <summary>
	/// The profile's own Silo collection this one was saved as (by its id, kept on this PC), else an empty one of the profile's own of the same
	/// name (ignoring case and the edges' spaces: a save whose answer was lost); null when there's none, or the list couldn't be read (Save then
	/// makes it). The 1.12 bug hunt's m6: a same-named one that holds titles is another collection (made in Silo's own app), never this one.
	/// </summary>
	/// <returns>
	/// 1.23.9 (the shipped-feature review's 8): <c>Unknown</c> when it was saved before (its id is kept) and the list couldn't be read:
	/// whether that one is still there isn't known, so Save sends nothing (it made a second collection).
	/// </returns>
	private static async Task<(BaseItemDto? Before, bool Unknown)> SiloSavedBefore(ISiloCollections silo, string title, string key)
	{
		if (await silo.OwnCollectionsAsync() is not { } own)
		{
			return (null, SavedPlaylists.Of(key) is not null);
		}

		if (SavedPlaylists.Of(key) is { } saved)
		{
			if (own.FirstOrDefault(x => x.Id == saved) is { } same)
			{
				return (same, false);
			}

			SavedPlaylists.SetSilo(key, null, unfinished: false); // removed in Silo: saved again
		}

		var name = title.Trim();
		return (own.FirstOrDefault(x => (x.ChildCount ?? 0) == 0 && string.Equals(x.Name?.Trim(), name, StringComparison.CurrentCultureIgnoreCase)), false);
	}

	/// <summary>
	/// 1.23.9 (the shipped-feature review's 8): "Nixie couldn't check whether “Heists” is already in your Silo collections, so nothing was
	/// saved. Press Save as a Silo collection to try again." (and "your playlists", "Save as playlist" on a Jellyfin server).
	/// </summary>
	public static string CouldntCheckText(string title, string where, string button) =>
		$"{AppIdentity.Name} couldn't check whether “{title}” is already in your {where}, so nothing was saved. Press {button} to try again.";

	/// <summary>What a collection of episodes only says if Save is pressed anyway (it isn't offered then).</summary>
	public const string SiloEpisodesOnlyText = "This collection holds episodes only. A Silo collection holds films and shows.";

	/// <summary>
	/// What "Save as a Silo collection" did, plainly: "Saved to your Silo collections as “Heists”."; the first 200 of how many; what Silo
	/// couldn't find; what's still to add when Silo stopped part way; and the episodes left out.
	/// </summary>
	public static string SiloSavedText(string title, SiloCollectionSave saved, int sent, int titles, int episodes)
	{
		var server = LoadMessages.ServerName();
		static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
		var notFound = saved.NotFound;
		var holds = saved.Held + saved.Added;
		string text;
		if (saved.Refused)
		{
			// 1.12 review (Minor 4): Silo refused the rest, plainly; never "press Save again" (it would be refused too)
			text = $"Saved {N(holds)} of {N(sent)} titles to your Silo collections as “{title}”. " + (saved.StoppedBy == 401
				? $"{server} refused the rest because your sign-in has ended. Sign in again to add them."
				: $"{server} refused the rest: this profile isn't allowed to add titles to it. Only the server's owner can change that.");
		}
		else if (saved.Stopped)
		{
			text = $"Saved {N(holds)} of {N(sent)} titles to your Silo collections as “{title}”. {server} stopped taking them: press {SaveToSiloWords} again to add the rest.";
		}
		else if (holds == 0)
		{
			text = $"Made “{title}” in your Silo collections, but {server} couldn't find any of its titles.";
			notFound = 0;
		}
		else
		{
			text = sent < titles
				? $"Saved the first {N(sent)} of {N(titles)} titles to your Silo collections as “{title}”: a collection from Nixie holds {N(PlaylistMost)} at most."
				: $"Saved to your Silo collections as “{title}”.";
		}

		if (notFound > 0)
		{
			text += notFound == 1 ? $" 1 title wasn't added: {server} couldn't find it." : $" {N(notFound)} titles weren't added: {server} couldn't find them.";
		}

		if (episodes > 0)
		{
			text += episodes == 1 ? " 1 episode was left out: a Silo collection holds films and shows." : $" {N(episodes)} episodes were left out: a Silo collection holds films and shows.";
		}

		return text;
	}

	/// <summary>Why Silo didn't make the collection, in Nixie's words (never Silo's error page; never "Jellyfin" or "your server").</summary>
	public static string SiloRefusal(int status) => status switch
	{
		401 => "Your sign-in has ended. Sign in again, then save the collection.",
		403 => $"{LoadMessages.ServerName()} doesn't let this profile make collections. Only the server's owner can change that.",
		429 or 503 => $"{LoadMessages.ServerName()} is busy. Try again in a few minutes.",
		// an answer that names no collection: it may have been made (Save again finds it by its name)
		200 or 201 => $"{LoadMessages.ServerName()} answered without saying which collection it made. Look in your Silo collections before saving again.",
		0 => $"Couldn't reach {LoadMessages.ServerName()}. Check the connection, then try again.",
		_ => $"{LoadMessages.ServerName()} didn't make the collection (error {status}). Try again later.",
	};
}

/// <summary>
/// Nixie 1.12 review (silo, B5, Major): beside the id a collection was saved as, whether that save to Silo stopped part way, so Save adds the
/// rest to the same Silo collection after leaving the page and after a restart; cleared when a save finishes, or the collection is forgotten.
/// Kept in the app's settings apart from the saved ids (<see cref="SettingKey"/>'s values stay plain ids, as every Nixie reads them).
/// </summary>
internal static partial class SavedPlaylists
{
	internal const string UnfinishedKey = "SavedAsSiloUnfinished";

	/// <summary>The Silo collection <paramref name="key"/> was saved as when that save stopped part way; null when it finished (or none).</summary>
	public static Guid? SiloUnfinished(string key) => Read(UnfinishedKey, key) is { } left && left == Of(key) ? left : null;

	/// <summary>Keeps the Silo collection <paramref name="key"/> was saved as (null forgets it), and whether its save stopped part way.</summary>
	public static void SetSilo(string key, Guid? id, bool unfinished)
	{
		Set(key, id);
		Write(UnfinishedKey, key, unfinished ? id : null);
	}

	private static Guid? Read(string setting, string key)
	{
		try
		{
			return Settings()?.ReadSettingRaw(setting) is System.Text.Json.Nodes.JsonObject map && map[key] is { } value &&
				Guid.TryParse(value.GetValue<string>(), out var id) ? id : null;
		}
		catch (Exception ex) when (ex is InvalidOperationException or FormatException or System.Text.Json.JsonException)
		{
			return null;
		}
	}

	private static void Write(string setting, string key, Guid? id)
	{
		if (Settings() is not { } settings)
		{
			return;
		}

		var map = settings.ReadSettingRaw(setting) is System.Text.Json.Nodes.JsonObject kept
			? System.Text.Json.Nodes.JsonNode.Parse(kept.ToJsonString()) as System.Text.Json.Nodes.JsonObject ?? []
			: [];
		if (id is { } collection)
		{
			map[key] = collection.ToString("N");
		}
		else if (!map.Remove(key))
		{
			return;
		}

		settings.SaveSetting(setting, map);
	}
}
