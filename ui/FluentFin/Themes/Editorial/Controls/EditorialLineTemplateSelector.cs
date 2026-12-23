using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Themes.Editorial.Controls;

/// <summary>Editorial: the Library grid's lines, each with its template (a section's heading, a row of posters, details).</summary>
/// <remarks>
/// Nixie 1.23.1: the templates are read from the page's resources by their keys each time, never kept here. The selector kept
/// them in properties (set in XAML), and every Editorial library page left with a row parked stayed in memory for good (about
/// 45 MB each): opening a title's details pushes a row out of the grid, and so does scrolling to the library's end.
/// <list type="bullet">
/// <item>An ItemsRepeater holds its selector by a plain COM reference, one the collector cannot see through.</item>
/// <item>It parks a row it has no use for in a pool attached to the row's DataTemplate, and the pool reaches the grid.</item>
/// <item>So grid, selector, template, pool, grid was a cycle with the selector as its root: the page was never let go.</item>
/// </list>
/// With no template kept, the selector reaches nothing, and the page goes when it is left. The page is held weakly.
/// </remarks>
public sealed partial class EditorialLineTemplateSelector : DataTemplateSelector
{
	/// <summary>The key of a section's heading in the page's resources.</summary>
	public const string SectionKey = "SectionTemplate";

	/// <summary>The key of a row of posters.</summary>
	public const string RowKey = "RowTemplate";

	/// <summary>The key of a title's details in place.</summary>
	public const string DetailsKey = "DetailsTemplate";

	/// <summary>1.6 colpage: the key of a line of the list view (View > List): one title across the width.</summary>
	public const string ListRowKey = "ListRowTemplate";

	private WeakReference<FrameworkElement>? _owner;

	/// <summary>The page whose resources hold the templates (held weakly). Called once, before the grid has any line.</summary>
	public void OwnedBy(FrameworkElement owner) => _owner = new WeakReference<FrameworkElement>(owner);

	private DataTemplate? Template(string key) =>
		_owner is not null && _owner.TryGetTarget(out var owner) && owner.Resources.TryGetValue(key, out var value) ? value as DataTemplate : null;

	/// <summary>Which template a line gets, by its key in the page's resources (null: none).</summary>
	public static string? KeyFor(object? item) => item switch
	{
		EditorialSectionLine => SectionKey,
		EditorialRowLine { Metrics.ListForm: true } => ListRowKey,
		EditorialRowLine => RowKey,
		EditorialDetailsLine => DetailsKey,
		_ => null,
	};

	protected override DataTemplate? SelectTemplateCore(object item) => KeyFor(item) switch
	{
		ListRowKey => Template(ListRowKey) ?? Template(RowKey),
		{ } key => Template(key),
		null => null,
	};

	protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
