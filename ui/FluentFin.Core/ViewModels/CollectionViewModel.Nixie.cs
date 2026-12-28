using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>Nixie 1.6: the library index and the saved collections, for pages whose view models the colpage stream owns (set by the app).</summary>
public static class SmartCollectionServices
{
	public static LibraryIndex? Index { get; set; }

	public static SmartCollectionStore? Store { get; set; }

	/// <summary>Settings → Collections (the kinds turned off).</summary>
	public static Contracts.Services.ILocalSettingsService? Settings { get; set; }
}

/// <summary>
/// Nixie 1.7.5 (the review): the playlist each Nixie collection was saved as ("Save as playlist"), by server, user and
/// collection, kept on this PC: the earlier save is found by its id first, so one renamed on the server is still the one.
/// </summary>
/// <summary>
/// Nixie 1.9.1 (silo): the servers (this run) that answered "Save as playlist" with 404 or 405: they serve no <c>/Playlists</c>
/// (Silo's contract says so), and the offer is not made again for them.
/// </summary>
internal static class PlaylistsUnsupported
{
	// per server and user: the 404 or 405 answers "Save as playlist" got, and when the last came. The second one is what the offer goes on
	// when it is a different save: at least MinGap after the first (a quick double press is one attempt) and within Window (a route that
	// is not served keeps answering; one 404 could be an item removed while it was saved, and a lone one long ago is not part of this);
	// a save that worked clears the count (1.9.1 leftovers)
	private static readonly Dictionary<string, (int Count, DateTimeOffset Last)> s_refusals = [];

	internal static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
	internal static readonly TimeSpan MinGap = TimeSpan.FromSeconds(30);

	/// <summary>The clock (tests move it).</summary>
	internal static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	private static string? KeyOf(string? serverId, Guid userId) => serverId is null ? null : serverId + "|" + userId.ToString("N");

	public static bool Is(string? serverId, Guid userId)
	{
		lock (s_refusals)
		{
			return KeyOf(serverId, userId) is { } key && s_refusals.TryGetValue(key, out var seen) && seen.Count >= 2;
		}
	}

	/// <summary>Notes a 404 or 405; true when this was the second, separate one for the server and user within <see cref="Window"/> (no playlists here).</summary>
	public static bool Refused(string? serverId, Guid userId)
	{
		if (KeyOf(serverId, userId) is not { } key)
		{
			return false;
		}

		lock (s_refusals)
		{
			var now = Now();
			if (!s_refusals.TryGetValue(key, out var seen) || (seen.Count < 2 && now - seen.Last > Window))
			{
				s_refusals[key] = (1, now); // the first (or a lone one long ago)
				return false;
			}

			if (seen.Count >= 2)
			{
				return true;
			}

			if (now - seen.Last < MinGap)
			{
				return false; // the same attempt pressed again
			}

			s_refusals[key] = (2, now);
			return true;
		}
	}

	/// <summary>A playlist was made: whatever was refused before was something else (an item gone), not a route that is not served.</summary>
	public static void Saved(string? serverId, Guid userId)
	{
		if (KeyOf(serverId, userId) is { } key)
		{
			lock (s_refusals)
			{
				s_refusals.Remove(key);
			}
		}
	}

	public static void Forget()
	{
		lock (s_refusals)
		{
			s_refusals.Clear();
		}
	}
}

internal static partial class SavedPlaylists // 1.12 (silo, B5): its Silo part in CollectionViewModel.SiloSave.cs
{
	internal const string SettingKey = "SavedAsPlaylist";

	/// <summary>Where they are kept (the app's settings; tests give their own).</summary>
	internal static Func<Contracts.Services.ILocalSettingsService?> Settings { get; set; } = () => SmartCollectionServices.Settings;

	internal static string KeyOf(string? serverId, Guid userId, string collectionId) => $"{serverId}|{userId:N}|{collectionId}";

	public static Guid? Of(string key)
	{
		try
		{
			return Settings()?.ReadSettingRaw(SettingKey) is System.Text.Json.Nodes.JsonObject map && map[key] is { } value &&
				Guid.TryParse(value.GetValue<string>(), out var id) ? id : null;
		}
		catch (Exception ex) when (ex is InvalidOperationException or FormatException or System.Text.Json.JsonException)
		{
			return null;
		}
	}

