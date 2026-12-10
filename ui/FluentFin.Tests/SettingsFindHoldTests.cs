namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.13 (the review of the qol stream, Minor 2): Find a setting fought the cards the page shows or hides. "player" typed, Windows
/// Media Player picked, the box emptied: the mpv cards came back; and the playback preferences, shown once loaded, showed unfiltered
/// over "No settings match". The find now holds its hiding over the page's own value (never writing it), lets go to what the page says
/// now, and narrows again when the page shows or hides a setting while words are in the box. The gate's qol-settings row checks both
/// on screen.
/// </summary>
public sealed class SettingsFindHoldTests
{
	private static string Code(params string[] parts) =>
		File.ReadAllText(AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts]))).Replace("\r\n", "\n", StringComparison.Ordinal);

	[Fact]
	public void TheFind_NeverWritesThePagesVisibility_ItHoldsItsOwnOverIt()
	{
		var find = Code("Controls", "SettingsFindFilter.cs");
		// the page's value is never set by the find (setting it lost what the page said under it)
		Assert.DoesNotMatch(@"\.Visibility\s*=\s*Visibility\.", find);
		Assert.DoesNotContain("SetValue(UIElement.VisibilityProperty", find, StringComparison.Ordinal);
		// what the page says is its own value under the hold, and it decides what the find may hide
		Assert.Contains("element.GetAnimationBaseValue(UIElement.VisibilityProperty)", find, StringComparison.Ordinal);
		Assert.Contains("if (!PageShows(element))\n\t\t{\n\t\t\treturn 0;", find, StringComparison.Ordinal);
		Assert.Contains("if (!shows && PageShows(element))", find, StringComparison.Ordinal);
		// hidden by a hold; let go, the element is as the page says now
		Assert.Contains("Storyboard.SetTargetProperty(hidden, nameof(UIElement.Visibility));", find, StringComparison.Ordinal);
		Assert.Contains("Hold(element).Stop(); // shown as the page says now", find, StringComparison.Ordinal);
		Assert.Contains("Hold(element).Begin();", find, StringComparison.Ordinal);
		// the page's own changes are watched, a hold's are not (the page's value is unchanged), and a page-hidden one is watched too
		Assert.Contains("element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty,", find, StringComparison.Ordinal);
		Assert.Contains("Watch(child); // the page may show it later", find, StringComparison.Ordinal);
		Assert.Contains("PageChanged?.Invoke(this, EventArgs.Empty);", find, StringComparison.Ordinal);
	}

	[Fact]
	public void ThePage_NarrowsAgain_WhenItShowsOrHidesASetting_WithWordsInTheBox()
	{
		var page = Code("Views", "SettingsPage.xaml.cs");
		Assert.Contains("_find.PageChanged += Find_PageChanged;", page, StringComparison.Ordinal);
		var handler = page[page.IndexOf("private void Find_PageChanged(", StringComparison.Ordinal)..];
		handler = handler[..handler.IndexOf("private void ShowFound(", StringComparison.Ordinal)];
		Assert.Contains("if (SettingsFind.Words(FindBox.Text).Count > 0)", handler, StringComparison.Ordinal);
		Assert.Contains("ShowFound(announce: false);", handler, StringComparison.Ordinal); // the count and No settings match follow; Narrator isn't told twice
		Assert.Contains("private void FindBox_TextChanged(object sender, TextChangedEventArgs e) => ShowFound(announce: true);", page, StringComparison.Ordinal);
		Assert.Contains("if (announce && SettingsFind.Words(query).Count > 0", page, StringComparison.Ordinal);
	}
}
