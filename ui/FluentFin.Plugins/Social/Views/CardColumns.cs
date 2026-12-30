using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace FluentFin.Plugins.Social.Views;

/// <summary>
/// The friends' cards: up to <see cref="Wide"/> of them take the whole width, one under the other; more stand in columns of one width, as many as
/// <see cref="MinColumnWidth"/> leaves room for. A row is as high as its highest card. The three choices on a card use it too.
/// </summary>
public sealed partial class CardColumns : Panel
{
	public double MinColumnWidth { get; set; } = 440;

	public double Gap { get; set; } = 12;

	public int Wide { get; set; } = 2;

	/// <summary>All of them side by side, or each on its own row.</summary>
	public bool InOneRow { get; set; }

	private int _columns = 1;

	private double WidthOf(double room, int columns) => Math.Max(0, (room - (Gap * (columns - 1))) / columns);

	protected override Size MeasureOverride(Size availableSize)
	{
		var room = double.IsInfinity(availableSize.Width) ? MinColumnWidth : availableSize.Width;
		_columns = FluentFin.Core.Social.CardGrid.Columns(room, Children.Count, MinColumnWidth, Gap, Wide, InOneRow);
		var width = WidthOf(room, _columns);
		double height = 0;
		double row = 0;
		for (var i = 0; i < Children.Count; i++)
		{
			Children[i].Measure(new Size(width, double.PositiveInfinity));
			row = Math.Max(row, Children[i].DesiredSize.Height);
			if ((i + 1) % _columns == 0 || i == Children.Count - 1)
			{
				height += row + (i == Children.Count - 1 ? 0 : Gap);
				row = 0;
			}
		}

		return new Size(room, height);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		var width = WidthOf(finalSize.Width, _columns);
		double y = 0;
		for (var first = 0; first < Children.Count; first += _columns)
		{
			double row = 0;
			for (var i = first; i < Math.Min(first + _columns, Children.Count); i++)
			{
				row = Math.Max(row, Children[i].DesiredSize.Height);
			}

			for (var i = first; i < Math.Min(first + _columns, Children.Count); i++)
			{
				Children[i].Arrange(new Rect((i - first) * (width + Gap), y, width, row));
			}

			y += row + Gap;
		}

		return finalSize;
	}
}
