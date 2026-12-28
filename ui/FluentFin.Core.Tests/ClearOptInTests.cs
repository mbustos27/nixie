using System.Text.Json.Nodes;
using FluentFin.Core.Hints;
using FluentFin.Core.Outside;
using FluentFin.Core.Settings;
using FluentFin.Core.Tests.Outside;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (clear; the owner: "most people aren't going to schlep to the settings to activate things like tmdb"): TMDb's public
/// exports and Wikidata are on by default, an older install's untouched off is turned on once (an off the user chose after using it
/// stays), and whatever went on is said once on Home with "Turn off". The once-only hints: a new install's first Home says what the
/// top bar holds; an X and they never come back; a harness run has none.
/// </summary>
public sealed class ClearOptInTests
{
	private static OutsideCache Cache(params OutsideSourceId[] used)
	{
		var cache = new OutsideCache(OutsideKit.TempFolder());
		foreach (var id in used)
		{
			var folder = Path.Combine(cache.Root, OutsideSources.Get(id).Key);
			Directory.CreateDirectory(folder);
			File.WriteAllText(Path.Combine(folder, "collections.dat"), "x");
		}

		return cache;
	}

	[Fact]
	public void ANewInstall_HasBothOn_AndIsToldOnce()
	{
		var store = new MemoryStore();
		OutsideDefaults.Apply(store, Cache());

		var hub = new OutsideHub(new HttpClient(), OutsideRouting.Real, "1.13.0", Cache(), store);
		Assert.True(hub.IsOn(OutsideSourceId.TmdbExports));
		Assert.True(hub.IsOn(OutsideSourceId.Wikidata));
		Assert.False(hub.IsOn(OutsideSourceId.Trakt));          // still an explicit yes
		Assert.False(hub.IsOn(OutsideSourceId.TmdbTrending));
		Assert.Equal(OnceHints.OutsideOn, OnceHints.Next(store)?.Id);
		Assert.Equal("true", store.Values[OutsideDefaults.MarkerKey]!.ToJsonString());
	}

	[Fact]
	public void AnOlderInstallsUntouchedOff_IsTurnedOn_Once()
	{
		var store = new MemoryStore();
		store.SaveSetting(SettingKeys.LookUpTmdbExports.Name, false);   // what 1.7 to 1.12 wrote out at their first read
		store.SaveSetting(SettingKeys.LookUpWikidata.Name, false);

		OutsideDefaults.Apply(store, Cache());

		Assert.Equal("true", store.Values[SettingKeys.LookUpTmdbExports.Name]!.ToJsonString());
		Assert.Equal("true", store.Values[SettingKeys.LookUpWikidata.Name]!.ToJsonString());
		Assert.Equal(OnceHints.OutsideOn, OnceHints.Next(store)?.Id);

		// once: the user turns one off again, and the next start leaves it so
		store.SaveSetting(SettingKeys.LookUpWikidata.Name, false);
		OutsideDefaults.Apply(store, Cache());
		Assert.Equal("false", store.Values[SettingKeys.LookUpWikidata.Name]!.ToJsonString());
	}

	[Fact]
	public void AnOffTheUserChoseAfterUsingIt_Stays()
	{
		var store = new MemoryStore();
		store.SaveSetting(SettingKeys.LookUpTmdbExports.Name, false);
		store.SaveSetting(SettingKeys.LookUpWikidata.Name, true);

		OutsideDefaults.Apply(store, Cache(OutsideSourceId.TmdbExports));   // TMDb's lists were fetched once: the off is the user's

		Assert.Equal("false", store.Values[SettingKeys.LookUpTmdbExports.Name]!.ToJsonString());
		Assert.Equal("true", store.Values[SettingKeys.LookUpWikidata.Name]!.ToJsonString());
		Assert.Null(OnceHints.Next(store));   // nothing went on: nothing to say
	}

