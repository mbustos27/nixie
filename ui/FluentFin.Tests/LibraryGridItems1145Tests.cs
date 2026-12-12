using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using FluentFin.Controls;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.14.5: Classic, Drive-in and Cinematic's library grid reads its titles with a key each (LibraryGridItems), so a big library's
/// later pages folded into the grid's order (one reset of the list) keep the cards drawn: in 1.14.4 each fold made every card in view
/// again, and the window held 150 to 260 ms after it while a Silo library of 12,500 shows loaded. The gate's libflow-real-themes check
/// counts the cards made (the app's "[perf] library cards" lines).
/// </summary>
public sealed class LibraryGridItems1145Tests
{
	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	private static BaseItemViewModel Title(string name, Guid? id = null) =>
		BaseItemViewModel.FromDto(new BaseItemDto { Id = id ?? Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Series });

	[Fact]
	public void TheGrid_ReadsTheViewModelsTitles_AndEachChangeAsItCame()
	{
		var shown = new ObservableCollection<BaseItemViewModel>([Title("A"), Title("B"), Title("C")]);
		var items = new LibraryGridItems(new ReadOnlyObservableCollection<BaseItemViewModel>(shown));
		var said = new List<(object? Sender, NotifyCollectionChangedAction Action, int Count)>();
		items.CollectionChanged += (sender, e) => said.Add((sender, e.Action, items.Count));

		shown.Add(Title("D"));
		shown.Move(3, 0);
		shown.RemoveAt(1);
		shown.Clear(); // a reset
		shown.Add(Title("E"));

		Assert.Equal(new[] { NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Move, NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Reset, NotifyCollectionChangedAction.Add }, said.Select(x => x.Action));
		Assert.All(said, x => Assert.Same(items, x.Sender));
		Assert.Equal(new[] { 4, 4, 3, 0, 1 }, said.Select(x => x.Count)); // the list as it is when each change is said
		Assert.Same(shown[0], items[0]);
		Assert.Equal(0, items.IndexOf(shown[0]));
		Assert.True(items.IsReadOnly);
		Assert.Throws<NotSupportedException>(() => items.Add(Title("F")));
	}

	[Fact]
	public void EachTitle_KeepsItsKeyInEveryOrder_AndNoTwoTitlesShareOne()
	{
		var same = Guid.NewGuid();
		var titles = new[] { Title("Alpha"), Title("Beta"), Title("Gamma"), Title("Delta", same), Title("Delta again", same) };
		var shown = new ObservableCollection<BaseItemViewModel>(titles);
		var items = new LibraryGridItems(new ReadOnlyObservableCollection<BaseItemViewModel>(shown));
		var before = Enumerable.Range(0, items.Count).Select(items.KeyFromIndex).ToList();
		Assert.Equal(titles.Length, before.Distinct(StringComparer.Ordinal).Count()); // the same id twice: two keys

		// a fold: the same titles in another order, with a new one among them (the view model's list said as one reset)
		var added = Title("Between");
		shown.Clear();
		foreach (var title in new[] { titles[4], titles[0], added, titles[2], titles[1], titles[3] })
		{
			shown.Add(title);
		}

		for (var i = 0; i < titles.Length; i++)
		{
			var at = shown.IndexOf(titles[i]);
			Assert.Equal(before[i], items.KeyFromIndex(at)); // its card is the one the repeater kept for it
			Assert.Equal(at, items.IndexFromKey(before[i]));
		}

		Assert.DoesNotContain(items.KeyFromIndex(shown.IndexOf(added)), before);
		Assert.Equal(-1, items.IndexFromKey("no such key"));
		Assert.IsAssignableFrom<IKeyIndexMapping>(items);
	}

