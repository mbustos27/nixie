using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (qol #11, the QOL pass of 2026-12-07): the searches a user ran, offered again in the empty search box with "Clear recent
/// searches" under them; kept on this PC per server and user, over a restart (a new settings service over the same file).
/// </summary>
public sealed class RecentSearchesTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-113-recent-" + Guid.NewGuid().ToString("N"));

	public void Dispose() => TestFolder.Delete(_root);

	private LocalSettingsService Start()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	private const string Server = "http://server.test:8096";

	[Fact]
	public void TheSearchesRun_AreOffered_NewestFirst_AfterARestart()
	{
		var user = Guid.NewGuid();
		RecentSearches.Add(Start(), Server, user, "sunny");
		RecentSearches.Add(Start(), Server, user, "tide of seasons");
		RecentSearches.Add(Start(), Server, user, "Sunny"); // the same words again: once, the newest, as typed now

		Assert.Equal(["Sunny", "tide of seasons"], RecentSearches.Read(Start(), Server, user));
	}

	[Fact]
	public void TheList_KeepsTheNewestEight_AndBlankWordsChangeNothing()
	{
		var user = Guid.NewGuid();
		for (var i = 1; i <= 10; i++)
		{
			RecentSearches.Add(Start(), Server, user, $"search {i}");
		}

		RecentSearches.Add(Start(), Server, user, "   ");
		RecentSearches.Add(Start(), Server, user, null);
		var list = RecentSearches.Read(Start(), Server, user);
		Assert.Equal(RecentSearches.Most, list.Count);
		Assert.Equal("search 10", list[0]);
		Assert.Equal("search 3", list[^1]);
	}

	[Fact]
	public void Words_AreTrimmed_SpacesFolded_AndALongPasteCut()
	{
		Assert.Equal(["night of the dead"], RecentSearches.With([], "  night   of the\tdead  "));
		var pasted = new string('a', 300);
		Assert.Equal(RecentSearches.LongestKept, RecentSearches.With([], pasted)[0].Length);
	}

	[Fact]
	public void Clear_ForgetsThemAll_AndTheBoxOffersNothing()
	{
		var user = Guid.NewGuid();
		RecentSearches.Add(Start(), Server, user, "sunny");
		RecentSearches.Clear(Start(), Server, user);

		Assert.Empty(RecentSearches.Read(Start(), Server, user));
		Assert.Empty(RecentSearches.Rows(RecentSearches.Read(Start(), Server, user)));
		Assert.Null(KeptChoices.Read(Start(), Server, user, RecentSearches.View));
	}

	[Fact]
	public void EachUser_AndEachServer_HasItsOwn()
	{
		var user = Guid.NewGuid();
		RecentSearches.Add(Start(), Server, user, "sunny");

		Assert.Empty(RecentSearches.Read(Start(), Server, Guid.NewGuid()));
		Assert.Empty(RecentSearches.Read(Start(), "http://other.test:8096", user));
		Assert.Equal(["sunny"], RecentSearches.Read(Start(), Server, user));
	}

	[Fact]
	public void TheEmptyBoxsRows_AreTheSearches_ThenClear_SaidForNarrator()
	{
		var rows = RecentSearches.Rows(["sunny", "tide"]);

		Assert.Equal(["Recent search: sunny", "Recent search: tide", "Clear recent searches"], rows.Select(r => r.ToString()));
		// while the arrows are on a row the box shows its words; on Clear it stays empty
		Assert.Equal("sunny", ((SearchRecent)rows[0]).Name);
		Assert.Equal("", ((SearchClearRecent)rows[2]).Name);
		Assert.Empty(RecentSearches.Rows([]));
	}

	[Fact]
	public void ChoosingARecentSearch_OpensItsResults_AndClear_ClearsOnly()
	{
		Assert.Equal(new SearchAction.ShowResults("sunny"), SearchSuggestions.OnSubmitted(new SearchRecent("sunny"), "sunny"));
		Assert.IsType<SearchAction.ClearRecent>(SearchSuggestions.OnSubmitted(new SearchClearRecent(), ""));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("not json")]
	[InlineData("{\"a\":1}")]
	[InlineData("[null, \" \"]")]
	public void AValueThatCantBeRead_IsNoSearches(string? text) => Assert.Empty(RecentSearches.Decode(text));

	[Fact]
	public void TheBehavior_KeepsWhatRuns_AndOffersThemOnAClickOrDown()
	{
		var code = File.ReadAllText(Path.Combine(UiRoot, "FluentFin", "Behaviors", "GlobalSearchBoxBehavior.cs"));
		Assert.Contains("KeepRecent(results.Query); // 1.13 (qol #11)", code, StringComparison.Ordinal);
		Assert.Contains("KeepRecent(_typed); // 1.13 (qol #11): the words that found it", code, StringComparison.Ordinal);
		Assert.Contains("RecentSearches.Clear(_settings, _jellyfinClient.BaseUrl, _jellyfinClient.UserId);", code, StringComparison.Ordinal);
		Assert.Contains("FocusState: Microsoft.UI.Xaml.FocusState.Pointer", code, StringComparison.Ordinal);
		var xaml = File.ReadAllText(Path.Combine(UiRoot, "FluentFin", "Views", "TitleBarControl.xaml"));
		Assert.Contains("<DataTemplate x:DataType=\"cvm:SearchRecent\">", xaml, StringComparison.Ordinal);
		Assert.Contains("Text=\"Clear recent searches\"", xaml, StringComparison.Ordinal);
	}

	private static string UiRoot { get; } = Find();

	private static string Find()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new InvalidOperationException("ui folder not found");
	}
}
