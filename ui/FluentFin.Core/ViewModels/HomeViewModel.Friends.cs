using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Outside;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.Social;

namespace FluentFin.Core.ViewModels;

public partial class HomeViewModel
{
	/// <summary>Nixie 1.19 (social): the most cards the "Suggested by friends" row shows.</summary>
	public const int SuggestedRowLength = 20;

	/// <summary>Titles friends suggested that this library has, newest first. Matched here by provider ids, on this PC only.</summary>
	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> SuggestedItems { get; set; } = [];

	[ObservableProperty]
	public partial bool HasSuggestedItems { get; set; }

	/// <summary>The friends store, or null where the app has none (a test host).</summary>
	internal static Func<SocialStore?> SuggestionStore { get; set; } = () =>
	{
		try
		{
			return Locator.GetService<SocialStore>();
		}
		catch (ArgumentException)
		{
			return null;
		}
	};

	/// <summary>
	/// The suggestions in the inbox (not dismissed) that <paramref name="snapshot"/>'s library holds, as cards. Never throws: Home has the
	/// row or doesn't, and the rest of Home is unaffected.
	/// </summary>
	internal void ShowSuggestedByFriends(IndexSnapshot snapshot)
	{
		try
		{
			var cards = SuggestedCards(SuggestionStore(), snapshot);
			if (cards.Count == SuggestedItems.Count && cards.Select(x => x.Dto.Id).SequenceEqual(SuggestedItems.Select(x => x.Dto.Id)))
			{
				return;
			}

			SuggestedItems = [.. cards];
			HasSuggestedItems = cards.Count > 0;
		}
		catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
		{
			SuggestedItems = [];
			HasSuggestedItems = false;
		}
	}

	/// <summary>
	/// Home shown again (a visit, or Back to a kept Home) after the Friends page may have added or dismissed a suggestion: the row follows
	/// the inbox at once, from the index already in memory. Nothing is read from the server.
	/// </summary>
	private void RefreshSuggestedFromIndex()
	{
		if (SmartCollectionServices.Index?.Current is { } snapshot && (snapshot.Key is not { } key || key == Services.HomeCache.FileKey(Session.Url ?? "", Session.User)))
		{
			ShowSuggestedByFriends(snapshot);
		}
	}

	internal static IReadOnlyList<BaseItemViewModel> SuggestedCards(SocialStore? store, IndexSnapshot snapshot)
	{
		if (store is null)
		{
			return [];
		}

		var wanted = store.Inbox().SelectMany(i => i.Pack.Titles).Where(t => t.HasId).DistinctBy(t => (t.Kind, t.Tmdb, t.Imdb, t.Tvdb)).ToList();
		if (wanted.Count == 0)
		{
			return [];
		}

		var matcher = new OutsideMatcher(snapshot);
		return [.. matcher.MatchAll(wanted.Select(t => t.ToRef())).DistinctBy(e => e.Id).Take(SuggestedRowLength).Select(e => BaseItemViewModel.FromDto(e.ToDto()))];
	}
}
