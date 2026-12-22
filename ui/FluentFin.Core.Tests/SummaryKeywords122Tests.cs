using System.Text.Json;
using FluentFin.Core.SmartCollections;
using Xunit;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (collections): a Silo list card that comes with no keywords gets the matchable ones its own summary says, and the
/// keywords the index had from the server are never dropped for an empty answer. The owner's logs: 98,144 titles with a kept
/// keyword on the morning of 10 December 2026, 0 from that day's whole read on. Every title and summary here is made up.
/// </summary>
public class SummaryKeywords122Tests(ITestOutputHelper output)
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 20, 0, 0, TimeSpan.FromHours(-8));

	private static SiloFacts Facts(string id, string? overview, params string[] keywords) =>
		SiloCatalogRead.Card(JsonSerializer.SerializeToElement(new { content_id = id, type = "movie", title = "Made up", overview, keywords }))!.Facts;

	[Theory]
	[InlineData("Three sisters plan one last heist on the night train to Lisbon.", "heist")]
	[InlineData("A baker wakes to the same Tuesday, caught in a TIME LOOP.", "time loop")]
	[InlineData("In a post-apocalyptic desert, two robots look for rain.", "post-apocalyptic future|robot")]
	[InlineData("Two brothers cross the front during the Second World War.", "world war ii")]
	[InlineData("The hunt for a serial killer brings a retired hit man home.", "hitman|serial killer")]
	[InlineData("A stand-up comedian buys a haunted house.", "haunted house|stand-up comedian")]
	public void ASummaryThatSaysIt_GivesTheKeyword(string overview, string expected) =>
		Assert.Equal(expected.Split('|').Order(), (Facts("movie-tmdb-1", overview).Keywords ?? []).Order());

	[Theory]
	[InlineData("Haunted by the ghost of his past, a judge puts his marriage on trial.")] // figures of speech
	[InlineData("She needs space. Her boss, a legend in the office, needs revenge.")]
	[InlineData("A film about high. School starts on Monday.")] // never across a sentence
	[InlineData("The heister and the piratess.")] // whole words only
	[InlineData("World War I")] // not II
	[InlineData("")]
	[InlineData(null)]
	public void ASummaryThatDoesnt_GivesNoWrongKeyword(string? overview)
	{
		var made = Facts("movie-tmdb-1", overview).Keywords ?? [];
		Assert.DoesNotContain(made, x => x is not "world war i");
	}

	[Fact]
	public void TheServersOwnKeywords_Win()
	{
		var facts = Facts("movie-tmdb-1", "A heist on a pirate ship.", "zombie", "some junk word");
		Assert.Equal(["zombie"], facts.Keywords!);
		Assert.Equal(2, facts.KeywordCount);
		Assert.Equal(0, Facts("movie-tmdb-1", "A heist.").KeywordCount); // the summary's are never counted as the server's
	}

	[Fact]
	public void EveryListedKeyword_IsOneTheIndexKeeps()
	{
		Assert.DoesNotContain(SummaryKeywords.Listed, x => !Keywords.Matchable.Contains(x));
		Assert.Equal(SummaryKeywords.Listed.Count(), SummaryKeywords.Listed.Distinct().Count());
	}

	[Fact]
	public void AServerThatStopsSendingKeywords_TakesNoneAway()
	{
		Guid had = Guid.NewGuid(), derived = Guid.NewGuid(), added = Guid.NewGuid();
		var before = SiloIndex.Empty with
		{
			Facts = new Dictionary<Guid, SiloFacts> { [had] = Facts("a", null, "zombie", "junk"), [derived] = Facts("b", "A heist.") },
		};
		var now = SiloIndex.Empty with
		{
			Facts = new Dictionary<Guid, SiloFacts> { [had] = Facts("a", "A pirate comes home."), [derived] = Facts("b", "A samurai."), [added] = Facts("c", "Vampires.") },
		};

		var kept = SummaryKeywords.KeepKnown(now, before);

		Assert.Equal(["zombie"], kept.Facts[had].Keywords!);
		Assert.Equal(2, kept.Facts[had].KeywordCount); // and again at the next read
		Assert.Equal(["samurai"], kept.Facts[derived].Keywords!); // a summary's follow the summary
		Assert.Equal(["vampire"], kept.Facts[added].Keywords!);
		Assert.Same(now, SummaryKeywords.KeepKnown(now, null));
	}

	/// <summary>
	/// The replay: the real builders on a made-up library of 60,000 films, as the server sends it now (no keywords), before and after.
	/// An assumption, not a measurement: one title in four that TMDb gives a listed keyword says it in its summary.
	/// </summary>
	[Fact]
	public void Replay_ThemesAndCategoriesComeBack()
	{
		var listed = SummaryKeywords.Listed.ToHashSet(StringComparer.Ordinal);
		var random = new Random(1222);
		// the library tags its films with the allowlist's keywords only; the owner's server had 291 of the 298, so the other listed
		// ones get the same sizes it gives those (40 to 2,100 films each)
		var others = listed.Where(x => !Keywords.Allowed.ContainsKey(x)).Order(StringComparer.Ordinal)
			.Select(x => (Keyword: x, Share: Math.Exp(Math.Log(40) + (random.NextDouble() * (Math.Log(2_100) - Math.Log(40)))) / 60_000)).ToList();
		var facts = new Dictionary<Guid, SiloFacts>();
		var bare = new List<IndexEntry>();
		foreach (var title in LibraryShape190.Library(60_000, 2_000))
		{
			bare.Add(title with { Tags = [], TagCount = 0 });
			var says = title.Tags.Where(x => listed.Contains(x) && random.Next(4) == 0).ToList();
			says.AddRange(others.Where(x => random.NextDouble() < x.Share / 4).Select(x => x.Keyword));
			facts[title.Id] = Facts("movie-made-up", "A story. " + string.Concat(says.Select(x => $"It has {(x == "artificial intelligence (a.i.)" ? "artificial intelligence" : x == "post-apocalyptic future" ? "a post-apocalyptic" : x)}. ")));
		}

		var before = LibraryShape190.Index(bare);
		var after = SiloOverlay.Apply(before with { Silo = SiloIndex.Empty with { Facts = facts } });
		var (themes, categories, seen) = Made(before);
		var (themesNow, categoriesNow, seenNow) = Made(after);
		output.WriteLine($"words seen {seen} -> {seenNow}; themes {themes} -> {themesNow}; categories {categories} -> {categoriesNow}");

		Assert.Equal(0, seen);
		Assert.Equal(0, themes);
		Assert.True(seenNow >= 60, $"{seenNow} words seen");
		Assert.True(themesNow >= 20, $"{themesNow} themes");
		Assert.True(categoriesNow >= categories + 30, $"{categories} -> {categoriesNow} categories");
	}

	private static (int Themes, int Categories, int Seen) Made(IndexSnapshot index)
	{
		var all = SmartCollectionCatalog.BuildAll(SmartCollectionCatalog.PublishedBuilders, index, Now, null, null, null, null, publishing: true);
		return (all.Count(x => x.Kind == SmartCollectionKind.Keyword), all.Count(x => x.Kind == SmartCollectionKind.MicroGenre),
			index.Entries.SelectMany(x => x.Tags).Distinct(StringComparer.Ordinal).Count());
	}
}
