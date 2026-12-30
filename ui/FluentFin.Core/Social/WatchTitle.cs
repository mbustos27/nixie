using System.ComponentModel;
using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.20.1 (Watch together): the ids every server shares of the title the player has now (<see cref="WatchTogetherSession.KeyOf"/>).
/// The player's item is not known when a play is accepted, it comes with the backend's <c>item</c> event, and again with each next
/// episode: so this follows the controls' item. In 1.19 and 1.20.0 it was read once, before there was an item: both sides of a direct
/// link had no title, and nothing was ever kept in step.
/// </summary>
public sealed class WatchTitle : IDisposable
{
	private readonly MpvControlsViewModel _controls;
	private readonly Func<Guid, Task<BaseItemDto?>> _read;
	private readonly Action<Exception>? _failed;
	private string? _item;

	public WatchTitle(MpvControlsViewModel controls, Func<Guid, Task<BaseItemDto?>> read, Action<Exception>? failed = null)
	{
		_controls = controls;
		_read = read;
		_failed = failed;
		_controls.PropertyChanged += OnControlsChanged;
		_ = Load();
	}

	/// <summary>"tmdb:603,imdb:tt0133093"; null until the item's ids are read, and when it has none.</summary>
	public string? Key { get; private set; }

	/// <summary>After 1.23.11: the title with its show's ids too (<see cref="WatchTitleRef"/>). Null until read, and for one no other server could know.</summary>
	public WatchTitleRef? Ref { get; private set; }

	/// <summary>The title's name in this library.</summary>
	public string? Name { get; private set; }

	/// <summary>The item's ids are read, or could not be: until then nobody can say which title it is.</summary>
	public bool IsRead { get; private set; }

	/// <summary>How long to wait before a read that failed is made again; a party can't match a title it couldn't read.</summary>
	internal TimeSpan Again { get; init; } = TimeSpan.FromSeconds(2);

	private const int Tries = 3;

	/// <summary>A title as this PC's own screens name it: a film, or a show with the episode's number.</summary>
	internal static string? NameOf(BaseItemDto? dto) => dto?.Type == BaseItemDto_Type.Episode && dto.SeriesName is { Length: > 0 } show
		? $"{show} {ItemLabels.EpisodeCode(dto)}".TrimEnd() : dto?.Name;

	private void OnControlsChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(MpvControlsViewModel.ItemId))
		{
			_ = Load();
		}
	}

	private async Task Load()
	{
		var item = _controls.ItemId;
		if (item == _item)
		{
			return;
		}

		_item = item;
		(Key, Ref, Name, IsRead) = (null, null, null, false); // the last item's ids are not this one's, not even while these are read
		if (!Guid.TryParse(item, out var id))
		{
			return;
		}

		for (var left = Tries; left > 0 && _item == item; left--)
		{
			try
			{
				var dto = await _read(id);
				if (_item != item)
				{
					return;
				}

				var key = WatchTogetherSession.KeyOf(dto); // still that item
				(Key, Name) = (key, NameOf(dto));
				var whole = await WatchTitleRef.OfAsync(dto, _read); // an episode's show is a second read
				// a read of Silo's own API that failed answers null, it doesn't throw; and many episodes are known by their show's ids alone
				var isShort = dto is null || (dto is { Type: BaseItemDto_Type.Episode, SeriesId: not null } && whole?.SeriesKey is null);
				if (isShort && left > 1)
				{
					await Task.Delay(Again);
					continue;
				}

				if (_item == item)
				{
					(Ref, IsRead) = (whole ?? (key is null ? null : new WatchTitleRef(false, key)), true);
				}

				return;
			}
			catch (Exception ex)
			{
				_failed?.Invoke(ex);
			}

			if (left > 1)
			{
				await Task.Delay(Again);
			}
		}

		if (_item == item)
		{
			IsRead = true; // it plays on; the party says it can't be matched
		}
	}

	public void Dispose() => _controls.PropertyChanged -= OnControlsChanged;
}
