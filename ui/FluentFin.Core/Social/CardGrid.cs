namespace FluentFin.Core.Social;

/// <summary>How many columns the Friends page's cards stand in.</summary>
public static class CardGrid
{
	public static int Columns(double room, int cards, double minColumn, double gap, int wide, bool inOneRow = false)
	{
		if (cards <= wide || !(room > 0))
		{
			return 1;
		}

		var columns = Math.Clamp((int)((room + gap) / (minColumn + gap)), 1, cards);
		return inOneRow && columns < cards ? 1 : columns; // the choices of one question: side by side, or one under the other, never two and one
	}
}

/// <summary>
/// The Friends page's two columns: the friends at the left, what they sent at the right, once there is room for both; one under the other below
/// that. Posters stand in rows of whole columns that fill the width.
/// </summary>
public static class FriendsLayout
{
	/// <summary>The room, inside the page's own margins, from which there are two columns (a window of about 1200).</summary>
	public const double TwoColumnsFrom = 1080;

	/// <summary>Inside a hero without a picture: what the friend sees beside who they are.</summary>
	public static bool ChoicesBeside(double room) => room >= 900;

	public const double ColumnGap = 32, PosterGap = 16, MinPoster = 126; // two rows of them, one under the other, fit on a 1080 screen

	/// <summary>The second column's width; 0: there is one column.</summary>
	public static double SideWidth(double room, bool hasSide) => hasSide && room >= TwoColumnsFrom ? Math.Round(Math.Clamp(room * 0.37, 400, 760)) : 0;

	/// <summary>How many posters stand side by side in <paramref name="room"/>, and how wide each is.</summary>
	public static (int Columns, double Width) Posters(double room, double min = MinPoster, double gap = PosterGap)
	{
		var columns = Math.Max(1, (int)((room + gap) / (min + gap)));
		return (columns, Math.Max(0, Math.Floor((room - (gap * (columns - 1))) / columns)));
	}

	/// <summary>Where each item goes, given how many posters wide it is: the row and the column it starts in, and how many it takes. An item wider than the row has a row of its own.</summary>
	public static IReadOnlyList<(int Row, int Column, int Span)> Place(IReadOnlyList<int> spans, int columns)
	{
		var places = new (int, int, int)[spans.Count];
		var (row, column) = (0, 0);
		for (var i = 0; i < places.Length; i++)
		{
			var span = Math.Clamp(spans[i], 1, columns);
			if (column + span > columns)
			{
				(row, column) = (row + 1, 0);
			}

			places[i] = (row, column, span);
			column += span;
		}

		return places;
	}
}