	/// <summary>Keeps <paramref name="id"/> for <paramref name="key"/>; null forgets it (deleted on the server).</summary>
	public static void Set(string key, Guid? id)
	{
		if (Settings() is not { } settings)
		{
			return;
		}

		var map = settings.ReadSettingRaw(SettingKey) is System.Text.Json.Nodes.JsonObject kept
			? System.Text.Json.Nodes.JsonNode.Parse(kept.ToJsonString()) as System.Text.Json.Nodes.JsonObject ?? []
			: [];
		if (id is { } playlist)
		{
			map[key] = playlist.ToString("N");
		}
		else if (!map.Remove(key))
		{
			return;
		}

		settings.SaveSetting(SettingKey, map);
	}
}

/// <summary>
/// Nixie 1.6 (plan 4.3; the collections stream's part of the shared Collection page, kept apart from colpage's file): a
/// Nixie collection opens here through its source (<see cref="NixieCollection"/>), with the eyebrow "Made by Nixie ·
/// Franchise", the "why" line, the 2×2 mosaic for its art, Favourite kept on this PC, and "Save as playlist"; an admin's
/// box set with a TMDb id shows "Also in your library": the owned films of that franchise it leaves out.
/// </summary>
public partial class CollectionViewModel
{
	/// <summary>The Nixie collection shown; null on a server's box set or playlist.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Eyebrow), nameof(Why), nameof(IsNixie), nameof(IsSavedFilter), nameof(CanMarkWatched), nameof(CanFavorite))]
	public partial NixieCollection? Nixie { get; private set; }

	public bool IsNixie => Nixie is not null;

	/// <summary>Over the title: "Made by Nixie · Franchise" for a Nixie collection, else "Collection" or "Playlist".</summary>
	public string Eyebrow => Nixie?.Eyebrow ?? Kind;

	/// <summary>Under the summary: where a Nixie collection came from ("" for the server's own).</summary>
	public string Why => Nixie?.Why ?? "";

	/// <summary>On an admin's box set: the owned films of its TMDb collection it leaves out, in release order.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(AlsoInLibraryTitle))]
	public partial IReadOnlyList<CollectionEntry> AlsoInLibrary { get; private set; } = [];

	/// <summary>"Also in your library · 1 film" (the section's heading and its list's name).</summary>
	public string AlsoInLibraryTitle => AlsoInLibrary.Count == 0 ? "" : $"Also in your library · {SmartCollectionKinds.CountText(AlsoInLibrary.Count, IndexKind.Movie)}";

	/// <summary>"Save as playlist" can run: a Nixie collection with titles, not saving now, not saved yet.</summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SaveAsPlaylistCommand))]
	public partial bool CanSaveAsPlaylist { get; private set; }

	/// <summary>
	/// Nixie 1.6.1 (bug hunt BH-160-m2): "Save as playlist" is offered: a Nixie collection holding something a playlist from
	/// Nixie holds (films, episodes, videos). A collection of shows only ("Unfinished series") never offers it: pressed, it
	/// could only say it can't.
	/// </summary>
	[ObservableProperty]
	public partial bool OffersSaveAsPlaylist { get; private set; }

	/// <summary>What "Save as playlist" did, or why the server said no ("" before it is pressed).</summary>
	[ObservableProperty]
	public partial string PlaylistMessage { get; private set; } = "";

	/// <summary>The playlist "Save as playlist" made (its Open link), or null.</summary>
	[ObservableProperty]
	public partial BaseItemDto? SavedPlaylist { get; private set; }

	private async Task OpenNixie(NixieCollection nixie)
	{
		Nixie = nixie;
		var favorite = SmartCollectionServices.Store is { } store && (await store.FavoritesAsync()).Contains(nixie.Collection.Id);
		Collection = nixie.AsItem(favorite);
		IsPlaylist = false;
		UseHeaderHook(nixie);
		await State.RunAsync(() => LoadNixie(nixie));
		ShowOutsideTitles(nixie); // 1.12 (B6): a trending list's titles the library doesn't have, behind the cards (Silo only)
	}

