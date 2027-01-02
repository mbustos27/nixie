using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

public partial class MovieViewModel(IJellyfinClient jellyfinClient, GlobalCommands commands) : ObservableObject, INavigationAware, IKeptOnBack
{
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PlayLabel), nameof(HasResumePoint), nameof(PlayNote))]
	public partial BaseItemDto Dto { get; set; }

	/// <summary>fluentfin-mpv: the play button's text, "Resume at 12:34" when the movie has a resume point.</summary>
	public string PlayLabel => ItemLabels.PlayLabel(Dto);

	/// <summary>fluentfin-mpv: shows "Play from beginning" next to Resume.</summary>
	public bool HasResumePoint => ItemLabels.ResumePosition(Dto) is not null;

	/// <summary>Nixie 1.23.12: what is left of the film, beside Editorial's Resume ("44 min left"); "" without a resume point.</summary>
	public string PlayNote => HasResumePoint ? EditorialHome.TimeLeft(Dto) : "";

	// Nixie 1.23.12: the page's own title marked or played, here or on another surface: Play's label follows (OwnUserData)
	private OwnUserData? _own;

	private OwnUserData Own => _own ??= new OwnUserData(() => Dto, TellPlay);

	private void TellPlay()
	{
		OnPropertyChanged(nameof(PlayLabel));
		OnPropertyChanged(nameof(HasResumePoint));
		OnPropertyChanged(nameof(PlayNote));
	}

	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> Similar { get; set; }

	/// <summary>Nixie 1.4.0: the collections the film is part of, for "Part of: Copper and Glass" (Controls.PartOfLink); none on an older server.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<BaseItemDto> PartOf { get; set; } = [];

	[ObservableProperty]
	public partial IList<MediaStream> AudioStreams { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SelectedAudioIndex), nameof(SelectedAudioLabel))]
	public partial MediaStream? SelectedAudio { get; set; }

	[ObservableProperty]
	public partial IList<MediaStream> SubtitleStreams { get; set; } = []; // 1.23.12: a film with no tracks listed failed to load (null)

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SelectedSubtitleIndex))]
	public partial MediaStream? SelectedSubtitle { get; set; }

	// 1.2.0 (1.1.3 UX audit, layout item 16): the pickers show plain labels ("English (5.1)", "English (CC)", "Off";
	// TrackLabels), strings so Narrator reads them, chosen by their place; the streams stay what Play sends
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SelectedAudioLabel))]
	public partial IReadOnlyList<string> AudioLabels { get; set; } = [];

	[ObservableProperty]
	public partial IReadOnlyList<string> SubtitleLabels { get; set; } = [];

	public int SelectedAudioIndex
	{
		get => AudioStreams?.IndexOf(SelectedAudio!) ?? -1;
		set => SelectedAudio = Pick(AudioStreams, value, SelectedAudio);
	}

	public int SelectedSubtitleIndex
	{
		get => SubtitleStreams?.IndexOf(SelectedSubtitle!) ?? -1;
		set => SelectedSubtitle = Pick(SubtitleStreams, value, SelectedSubtitle);
	}

	/// <summary>The one audio track's label, when there is no choice to make.</summary>
	public string SelectedAudioLabel => SelectedAudioIndex is >= 0 and var i && i < AudioLabels.Count ? AudioLabels[i] : "";

	// a picker that lost its items (-1) keeps the choice
	private static MediaStream? Pick(IList<MediaStream>? streams, int index, MediaStream? current) =>
		streams is not null && index >= 0 && index < streams.Count ? streams[index] : current;

	[ObservableProperty]
	public partial bool HasSubtitles { get; set; }

	[ObservableProperty]
	public partial string VideoTitle { get; set; }

	public IJellyfinClient JellyfinClient { get; } = jellyfinClient;

	/// <summary>fluentfin-mpv: this movie could not be loaded: said on the page, with Retry (docs/research/ux-review.md §3.11).</summary>
	public LoadState State { get; } = new("this movie");

	public Task OnNavigatedFrom()
	{
		_own?.Stop();
		return Task.CompletedTask;
	}

	// ---- Nixie 1.7.4: Back shows the film's page as it was (IKeptOnBack) ------------------------------------------------------

	public bool CanKeep => State.IsLoaded && Dto is not null;

	/// <summary>
	/// Back or Forward shows the page as it was (the tracks picked stay picked). When something may have changed since (a play,
	/// a watch state), the film and More like this are asked again behind it: its watch state, favourite and resume point (Play's
	/// label) in place, the same cards kept.
	/// </summary>
	public async Task Returned(object parameter, bool stale)
	{
		if (Dto?.Id is not { } id)
		{
			return;
		}

		Own.Listen(id);
		TellPlay(); // what was told while the page was away may be on its record already (its header's), with nobody to say so
		if (!stale)
		{
			return;
		}

		var shown = Dto;
		// 1.8.1 (BH-175-q2): each write only while this refresh is the newest (an older one whose answers came last overwrote a
		// newer one's: Back, Forward and Back while the server was slow)
		await State.RefreshBehindAsync(async newest =>
		{
			var similar = JellyfinClient.GetSimilarItems(shown);
			var fresh = await Services.AnswerTrace.Own(() => Own.Read(() => JellyfinClient.GetItem(id), newest)); // 1.23.12: "gone" is judged by this answer alone
			if (fresh is null)
			{
				return LoadMessages.CouldNotLoadTitle("this movie"); // 1.9: or that the server no longer has it
			}

			if (newest() && KeptCards.RefreshItem(shown, fresh))
			{
				TellPlay();
			}

			if (await similar is { Items: { } items } && newest() && !(Similar is { } cards && KeptCards.Refresh([.. cards], items)))
			{
				Similar = [.. items.Select(BaseItemViewModel.FromDto)];
			}

			return LoadOutcome.Loaded;
		});
	}

	// fluentfin-mpv: whether the user changed a picker after the page chose its defaults. The mpv player sends a track pick
	// only then; otherwise the backend's remembered tracks and language defaults apply. The other players are unchanged.
	private bool _streamsPreselected;
	private bool _streamsPicked;
	private bool _audioPicked; // 1.25.3

	partial void OnSelectedAudioChanged(MediaStream? value) => _streamsPicked |= _audioPicked |= _streamsPreselected && value is not null;

	partial void OnSelectedSubtitleChanged(MediaStream? value) => _streamsPicked |= _streamsPreselected && value is not null;

	// Nixie 1.23.12: nothing while the title isn't in (it opened the player, which said "Nothing to play.")
	[RelayCommand]
	private Task Play() => Dto is null ? Task.CompletedTask : commands.Play(Dto, PlaybackSelection.From(SelectedAudio, SelectedSubtitle), _streamsPicked, audioPicked: _audioPicked);

	// fluentfin-mpv: the secondary action next to Resume (docs/research/ux-review.md I2)
	[RelayCommand]
	private Task PlayFromBeginning() => Dto is null ? Task.CompletedTask : commands.Play(Dto, PlaybackSelection.From(SelectedAudio, SelectedSubtitle), _streamsPicked, fromBeginning: true, audioPicked: _audioPicked);

	public async Task OnNavigatedTo(object parameter)
	{
		if (parameter is not BaseItemDto dto)
		{
			return;
		}

		if (dto.Id is not { } id)
		{
			return;
		}

		Own.Listen(id);
		await State.RunAsync(async () =>
		{
			await UpdateMovie(id);
			if (Dto?.Id != id)
			{
				return LoadMessages.CouldNotLoadTitle("this movie"); // 1.9: or that the server no longer has it
			}

			await Task.WhenAll(UpdateSimilar(dto), UpdatePartOf(id));
			return LoadOutcome.Loaded;
		});
	}

	private async Task UpdateMovie(Guid id)
	{
		_streamsPreselected = _streamsPicked = _audioPicked = false;
		var movie = await Services.AnswerTrace.Own(() => Own.Read(() => JellyfinClient.GetItem(id))); // 1.23.12: "gone" is judged by this answer alone
		if (movie is null)
		{
			return;
		}

		Dto = movie;

		if (Dto.MediaStreams is { Count: > 0 } streams)
		{
			VideoTitle = streams.FirstOrDefault(x => x.Type == MediaStream_Type.Video)?.DisplayTitle ?? string.Empty;

			AudioStreams = streams.Where(x => x.Type == MediaStream_Type.Audio).ToList();
			AudioLabels = TrackLabels.Labels(AudioStreams);
			SelectedAudio = AudioNames.Start([.. AudioStreams]); // 1.25.3: what plays when nobody picks, not a commentary

			var defaultItem = new MediaStream();
			typeof(MediaStream).GetProperty(nameof(MediaStream.DisplayTitle))!.SetValue(defaultItem, "None");

			SubtitleStreams = [defaultItem, .. streams.Where(x => x.Type == MediaStream_Type.Subtitle).ToList()];
			SubtitleLabels = TrackLabels.Labels(SubtitleStreams);
			HasSubtitles = SubtitleStreams.Count > 1;
		}

		// Nixie 1.23.12: a title with two or more versions too (the page lists the first one's tracks; its picker was empty), and "Off"
		// when the default isn't among the tracks
		if (Dto.MediaSources is { Count: > 0 } sources)
		{
			var chosen = sources[0].DefaultSubtitleStreamIndex is > 0 and var index ? SubtitleStreams.FirstOrDefault(x => x.Index == index) : null;
			SelectedSubtitle = chosen ?? SubtitleStreams.FirstOrDefault();
		}

		_streamsPreselected = true;
	}

	private async Task UpdatePartOf(Guid id) => PartOf = await (JellyfinClient.GetItemCollections(id) ?? Task.FromResult<IReadOnlyList<BaseItemDto>>([])) ?? [];

	/// <summary>Nixie 1.13 (F5): "More like this"'s See all: the row's titles, then more alike from the library index (<see cref="MoreLikeThis"/>).</summary>
	public ItemGridRequest SimilarSeeAllRequest() => MoreLikeThis.SeeAllRequest(JellyfinClient, Dto, Similar);

	private async Task UpdateSimilar(BaseItemDto dto)
	{
		var response = await JellyfinClient.GetSimilarItems(dto);

		if (response is null or { Items: null })
		{
			return;
		}

		Similar = [.. response.Items.Select(BaseItemViewModel.FromDto)];
	}
}
