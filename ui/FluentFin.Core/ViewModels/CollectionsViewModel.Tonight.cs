using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.ViewModels;

/// <summary>One row of titles to play on the Collections page: its title and its cards.</summary>
public sealed class CollectionsTitleRow(string key, string title)
{
	public string Key { get; } = key;

	public string Title { get; } = title;

	public ObservableCollection<BaseItemViewModel> Items { get; } = [];
}

/// <summary>Tonight's pick as the page shows it.</summary>
public sealed partial class TonightPickViewModel : ObservableObject
{
	[ObservableProperty]
	public partial BaseItemDto Dto { get; set; } = new();

	public string Name => Dto.Name ?? "";

	[ObservableProperty]
	public partial string Facts { get; set; } = "";

	[ObservableProperty]
	public partial string Reason { get; set; } = "";

	/// <summary>The server's summary, once its item is in ("" before: the space is the page's).</summary>
	[ObservableProperty]
	public partial string Overview { get; set; } = "";

	/// <summary>The server's full item (for the backdrop); null until it is in.</summary>
	[ObservableProperty]
	public partial BaseItemDto? Full { get; set; }

	[ObservableProperty]
	public partial bool HasAnother { get; set; }

	public string PlayName => $"Play {Name}";

	public string DetailsName => $"Details for {Name}";

	public string SpokenName => $"Tonight's pick: {Name}. {Reason}";

	partial void OnDtoChanged(BaseItemDto value)
	{
		OnPropertyChanged(nameof(Name));
		OnPropertyChanged(nameof(PlayName));
		OnPropertyChanged(nameof(DetailsName));
		OnPropertyChanged(nameof(SpokenName));
	}

	partial void OnReasonChanged(string value) => OnPropertyChanged(nameof(SpokenName));
}

/// <summary>
/// Nixie 1.16: Tonight's pick and the rows of titles to play above the collections (<see cref="SmartCollections.Tonight"/>),
/// made with the collections off the UI thread.
/// </summary>
public partial class CollectionsViewModel
{
	/// <summary>The pick, or null (See all, no index yet, everything watched).</summary>
	[ObservableProperty]
	public partial TonightPickViewModel? Pick { get; private set; }

	/// <summary>
	/// 1.16.1: a first read of the libraries is running and Tonight's pick is still to come (it waits for the whole index, seconds
	/// after the server's collections): its panel's space is kept, so the collections the user sees don't move when it arrives.
	/// </summary>
	[ObservableProperty]
	public partial bool PickPending { get; internal set; }

	/// <summary>The pick's panel is in the page: the pick, or its kept space.</summary>
	public bool ShowsPickSpace => Pick is not null || (PickPending && !Place.SeeAll && Place.Section == CollectionsSection.All);

	/// <summary>There is a pick to show (not only its kept space).</summary>
	public bool HasPick => Pick is not null;

	partial void OnPickChanged(TonightPickViewModel? value)
	{
		OnPropertyChanged(nameof(ShowsPickSpace));
		OnPropertyChanged(nameof(HasPick));
	}

	partial void OnPickPendingChanged(bool value) => OnPropertyChanged(nameof(ShowsPickSpace));

	public ObservableCollection<CollectionsTitleRow> TitleRows { get; } = [];

	private Tonight _tonight = Tonight.None;

	// how far "Another" has gone, on the day it was pressed
	private (int Day, int Skip) _another;

	/// <summary>Tonight's "Another": the next of the day's picks (no read of the library: the picks are made).</summary>
	public Task Another()
	{
		if (_tonight.Picks.Count < 2)
		{
			return Task.CompletedTask;
		}

		var day = SmartCollectionCatalog.Now(_time).DayOfYear;
		_another = (day, (_another.Day == day ? _another.Skip : 0) + 1);
		return ShowPick();
	}

	public void PlayPick()
	{
		if (Pick is { } pick)
		{
			_ = commands.PlayDto(pick.Full ?? pick.Dto);
		}
	}

	public void OpenPick()
	{
		if (Pick is { } pick)
		{
			commands.DisplayDto(pick.Full ?? pick.Dto);
		}
	}