	/// <summary>
	/// The colpage stream's "// 1.6 collections" hook in CollectionViewModel (wip/150-colpage): the header's eyebrow ("Made by
	/// Nixie · Franchise"), its why line, and whether the cards are numbered (a franchise yes, a decade no); its header makes the
	/// 2×2 mosaic from the titles when there is no backdrop (1.6 integration: on since the two branches merged).
	/// </summary>
	private void UseHeaderHook(NixieCollection nixie)
	{
		HeaderEyebrow = nixie.Eyebrow;
		HeaderWhy = nixie.Why;
		PositionsOverride = nixie.HasOwnOrder;
	}

	private async Task<LoadOutcome> LoadNixie(NixieCollection nixie)
	{
		// 1.12 (silo, B5): on Silo, whether the profile may make collections, asked beside the titles (once a sign-in): the button is
		// there, or not, when the page shows (no jump)
		var silo = SiloCollections.Of(JellyfinClient);
		SavesToSilo = silo is not null;
		var siloMay = silo?.CanSaveAsync() ?? Task.FromResult<bool?>(false);
		var items = await nixie.LoadItems(JellyfinClient, UntilLeft());
		var mayMake = await siloMay;
		if (items is null)
		{
			CanSaveAsPlaylist = false;
			OffersSaveAsPlaylist = false;
			return LoadMessages.CouldNotLoad("this collection");
		}

		// 1.9 (the index's load, the review's item 4): titles asked by id that the server didn't answer, while the index says
		// titles were removed (RemovalsDue): out of the index now, Made by Nixie's other rows with them, not at the day's read
		if (nixie.Collection.Filter is null && items.Count < nixie.Collection.ItemIds.Count && SmartCollectionServices.Index is { } index)
		{
			var came = items.Select(x => x.Id).OfType<Guid>().ToHashSet();
			_ = index.TitlesGone([.. nixie.Collection.ItemIds.Where(x => !came.Contains(x))]);
		}

		_serverOrder = [.. items];
		_placeKnown = false;
		// 1.9.1: R puts the page back as it was: its order, Hide watched and (only with them) its direction
		if (KeepsPlace?.Invoke() == true && CollectionPlaces.Recall(JellyfinClient.UserId, CollectionPlaces.KeyOf(nixie.Collection.Id)) is { } place)
		{
			Order = Offered(place.Order); // 1.12 (silo, B4)
			HideWatched = place.HideWatched;
			RecallDirection(true); // 1.8
		}

		_placeKnown = true;
		Update();

		OffersSaveAsPlaylist = silo is not null
			// 1.12 (silo, B5): films and shows, where the profile may make collections; the 1.12 bug hunt's m7: where that couldn't be read too
			// (a busy Silo): Save's own refusal words speak if it may not
			? mayMake != false && _serverOrder.Any(SiloCollections.Holds)
			: _serverOrder.Any(IsPlaylistItem) && !PlaylistsUnsupported.Is(SessionInfo.ServerId, JellyfinClient.UserId); // 1.6.1 (BH-160-m2): never on shows only; 1.9.1: nor where the server has no playlists
		CanSaveAsPlaylist = OffersSaveAsPlaylist && (SavedPlaylist is null || _siloUnfinished is not null);
		SiloOpened(nixie); // 1.12 review (B5, Major): a save to Silo left part way, kept on this PC
		return _serverOrder.Count == 0 ? EmptyOutcome(nixie.Collection) : LoadOutcome.Loaded;
	}

	/// <summary>
	/// What an empty Nixie collection says. 1.7.3 fix round (BH-173-M2, rule 11): a saved filter is Nixie's own filter over a
	/// library, so it says the filter matches nothing now, not that the titles left the server (which answered).
	/// </summary>
	public static LoadOutcome EmptyOutcome(SmartCollection collection) => collection.Ended
		// 1.8 (BH-180-m1): a pin Nixie no longer makes: what happened and what the user can do on this PC
		? LoadOutcome.Empty(EndedHeading, EndedText)
		: collection.Filter is { } filter
		? LoadOutcome.Empty("Nothing matches now", $"No titles in {(string.IsNullOrWhiteSpace(filter.LibraryName) ? "this library" : filter.LibraryName)} match this filter now.")
		: LoadOutcome.Empty("Nothing here now", $"None of the titles in this collection are on {LoadMessages.ServerName()} any more.");

	/// <summary>1.8 (BH-180-m1): an ended pin's page.</summary>
	public const string EndedHeading = "This collection has ended";

