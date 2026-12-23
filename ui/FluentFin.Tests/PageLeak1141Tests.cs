using System.Runtime.CompilerServices;
using FluentFin.Services;
using Microsoft.UI.Dispatching;
using Windows.Foundation;

namespace FluentFin.Tests;

/// <summary>
/// 1.14.1 (BH-1141-M2: each top-bar visit to Home left the old Home page alive, 21-50 MB a round). A
/// <see cref="DispatcherQueueTimer"/> isn't a XAML object: it holds its Tick handler by a plain COM reference, which the GC counts
/// as a root. A handler that holds its page made page, timer, handler, page a cycle no collection broke, Stop or not; every Home
/// page made one in its constructor (its notice timer). <see cref="UiDispatch.WeakTick{T}(T, string, Action{T, DispatcherQueueTimer})"/>
/// holds the owner weakly. Settings the same way: XAML holds its view model, and the view model held the page (Confirm, the Silo
/// sign-in, a PropertyChanged handler), so the page hands them over only while it is shown. The gate's page-leak row
/// (tools\gate\checks\4-page-leak.ps1: the app's live pages after a full collection) covers the pages themselves.
/// </summary>
public sealed class PageLeak1141Tests
{
	private sealed class Owner
	{
		public int Ticks { get; set; }
	}

	// what a DispatcherQueueTimer does with its Tick handler: holds it, strongly, for as long as the timer lives
	private static readonly List<object> s_timerHeld = [];

	// an owner (a page) whose timer's Tick is subscribed as the Home pages did (a lambda holding the page) or through WeakTick
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference MakeOwner(bool weak)
	{
		var owner = new Owner();
		TypedEventHandler<DispatcherQueueTimer, object> handler = weak
			? UiDispatch.WeakTick(owner, "a test's timer", static (o, _) => o.Ticks++)
			: (_, _) => owner.Ticks++;
		s_timerHeld.Add(handler);
		return new WeakReference(owner);
	}