	[Fact]
	public void AnOffTheUserChose_Stays_AfterThePurgeDeletedItsOldLists()
	{
		// review of 1.13 clear, Major 1: someone turned Wikidata off in 1.7; its lists aged out and the start's purge (which runs
		// before the default is applied) deleted them, keeping the folder. The off is still theirs.
		var root = OutsideKit.TempFolder();
		var fetched = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
		new OutsideCache(root, () => fetched).Write(OutsideSources.Get(OutsideSourceId.Wikidata), "awards", [1, 2, 3]);
		var later = new OutsideCache(root, () => fetched.AddDays(400));
		Assert.True(later.Purge() > 0);
		Assert.Empty(Directory.GetFiles(Path.Combine(root, OutsideSources.Get(OutsideSourceId.Wikidata).Key)));

		var store = new MemoryStore();
		store.SaveSetting(SettingKeys.LookUpTmdbExports.Name, false);
		store.SaveSetting(SettingKeys.LookUpWikidata.Name, false);
		OutsideDefaults.Apply(store, later);

		Assert.Equal("false", store.Values[SettingKeys.LookUpWikidata.Name]!.ToJsonString());
		Assert.Equal("true", store.Values[SettingKeys.LookUpTmdbExports.Name]!.ToJsonString());   // never used: the new default
	}

	[Theory]
	[InlineData(null, false, null)]       // never saved: the new default (on) applies
	[InlineData("true", false, null)]     // on already
	[InlineData("false", false, true)]    // the old default, never used: on
	[InlineData("false", true, null)]     // used, then turned off: the user's choice
	public void Decide_TurnsOnOnlyAnOffThatWasNeverAChoice(string? saved, bool everUsed, bool? expected)
	{
		Assert.Equal(expected, OutsideDefaults.Decide(saved is null ? null : JsonNode.Parse(saved), everUsed));
	}

	[Fact]
	public void TurnOff_TurnsBothOff_AndNothingElse()
	{
		var store = new MemoryStore();
		store.SaveSetting(SettingKeys.LookUpTrakt.Name, true);
		var hub = new OutsideHub(new HttpClient(), OutsideRouting.Real, "1.13.0", Cache(), store);
		OutsideDefaults.TurnOff(hub);
		Assert.False(hub.IsOn(OutsideSourceId.TmdbExports));
		Assert.False(hub.IsOn(OutsideSourceId.Wikidata));
		Assert.True(hub.IsOn(OutsideSourceId.Trakt));
	}

	[Fact]
	public void ANewInstall_IsShownAroundOnce_TheTourFirst_ThenTheLookups()
	{
		var store = new MemoryStore();
		OutsideDefaults.Apply(store, Cache());
		OnceHints.Start(store);

		var first = OnceHints.Next(store)!;
		Assert.Equal(OnceHints.HomeTour, first.Id);
		Assert.Null(first.Action);   // the X alone
		Assert.Contains("top bar", first.Message, StringComparison.Ordinal);
		Assert.Contains("account menu", first.Message, StringComparison.Ordinal);

		OnceHints.Seen(store, first.Id);
		var second = OnceHints.Next(store)!;
		Assert.Equal(OnceHints.OutsideOn, second.Id);
		Assert.Equal("Turn off", second.Action);
		Assert.Contains("nothing about you, the server or what you watch.", second.Message, StringComparison.Ordinal);
		// review of 1.13 clear (Minor 5): what is sent, said plainly, and that the services see this PC's address as any web request does
		Assert.Contains("A request asks for the same lists everyone gets and names Nixie, its version and its GitHub page", second.Message, StringComparison.Ordinal);
		Assert.Contains("Like any web request, TMDb and Wikidata see this PC's internet address.", second.Message, StringComparison.Ordinal);

		OnceHints.Seen(store, second.Id);
		Assert.Null(OnceHints.Next(store));

		// a start after that queues nothing again
		OnceHints.Start(store);
		OutsideDefaults.Apply(store, Cache());
		Assert.Null(OnceHints.Next(store));
	}

	[Fact]
	public void AnInstallUsedBefore_GetsNoTour()
	{
		var store = new MemoryStore();
		store.Values[SettingKeys.Servers.Name] = JsonNode.Parse("""[{"Name":"a server"}]""");
		OnceHints.Start(store);
		Assert.Null(OnceHints.Next(store));
	}

	[Fact]
	public void AHintQueuedTwice_ShowsOnce_AndAnUnknownOneIsSkipped()
	{
		var store = new MemoryStore();
		OnceHints.Queue(store, "from-a-later-version");
		OnceHints.Queue(store, OnceHints.OutsideOn);
		OnceHints.Queue(store, OnceHints.OutsideOn);
		Assert.Equal(OnceHints.OutsideOn, OnceHints.Next(store)?.Id);
		OnceHints.Seen(store, OnceHints.OutsideOn);
		OnceHints.Queue(store, OnceHints.OutsideOn);   // seen: never again
		Assert.Null(OnceHints.Next(store));
	}