	public const string EndedText = "Nixie no longer makes it: a week's Spotlight, or a pick from what you watched, moves on. Unpin it to take it out of Saved.";

	/// <summary>After a server's box set is in: "Also in your library", from the library index (none without a TMDb id).</summary>
	private async Task AfterServerLoad()
	{
		if (Nixie is not null || Collection is not { Type: BaseItemDto_Type.BoxSet } set || IndexEntry.ProviderId(set, "Tmdb") is not { } tmdb
			|| SmartCollectionServices.Index is not { } index || await index.GetAsync() is not { } snapshot)
		{
			return;
		}

		var missing = FranchiseBuilder.AlsoInLibrary(snapshot, tmdb, _serverOrder.Select(x => x.Id).OfType<Guid>());
		if (missing.Count == 0)
		{
			return;
		}

		var items = await JellyfinClient.GetItemsByIds([.. missing.Select(x => x.Id)]);
		AlsoInLibrary = [.. (items ?? [.. missing.Select(x => x.ToDto())]).Select(x => new CollectionEntry(BaseItemViewModel.FromDto(x), 0, false))];
		Pictures.Start(); // 1.21.1
	}

	/// <summary>
	/// "Save as playlist": the collection, in its order, as a playlist of the user's own on the server (the user's explicit
	/// action; nothing else Nixie makes is written to the server). The server's no is said in Nixie's words.
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanSaveAsPlaylist))]
	public async Task SaveAsPlaylist()
	{
		if (Nixie is null || _serverOrder.Count == 0 || !CanSaveAsPlaylist)
		{
			return;
		}

		if (SiloCollections.Of(JellyfinClient) is { } silo)
		{
			await SaveToSilo(silo, Nixie);
			return;
		}

		// review Major 3: films and episodes only (the server adds every episode of a show sent to it), and at most
		// PlaylistMost of them, the first in the collection's order
		var ordered = InShownOrder(); // as the cards run (1.12 review, Major: "My rating" too)
		var playable = ordered.Where(IsPlaylistItem).ToList();
		var shows = ordered.Count - playable.Count;
		if (playable.Count == 0)
		{
			CanSaveAsPlaylist = false;
			OffersSaveAsPlaylist = false;
			PlaylistMessage = ShowsOnlyText;
			return;
		}

		CanSaveAsPlaylist = false;
		PlaylistMessage = "Saving to your playlists…";
		// 1.6.1 (BH-160-m2): saved before (this page left and opened again, another start, a 200 that named no playlist): the
		// user's playlist of that name is the one, not a second copy
		var key = SavedPlaylists.KeyOf(SessionInfo.ServerId, JellyfinClient.UserId, Nixie.Collection.Id);
		var (before, unknown) = await SavedBefore(Title, key);
		if (unknown)
		{
			// 1.23.9 (the shipped-feature review's 8): saved before (its id is kept on this PC), and the list of playlists couldn't be
			// read: nothing is sent (it made a second playlist), and Save stays on
			PlaylistMessage = CouldntCheckText(Title, "playlists", "Save as playlist");
			CanSaveAsPlaylist = true;
			return;
		}

		if (before is not null)
		{
			SavedPlaylist = before;
			SavedPlaylists.Set(key, before.Id);
			PlaylistMessage = $"Already in your playlists as “{before.Name}”.";
			return;
		}

		var ids = playable.Take(PlaylistMost).Select(x => x.Id).OfType<Guid>().ToList();
		var made = await JellyfinClient.CreatePlaylist(Title, ids);
		if (made.Created)
		{
			PlaylistsUnsupported.Saved(SessionInfo.ServerId, JellyfinClient.UserId);
			SavedPlaylists.Set(key, made.Id);
			SavedPlaylist = new BaseItemDto { Id = made.Id, Name = Title, Type = BaseItemDto_Type.Playlist };
			PlaylistMessage = SavedText(Title, ids.Count, playable.Count, shows);
			return;
		}

		PlaylistMessage = PlaylistRefusal(made.Status);
		if (made.Status is 404 or 405 && PlaylistsUnsupported.Refused(SessionInfo.ServerId, JellyfinClient.UserId))
		{
			// Nixie 1.9.1 (silo): "/Playlists is not served" (jellycompat-api.md 1038): a second 404 or 405 says it never will be
			// here: the button goes, for this server, until the app is started again (one could be an item removed mid-save)
			PlaylistMessage = NoPlaylistsText;
			OffersSaveAsPlaylist = false;
			return;
		}

		CanSaveAsPlaylist = true;
	}

	/// <summary>What a collection of shows only says if Save is pressed anyway (it isn't offered: <see cref="OffersSaveAsPlaylist"/>).</summary>
	public const string ShowsOnlyText = "This collection holds shows only. A playlist from Nixie holds films and episodes: a show would add every one of its episodes.";

	/// <summary>
	/// The user's playlist named <paramref name="title"/> (as the server's list of playlists has it, ignoring case and the
	/// edges' spaces), or null: none, or the list could not be read (then Save makes it, as asked). 1.7.5 (the 1.6.1 review):
	/// the user's own, checked by its id (<see cref="IJellyfinClient.IsOwnPlaylist"/>): another user's public playlist of that
	/// name read "Already in your playlists", and Open took the user to it. Only the ones whose name matches are asked about.
	/// The review: the playlist this collection was saved as (<see cref="SavedPlaylists"/>) by its id first: renamed on the
	/// server, it is still the one.
	/// </summary>
	private async Task<(BaseItemDto? Before, bool Unknown)> SavedBefore(string title, string key)
	{
		var name = title.Trim();
		var playlists = await JellyfinClient.GetPlaylists();
		if (SavedPlaylists.Of(key) is { } saved)
		{
			if (playlists?.Items is not { } listed)
			{
				return (null, true); // 1.23.9: saved before, and whether it is still there can't be read: nothing is sent
			}

			if (listed.FirstOrDefault(x => x.Id == saved && x.Type == BaseItemDto_Type.Playlist) is { } same)
			{
				return (same, false);
			}

			SavedPlaylists.Set(key, null); // deleted on the server: saved again
		}

		foreach (var playlist in playlists?.Items?.Where(x => x is { Id: not null, Type: BaseItemDto_Type.Playlist } &&
			string.Equals(x.Name?.Trim(), name, StringComparison.CurrentCultureIgnoreCase)) ?? [])
		{
			// a server that couldn't say (null): the name, as before (a second copy is the worse mistake)
			if (await JellyfinClient.IsOwnPlaylist(playlist.Id!.Value) is not false)
			{
				return (playlist, false);
			}
		}

		return (null, false);
	}

	/// <summary>The most titles "Save as playlist" sends: the first ones in the collection's order (a "Highly rated" of thousands is not one request).</summary>
	public const int PlaylistMost = 200;

	/// <summary>What a playlist holds from Nixie: films and episodes (a show sent to the server would bring every episode).</summary>
	public static bool IsPlaylistItem(BaseItemDto item) =>
		item.Id is not null && item.Type is BaseItemDto_Type.Movie or BaseItemDto_Type.Episode or BaseItemDto_Type.Video or BaseItemDto_Type.MusicVideo;

	/// <summary>
	/// What "Save as playlist" did, plainly: "Saved to your playlists as “Heists”"; when the collection was too big, the
	/// first N of how many; and the shows left out.
	/// </summary>
	public static string SavedText(string title, int saved, int films, int shows)
	{
		var text = saved < films
			? $"Saved the first {saved.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)} of {films.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)} titles to your playlists as “{title}”: a playlist from Nixie holds {PlaylistMost.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)} at most."
			: $"Saved to your playlists as “{title}”.";
		return shows == 0 ? text
			: $"{text} {(shows == 1 ? "1 show was" : $"{shows.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)} shows were")} left out: a show would add every one of its episodes.";
	}

	/// <summary>Nixie 1.9.1 (silo): what a server that answered the route with 404 or 405 twice says.</summary>
	public const string NoPlaylistsText = "This server doesn't support playlists.";

	/// <summary>Why a playlist wasn't made, in Nixie's words (never the server's error page).</summary>
	public static string PlaylistRefusal(int status) => status switch
	{
		401 => "Your sign-in has ended. Sign in again, then save the playlist.",
		403 => $"{LoadMessages.ServerName()} doesn't let your account make playlists. Only the server's owner can change that.",
		// 1.6.1 (BH-160-m2): an answer that names no playlist: it may have been made (Save again finds it by its name)
		200 => $"{LoadMessages.ServerName()} answered without saying which playlist it made. Look in your playlists before saving again.",
		0 => $"Couldn't reach {LoadMessages.ServerName()}. Check the connection, then try again.",
		_ => $"{LoadMessages.ServerName()} didn't make the playlist (error {status}). Try again later.",
	};

	/// <summary>A saved filter ("Save as collection") can be removed from its own page: the way out of keeping one.</summary>
	public bool IsSavedFilter => Nixie?.Collection.Kind == SmartCollectionKind.Saved;

	/// <summary>Removes a saved filter from Saved (on this PC), and goes back to where it was opened from.</summary>
	[RelayCommand]
	public async Task RemoveSaved()
	{
		if (Nixie is not { Collection.Kind: SmartCollectionKind.Saved } nixie || SmartCollectionServices.Store is not { } store)
		{
			return;
		}

		try
		{
			await store.RemoveSaved(nixie.Collection.Id);
		}
		catch (IOException)
		{
			// 1.23.9 (the shipped-feature review's 4): not written, so it is still saved: said, and the page stays (it went Back as
			// if removed, and the filter was there again after a restart)
			ItemUserData.SayRefused(NotKeptText($"Couldn't remove {nixie.Collection.Title}"));
			return;
		}

		commands.GoBack();
	}

	/// <summary>
	/// 1.23.9: "Couldn't add The Matrix to Saved: Nixie couldn't write to its files on this PC just now. Try again in a moment." What a
	/// pin or a saved filter says when the file on this PC couldn't be written or read (the disk full, the file held by another program).
	/// </summary>
	public static string NotKeptText(string what) => $"{what}: {AppIdentity.Name} couldn't write to its files on this PC just now. Try again in a moment.";

	/// <summary>Opens the playlist "Save as playlist" made.</summary>
	[RelayCommand]
	public void OpenSavedPlaylist()
	{
		if (SavedPlaylist is { } playlist)
		{
			commands.DisplayDto(playlist);
		}
	}

	// a Nixie collection's Favourite is kept on this PC (it isn't a server item); true when it was one
	private async Task<bool> SetNixieFavorite(bool favorite)
	{
		if (Nixie is not { } nixie)
		{
			return false;
		}

		if (SmartCollectionServices.Store is { } store
			&& !await store.SetFavorite(nixie.Collection.Id, favorite, nixie.Collection.Title)) // 1.8 (BH-180-m1): its title kept with the pin
		{
			// 1.23.9 (the shipped-feature review's 4): not written: the toggle goes back to what is kept, and the window says why
			// (it showed pinned, and the pin was gone after a restart)
			OnPropertyChanged(nameof(IsFavorite));
			ItemUserData.SayRefused(NotKeptText(favorite ? $"Couldn't add {nixie.Collection.Title} to Saved" : $"Couldn't take {nixie.Collection.Title} out of Saved"));
			return true;
		}

		Collection = nixie.AsItem(favorite);
		OnPropertyChanged(nameof(IsFavorite));
		return true;
	}

	/// <summary>
	/// Review Major 4: the whole set's Watched toggle shows on a server's box set or playlist only. A Nixie collection writes
	/// nothing to the server but "Save as playlist" (the plan): its toggle is hidden, and a call from anywhere else changes
	/// nothing (true: it was a Nixie collection, and nothing was sent).
	/// </summary>
	public bool CanMarkWatched => Nixie is null && ServerTakesMarks;

	/// <summary>
	/// 1.23.9 (the shipped-feature review's 2): the Favorite toggle shows on a Nixie collection (kept on this PC) and on a server's set
	/// the server keeps a favorite for. Silo keeps none for a collection: the press sent nothing, and the notice said to open the page
	/// again and try again, which gave the same result every time.
	/// </summary>
	public bool CanFavorite => Nixie is not null || ServerTakesMarks;

	// a Jellyfin server takes a mark for a box set or a playlist; Silo has no route for a collection (Services.ItemMarks)
	private bool ServerTakesMarks => Services.ItemMarks.Taken(JellyfinClient, Collection);

	private Task<bool> SetNixieWatched(bool played)
	{
		_ = played;
		return Task.FromResult(Nixie is not null);
	}
}
