using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

public partial class GlobalCommands(INavigationServiceCore navigationService,
									IJellyfinClient jellyfinClient,
									INavigationViewServiceCore navigationViewService,
									ISettings settings)
{
	[RelayCommand]
	public Task PlayDto(BaseItemDto dto) => Play(dto, null);

	/// <param name="streamsPicked">fluentfin-mpv: the user changed a stream picker on the item page (only the mpv player uses it).</param>
	/// <param name="audioPicked">1.25.3: the audio's was one of them.</param>
	/// <param name="fromBeginning">fluentfin-mpv: "Play from beginning": start at 0 rather than at the item's resume point.</param>
	public async Task Play(BaseItemDto dto, PlaybackSelection? selection, bool streamsPicked = true, bool fromBeginning = false, bool audioPicked = true)
	{
		if (dto is null)
		{
			return; // Nixie 1.23.12: a page still loading (Try again on a title that couldn't be loaded): Play has no title yet
		}

		// fluentfin-mpv (startup-perf): the play timeline in the log counts from here (MpvPlayTimeline)
		PerfLog.PlayPressed();
		_plays++; // 1.21.1: a Shuffle still waiting for the server is not wanted any more
		// Nixie 1.19 (social, Watch together, Beta): SyncPlay works with the mpv player too (docs/BRIDGE.md section 6)
		if (SessionInfo.GroupId is not null)
		{
			if (await HeldElsewhere(dto))
			{
				return; // 1.26 (Watch together lock): a group on the server isn't a party with the friend
			}

			var ids = await GetItemIds(dto);
			var info = await jellyfinClient.GetItem(ids[0]!.Value);

			var request = new PlayRequestDto
			{
				PlayingItemPosition = 0,
				PlayingQueue = ids,
				StartPositionTicks = fromBeginning ? 0 : info?.UserData?.PlaybackPositionTicks ?? 0,
			};
			await jellyfinClient.SignalNewPlaylist(request);
		}
		else if (!string.IsNullOrEmpty(SessionInfo.RemoteSessionId) && SessionInfo.SessionId != SessionInfo.RemoteSessionId)
		{
			if (await HeldElsewhere(dto))
			{
				return; // 1.26 (Watch together lock)
			}

			await jellyfinClient.PlayOnSession(SessionInfo.RemoteSessionId, await GetItemIds(dto));
		}
		else
		{
			// fluentfin-mpv: with the mpv player only a pick the user made is sent (docs/BRIDGE.md §4)
			if (settings.MediaPlayer == MediaPlayerType.Mpv)
			{
				selection = Mpv.MpvTrackPick.ForPlay(dto, selection, streamsPicked, audioPicked);
			}

			navigationService.NavigateTo("FluentFin.ViewModels.VideoPlayerViewModel", selection is null && !fromBeginning ? dto : new PlaybackRequest(dto, selection, fromBeginning));
		}
	}

	// 1.5 qacheck
	/// <summary>
	/// 1.5 (the first run against a real server): a playlist's Play plays the playlist, in its own order from
	/// <paramref name="start"/>, so Next and the item's end go on to the playlist's next item. Through <see cref="Play"/> the
	/// first item alone decided the queue: an episode brought its whole series (Shift+N played its next episode, not the
	/// playlist's next item). With the mpv player only (FluentFin's own players keep <see cref="Play"/>); a remote session
	/// gets the playlist from that item. <paramref name="items"/> are what the page plays (the items it can play).
	/// </summary>
	/// <param name="anyStart">1.26 (Watch together lock): the person picked the list, not this item of it: one that may not play now is skipped.</param>
	public async Task PlayInOrder(IReadOnlyList<BaseItemDto> items, int start, bool fromBeginning = false, bool anyStart = false)
	{
		if (start < 0 || start >= items.Count)
		{
			return;
		}

		var remote = !string.IsNullOrEmpty(SessionInfo.RemoteSessionId) && SessionInfo.SessionId != SessionInfo.RemoteSessionId;
		if (anyStart && (remote || settings.MediaPlayer != MediaPlayerType.Mpv) && Social.Locks.WatchLockGate.App is { IsNeeded: true } gate)
		{
			// FluentFin's own players have no such queue, and another device's isn't this PC's: the first that may play goes
			(start, var skipped) = await gate.FirstFreeAsync(items, start);
			if (skipped is not null)
			{
				ItemUserData.Say(skipped);
			}
		}

		var item = items[start];
		var playable = items.Select((x, i) => (x, i)).Where(p => p.x.Id.HasValue).ToList();
		var at = playable.FindIndex(p => p.i == start);
		if (at < 0 || settings.MediaPlayer != MediaPlayerType.Mpv)
		{
			await Play(item, null, streamsPicked: false, fromBeginning: fromBeginning);
			return;
		}

		if (!string.IsNullOrEmpty(SessionInfo.RemoteSessionId) && SessionInfo.SessionId != SessionInfo.RemoteSessionId)
		{
			_plays++;
			if (await HeldElsewhere(item))
			{
				return; // 1.26 (Watch together lock)
			}

			var free = new List<Guid?>();
			foreach (var (x, _) in playable.Skip(at))
			{
				if (Social.Locks.WatchLockGate.App is not { } locked || await locked.HeldAsync(x) is null)
				{
					free.Add(x.Id);
				}
			}

			await jellyfinClient.PlayOnSession(SessionInfo.RemoteSessionId, free);
			return;
		}

		PerfLog.PlayPressed();
		_plays++;
		var ticks = fromBeginning ? 0 : item.UserData?.PlaybackPositionTicks ?? 0;
		navigationService.NavigateTo("FluentFin.ViewModels.VideoPlayerViewModel", new Mpv.QueuePlayRequest(item,
			Mpv.BridgePlayRequest.FromPlaylist(playable.Select(p => p.x.Id!.Value), at, ticks, selection: null)) { Items = [.. playable.Select(p => p.x)], AnyStart = anyStart });
	}
	// end 1.5 qacheck

	/// <summary>1.26 (Watch together lock): a play on another device never opens the player here, so the gate is asked before it is sent, and the answer is said.</summary>
	private static async Task<bool> HeldElsewhere(BaseItemDto dto)
	{
		if (Social.Locks.WatchLockGate.App is not { } gate || await gate.HeldAsync(dto) is not { } held)
		{
			return false;
		}

		ItemUserData.Say(Social.Locks.WatchLockText.Together(held));
		return true;
	}

	// 1.21 (what's new)
	/// <summary>Shuffle's dice (tests fix them).</summary>
	internal Func<int, int> Pick { get; set; } = Random.Shared.Next;

	/// <summary>How long a Shuffle or a Continue here waits for the server.</summary>
	internal TimeSpan ShuffleWait { get; set; } = TimeSpan.FromSeconds(20);

	private int _plays; // 1.21.1: one more at every press that starts something

	private static (string?, Guid?) SignIn() => (SessionInfo.BaseUrl, SessionInfo.CurrentUser?.Id);

	/// <summary>
	/// 1.21.1: what a play has to ask the server first, for at most <see cref="ShuffleWait"/> (then said, as "Couldn't shuffle Copper Mine").
	/// Not wanted any more, and nothing said, once the page was left (the player's opening too), something else was started, or
	/// another profile or server is in use: on a slow server a Shuffle replaced the film started meanwhile.
	/// </summary>
	private async Task<(bool Wanted, T? Answer)> AskToPlay<T>(string what, BaseItemDto of, Func<CancellationToken, Task<T>> ask, CancellationToken left = default)
	{
		var (press, signIn, moved, slow) = (++_plays, SignIn(), false, false);
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(left);
		void Moved(object? sender, EventArgs e)
		{
			moved = true;
			stop.Cancel();
		}

		T? answer = default;
		navigationService.PageChanged += Moved;
		try
		{
			stop.CancelAfter(ShuffleWait);
			answer = await ask(stop.Token).WaitAsync(stop.Token);
		}
		catch (OperationCanceledException) when (stop.IsCancellationRequested)
		{
			slow = true;
		}
		finally
		{
			navigationService.PageChanged -= Moved;
		}

		if (moved || left.IsCancellationRequested || press != _plays || signIn != SignIn())
		{
			return (false, default);
		}

		if (slow)
		{
			ItemUserData.Say($"Couldn't {what} {NameOf(of)}. {LoadMessages.ServerName()} took too long to answer. Try again in a moment.");
		}

		return (!slow, answer);
	}

	private static string NameOf(BaseItemDto dto) => string.IsNullOrWhiteSpace(dto.Name) ? "this" : dto.Name.Trim();

	/// <summary>
	/// Nixie 1.21: a show's or a season's Shuffle (a title's menu): the titles not watched yet, once each, in a random order
	/// (<see cref="WhatsNew.ShuffleOrder"/>), as a queue of its own. Says why in the window's notice when there is nothing to play.
	/// </summary>
	[RelayCommand(AllowConcurrentExecutions = true)] // 1.21.1: another title's Shuffle takes over from one still waiting
	public async Task Shuffle(BaseItemDto dto)
	{
		if (await AskToPlay("shuffle", dto, _ => WhatsNew.ShuffleSource.OfTitle(jellyfinClient, dto, Pick)) is (true, var queue))
		{
			await PlayShuffled(queue, dto);
		}
	}

	/// <summary>Nixie 1.21: a library's Shuffle (its toolbar), from the index in memory, and from the server for one the index doesn't hold.</summary>
	/// <param name="left">The library's page was left: nothing plays or is said any more.</param>
	public async Task ShuffleLibrary(BaseItemDto library, CancellationToken left = default)
	{
		if (library.Id is not null
			&& await AskToPlay("shuffle", library, stop => WhatsNew.ShuffleSource.OfLibrary(jellyfinClient, SmartCollectionServices.Index?.Current, library, Pick, stop), left) is (true, var queue))
		{
			await PlayShuffled(queue, library);
		}
	}

	private Task PlayShuffled(IReadOnlyList<BaseItemDto>? queue, BaseItemDto of)
	{
		if (queue is { Count: > 0 })
		{
			return PlayInOrder(queue, 0, anyStart: true);
		}

		var name = NameOf(of);
		ItemUserData.Say(queue is null ? $"Couldn't shuffle {name}. {LoadMessages.CheckServer(button: false)}" : $"There's nothing in {name} to shuffle.");
		return Task.CompletedTask;
	}

	/// <summary>
	/// Nixie 1.21 (On your other devices): Continue here: the title from where the other device is, with its show's queue around an episode as
	/// Play has. A place the other device didn't say is the server's resume point, never the start. The other device goes on as it was. FluentFin's own players start at the resume point the server keeps.
	/// </summary>
	public async Task ContinueHere(BaseItemDto item, TimeSpan? position)
	{
		if (item.Id is not { } id)
		{
			return;
		}

		if (settings.MediaPlayer != MediaPlayerType.Mpv || SessionInfo.GroupId is not null
			|| (!string.IsNullOrEmpty(SessionInfo.RemoteSessionId) && SessionInfo.SessionId != SessionInfo.RemoteSessionId))
		{
			await Play(item, null, streamsPicked: false);
			return;
		}

		PerfLog.PlayPressed();
		if (await AskToPlay("continue", item, _ => PlaceAndQueue(item, id, position)) is not (true, var found))
		{
			return;
		}

		if (found is not { } from)
		{
			ItemUserData.Say($"Couldn't continue {NameOf(item)}. {LoadMessages.CheckServer(button: false)}");
			return;
		}

		navigationService.NavigateTo("FluentFin.ViewModels.VideoPlayerViewModel", new Mpv.QueuePlayRequest(item,
			Mpv.BridgePlayRequest.FromPlaylist(from.Ids, from.Ids.IndexOf(id), from.Position.Ticks, selection: null)));
	}

	/// <summary>Where a Continue here starts and the queue around it; null when the server's resume point was needed and didn't come.</summary>
	private async Task<(TimeSpan Position, List<Guid> Ids)?> PlaceAndQueue(BaseItemDto item, Guid id, TimeSpan? position)
	{
		if (position is null)
		{
			if (await jellyfinClient.GetItem(id) is not { } kept)
			{
				return null;
			}

			position = TimeSpan.FromTicks(kept.UserData?.PlaybackPositionTicks ?? 0);
		}

		List<Guid> ids = [id];
		if (item is { Type: BaseItemDto_Type.Episode, SeriesId: { } series } && (await jellyfinClient.GetSeriesEpisodes(series))?.Items is { } episodes)
		{
			List<Guid> all = [.. episodes.Where(x => x.LocationType != BaseItemDto_LocationType.Virtual).Select(x => x.Id).OfType<Guid>()];
			ids = all.Contains(id) ? all : ids; // an episode its show doesn't list plays alone
		}

		return (position.Value, ids);
	}
	// end 1.21

	// 1.5 huntfix (BH-150-m1): upstream's ResetWatchProgress(Guid) removed: nothing ran it since ResetWatchProgressOf, and it
	// changed nothing on screen

	// 1.5 fixes
	/// <summary>1.5 (the button review's L38): the item menu's Reset watch progress, with an Undo (<see cref="ItemUserData.ResetProgressAsync"/>).</summary>
	[RelayCommand]
	public Task ResetWatchProgressOf(BaseItemDto dto) => ItemUserData.ResetProgressAsync(jellyfinClient, dto);
	// END 1.5 fixes

	// 1.2.0: through ItemUserData, which puts the server's answer into the item's copy (so the next toggle goes the
	// other way and the menu says the right thing) and tells every card, hero and row; before, a second click sent the first
	// one's request again. The More menu uses these; a toggle button sends the state it shows (SetWatched, SetFavorite).
	[RelayCommand]
	public Task ToggleWatched(BaseItemDto dto) => SetWatched(dto, !(dto.UserData?.Played ?? false));

	[RelayCommand]
	public Task ToggleFavorite(BaseItemDto dto) => SetFavorite(dto, !(dto.UserData?.IsFavorite ?? false));

	/// <summary>1.2.0: a Watched toggle: the state it shows after the click (two quick clicks end where the second one left it).</summary>
	public Task<bool> SetWatched(BaseItemDto dto, bool played) => ItemUserData.SetPlayedAsync(jellyfinClient, dto, played);

	/// <summary>1.2.0: a Favourite toggle: the state it shows after the click.</summary>
	public Task<bool> SetFavorite(BaseItemDto dto, bool favorite) => ItemUserData.SetFavoriteAsync(jellyfinClient, dto, favorite);

	/// <summary>
	/// Nixie 1.4.0 (the bug hunt's m5, the rest of the UX review's X2): an item Nixie has no page for was opened (a song, a photo,
	/// a book, a person): what to tell the user (the app shows it in a message). Nothing is opened silently any more.
	/// </summary>
	public event EventHandler<(string Title, string Message)>? CannotOpen;

	/// <summary>Where <see cref="DisplayDto"/> takes an item of each type: its page's view model, or null (<see cref="CannotOpen"/>).</summary>
	public static Type? PageFor(BaseItemDto_Type? type) => type switch
	{
		BaseItemDto_Type.Movie => typeof(MovieViewModel),
		// a trailer: the item page, whose Play plays it alone (MpvQueue). 1.5 (BH-140-m5): a home video and a music video too
		// (MpvQueue plays each alone since 1.4.0; they said "can't open")
		BaseItemDto_Type.Trailer or BaseItemDto_Type.Video or BaseItemDto_Type.MusicVideo => typeof(MovieViewModel),
		BaseItemDto_Type.Series => typeof(SeriesViewModel),
		BaseItemDto_Type.Season => typeof(SeasonViewModel),
		BaseItemDto_Type.Episode => typeof(EpisodeViewModel),
		// 1.5 search (people search for actors): a person opens "With <name>", their films and shows, until the person
		// collections arrive
		BaseItemDto_Type.Person => typeof(PersonItemsViewModel),
		// Nixie 1.4.0 (the UX review's plan item 1, X1): a box set opens the shared Collection page, in its own order; a
		// playlist too, as an ordered list (1.3.1 opened both as the library page); an album as the list of what it holds
		BaseItemDto_Type.BoxSet or BaseItemDto_Type.Playlist or BaseItemDto_Type.MusicAlbum or BaseItemDto_Type.PhotoAlbum => typeof(CollectionViewModel),
		BaseItemDto_Type.Folder or BaseItemDto_Type.CollectionFolder or BaseItemDto_Type.UserView or BaseItemDto_Type.AggregateFolder
			or BaseItemDto_Type.ManualPlaylistsFolder or BaseItemDto_Type.PlaylistsFolder or BaseItemDto_Type.ChannelFolderItem
			or BaseItemDto_Type.Channel or BaseItemDto_Type.BasePluginFolder => typeof(LibraryViewModel),
		_ => null,
	};

	/// <summary>The message for an item with no page: "Nixie can't open Song name here".</summary>
	public static (string Title, string Message) CannotOpenText(BaseItemDto dto) =>
		($"{AppIdentity.Name} can't open {(string.IsNullOrWhiteSpace(dto.Name) ? "this item" : dto.Name.Trim())} here",
		 $"{AppIdentity.Name} has pages for films, shows, collections and playlists. Open this one in Jellyfin's web app on {LoadMessages.ServerName()}.");

	[RelayCommand]
	public void DisplayDto(BaseItemDto dto)
	{
		if (PageFor(dto.Type) is { } page)
		{
			navigationService.NavigateTo(page.FullName!, dto);
			return;
		}

		CannotOpen?.Invoke(this, CannotOpenText(dto));
	}

	// 1.6 integration: topbar's interim OpenCollections (the server's box-set view, else the Libraries page lit as
	// Collections, CollectionsRoute) gave way to the Collections page below; the top bar opens it (TopNavigation.Open)
	// 1.6 collections
	/// <summary>
	/// Nixie 1.6: the one Collections destination (the top bar's, the Libraries page's "Collections &amp; playlists" tiles): the
	/// Collections page at <paramref name="section"/> (the server's box sets, Playlists, Made by Nixie or Saved).
	/// </summary>
	public void OpenCollections(CollectionsSection section = CollectionsSection.All) => OpenCollectionsAt(new CollectionsPlace(section));

	/// <summary>Nixie 1.6: the Collections page at a place (a row's "See all": every collection of one kind).</summary>
	public void OpenCollectionsAt(CollectionsPlace place) => navigationService.NavigateTo(typeof(CollectionsViewModel).FullName!, place);

	/// <summary>Nixie 1.6: back to where a page was opened from (a saved filter removed from its own page).</summary>
	public void GoBack() => navigationService.GoBack();

	/// <summary>Nixie 1.6: a collection Nixie made, on the shared Collection page.</summary>
	public void OpenSmartCollection(SmartCollections.SmartCollection collection) =>
		navigationService.NavigateTo(typeof(CollectionViewModel).FullName!, new NixieCollection(collection));

	/// <summary>Nixie 1.13 (D2): a For you Genres tile: the genre across its library, in the library's grid (unwatched, newest first).</summary>
	public void OpenLibraryGenre(LibraryGenre genre) => navigationService.NavigateTo(typeof(LibraryViewModel).FullName!, genre);
	// end 1.6 collections

	[RelayCommand]
	public void NavigateToSegmentsEditor(BaseItemDto dto)
	{
		navigationService.NavigateTo("FluentFin.ViewModels.MediaSegmentsEditorViewModel", dto);
	}

	[RelayCommand]
	public async Task DeleteItem(BaseItemDto dto)
	{
		await jellyfinClient.DeleteItem(dto);
	}

	// Nixie 1.4.0: no "Add to the top bar" (PinToSideBar): every library is a tab (the top bar stream deleted the pins). Unpin
	// stays while saved pins and the command factory (CommandFactory "Unpin") still name it
	[RelayCommand]
	private void UnPinFromSideBar(CustomNavigationViewItem item)
	{
		navigationViewService.RemoveNavigationItem(item);
	}

	private async Task<List<Guid?>> GetItemIds(BaseItemDto dto)
	{
		var playlist = dto.Type switch
		{
			BaseItemDto_Type.Movie => PlaylistViewModel.FromMovie(dto),
			BaseItemDto_Type.Episode => await PlaylistViewModel.FromEpisode(jellyfinClient, dto),
			BaseItemDto_Type.Series => await PlaylistViewModel.FromSeries(jellyfinClient, dto),
			BaseItemDto_Type.Season => await PlaylistViewModel.FromSeason(jellyfinClient, dto),
			_ => new PlaylistViewModel()
		};

		return playlist.IdsFrom(dto); // Nixie 1.23.1: an episode starts at itself, not where the series' rule would
	}

}