	[Fact]
	public void AHarnessRun_HasNoHints()
	{
		var store = new MemoryStore();
		OnceHints.Start(store);
		store.SaveSetting(OnceHints.DoneKey, true);
		Assert.Null(OnceHints.Next(store));

		// and offscreen\prepare.ps1 says so, with both lookups off, unless a run asks
		var prepare = File.ReadAllText(Path.Combine(ClearPaths.Ui, "..", "tools", "ui-harness", "offscreen", "prepare.ps1"));
		Assert.Contains("-NotePropertyName HintsDone -NotePropertyValue $true", prepare);
		Assert.Contains("-NotePropertyName LookUpTmdbExports -NotePropertyValue $false", prepare);
		Assert.Contains("-NotePropertyName LookUpWikidata -NotePropertyValue $false", prepare);
		Assert.Contains("-NotePropertyName OutsideLookupsDefaultOn -NotePropertyValue $true", prepare);
	}

	// ---- the trending rows offered on the Collections page (TrendingOffer)

	[Fact]
	public void TheTrendingOffer_SaysWhatIsSent_AndOneClickTurnsTraktOn_ThenItGoes()
	{
		using var rig = new TrendingRig(appToken: TrendingFake.AppToken);
		var offer = new TrendingOffer(new TrendingSourcesSettingsViewModel(rig.Sources, rig.Token), rig.Store);
		var said = new List<string?>();
		offer.PropertyChanged += (_, e) => said.Add(e.PropertyName);

		Assert.True(offer.IsShown);
		Assert.True(offer.CanTurnOnTrakt);
		Assert.Contains("your account, the server and what you watch are never sent", TrendingOffer.Message, StringComparison.Ordinal);
		Assert.Contains("Like any web request, Trakt and TMDb see this PC's internet address.", TrendingOffer.Message, StringComparison.Ordinal);
		Assert.False(rig.Store.ReadSetting(SettingKeys.LookUpTrakt.Name, false));   // nothing on before the click

		offer.TurnOnTraktCommand.Execute(null);

		Assert.True(rig.Store.ReadSetting(SettingKeys.LookUpTrakt.Name, false));
		Assert.False(rig.Store.ReadSetting(SettingKeys.LookUpTmdbTrending.Name, false));   // only the one clicked
		Assert.False(offer.IsShown);
		Assert.Contains(nameof(TrendingOffer.IsShown), said);
	}

	[Fact]
	public void TmdbTrending_WithNixiesKey_IsOneClick()
	{
		using var rig = new TrendingRig(appToken: TrendingFake.AppToken);
		var offer = new TrendingOffer(new TrendingSourcesSettingsViewModel(rig.Sources, rig.Token), rig.Store);
		offer.TurnOnTmdbCommand.Execute(null);
		Assert.True(rig.Store.ReadSetting(SettingKeys.LookUpTmdbTrending.Name, false));
		Assert.False(offer.ShowsToken);
		Assert.False(offer.IsShown);
	}

	[Fact]
	public void TmdbTrending_WithNoKey_OpensTheTokenFieldRightThere_AndSaveTurnsItOn()
	{
		using var rig = new TrendingRig(clientId: null);   // a copy with neither Trakt's registration nor a TMDb key
		var offer = new TrendingOffer(new TrendingSourcesSettingsViewModel(rig.Sources, rig.Token), rig.Store);
		Assert.False(offer.CanTurnOnTrakt);   // no Trakt button in such a copy

		offer.TurnOnTmdbCommand.Execute(null);
		Assert.True(offer.ShowsToken);
		Assert.False(rig.Store.ReadSetting(SettingKeys.LookUpTmdbTrending.Name, false));   // nothing on yet
		Assert.True(offer.IsShown);

		// a short key is refused (Settings' check and words), and nothing turns on
		offer.Trending.TokenEntry = "abc";
		offer.SaveTokenAndTurnOnCommand.Execute(null);
		Assert.True(offer.ShowsToken);
		Assert.False(rig.Store.ReadSetting(SettingKeys.LookUpTmdbTrending.Name, false));
		Assert.NotEqual("", offer.Trending.TokenMessage);

		offer.Trending.TokenEntry = TrendingFake.Token;
		offer.SaveTokenAndTurnOnCommand.Execute(null);
		Assert.True(rig.Store.ReadSetting(SettingKeys.LookUpTmdbTrending.Name, false));
		Assert.False(offer.ShowsToken);
		Assert.False(offer.IsShown);
	}

