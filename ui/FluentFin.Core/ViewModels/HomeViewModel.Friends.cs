using System.Collections.ObjectModel;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Outside;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.Social;
using Jellyfin.Sdk.Generated.Models;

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
			_ = ReadPicturesOf(SuggestedItems); // 1.20.1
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
			_ = ShowExtraListsAsync(snapshot); // 1.20.1: a list turned on or off in Settings since: its row follows
		}
	}

	/// <summary>1.21 (friend inbox): a suggestion that arrives while Home shows is in the row at once.</summary>
	private void ListenToSuggestions()
	{
		if (SuggestionStore() is not { } store)
		{
			return;
		}

		System.Reactive.Linq.Observable.FromEvent(h => store.Delivered += h, h => store.Delivered -= h)
			.ObserveOn(ReactiveUI.RxSchedulers.MainThreadScheduler)
			.Subscribe(_ => RefreshSuggestedFromIndex())
			.DisposeWith(_disposable);
	}

	/// <summary>1.20.1: a watched or favorite change reaches these two rows' cards, as every other row's.</summary>
	private void ProcessSocialItemChanged(UserItemDataDto userData, Guid guid)
	{
		foreach (var card in SuggestedItems.Concat(ExtraItems).Where(x => x.Id == guid).ToList())
		{
			ApplyUserData(card, userData);
		}
	}

	/// <summary>1.20.1: on Silo, the posters of a row made from the index (<see cref="Services.SiloRowPictures"/>); Home left ends it.</summary>
	private Task ReadPicturesOf(ObservableCollection<BaseItemViewModel> row)
	{
		var cancel = new CancellationTokenSource();
		_disposable.Add(System.Reactive.Disposables.Disposable.Create(cancel.Cancel));
		return Services.SiloRowPictures.FillAsync(JellyfinClient, [row], cancel.Token);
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
