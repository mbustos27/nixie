using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Core.Tests.Journal;

/// <summary>
/// Nixie 1.12 (silo, B4; the review's 5), as 1.10.1's sign-in words: on a Silo sign-in the Diary never says "Jellyfin" (its status lines,
/// the empty diary, a sync's error, the Sync button's name, each line's date note, the "not told yet" mark and the delete dialog); it says
/// Silo. The page's own words saying Jellyfin are only in the switch Silo never shows. On a Jellyfin server the words are as before.
/// </summary>
public sealed class DiarySiloWordsTests : IDisposable
{
	private readonly TempJournal _journal = new();

	public void Dispose() => _journal.Dispose();

	private DiaryViewModel Diary() => new(_journal.Service, _journal.NewSync(), Moq.Mock.Of<INavigationServiceCore>(), NullLogger<DiaryViewModel>.Instance)
	{
		TimeZone = TimeZoneInfo.Utc,
		Culture = CultureInfo.GetCultureInfo("en-US"),
	};

	private void Add(DiaryDateSource source, bool onServer = true) => _journal.Store.AddEntry(TempJournal.Alice, new DiaryEntry
	{
		ItemId = Guid.NewGuid(),
		SeriesId = Guid.NewGuid(),
		SeriesName = "Severance",
		SeasonNumber = 2,
		EpisodeNumber = 5,
		Title = "Trojan's Horse",
		WatchedAt = source == DiaryDateSource.Unknown ? null : new DateTimeOffset(2026, 11, 14, 20, 0, 0, TimeSpan.Zero),
		DateSource = source,
		Source = DiaryEntrySource.AutoLog,
		OnServer = onServer,
	});

	// every word the Diary's view models put on the page, through its states: never synced, a sync that failed, one that worked, empty
	// and with a line of each date source
	private async Task<List<string>> Words()
	{
		var words = new List<string>();
		var vm = Diary();
		void Take() => words.AddRange([vm.StatusText, vm.EmptyText, vm.ErrorText ?? "", vm.SyncName]);
		vm.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(DiaryViewModel.StatusText))
			{
				words.Add(vm.StatusText);
			}
		};

		await vm.LoadAsync();
		Take();

		_journal.Server.FailPagesFrom = 0; // a sync the server doesn't answer: its error is shown
		await vm.SyncCommand.ExecuteAsync(null);
		Take();

		_journal.Server.FailPagesFrom = null;
		await vm.SyncCommand.ExecuteAsync(null);
		Take();

		foreach (var source in Enum.GetValues<DiaryDateSource>())
		{
			Add(source, onServer: false);
		}

		await vm.LoadAsync();
		Take();
		foreach (var line in vm.Groups.SelectMany(x => x))
		{
			words.AddRange([line.DateNote, line.NotToldText, line.DeleteText, line.DateText]);
		}

		Assert.Equal(Enum.GetValues<DiaryDateSource>().Length, vm.Groups.SelectMany(x => x).Count());
		return words;
	}

	[Fact]
	public async Task OnASiloSignIn_NothingTheDiarySays_NamesJellyfin()
	{
		_journal.Server.KeepsRatings = true;
		using var silo = SessionInfo.KindForTests(ServerSessionKind.Silo);

		var words = await Words();

		Assert.DoesNotContain(words, x => x.Contains("jellyfin", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain(words, x => x.Contains("your server", StringComparison.OrdinalIgnoreCase));
		Assert.Contains("Not synced with Silo yet.", words);
		Assert.Contains("Syncing with Silo…", words);
		Assert.Contains("Sync with Silo", words);
		Assert.Contains("The last sync did not finish: Silo did not answer.", words);
		Assert.Contains("Approximate: Silo's last-played date", words);
		Assert.Contains("Silo has it as played, with no date", words);
		Assert.Contains("Silo was not told yet; it is marked played when the server answers", words);
		Assert.Contains(words, x => x.EndsWith(". Silo still has it as watched; a sync does not bring the entry back.", StringComparison.Ordinal));
	}

	[Fact]
	public async Task OnASiloSignIn_WhoseSessionHasntBegun_TheDiaryStillSaysSilo()
	{
		using var silo = SessionInfo.KindForTests(ServerSessionKind.Silo); // the router's Jellyfin side: no ratings kept yet

		var words = await Words();

		Assert.DoesNotContain(words, x => x.Contains("jellyfin", StringComparison.OrdinalIgnoreCase));
		Assert.Contains("Sync with Silo", words);
	}

	[Fact]
	public async Task OnAJellyfinServer_TheWordsAreAsBefore()
	{
		using var jellyfin = SessionInfo.KindForTests(ServerSessionKind.Jellyfin);

		var words = await Words();

		Assert.Contains("Not synced with Jellyfin yet.", words);
		Assert.Contains("Syncing with Jellyfin…", words);
		Assert.Contains("Sync with Jellyfin", words);
		Assert.Contains("The last sync did not finish: Jellyfin did not answer.", words);
		Assert.Contains("Approximate: Jellyfin's last-played date", words);
		Assert.Contains("Jellyfin has it as played, with no date", words);
		Assert.Contains("Jellyfin was not told yet; it is marked played when the server answers", words);
		Assert.Contains(words, x => x.EndsWith(". Jellyfin still has it as watched; a sync does not bring the entry back.", StringComparison.Ordinal));
	}

	[Fact]
	public void ThePage_SaysJellyfinOnlyInTheSwitchSiloNeverShows_AndTakesTheRestFromItsViewModels()
	{
		var path = Path.Combine(RepoRoot, "FluentFin.Plugins", "Journal", "Views", "DiaryPage.xaml");
		var doc = XDocument.Load(path);
		var shown = new[] { "Text", "Header", "PlaceholderText", "Content", "AutomationProperties.Name", "ToolTipService.ToolTip", "Label", "OffContent", "OnContent" };
		var saying = doc.Descendants()
			.SelectMany(e => e.Attributes().Where(a => shown.Contains(a.Name.LocalName) && !a.Value.StartsWith('{') && a.Value.Contains("jellyfin", StringComparison.OrdinalIgnoreCase)).Select(a => (Element: e, a.Value)))
			.ToList();

		Assert.NotEmpty(saying); // the switch's own words
		foreach (var (element, value) in saying)
		{
			// inside the panel shown only where the server keeps no ratings (never on Silo)
			Assert.True(element.AncestorsAndSelf().Any(x => (string?)x.Attribute("Visibility") == "{x:Bind ViewModel.OffersMirrorRating, Mode=OneWay}"), value);
		}

		var sync = doc.Descendants().Single(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Command") == "{x:Bind ViewModel.SyncCommand}");
		Assert.Equal("{x:Bind ViewModel.SyncName, Mode=OneWay}", (string?)sync.Attribute("AutomationProperties.Name"));
		Assert.Contains(doc.Descendants(), e => (string?)e.Attribute("ToolTipService.ToolTip") == "{x:Bind NotToldText}");

		// the code behind: no string of its own naming Jellyfin (the delete dialog's words are the line's)
		var code = File.ReadAllText(path + ".cs");
		Assert.DoesNotMatch(new Regex("\"[^\"\\n]*Jellyfin[^\"\\n]*\""), code);
		Assert.Contains("entry.DeleteText", code, StringComparison.Ordinal);
	}

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}
}
