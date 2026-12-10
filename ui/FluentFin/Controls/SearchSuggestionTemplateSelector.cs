using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>fluentfin-mpv: the search box's rows: an item, or a message (no results, a failed search: SearchSuggestions).</summary>
public sealed partial class SearchSuggestionTemplateSelector : DataTemplateSelector
{
	public DataTemplate? ItemTemplate { get; set; }

	public DataTemplate? MessageTemplate { get; set; }

	/// <summary>Seaglass 1.1.4: the "See all n results" row (SearchSeeAll).</summary>
	public DataTemplate? SeeAllTemplate { get; set; }

	/// <summary>Nixie 1.13 (qol #11): a recent search (SearchRecent).</summary>
	public DataTemplate? RecentTemplate { get; set; }

	/// <summary>Nixie 1.13 (qol #11): "Clear recent searches" (SearchClearRecent).</summary>
	public DataTemplate? ClearRecentTemplate { get; set; }

	protected override DataTemplate? SelectTemplateCore(object item) => item switch
	{
		SearchMessage => MessageTemplate,
		SearchSeeAll => SeeAllTemplate,
		SearchRecent => RecentTemplate,
		SearchClearRecent => ClearRecentTemplate,
		_ => ItemTemplate,
	};

	protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
