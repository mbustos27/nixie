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
		Key = null; // the last item's ids are not this one's, not even while these are read
		if (!Guid.TryParse(item, out var id))
		{
			return;
		}

		try
		{
			var key = WatchTogetherSession.KeyOf(await _read(id));
			if (_item == item)
			{
				Key = key; // still that item
			}
		}
		catch (Exception ex)
		{
			_failed?.Invoke(ex);
		}
	}

	public void Dispose() => _controls.PropertyChanged -= OnControlsChanged;
}
