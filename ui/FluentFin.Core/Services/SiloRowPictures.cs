using System.Collections.ObjectModel;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.20.1: rows made from the library index on Silo (the Collections page's titles, Home's "Suggested by friends" and extra lists)
/// have a poster tag but no picture address until Silo is asked: they stayed blank. As Home's Made by Nixie rows do since 1.15.1, the
/// addresses are read behind, and each card is made again where it stands. Nothing is asked on Jellyfin.
/// </summary>
internal static class SiloRowPictures
{
	/// <summary>True when it ran to its end (or had nothing to do); false when it was left before. Never throws. Call it on the rows' thread.</summary>
	public static async Task<bool> FillAsync(IJellyfinClient? client, IReadOnlyList<ObservableCollection<BaseItemViewModel>> rows, CancellationToken cancel)
	{
		try
		{
			var cards = rows.SelectMany(x => x).Select(x => x.Dto).Where(x => x?.Id is not null).DistinctBy(x => x.Id).ToList();
			if (cards.Count == 0 || SiloCardPicturesOf.Of(client) is not { } pictures)
			{
				return true;
			}

			var read = (await pictures.ReadPicturesAsync(cards, cancel)).ToHashSet();
			if (cancel.IsCancellationRequested)
			{
				return false;
			}

			foreach (var row in rows)
			{
				for (var i = 0; i < row.Count; i++)
				{
					if (row[i].Dto is { Id: { } id } dto && read.Contains(id))
					{
						row[i] = BaseItemViewModel.FromDto(dto);
					}
				}
			}

			return true;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception)
		{
			return true; // the tiles stay as they are
		}
	}
}
