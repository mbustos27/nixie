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
		try
		{
			var (header, cards) = await ExtraCardsAsync(ExtraSourcesOf(), snapshot, cancel); // back on the page's thread: the row's properties change there
			if (cards.Count == 0)
			{
				ExtraItems = [];
				HasExtraItems = false;
				return;
			}

			ExtraHeader = header;
			ExtraItems = [.. cards];
			HasExtraItems = true;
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

		var matcher = new OutsideMatcher(snapshot);
		foreach (var source in Enum.GetValues<ExtraSource>())
		{
			if (await sources.LoadAsync(source, cancel).ConfigureAwait(false) is not { } list)
			{
				continue;
			}

			var cards = matcher.MatchAll(list.Titles.Select(t => t.Ref)).DistinctBy(e => e.Id).Take(ExtraRowLength).Select(e => BaseItemViewModel.FromDto(e.ToDto())).ToList();
			if (cards.Count > 0)
			{
				return (list.Name, cards);
			}
		}

		return ("", []);
	}
}
