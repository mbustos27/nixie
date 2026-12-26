using System.Xml.Linq;

namespace FluentFin.Tests;

/// <summary>Nixie 1.23.7 (the overlap hunt's ED-3): the keyboard's ring on the first poster of an Editorial row.</summary>
public class EditorialShelfRingTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string Root => Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin");

	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts])).Replace("\r\n", "\n");

	/// <summary>
	/// 1.23.7 (the overlap hunt's ED-3): the room Editorial's shelf gives a poster's focus ring was its scroller's padding, and a
	/// scroll viewer clips at its presenter, inside the padding: the first poster's ring was cut at its top and left. The cards
	/// draw past the presenter and the scroller's own bounds clip them; the padding (the row's layout, which paging reads) stays.
	/// The running app: then-1236-overlap.ps1, part ring.
	/// </summary>
	[Fact]
	public void EditorialsShelf_ClipsItsRowAtTheRingsRoom_NotAtThePosters()
	{
		var code = Source("Themes", "Editorial", "Controls", "EditorialShelf.xaml.cs");
		var adopt = code[code.IndexOf("private void AdoptRow()", StringComparison.Ordinal)..code.IndexOf("private void SeeAllButton_Click(", StringComparison.Ordinal)];
		Assert.Contains("Row.Margin = new Thickness(-RingRoom, -RingRoom, -RingRoom, 0);", adopt);
		Assert.Contains("_scroller.Padding = new Thickness(RingRoom, RingRoom, RingRoom, 0);", adopt);
		Assert.Contains("_scroller.CanContentRenderOutsideBounds = true;", adopt);
		Assert.Contains("_scroller.SizeChanged += (_, _) => ClipRow();", adopt);
		Assert.Contains("scroller.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, scroller.ActualWidth, scroller.ActualHeight) };", adopt);
		// the ring (4 px outside the art) and the opened rim fit the room
		var poster = XDocument.Load(Path.Combine(Root, "Themes", "Editorial", "Controls", "EditorialPoster.xaml"));
		var ring = poster.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "FocusRing");
		Assert.Equal("-4", (string?)ring.Attribute("Margin"));
		Assert.Contains("private const double RingRoom = 10;", code);
	}
}
