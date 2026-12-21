using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Outside;
using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.ViewModels;

// Nixie 1.19 (social, extras): Home's row of the first opt-in list (TVmaze, AniList, MDBList) that has titles this library holds
public partial class HomeViewModel
{
	public const int ExtraRowLength = 20;

	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> ExtraItems { get; set; } = [];

	[ObservableProperty]
	public partial bool HasExtraItems { get; set; }

	[ObservableProperty]
	public partial string ExtraHeader { get; set; } = "";

	private int _extraAsk;

	/// <summary>The extras' reader, or null where the app has none (a test host).</summary>
	internal static Func<ExtraSources?> ExtraSourcesOf { get; set; } = () =>
	{
		try
		{
			return Locator.GetService<ExtraSources>();
		}
		catch (ArgumentException)
		{
			return null;
		}
	};

	/// <summary>
	/// After the first screen: reads each site that is on (at most once a day each, off the screen's path), matches its titles to the library
	/// on this PC and shows the first list that has any. Never throws; with every switch off nothing is contacted and no row shows.
	/// </summary>
	internal async Task ShowExtraListsAsync(IndexSnapshot snapshot, CancellationToken cancel = default)
	{
		var ask = ++_extraAsk;
		var session = Session;
		try
		{
			var sources = ExtraSourcesOf();
			var (header, cards) = await Task.Run(() => ExtraCardsAsync(sources, snapshot, cancel), cancel); // back on the page's thread: the row's properties change there
			if (ask != _extraAsk || Session != session)
			{
				return; // 1.20.1: a newer ask has it, or another server or user does
			}

			if (HasExtraItems && header == ExtraHeader && cards.Select(x => x.Dto.Id).SequenceEqual(ExtraItems.Select(x => x.Dto.Id)))
			{
				return; // the row as it is: nothing is drawn again
			}

			if (cards.Count == 0)
			{
				ExtraItems = [];
				HasExtraItems = false;
				return;
			}

			ExtraHeader = header;
			ExtraItems = [.. cards];
			HasExtraItems = true;
			_ = ReadPicturesOf(ExtraItems); // 1.20.1
		}
		catch (Exception)
		// the row is an extra: whatever goes wrong with it (a site, a parse, a number too big) leaves it out and leaves Home as it is, and nothing is left unobserved
		{
			ExtraItems = [];
			HasExtraItems = false;
		}
	}

	internal static async Task<(string Header, IReadOnlyList<BaseItemViewModel> Cards)> ExtraCardsAsync(ExtraSources? sources, IndexSnapshot snapshot, CancellationToken cancel)
	{
		if (sources is null)
		{
			return ("", []);
		}

		OutsideMatcher? matcher = null; // the whole library's ids: only once there is a list to match
		foreach (var source in Enum.GetValues<ExtraSource>())
		{
			if (await sources.LoadAsync(source, cancel).ConfigureAwait(false) is not { } list)
			{
				continue;
			}

			matcher ??= new OutsideMatcher(snapshot);
			var cards = matcher.MatchAll(list.Titles.Select(t => t.Ref)).DistinctBy(e => e.Id).Take(ExtraRowLength).Select(e => BaseItemViewModel.FromDto(e.ToDto())).ToList();
			if (cards.Count > 0)
			{
				return (list.Name, cards);
			}
		}

		return ("", []);
	}
}