	// the rows and the pick of this show; none on a See all
	internal void ShowTonight(Tonight? made)
	{
		if (made is not null)
		{
			_tonight = made;
		}

		var rows = Place.SeeAll ? [] : _tonight.Rows;
		var same = rows.Count == TitleRows.Count && rows.Zip(TitleRows).All(x => x.First.Key == x.Second.Key && x.First.Title == x.Second.Title
			&& x.First.Titles.Select(t => t.Id).SequenceEqual(x.Second.Items.Select(c => c.Dto?.Id ?? Guid.Empty)));
		if (!same)
		{
			TitleRows.Clear();
			foreach (var row in rows)
			{
				var shelf = new CollectionsTitleRow(row.Key, row.Title);
				foreach (var title in row.Titles)
				{
					shelf.Items.Add(BaseItemViewModel.FromDto(title.ToDto()));
				}

				TitleRows.Add(shelf);
			}
		}

		if (!same)
		{
			Pictures.Start(); // 1.20.1
		}

		PickLoaded = ShowPick();
		if (made is not null || Place.SeeAll)
		{
			PickPending = false; // after the pick is set: the panel's space is never let go in between
		}
	}

	/// <summary>1.20.1: on Silo, the rows' posters whose addresses aren't known yet, read behind them; the page left ends it, and Back asks for the rest.</summary>
	/// <remarks>1.21.1: then the collections' tiles, whose covers are made of titles' posters: the first of each row before the ones to scroll to.</remarks>
	internal SiloRowPictures Pictures => field ??= new(() => JellyfinClient, () =>
		TitleRows.SelectMany(x => x.Items).Select(x => x.Dto)
			.Concat(Rows.SelectMany(x => x.Tiles.Take(TilesInView)).Concat(GridTiles).Concat(Rows.SelectMany(x => x.Tiles.Skip(TilesInView))).SelectMany(x => x.Mosaic)),
		came =>
		{
			SiloRowPictures.DrawAgain(TitleRows.Select(x => x.Items), came);
			foreach (var tile in Rows.SelectMany(x => x.Tiles).Concat(GridTiles))
			{
				tile.DrawAgain(came);
			}
		});

	// about how many of a row's tiles a wide window shows
	private const int TilesInView = 8;

	/// <summary>Tests: the pick's full item read (done when none was asked).</summary>
	internal Task PickLoaded { get; private set; } = Task.CompletedTask;

	private async Task ShowPick()
	{
		if (Place.SeeAll || _tonight.Picks.Count == 0)
		{
			Pick = null;
			return;
		}

		var day = SmartCollectionCatalog.Now(_time).DayOfYear;
		var at = (_another.Day == day ? _another.Skip : 0) % _tonight.Picks.Count;
		var candidate = _tonight.Picks[at];
		var pick = Pick ?? new TonightPickViewModel();
		pick.HasAnother = _tonight.Picks.Count > 1;
		pick.Reason = candidate.Reason;
		if (pick.Dto.Id != candidate.Title.Id)
		{
			pick.Full = null;
			pick.Overview = "";
			pick.Dto = candidate.Title.ToDto();
			pick.Facts = FactsOf(candidate.Title);
		}

		Pick = pick;
		if (pick.Full is not null)
		{
			return;
		}

		// the one title's own item (its summary and backdrop); without it the pick shows as the index has it
		try
		{
			if (await JellyfinClient.GetItem(candidate.Title.Id) is { } full && pick.Dto.Id == candidate.Title.Id)
			{
				pick.Full = full;
				pick.Overview = full.Overview ?? "";
				if (SiloCardPicturesOf.Of(JellyfinClient) is not null)
				{
					pick.Dto = candidate.Title.ToDto(); // 1.20.1: its poster's address came with the item: drawn now
				}
			}
		}
		catch (Exception ex)
		{
			_log.LogDebug("Collections: Tonight's pick's item didn't come ({Error})", ex.GetType().Name);
		}
	}

	/// <summary>"2019 · 1 h 52 min · Crime, Drama".</summary>
	internal static string FactsOf(IndexEntry title)
	{
		List<string> facts = [];
		if (title.Year is { } year)
		{
			facts.Add(year.ToString(CultureInfo.CurrentCulture));
		}

		if (title.Kind == IndexKind.Series)
		{
			facts.Add("Show");
		}
		else if (title.RunTimeTicks is { } ticks and > 0)
		{
			var minutes = (int)Math.Round(TimeSpan.FromTicks(ticks).TotalMinutes);
			facts.Add(minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{minutes} min");
		}

		if (title.Genres.Length > 0)
		{
			facts.Add(string.Join(", ", title.Genres.Take(3)));
		}

		return string.Join(" · ", facts);
	}
}
