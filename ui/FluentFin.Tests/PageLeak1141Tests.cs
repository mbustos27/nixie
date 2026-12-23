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

	/// <summary>
	/// 1.23: every play kept its player page, its view model and the controls' whole tree (7 pages after 6 plays, about 65 MB, 22
	/// threads and 700 handles a play). The heap named one holder outside the page's own tree: a <see cref="DispatcherQueueTimer"/>'s
	/// Tick (the controls' heartbeat, <c>_tick.Tick += OnTick</c>, there since the controls were written), which held the controls,
	/// their view model, the page's view model and the page. Every timer of the player page and of what is on it is now
	/// <see cref="UiDispatch.WeakTimer{T}"/>'s: made once, its Tick holding the owner weakly. The pages themselves are counted by the
	/// gate's page-leak-player job (tools\gate\checks\4-page-leak.ps1, PL_PARTS=player).
	/// </summary>
	[Theory]
	[InlineData(1, "Controls", "MpvPlayerControls.xaml.cs")]
	[InlineData(1, "Controls", "MpvPlayerControls.Bars.cs")]
	[InlineData(0, "Controls", "MpvPlayerControls.Fold.cs")]
	[InlineData(0, "Controls", "MpvPlayerControls.Mini.cs")]
	[InlineData(0, "Controls", "MpvPlayerControls.Skip.cs")]
	[InlineData(0, "Controls", "MpvPlayerControls.StillWatching.cs")]
	[InlineData(1, "Controls", "PlaybackStatsPanel.xaml.cs")]
	[InlineData(1, "Controls", "SubtitleToolsPanel.xaml.cs")]
	[InlineData(0, "Controls", "StillWatchingPrompt.xaml.cs")]
	[InlineData(1, "Views", "VideoPlayerPage.xaml.cs")]
	[InlineData(5, "Views", "VideoPlayerPage.MiniPlayer.cs")]
	[InlineData(0, "Views", "VideoPlayerPage.Frames.cs")]
	public void ThePlayerPage_AndWhatIsOnIt_KeepNoTimerThatHoldsThem(int timers, params string[] path)
	{
		var code = Source(path);
		// no Tick handler of the owner's own (a method or a lambda: either holds it), and no timer made bare
		Assert.DoesNotContain(".Tick +=", code);
		Assert.DoesNotContain("CreateTimer()", code);
		Assert.DoesNotContain("new DispatcherTimer", code);
		var made = System.Text.RegularExpressions.Regex.Matches(code, @"(_\w+) (?:\?\?)?= (?:FluentFin\.Services\.)?UiDispatch\.WeakTimer\(DispatcherQueue, this, ""[^""]+"", static \(");
		Assert.Equal(timers, made.Count);
		// each in its own field, made once
		Assert.Equal(timers, made.Select(m => m.Groups[1].Value).Distinct().Count());
	}

	[Fact]
	public void AWeakTimer_IsATimerWhoseTickIsWeakTicks()
	{
		var code = Source("Services", "UiDispatch.cs");
		var at = code.IndexOf("public static DispatcherQueueTimer WeakTimer<T>(", StringComparison.Ordinal);
		Assert.True(at > 0, "UiDispatch.WeakTimer is gone");
		var body = code[at..code.IndexOf("\n\t}", at, StringComparison.Ordinal)];
		Assert.Contains("timer.Tick += UiDispatch.WeakTick(owner, what, tick);", body);
	}

	[Fact]
	public void TheLeakLines_CountThePagesViewModelsToo_AndTheGatePlaysAndLeaves()
	{
		var navigation = Source("Services", "NavigationService.cs");
		Assert.Contains("CountLiveViewModels(frame.GetPageViewModel());", navigation);
		Assert.Contains("_logger?.LogInformation(\"[leak] live view models: {ViewModels}\", CountLive(SeenViewModels, shown));", navigation);
		// the same counter as the pages' line: a view model shown once counts once, and one let go counts no more
		var seen = new List<WeakReference<object>>();
		var kept = new Owner();
		Assert.Equal("Owner 1", NavigationService.CountLive<object>(seen, kept));
		Assert.Equal("Owner 1", NavigationService.CountLive<object>(seen, kept));
		MakeAndCount(seen);
		Assert.Equal("Owner 1", NavigationService.CountLive<object>(seen, null));
		GC.KeepAlive(kept);

		var job = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("tools", "gate", "manifest", "leak1141.psd1")));
		var player = job[job.IndexOf("Id       = 'page-leak-player'", StringComparison.Ordinal)..];
		Assert.Contains("PL_PARTS = 'player'", player);
		Assert.Contains("PL_ROUNDS = '6'", player);
		Assert.Contains("NIXIE_FAKE_PROFILE = 'silo-native'", player);
		Assert.Contains("Themes   = 'all'", player[..player.IndexOf("Fails173", StringComparison.Ordinal)]); // 1.23.1: Editorial and Cinematic too
		var check = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("tools", "gate", "checks", "4-page-leak.ps1")));
		Assert.Contains("$plPages -le 1 -and $null -ne $plVms -and $plVms -le 1", check);
		// 1.23.1: and six plays to the Up next countdown (Drive-in: its board standing each time), each left by Back: none left at all
		Assert.Contains("PL_COUNTDOWN = '6'", player);
		Assert.Contains("$plCdDone -eq $plCount -and $plBoardOk -and $plLine -and $plPages -eq 0 -and $null -ne $plVms -and $plVms -eq 0", check);
		Assert.Contains("$plBoardOk = if ($plTheme -eq 'DriveIn') { $plBoards -eq $plCount } else { $plBoards -eq 0 }", check);
	}

	// 1.23.1: Editorial kept every library page left with a row parked (a title's details opened, or the library scrolled to its
	// end): 8 pages after 8 rounds, about 45 MB each. An ItemsRepeater holds its template selector by a plain COM reference, and
	// parks a row in a pool on the row's DataTemplate; the selector kept that template, so grid, selector, template, pool, grid
	// was a cycle with a root. The selector keeps no template now (it reads the page's resources, the page held weakly).
	[Fact]
	public void EditorialsLineSelector_KeepsNoTemplate_AndThePageNamesItselfToIt()
	{
		var selector = typeof(FluentFin.Themes.Editorial.Controls.EditorialLineTemplateSelector);
		var kept = selector
			.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)
			.Where(f => typeof(Microsoft.UI.Xaml.DependencyObject).IsAssignableFrom(f.FieldType))
			.Select(f => f.Name)
			.ToList();
		Assert.True(kept.Count == 0, "the selector keeps a XAML object (a template kept here keeps every library page left): " + string.Join(", ", kept));

		// each kind of line gets its template by its key
		var item = FluentFin.Core.ViewModels.BaseItemViewModel.FromDto(new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Guid.NewGuid(), Name = "A" });
		var row = new FluentFin.Core.ViewModels.EditorialRowLine([item], 0, "A", 1);
		Assert.Equal("SectionTemplate", FluentFin.Themes.Editorial.Controls.EditorialLineTemplateSelector.KeyFor(new FluentFin.Core.ViewModels.EditorialSectionLine("A", "1 film", 0)));
		Assert.Equal("RowTemplate", FluentFin.Themes.Editorial.Controls.EditorialLineTemplateSelector.KeyFor(row));
		Assert.Equal("ListRowTemplate", FluentFin.Themes.Editorial.Controls.EditorialLineTemplateSelector.KeyFor(row with { Metrics = new FluentFin.Core.ViewModels.EditorialGridMetrics { ListForm = true } }));
		Assert.Equal("DetailsTemplate", FluentFin.Themes.Editorial.Controls.EditorialLineTemplateSelector.KeyFor(new FluentFin.Core.ViewModels.EditorialDetailsLine(item)));
		Assert.Null(FluentFin.Themes.Editorial.Controls.EditorialLineTemplateSelector.KeyFor("not a line"));

		// the page's resources hold a template under each key, the selector is given none, and the page names itself to it
		var xaml = Source("Themes", "Editorial", "Views", "EditorialLibraryPage.xaml");
		foreach (var key in new[] { "SectionTemplate", "RowTemplate", "ListRowTemplate", "DetailsTemplate" })
		{
			Assert.Contains($"<DataTemplate x:Key=\"{key}\"", xaml);
		}

		Assert.Contains("<ec:EditorialLineTemplateSelector x:Key=\"LineTemplates\" />", xaml);
		Assert.Contains("ItemTemplate=\"{StaticResource LineTemplates}\"", xaml);
		Assert.Contains("((EditorialLineTemplateSelector)Resources[\"LineTemplates\"]).OwnedBy(this);", Source("Themes", "Editorial", "Views", "EditorialLibraryPage.xaml.cs"));

		// the gate counts the library pages in every theme: a title opened, and the library's end
		var job = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("tools", "gate", "manifest", "leak1141.psd1")));
		var library = job[job.IndexOf("Id       = 'page-leak-library'", StringComparison.Ordinal)..];
		Assert.Contains("PL_PARTS = 'library'", library);
		Assert.Contains("Themes   = 'all'", library);
		var check = File.ReadAllText(AppVersionTests.FindUp(Path.Combine("tools", "gate", "checks", "4-page-leak.ps1")));
		Assert.Contains("$plLibMost = 2", check);
		Assert.Equal(2, check.Split("$plLibraries -le $plLibMost").Length - 1);
	}

	// a view model shown and let go (never on the caller's stack)
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void MakeAndCount(List<WeakReference<object>> seen) => Assert.Equal("Owner 2", NavigationService.CountLive<object>(seen, new Owner()));

	/// <summary>
	/// 1.23.1: the leak count's switch (NIXIE_HARNESS_LEAKS) was read in a release build too, the one harness switch without the release
	/// check: with it set, an installed Nixie ran three full collections after every page change. A release never counts, and both
	/// readers of the variable go through the one rule.
	/// </summary>
	[Theory]
	[InlineData("1", false, true)]
	[InlineData("1", true, false)]
	[InlineData(null, false, false)]
	[InlineData("", false, false)]
	[InlineData("0", false, false)]
	[InlineData("true", false, false)]
	public void TheLeakCount_IsADevBuildsSwitch_AndAReleaseNeverReadsItAsOn(string? value, bool release, bool counts)
	{
		Assert.Equal(counts, NavigationService.CountsLeaks(value, release));

		const string Rule = "CountsLeaks(Environment.GetEnvironmentVariable(LeaksVariable), Core.AppVersion.IsReleasePackage)";
		var navigation = Source("Services", "NavigationService.cs");
		Assert.Contains("private static readonly bool CountsLivePages = " + Rule + ";", navigation);
		Assert.Contains("private static readonly bool On = NavigationService." + Rule.Replace("LeaksVariable", "NavigationService.LeaksVariable") + ";", Source("Services", "LiveCount.cs"));
		// nothing in the app reads the variable by its name any other way
		var app = Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin");
		var readers = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
			.Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
			.Where(f => File.ReadAllText(f).Contains("GetEnvironmentVariable(\"" + NavigationService.LeaksVariable + "\")", StringComparison.Ordinal))
			.Select(Path.GetFileName);
		Assert.Empty(readers);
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
