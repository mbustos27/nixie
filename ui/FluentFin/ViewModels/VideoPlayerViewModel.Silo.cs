using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.11.1 (silo): a built-in player's play on Silo whose stream link runs out (Silo's signed reference lives with its plan, 24 h at
/// most). The player can't take a new link mid-stream, so 90 s before it runs out (<see cref="SiloClient.StreamDue"/>) the play reopens at
/// its spot on Silo's new plan (<see cref="SiloClient.RestreamAsync"/>), paused again if it was. The mpv player's is the bridge's
/// (<c>refresh_stream</c>, docs\BRIDGE.md §7).
/// </summary>
public partial class VideoPlayerViewModel
{
	/// <summary>How long the player's Stopped is the reopen's own (the old link let go), not the viewer's.</summary>
	internal static readonly TimeSpan RestreamQuiet = TimeSpan.FromSeconds(10);

	// UTC ticks: set on the UI thread, read on the player's own (its Stopped), so read and written whole
	private long _restreamingUntil;

	// the old stream's Stopped while the play reopens on its new link: no stop report (the play goes on)
	private bool Restreaming => DateTime.UtcNow.Ticks < Interlocked.Read(ref _restreamingUntil);

	/// <summary>Tests: whether the player's Stopped is the reopen's own now.</summary>
	internal bool RestreamingNow => Restreaming;

	private void ListenForStreamLinks()
	{
		if (siloClient is not { } silo)
		{
			return;
		}

		Observable.FromEventPattern<SiloStreamRefreshed>(h => silo.StreamDue += h, h => silo.StreamDue -= h)
			.Select(e => e.EventArgs)
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(due => _ = RestreamAsync(due))
			.DisposeWith(_disposables);
	}

	/// <summary>
	/// The play of <paramref name="due"/>'s session, if it is this page's, reopened at its spot on a new stream link: the same tracks as its
	/// start chose, its subtitle opened again, paused again if it was. True when it reopened; false when it isn't this page's play, the page
	/// moved on meanwhile, or Silo gave no new plan (the play then goes on until its link runs out).
	/// </summary>
	internal async Task<bool> RestreamAsync(SiloStreamRefreshed due)
	{
		if (siloClient is not { } silo || MediaPlayer is not { } mp || Playlist.SelectedItem is not { Media: { } media } item || media.PlaybackSessionId != due.SessionId)
		{
			return false;
		}

		var paused = !mp.IsPlaying;
		var offset = TimeSpan.FromSeconds(SiloPlayerTime.OffsetOf(media.PlaybackSessionId)); // the item's time is the player's plus this
		var fresh = await silo.RestreamAsync(due.SessionId, mp.Position);
		if (fresh is null || !ReferenceEquals(MediaPlayer, mp) || !ReferenceEquals(Playlist.SelectedItem, item) || !ReferenceEquals(item.Media, media))
		{
			return false;
		}

		var itemPosition = mp.Position + offset; // where it is now: it played on while Silo answered
		item.Media = fresh;
		PlayMethod = fresh.PlayMethod;
		var selection = item.Selection;
		var audioIndex = selection?.AudioStreamIndex ?? fresh.MediaSourceInfo.DefaultAudioStreamIndex;
		var audioOrdinal = selection?.AudioStreamIndex is { } selectedAudio && fresh.PlayMethod == PlaybackProgressInfo_PlayMethod.DirectPlay
			? fresh.MediaSourceInfo.MediaStreams?.Where(x => x.Type == MediaStream_Type.Audio).ToList().FindIndex(x => x.Index == selectedAudio)
			: null;

		Interlocked.Exchange(ref _restreamingUntil, (DateTime.UtcNow + RestreamQuiet).Ticks);
		if (!mp.Play(fresh.Uri, audioIndex ?? 0, audioOrdinal is >= 0 ? audioOrdinal : null))
		{
			logger.LogError("Unable to open the play's new stream link ({Playback})", DescribePlayback());
		}

		if (SiloPlayerTime.PlayerPosition(fresh.PlaybackSessionId, itemPosition) is { } at)
		{
			mp.SeekTo(at);
		}

		if (paused)
		{
			mp.Pause();
		}

		var subtitleIndex = selection?.SubtitleStreamIndex ?? fresh.MediaSourceInfo.DefaultSubtitleStreamIndex;
		if (fresh.MediaSourceInfo.MediaStreams?.FirstOrDefault(x => x.Type == MediaStream_Type.Subtitle && x.Index == subtitleIndex) is { } subtitleStream)
		{
			_ = OpenSubtitlesWhenReady(mp, item, fresh, subtitleStream);
		}

		logger.LogInformation("The play went on on a new stream link from {Position} ({Player}, {How})", itemPosition, MediaPlayerType,
			fresh.PlaybackSessionId == due.SessionId ? "the same play session" : "a new play session");
		return true;
	}
}