	[Fact]
	public void AViewModelKeptForBack_DoesNotKeepTheGridsListOfAPageLeft()
	{
		var shown = new ObservableCollection<BaseItemViewModel>([Title("A")]);
		var view = new ReadOnlyObservableCollection<BaseItemViewModel>(shown);
		var left = ListOfAPageLeft(view);
		for (var i = 0; i < 3 && Alive(left); i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}

		Assert.False(Alive(left));
		shown.Add(Title("B")); // (its forwarder lets go of the view model's list here; nothing throws)
		Assert.Equal(2, view.Count);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference<LibraryGridItems> ListOfAPageLeft(ReadOnlyObservableCollection<BaseItemViewModel> view) => new(new LibraryGridItems(view));

	// (in a frame of its own: a Debug build keeps what TryGetTarget hands out alive until its caller returns)
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static bool Alive(WeakReference<LibraryGridItems> list) => list.TryGetTarget(out _);

	/// <summary>
	/// The review of 04dcf14c (Major): a new layout parks the cards drawn by their keys, so Cinematic, which set its layout before its
	/// template, showed View > List with the grid's stills. Each theme swaps the template first, after laying out any reset still waiting
	/// (a fold, a sort or a filter that landed in the same frame parks the cards too).
	/// </summary>
	[Theory]
	[InlineData("Views/LibraryPage.xaml.cs", "private void ShowView()")]
	[InlineData("Themes/DriveIn/Views/DriveInLibraryPage.xaml.cs", "private void ShowView()")]
	[InlineData("Themes/Cinematic/Views/CinematicLibraryPage.xaml.cs", "private void LayGrid(bool narrow, double side)")]
	public void AViewSwitch_SwapsTheTemplateBeforeTheLayout_AfterAnyResetIsLaidOut(string page, string method)
	{
		var code = Source(page.Split('/'));
		var body = code[code.IndexOf(method, StringComparison.Ordinal)..];
		body = body[..body.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		var swap = body.IndexOf("GridRepeater.ItemTemplate = template;", StringComparison.Ordinal);
		Assert.True(swap > 0);
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(body, @"GridRepeater\.ItemTemplate ="));
		Assert.EndsWith("GridRepeater.UpdateLayout();", body[..swap].TrimEnd().Split('\n')
			.Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)).Last().Trim());
		Assert.True(swap < body.IndexOf("GridRepeater.Layout =", StringComparison.Ordinal)); // every Layout set after it
	}

	[Theory]
	[InlineData("Views/LibraryPage.xaml")]
	[InlineData("Themes/DriveIn/Views/DriveInLibraryPage.xaml")]
	[InlineData("Themes/Cinematic/Views/CinematicLibraryPage.xaml")]
	public void EachGridTheme_TakesItsTitlesFromTheHost_NotTheViewModelsListBare(string page)
	{
		var xaml = Source(page.Split('/'));
		var repeater = xaml[xaml.IndexOf("x:Name=\"GridRepeater\"", StringComparison.Ordinal)..];
		repeater = repeater[..repeater.IndexOf('>')];
		Assert.DoesNotContain("ItemsSource", repeater); // (an x:Bind here would put the bare list back as the page loads)

		var host = Source("Controls", "LibraryGridHost.cs");
		Assert.Contains("repeater.ItemsSource = new LibraryGridItems(vm.Items);", host);
		Assert.Contains("\"[perf] library cards since the lines before: made {Made}, moved {Moved}, let go {Cleared} ({Titles} titles)\"", host);
		// the window's every layout is heard only once after a change of the titles (LayoutUpdated is global: a page that stayed on it
		// would be called on each layout anywhere for as long as it lived)
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(host, @"LayoutUpdated \+="));
		Assert.Contains("_repeater.LayoutUpdated += SayCards;", host);
		var say = host[host.IndexOf("private void SayCards(object? sender, object e)", StringComparison.Ordinal)..];
		Assert.StartsWith("private void SayCards(object? sender, object e)\n\t{\n\t\t_repeater.LayoutUpdated -= SayCards;", say);
	}
}
