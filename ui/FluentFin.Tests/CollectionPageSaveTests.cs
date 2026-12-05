namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.6.1 (bug hunt BH-160-m2, and the keyboard after a save): the Collection page offers Save as playlist only where
/// it can save (never on a collection of shows only), and the keyboard never stays on Save once it turns itself off: a
/// disabled button gets no keys (then-160-collections: Back did nothing after a save).
/// </summary>
public sealed class CollectionPageSaveTests
{
	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	[Fact]
	public void SaveAsPlaylist_IsShownOnlyWhereItCanSave()
	{
		var xaml = Source("Views", "CollectionPage.xaml");
		var button = xaml[xaml.IndexOf("x:Name=\"SaveAsPlaylistButton\"", StringComparison.Ordinal)..];
		button = button[..button.IndexOf('>')];

		Assert.Contains("Visibility=\"{x:Bind ViewModel.OffersSaveAsPlaylist, Mode=OneWay}\"", button);
	}

	/// <summary>
	/// Nixie 1.12 (silo, B5): on Silo the button is "Save as a Silo collection" (Silo has no playlists): its words, its Narrator name and
	/// its tooltip come from the view model, and so does the Open link's name; none of them is the playlist's fixed text any more.
	/// </summary>
	[Fact]
	public void SavesWords_AndOpensName_FollowTheServer()
	{
		var xaml = Source("Views", "CollectionPage.xaml");
		var at = xaml.IndexOf("x:Name=\"SaveAsPlaylistButton\"", StringComparison.Ordinal);
		var button = xaml[at..xaml.IndexOf("</Button>", at, StringComparison.Ordinal)];
		Assert.Contains("AutomationProperties.Name=\"{x:Bind ViewModel.SaveWords, Mode=OneWay}\"", button);
		Assert.Contains("ToolTipService.ToolTip=\"{x:Bind ViewModel.SaveTip, Mode=OneWay}\"", button);
		Assert.Contains("<TextBlock Text=\"{x:Bind ViewModel.SaveWords, Mode=OneWay}\" />", button);
		Assert.DoesNotContain("\"Save as playlist\"", button);

		var open = xaml[xaml.IndexOf("x:Name=\"OpenPlaylistLink\"", StringComparison.Ordinal)..];
		open = open[..open.IndexOf("/>", StringComparison.Ordinal)];
		Assert.Contains("AutomationProperties.Name=\"{x:Bind ViewModel.OpenSavedName, Mode=OneWay}\"", open);
	}

	[Fact]
	public void TheKeyboard_LeavesSaveWhenItTurnsOff_ForOpenOnceSaved_OrBackToSave()
	{
		var page = Source("Views", "CollectionPage.xaml.cs");

		Assert.Contains("SaveAsPlaylistButton.IsEnabledChanged += (_, e) => OnSaveEnabledChanged((bool)e.NewValue);", page);
		var turned = page[page.IndexOf("private void OnSaveEnabledChanged(bool enabled)", StringComparison.Ordinal)..];
		turned = turned[..turned.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.Contains("if (!enabled && SaveAsPlaylistButton.FocusState != FocusState.Unfocused)", turned);
		Assert.Contains("FavoriteToggle.Focus(_saveHadKeyboard.Value);", turned);
		Assert.Contains("SaveAsPlaylistButton.Focus(how);", turned);
		// saved: on to Open, unless the user went elsewhere while it saved
		var saved = page[page.IndexOf("e.PropertyName == nameof(CollectionViewModel.SavedPlaylist)", StringComparison.Ordinal)..];
		saved = saved[..saved.IndexOf("Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);", StringComparison.Ordinal)];
		Assert.Contains("if (KeyboardWaitsOnFavourite)", saved);
		Assert.Contains("OpenPlaylistLink.Focus(how);", saved);
	}
}
