using System.ComponentModel;
using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social.Sync;

/// <summary>
/// Nixie 1.23 (friend status): tells <see cref="FriendPresence"/> what the player has, while the player page is open: which item, and whether it
/// is paused. The item's shared ids are read from the server only when <see cref="FriendPresence"/> asks, which it does while some friend gets
/// titles; for everyone else playing only counts as being there. Like <see cref="WatchTitle"/>, it follows the controls' item, which comes
/// after the play was accepted and again with each next episode.
/// </summary>
public sealed class PlayingStatus : IDisposable
{
	private readonly MpvControlsViewModel _controls;
	private readonly FriendPresence _presence;
	private readonly Func<Guid, Task<BaseItemDto?>> _read;

	public PlayingStatus(MpvControlsViewModel controls, FriendPresence presence, Func<Guid, Task<BaseItemDto?>> read)
	{
		(_controls, _presence, _read) = (controls, presence, read);
		_controls.PropertyChanged += OnControlsChanged;
		Tell();
	}

	private void OnControlsChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(MpvControlsViewModel.ItemId) or nameof(MpvControlsViewModel.IsPaused))
		{
			Tell();
		}
	}

	private void Tell()
	{
		var item = _controls.ItemId;
		_presence.Playing(item, _controls.IsPaused, item is null ? null : () => WatchedOf(item, _read));
	}

	/// <summary>
	/// What a friend may be told plays: a film by its own shared ids; an episode by its show's, with the season and episode numbers. Null for
	/// anything else, and for a title with no id every server shares (a home video): nothing of this server's own is ever named.
	/// </summary>
	public static async Task<WatchedTitle?> WatchedOf(string? item, Func<Guid, Task<BaseItemDto?>> read)
	{
		if (!Guid.TryParse(item, out var id) || await read(id).ConfigureAwait(false) is not { } dto)
		{
			return null;
		}

		if (dto.Type == BaseItemDto_Type.Episode)
		{
			return dto.SeriesId is { } series && FriendSuggest.TitleOf(await read(series).ConfigureAwait(false)) is { } show
				? WatchedTitle.Clean(new WatchedTitle(show, dto.ParentIndexNumber, dto.IndexNumber))
				: null;
		}

		return FriendSuggest.TitleOf(dto) is { Kind: PackTitle.Movie } film ? WatchedTitle.Clean(new WatchedTitle(film)) : null;
	}

	/// <summary>The player page is left: nothing plays any more.</summary>
	public void Dispose()
	{
		_controls.PropertyChanged -= OnControlsChanged;
		_presence.Stopped();
	}
}
