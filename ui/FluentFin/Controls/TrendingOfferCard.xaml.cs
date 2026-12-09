using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.13 (clear): the trending offer (<see cref="TrendingOffer"/>) in the Collections page's Made by Nixie heading row, made only
/// for that row (x:Load on <c>CollectionsRow.OffersTrending</c>). Its switches follow Settings' while it is on the page.
/// </summary>
public sealed partial class TrendingOfferCard : UserControl
{
	public TrendingOffer Offer { get; } = new(
		new TrendingSourcesSettingsViewModel(App.GetService<TrendingSources>(), App.GetService<TmdbToken>(),
			Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread() is { } queue ? a => queue.TryEnqueue(() => a()) : null),
		App.GetService<ILocalSettingsService>());

	public TrendingOfferCard()
	{
		InitializeComponent();
		// closed, it takes no room (nor the row's spacing around it)
		Visibility = Offer.IsShown ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
		Offer.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(TrendingOffer.IsShown))
			{
				Visibility = Offer.IsShown ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
			}
		};
		Loaded += (_, _) => Offer.Trending.Attach();
		Unloaded += (_, _) => Offer.Trending.Detach(); // nothing held once it leaves the page
	}

	/// <summary>The offer's X: closed for good (a close by IsOpen following the offer is not the user's).</summary>
	private void OnTrendingOfferClose(InfoBar sender, object args) => Offer.Close();
}