	[Fact]
	public void TheOffersX_ClosesItForGood_AndTurnsNothingOn()
	{
		using var rig = new TrendingRig(appToken: TrendingFake.AppToken);
		var offer = new TrendingOffer(new TrendingSourcesSettingsViewModel(rig.Sources, rig.Token), rig.Store);
		offer.TurnOnTmdbCommand.Execute(null);   // on, then off again in Settings
		offer.Trending.TmdbTrending.IsOn = false;
		Assert.True(offer.IsShown);   // both off again: offered again, until its X

		offer.CloseCommand.Execute(null);
		Assert.False(offer.IsShown);
		Assert.False(rig.Store.ReadSetting(SettingKeys.LookUpTrakt.Name, false));
		Assert.False(rig.Store.ReadSetting(SettingKeys.LookUpTmdbTrending.Name, false));

		// a new page (Back, a theme switch, a restart) reads the same
		Assert.False(new TrendingOffer(new TrendingSourcesSettingsViewModel(rig.Sources, rig.Token), rig.Store).IsShown);
	}

	[Fact]
	public void TheCollectionsPage_OffersTrending_UnderMadeByNixie_AndItsXIsTheUsers()
	{
		// under the Made by Nixie heading, where the rows would show (at the page's top a first row brought into view hid it half under
		// the title bar: the gate's clear113-hints), made only for that row; the rows are hidden on See all, the offer with them
		var page = ClearPaths.Text("FluentFin", "Views", "CollectionsPage.xaml");
		var source = page.IndexOf("x:Name=\"MadeByNixieSource\"", StringComparison.Ordinal);
		var card = page.IndexOf("<lc:TrendingOfferCard x:Name=\"TrendingOffer\" x:Load=\"{x:Bind OffersTrending, Mode=OneWay}\" />", StringComparison.Ordinal);
		Assert.True(source > 0 && card > source && card < page.IndexOf("<lc:ShelfRow", source, StringComparison.Ordinal), "the card sits under the source line, over the row");
		// 1.23.9: the page's one bar is its warning for a server list that couldn't be read (UnreadBar, under the title); the offer is never a bar of the page's
		var bars = System.Text.RegularExpressions.Regex.Matches(page, @"<InfoBar\s");
		var bar = Assert.Single(bars).Index;
		Assert.StartsWith("x:Name=\"UnreadBar\"", page[(bar + "<InfoBar".Length)..].TrimStart(), StringComparison.Ordinal);
		Assert.True(bar < source, "the warning is over the rows");

		var xaml = ClearPaths.Text("FluentFin", "Controls", "TrendingOfferCard.xaml");
		Assert.Contains("IsOpen=\"{x:Bind Offer.IsShown, Mode=OneWay}\"", xaml, StringComparison.Ordinal); // a bool, never a function (BindingXamlTests)
		Assert.Contains("CloseButtonClick=\"OnTrendingOfferClose\"", xaml, StringComparison.Ordinal);   // the X only (not a close by IsOpen)
		Assert.Contains("Password=\"{x:Bind Offer.Trending.TokenEntry, Mode=TwoWay}\"", xaml, StringComparison.Ordinal);
		var code = ClearPaths.Text("FluentFin", "Controls", "TrendingOfferCard.xaml.cs");
		Assert.Contains("Unloaded += (_, _) => Offer.Trending.Detach();", code, StringComparison.Ordinal);   // nothing held once it leaves
	}

	[Fact]
	public void TheShell_ShowsTheHint_OnHomeOnly_AndTheXIsTheUsers()
	{
		var shell = ClearPaths.Text("FluentFin", "Views", "ShellPage.xaml.cs");
		Assert.Contains("ShowHint(KeyOf(e.SourcePageType) == Core.ViewModels.TopTabs.HomeKey);", shell);
		Assert.Contains("args.Reason == InfoBarCloseReason.CloseButton", shell);
		Assert.Contains("Core.Outside.OutsideDefaults.TurnOff(", shell);
		var app = ClearPaths.Text("FluentFin", "App.xaml.cs");
		Assert.True(app.IndexOf("OutsideDefaults.Apply(", StringComparison.Ordinal) < app.IndexOf("OnceHints.Start(", StringComparison.Ordinal),
			"the tour is put first, ahead of the lookups' line");
	}
}