	private static void Collect()
	{
		for (var i = 0; i < 3; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
	}

	[Fact]
	public void ATimersOwner_IsCollected_WhenItsTickHoldsItWeakly_AndKept_WhenItsTickHoldsIt()
	{
		var weak = MakeOwner(weak: true);
		var held = MakeOwner(weak: false);
		Collect();
		Assert.False(weak.IsAlive, "the owner of a timer whose Tick is WeakTick's was collected while the timer held the handler");
		// what WeakTick is for: a handler holding its owner keeps it as long as the timer holds the handler
		Assert.True(held.IsAlive, "a timer's Tick holding its owner keeps it (the 1.14.0 leak)");
		GC.KeepAlive(s_timerHeld);
	}

	[Fact]
	public void TheSettingsPage_HandsTheViewModelItsHooks_OnlyWhileItIsShown()
	{
		var page = Source("Views", "SettingsPage.xaml.cs");
		var ctor = page[page.IndexOf("public SettingsPage()", StringComparison.Ordinal)..page.IndexOf("private void HookViewModel()", StringComparison.Ordinal)];
		// nothing of the page handed to the view model for good (XAML holds the view model, so a view model holding the page kept it)
		Assert.DoesNotContain("ViewModel.Confirm = ", ctor);
		Assert.DoesNotContain("ViewModel.OpenSiloSignIn = ", ctor);
		Assert.DoesNotContain("ViewModel.PropertyChanged += ", ctor);
		Assert.Contains("Loaded += (_, _) => HookViewModel();", ctor);
		Assert.Contains("UnhookViewModel();", ctor[ctor.IndexOf("Unloaded += (_, _) =>\n\t\t{\n\t\t\tif (!IsLoaded)", StringComparison.Ordinal)..]);
		// 1.14.5 (the leak review's Minor): hooked from the first Loaded only, never in the constructor: a page a fast second click
		// replaced before it was shown gets no Unloaded, so it would keep its hooks (and be kept by them)
		Assert.DoesNotContain("\n\t\tHookViewModel();", ctor);
		// and its theme picker isn't held by the app's ThemeService until then (ThemeSwitchTests: the picker's own behavior)
		Assert.DoesNotContain("ThemePicker.PropertyChanged += ", ctor);
		Assert.DoesNotContain("ThemePicker.Attach()", ctor);
		Assert.Contains("SwitchAsync(id), attach: false);", page[..page.IndexOf("public SettingsPage()", StringComparison.Ordinal)]);

		var hook = page[page.IndexOf("private void HookViewModel()", StringComparison.Ordinal)..page.IndexOf("private void UnhookViewModel()", StringComparison.Ordinal)];
		var unhook = page[page.IndexOf("private void UnhookViewModel()", StringComparison.Ordinal)..];
		unhook = unhook[..unhook.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("ViewModel.Confirm = null;", unhook);
		Assert.Contains("ViewModel.OpenSiloSignIn = null;", unhook);
		Assert.Contains("ThemePicker.Attach();", hook);
		Assert.Contains("ThemePicker.Detach();", unhook);
		Assert.Contains("ThemePicker.PropertyChanged -= OnThemePickerChanged;", unhook);
		// every handler the hook adds, the unhook takes
		var added = System.Text.RegularExpressions.Regex.Matches(hook, @"ViewModel\.PropertyChanged \+= (\w+);");
		Assert.Equal(2, added.Count);
		foreach (System.Text.RegularExpressions.Match m in added)
		{
			Assert.Contains($"ViewModel.PropertyChanged -= {m.Groups[1].Value};", unhook);
		}
	}

	/// <summary>
	/// 1.22.1: 1.22.0 kept every Settings page left (4 alive after 4 visits, about 37 MB a visit): the constructor gave the Direct
	/// link view model a PropertyChanged lambda that held the page, and XAML holds that view model too (its commands). The test
	/// above named the handlers it knew, so a new one passed it. This one knows none by name: whatever the page subscribes to on
	/// a view model or a list is a named method, never in the constructor, and taken back. The pages themselves are counted on
	/// screen by the gate's page-leak job (tools\gate\checks\4-page-leak.ps1), which fails on 1.22.0 and has to be run.
	/// </summary>
	[Fact]
	public void TheSettingsPage_TakesBackEveryHandlerItGivesAViewModelOrAList()
	{
		var page = Source("Views", "SettingsPage.xaml.cs");
		var ctor = page[page.IndexOf("public SettingsPage()", StringComparison.Ordinal)..page.IndexOf("private void HookViewModel()", StringComparison.Ordinal)];
		Assert.DoesNotContain("PropertyChanged +=", ctor);
		Assert.DoesNotContain("CollectionChanged +=", ctor);

		var added = System.Text.RegularExpressions.Regex.Matches(page, @"([\w.]+)\.(PropertyChanged|CollectionChanged) \+= ([^;\n]*)");
		Assert.True(added.Count >= 4, $"the page's subscriptions were not read (found {added.Count})");
		var unhook = page[page.IndexOf("private void UnhookViewModel()", StringComparison.Ordinal)..];
		unhook = unhook[..unhook.IndexOf("\n\t}", StringComparison.Ordinal)];
		foreach (System.Text.RegularExpressions.Match m in added)
		{
			var (target, change, handler) = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
			Assert.True(System.Text.RegularExpressions.Regex.IsMatch(handler, @"^\w+$"), $"{target}.{change} gets a handler with no name, which can't be taken back: {handler}");
			Assert.Contains($"{target}.{change} -= {handler};", unhook);
		}
	}

	/// <summary>
	/// 1.23.1: Back keeps the view models of the pages left, and the letter row's handler on one kept the row's whole library page
	/// (3 library pages alive where the frame keeps 1). The row hears its view model only while it is shown; the pages are counted
	/// by the gate's page-leak job (library pages at most 2).
	/// </summary>
	[Fact]
	public void TheLetterRow_HearsItsViewModel_OnlyWhileItIsShown()
	{
		var row = Source("Controls", "LetterBar.xaml.cs");
		var ctor = row[row.IndexOf("public LetterBar()", StringComparison.Ordinal)..row.IndexOf("internal ItemsRepeater Repeater", StringComparison.Ordinal)];
		Assert.Contains("Unloaded += (_, _) =>\n\t\t{\n\t\t\tif (!IsLoaded)", ctor);
		Assert.Contains("Watch(null);", ctor[ctor.IndexOf("Unloaded += ", StringComparison.Ordinal)..ctor.IndexOf("Loaded += (_, _) =>\n\t\t{\n\t\t\tWatch(ViewModel);", StringComparison.Ordinal)]);
		// never before its Loaded: a row whose page was replaced before it was shown gets no Unloaded
		Assert.Contains("Watch(IsLoaded ? newValue : null);", row);
		// one place adds the handler and the same place takes it back
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(row, @"\.PropertyChanged \+= "));
		var watch = row[row.IndexOf("private void Watch(LibraryViewModel? vm)", StringComparison.Ordinal)..row.IndexOf("partial void OnViewModelChanged", StringComparison.Ordinal)];
		Assert.Contains("_watched.PropertyChanged -= ViewModel_PropertyChanged;", watch);
		Assert.Contains("vm.PropertyChanged += ViewModel_PropertyChanged;", watch);
		Assert.Contains("library pages {4} (at most 2)", File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "..", "tools", "gate", "checks", "4-page-leak.ps1")));
	}

	/// <summary>
	/// 1.23.1: every visit to Settings left its theme tiles alive, and through their view model every view model of that visit
	/// (the page itself was let go, so the page count said 1). XAML holds the tiles' view model, and its options held the tiles
	/// by a handler added for good. The tiles hear their options only while shown; the gate's page-leak job counts the view models.
	/// </summary>
	[Fact]
	public void TheThemeTiles_HearTheirOptions_OnlyWhileTheyAreShown()
	{
		var tiles = Source("Controls", "ThemePicker.xaml.cs");
		var ctor = tiles[tiles.IndexOf("public ThemePicker()", StringComparison.Ordinal)..tiles.IndexOf("private ThemePickerViewModel? _heard;", StringComparison.Ordinal)];
		Assert.Contains("Loaded += (_, _) => Hear(ViewModel);", ctor);
		Assert.Contains("Unloaded += (_, _) =>\n\t\t{\n\t\t\tif (!IsLoaded)", ctor);
		Assert.Contains("Hear(null);", ctor);
		// one place adds the handler, the same place takes it back, and a view model set before the tiles are shown is not heard yet
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(tiles, @"\.PropertyChanged \+= "));
		Assert.Contains("option.PropertyChanged -= OnOptionChanged;", tiles);
		Assert.Contains("picker.Hear(picker.IsLoaded ? e.NewValue as ThemePickerViewModel : null);", tiles);

		var check = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "..", "tools", "gate", "checks", "4-page-leak.ps1"));
		Assert.Contains("$plModels -le $plModelsMost", check);
		Assert.Contains("CountLiveModels(frame.Content as Page);", Source("Services", "NavigationService.cs"));
	}

	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	[Theory]
	[InlineData("Views", "HomePage.xaml.cs")]
	[InlineData("Themes", "DriveIn", "Views", "DriveInHomePage.xaml.cs")]
	[InlineData("Themes", "Editorial", "Views", "EditorialHomePage.xaml.cs")]
	[InlineData("Themes", "Cinematic", "Views", "CinematicHomePage.xaml.cs")]
	public void EveryHomePage_ItsTimers_HoldThePageWeakly(params string[] path)
	{
		var page = Source(path);
		// the notice timer (made in the constructor, so on every visit) and Back's place timer
		Assert.Contains("_noticeTimer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, ", page.Replace("_noticeTimer.Tick += UiDispatch.WeakTick(this, ", "_noticeTimer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, "));
		Assert.Contains("timer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, (place, started), ", page);
		// no Tick handler of the page's own is a lambda (which would hold the page again)
		Assert.DoesNotContain(".Tick += (", page);
	}
}
