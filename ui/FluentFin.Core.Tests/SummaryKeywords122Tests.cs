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

	private static SiloFacts Facts(string id, string? overview, params string[] keywords) => Titled(id, overview, [], keywords);

	private static SiloFacts Titled(string id, string? overview, string[] genres, params string[] keywords) =>
		SiloCatalogRead.Card(JsonSerializer.SerializeToElement(new { content_id = id, type = "movie", title = "Made up", overview, genres, keywords }))!.Facts;

	/// <summary>Summaries whose words mislead: none of them gives any keyword. The first twelve are the review's; all made up.</summary>
	public static readonly (string Genres, string Summary)[] Misleading =
	[
		("Drama", "A surgeon haunted by the ghosts of his past returns to the ward he fled."),
		("Romance", "Across a crowded platform she spies a stranger with her own suitcase."),
		("Comedy,Romance", "Two exes are back in time for the wedding neither wanted to attend."),
		("Family", "A lonely boy and his boxer puppy walk the coast to find his father."),
		("Comedy", "On Boxing Day, four cousins try to return the same sofa."),
		("Drama", "Illegal aliens cross the desert with a guide who has lost his nerve."),
		("Crime,Mystery", "Detective Joe Christmas is handed a case nobody else would take."),
		("Drama", "A widow buys a white house on the hill and stops answering the phone."),
		("Documentary", "The Minnesota Vikings chase a title through the coldest season on record."),
		("Romance,Drama", "Her return sets off a hurricane of emotions in the village."),
		("Comedy", "Le nouveau chef du village est une femme qui aime le silence."),
		("Drama", "This is not a heist, says the banker, but nobody at the table believes him."),
		// everyday words
		("Comedy", "Der neue Chef ist ein Mann mit einem Plan und die Firma ist pleite."),
		("Drama", "A tsunami of debt forces a dairy farmer to sell the herd."),
		("Drama", "After an avalanche of bad press, a senator hides at her sister's farm."),
		("Drama,Romance", "Their marriage is a shipwreck of old promises."),
		("Comedy", "An office worker moves through his days like a robot until the lift breaks."),
		("Comedy", "He turns up to the funeral in a vampire costume and cannot get it off."),
		("Comedy", "The night shift staggers home like zombies."),
		("Drama", "A pitcher traded to the Pittsburgh Pirates learns his father is ill."),
		("Thriller", "Software pirates leak a bank's code and one of them wants out."),
		("Comedy", "A computer wizard is hired to fix a printer that hates him."),
		("Drama", "At work she is a dragon; at home she cannot sleep."),
		("Comedy,Crime", "A thief dressed as Santa Claus gets stuck in a department store lift."),
		("Drama", "He leaves his law firm to grow olives."),
		("Romance", "Former high school sweethearts meet again at a garage sale."),
		("Drama", "She leaves her small town for the city and never writes."),
		("Drama", "A Vietnam War veteran teaches a girl to fish."),
		("Drama", "The worst flood since World War II cuts a valley in two."),
		("Comedy", "A cold war breaks out between two neighbors over a hedge."),
		("Drama", "For the refugees, the parallel worlds of rich and poor meet at the laundry."),
		("Drama", "An old photo album becomes a time machine for a man losing his memory."),
		("Documentary", "A gardener wages war on invasive plants, an alien species in his valley."),
		("Drama", "She is a spaceship, her son decides, and he is the moon."),
		("Comedy", "Two brothers open a robot toy shop on the wrong street."),
		("Drama", "A boy who dreams of being an astronaut cares for his grandmother."),
		("Drama", "A former NASA engineer opens a bakery."),
		("Comedy", "The town's PTA mafia decides who bakes for the fair."),
		("Music,Documentary", "Gangster rap finds its voice in a borrowed garage."),
		("Drama", "A critic calls the young striker a sorcerer; he only wants to go home."),
		("Comedy,Drama", "A witch hunt begins at a primary school over a missing hamster."),
		("Drama", "He plays baseball with his son on Sundays and says very little."),
		("Romance", "A music box ballerina is all her mother left her."),
		("Drama", "Always the bridesmaid, she decides to move to Lisbon."),
		("Thriller", "A woman begins to spy on her neighbors through the wall."),
		("Drama", "The exorcism of an old grief takes one long weekend."),
		("Action,Thriller", "An actor who plays a hitman on television loses his memory."),
		("Comedy", "A failing stage company puts on a zombie movie by mistake."),
		("Drama", "A parody of justice sends an innocent man away for a year."),
		("Drama", "After a prayer of thanksgiving, the family stops speaking."),
		("Drama", "He was born on Christmas Day and has never been given a present of his own."),
		("Comedy", "The rock star economist gives a lecture nobody attends."),
		("Drama", "Her smile is a volcano, his silence is the sea."),
		("Drama", "The dinosaurs of the board refuse to sell the paper."),
		("Comedy", "A man who is no assassin is paid as one."),
		("Drama", "A chef-lieu in the north waits for a train that never comes."),
		("Drama", "Lost at sea in a new job, she writes letters to her old one."),
		("Drama", "They call the courtroom clerk by the wrong name for thirty years."),
		("Comedy", "A treasure hunt for the neighbors' children ends in the pond."),
		("Drama", "Gladiators of the kitchen, two sisters fight over one recipe."),
		("Drama", "In high school he was a star; at forty he sells cars."),
		("Adventure,Family", "A boy sets his toy pirate ship on the river and follows it."),
		("Comedy", "Two brothers run a shop that rents nothing but kung fu movies."),
		("Documentary", "Two sisters run a camera firm whose dinosaur of a company refused to go digital."), // the second review's
		("Horror,Comedy", "Her vampire of a landlord raises the rent again."),
		("Fantasy,Family", "A dragon of an aunt moves into the spare room."),
		("Adventure", "The gang's pirate of a captain sells the boat for beer."),
		("Drama", "He travels back to his village to sell his mother's house."),
		("Science Fiction", "A pilot travels back to Mars for the crew she left."), // the third review's
		("Fantasy", "The prince travels back to the castle, 300 miles north."),
		("War,Drama", "In 1951, two friends desert and walk home across Korea."),
		("Drama", "A student writes about the Nazis and a letter dated 1943."),
		("Romance", "A wedding in a castle, a medieval banquet and one missing ring."),
	];

	/// <summary>Summaries that do say it: the keyword each one must give.</summary>
	public static readonly (string Genres, string Summary, string Keywords)[] True =
	[
		("Crime", "Three sisters plan one last heist on the night train to Lisbon.", "heist"),
		("", "A baker wakes to the same Tuesday, caught in a TIME LOOP.", "time loop"),
		("Science Fiction", "In a post-apocalyptic desert, two robots look for rain.", "post-apocalyptic future|robot"),
		("War", "Two brothers cross the front during the Second World War.", "world war ii"),
		("Crime", "The hunt for a serial killer brings a retired hit man home.", "hitman|serial killer"),
		("Comedy", "A stand-up comedian buys a haunted house.", "haunted house|stand-up comedian"),
		("Horror", "The ghosts haunt a lighthouse, and one vengeful ghost wants company.", "ghost"),
		("Action,Thriller", "A spy is sent to Vienna to kill her teacher.", "spy"),
		("Drama", "A double agent loses the only man who knows his name.", "spy"),
		("Science Fiction", "A clockmaker is sent back in time to stop his own birth.", "time travel"),
		("Drama", "An aspiring boxer trains in a flooded gym.", "boxing"),
		("Science Fiction", "An alien race asks a village choir for shelter.", "alien"),
		("Science Fiction", "An alien invasion begins during a school play.", "alien|alien invasion"),
		("Family", "A grumpy mayor tries to cancel the holiday until the Christmas spirit finds him.", "christmas"),
		("Family", "On Christmas Eve, two children wait for their mother's train.", "christmas"),
		("Drama", "On Christmas Eve, a boy leaves a letter for Santa under the Christmas tree.", "christmas"),
		("Drama", "The president's daughter hides in the White House kitchens.", "white house"),
		("Drama", "White House staff cover for a president who cannot speak.", "white house"),
		("History", "A Viking chieftain gives up his ship.", "viking"),
		("Drama", "Hurricane Katrina takes the house and leaves the piano.", "hurricane"),
		("Thriller", "Six climbers are buried by an avalanche and find a door.", "avalanche"),
		("Drama", "A celebrity chef goes home to cook for nobody.", "chef"),
		("Adventure", "A band of pirates steals a map from a convent.", "pirate"),
		("Horror", "Zombies take the last ferry.", "zombie"),
		("Horror,Fantasy", "A vampire answers an advert for a night nurse.", "vampire"),
		("Fantasy", "A young wizard forgets every spell but one.", "wizard"),
		("Fantasy", "The last dragon sleeps under a car park.", "dragon"),
		("Drama", "A lawyer at a failing law firm takes a case against her father.", "law firm"),
		("Drama", "Two high school students run the town's only newspaper.", "high school"),
		("Drama", "A massive earthquake traps a wedding party.", "earthquake"),
		("Documentary", "A tsunami, told by the people who outran it.", "tsunami"),
		("Romance,Comedy", "A wedding planner falls for the groom.", "wedding planner"),
		("Science Fiction", "The crew of a spaceship votes on turning back.", "spaceship"),
		("Drama", "Two astronauts share one orbit and one secret.", "astronaut"),
		("Drama", "A Holocaust survivor hears a familiar song.", "holocaust"),
		("Thriller", "At the height of the Cold War, a cook overhears a name.", "cold war"),
		("Drama", "A fisherman lost at sea talks to his boat.", "lost at sea"),
		("Horror", "On Halloween night the masks do not come off.", "halloween"),
		("Family", "Thanksgiving dinner goes wrong before the turkey is cooked.", "thanksgiving"),
		("Drama", "Based on a true story, a teacher walks to the sea.", "based on true story"),
		("Western", "A gunslinger buys a school.", "gunslinger"),
		("Drama", "A retired boxer teaches a deaf boy to skip rope.", "boxing"),
		("Action", "A CIA operative is left behind in Lisbon.", "spy"),
		("Drama", "A CIA agent's wife finds a second passport.", "spy"),
		("Science Fiction", "An engineer travels back to 1955 to return a watch.", "time travel"),
		("Fantasy", "A maid travels back to the 14th century and burns the bread.", "time travel"),
		("War", "In 1943, a village hides two pilots from the Nazis.", "world war ii"),
	];

	private static string[] Split(string genres) => genres.Split(',', StringSplitOptions.RemoveEmptyEntries);

	public static IEnumerable<object[]> MisleadingRows => Misleading.Select(x => new object[] { x.Genres, x.Summary });

	public static IEnumerable<object[]> TrueRows => True.Select(x => new object[] { x.Genres, x.Summary, x.Keywords });

	[Theory]
	[MemberData(nameof(MisleadingRows))]
	public void ASummaryThatMisleads_GivesNothing(string genres, string summary) => Assert.Empty(SummaryKeywords.Of(summary, Split(genres)));

	[Theory]
	[MemberData(nameof(TrueRows))]
	public void ASummaryThatSaysIt_GivesTheKeyword(string genres, string summary, string expected) =>
		Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries).Order(), SummaryKeywords.Of(summary, Split(genres)).Order());

	[Fact]
	public void HowManyOfEachPass()
	{
		output.WriteLine($"misleading, nothing given: {Misleading.Count(x => SummaryKeywords.Of(x.Summary, Split(x.Genres)).Length == 0)} of {Misleading.Length}; "
			+ $"true, exactly those given: {True.Count(x => SummaryKeywords.Of(x.Summary, Split(x.Genres)).Order().SequenceEqual(x.Keywords.Split('|', StringSplitOptions.RemoveEmptyEntries).Order()))} of {True.Length}");
	}

	[Theory]
	[InlineData("A film about high. School students wait.")] // never across a sentence
	[InlineData("The heister and the piratess.")] // whole words only
	[InlineData("")]
	[InlineData(null)]
	public void NoWordsOfTheList_GiveNothing(string? overview) => Assert.Empty(SummaryKeywords.Of(overview));

	[Fact]
	public void TheServersOwnKeywords_Win_AndAGuessIsNeverCalledTheServers()
	{
		var facts = Facts("movie-tmdb-1", "A heist on a pirate ship.", "zombie", "some junk word");
		Assert.Equal(["zombie"], facts.Keywords!);
		Assert.Null(facts.Guessed);
		Assert.Equal(2, facts.KeywordCount);

		var guessed = Titled("movie-tmdb-1", "A heist on a pirate ship.", ["Adventure"]);
		Assert.Null(guessed.Keywords);
		Assert.Equal(["heist", "pirate", "pirate ship"], guessed.Guessed!.Order());
		Assert.Equal(0, guessed.KeywordCount);
		Assert.Equal(guessed.Guessed, JsonSerializer.Deserialize<SiloFacts>(JsonSerializer.Serialize(guessed))!.Guessed); // saved, and still a guess
	}

	[Fact]
	public void AGuess_FillsTheRows_AndNothingElse()
	{
		var films = Enumerable.Range(0, 6).Select(i => new IndexEntry { Id = Guid.NewGuid(), Name = $"Film {i}", Kind = IndexKind.Movie, Year = 2000 + i }).ToList();
		var index = SiloOverlay.Apply(LibraryShape190.Index(films) with { Silo = SiloIndex.Empty with { Facts = films.ToDictionary(x => x.Id, _ => Facts("m", "One last heist.")) } });

		Assert.All(index.Entries, x => Assert.Equal((0, "heist", "heist"), (x.Tags.Length, string.Join(",", x.Guessed), string.Join(",", x.AllTags))));
		Assert.Empty(FluentFin.Core.ViewModels.ForYouBuild.GridDto(index.Entries[0]).Tags!); // the cards' and the library's tags
		var saved = JsonSerializer.Deserialize<IndexEntry>(JsonSerializer.Serialize(index.Entries[0]))!;
		Assert.Equal(["heist"], saved.Guessed);
		Assert.DoesNotContain("Guessed", JsonSerializer.Serialize(films[0]), StringComparison.Ordinal);

		var row = Assert.Single(SmartCollectionCatalog.BuildAll([new FluentFin.Core.SmartCollections.Builders.KeywordBuilder()], index, Now, null, null, null, null));
		Assert.Equal(6, row.ItemIds.Count);
		Assert.DoesNotContain("TMDb", row.Why + row.ReasonText, StringComparison.Ordinal); // it isn't TMDb's keyword
		Assert.Equal("Titles whose keywords or summary say “heist”", row.Why);

		// the server sends its keywords again: the guess goes
		var again = SiloOverlay.Apply(index with { Silo = SiloIndex.Empty with { Facts = films.ToDictionary(x => x.Id, _ => Facts("m", "One last heist.", "zombie")) } }, index.Silo);
		Assert.All(again.Entries, x => Assert.Equal(("zombie", 0), (string.Join(",", x.Tags), x.Guessed.Length)));
	}

	[Fact]
	public void NoReasonLine_SaysAKeywordIsTmdbs_OfACategoryASummaryCanFill()
	{
		var listed = SummaryKeywords.Listed.ToHashSet(StringComparer.Ordinal);
		Assert.DoesNotContain(MicroGenres.Shipped.Categories, x => x.Rule.KeywordsAny.Concat(x.Rule.KeywordsAll).Any(listed.Contains) && x.Reason.Contains("TMDb", StringComparison.Ordinal));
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
			Facts = new Dictionary<Guid, SiloFacts> { [had] = Facts("a", "A cyborg comes home."), [derived] = Facts("b", "A cyborg."), [added] = Facts("c", "A mobster.") },
		};

		var kept = SummaryKeywords.KeepKnown(now, before);

		Assert.Equal(["zombie"], kept.Facts[had].Keywords!);
		Assert.Null(kept.Facts[had].Guessed);
		Assert.Equal(2, kept.Facts[had].KeywordCount); // and again at the next read
		Assert.Equal(["cyborg"], kept.Facts[derived].Guessed!); // a summary's follow the summary
		Assert.Equal(["mobster"], kept.Facts[added].Guessed!);
		Assert.Same(now, SummaryKeywords.KeepKnown(now, null));
	}

	[Theory]
	[InlineData(100, 1, 0, false)] // a correction to one title
	[InlineData(100, 19, 0, false)] // under a fifth
	[InlineData(100, 20, 0, true)] // the least outage
	[InlineData(1000, 150, 0, false)] // many, but under a fifth
	[InlineData(1000, 940, 0, true)] // 6 % of the cards still come with some (the second review)
	[InlineData(100, 100, 900, true)] // among nine times as many that never had any
	[InlineData(100, 5, 900, false)] // and a few there are still corrections
	[InlineData(10, 9, 0, true)] // a small read: one of ten still has some
	[InlineData(10, 3, 0, false)]
	public void ManyThatLoseTheirKeywordsAtOnce_KeepThem_AFewDont(int had, int lost, int never, bool kept)
	{
		var ids = Enumerable.Range(0, had + never).Select(_ => Guid.NewGuid()).ToList();
		var before = SiloIndex.Empty with { Facts = ids.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i < had ? Facts("a", null, "zombie") : Facts("a", null)) };
		var now = SiloIndex.Empty with { Facts = ids.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i >= lost && x.i < had ? Facts("a", null, "zombie") : Facts("a", null)) };

		foreach (var read in new IReadOnlyCollection<Guid>?[] { null, ids })
		{
			var facts = SummaryKeywords.KeepKnown(now, before, read).Facts;
			Assert.Equal(kept ? had : had - lost, facts.Values.Count(x => x.Keywords is ["zombie"]));
		}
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
			facts[title.Id] = Titled("movie-made-up", "A story. " + string.Concat(says.Select(x => $"It has {Said(x)}. ")), title.Genres);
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

	// how a summary says a keyword: a phrase of its own, else its everyday word and another that backs it (none: the genres decide)
	private static string Said(string keyword) =>
		SummaryKeywords.SureOf(keyword) ?? (SummaryKeywords.WeakOf(keyword) is { With: { } with } weak ? $"{weak.Phrase} and {with}" : SummaryKeywords.WeakOf(keyword).Phrase);

	private static (int Themes, int Categories, int Seen) Made(IndexSnapshot index)
	{
		var all = SmartCollectionCatalog.BuildAll(SmartCollectionCatalog.PublishedBuilders, index, Now, null, null, null, null, publishing: true);
		return (all.Count(x => x.Kind == SmartCollectionKind.Keyword), all.Count(x => x.Kind == SmartCollectionKind.MicroGenre),
			index.Entries.SelectMany(x => x.AllTags).Distinct(StringComparer.Ordinal).Count());
	}
}
