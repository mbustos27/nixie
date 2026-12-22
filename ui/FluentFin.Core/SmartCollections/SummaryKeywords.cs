namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.22 (collections): the matchable keywords a title's own summary says, for a Silo list card that came with none. From
/// 10 December 2026 a server's lists brought no keyword for any of 190,000 titles: the keyword themes went from 70 to 3 and the
/// categories from 262 to 129. The summary comes on the same card, so nothing more is asked.
/// <para>
/// Only words that mean one thing in a summary are here ("heist", "time loop", "serial killer"). Words with everyday meanings
/// ("ghost" of a past, "trial" by fire, "space", "boss", "legend", "revenge") are left out: a title missed is better than one
/// in the wrong row. The server's own keywords always win (<see cref="SiloCatalogRead.Card"/> asks here only when it sent none,
/// and <see cref="KeepKnown"/> keeps those it sent before).
/// </para>
/// </summary>
internal static class SummaryKeywords
{
	// the keyword (one of Keywords.Matchable) and the words of a summary that say it
	private static readonly (string Keyword, string[] Words)[] Said =
	[
		("heist", ["heist", "heists"]),
		("bank robbery", ["bank robbery", "bank robberies", "bank robber", "bank robbers"]),
		("train robbery", ["train robbery", "train robbers"]),
		("hitman", ["hitman", "hitmen", "hit man", "hit men"]),
		("contract killer", ["contract killer", "contract killers"]),
		("assassin", ["assassin", "assassins"]),
		("serial killer", ["serial killer", "serial killers"]),
		("mafia", ["mafia", "cosa nostra"]),
		("mobster", ["mobster", "mobsters", "mob boss"]),
		("gangster", ["gangster", "gangsters"]),
		("crime boss", ["crime boss", "crime lord", "crime kingpin"]),
		("crime family", ["crime family"]),
		("organized crime", ["organized crime", "organised crime"]),
		("drug cartel", ["drug cartel", "drug cartels"]),
		("drug lord", ["drug lord", "drug lords", "drug kingpin"]),
		("drug dealer", ["drug dealer", "drug dealers"]),
		("drug trafficking", ["drug trafficking", "drug traffickers", "drug smuggling", "drug smugglers"]),
		("bounty hunter", ["bounty hunter", "bounty hunters"]),
		("street racing", ["street racing", "street racer", "street racers"]),
		("private detective", ["private detective", "private eye"]),
		("private investigator", ["private investigator", "private investigators"]),
		("murder mystery", ["murder mystery"]),
		("whodunit", ["whodunit", "whodunnit"]),
		("home invasion", ["home invasion", "home invaders"]),
		("espionage", ["espionage"]),
		("spy", ["spy", "spies", "double agent"]),
		("secret agent", ["secret agent", "secret agents"]),
		("whistleblower", ["whistleblower", "whistleblowers"]),
		("government conspiracy", ["government conspiracy"]),
		("political campaign", ["political campaign", "presidential campaign"]),
		("white house", ["white house"]),
		("courtroom", ["courtroom"]),
		("law firm", ["law firm"]),
		("time travel", ["time travel", "time travels", "time traveler", "time travelers", "time traveller", "time travellers", "time machine", "back in time"]),
		("time loop", ["time loop"]),
		("parallel world", ["parallel world", "parallel worlds", "parallel universe", "parallel universes"]),
		("virtual reality", ["virtual reality"]),
		("dystopia", ["dystopia", "dystopian"]),
		("cyberpunk", ["cyberpunk"]),
		("post-apocalyptic future", ["post apocalyptic", "postapocalyptic"]),
		("artificial intelligence (a.i.)", ["artificial intelligence"]),
		("robot", ["robot", "robots"]),
		("android", ["androids"]),
		("cyborg", ["cyborg", "cyborgs"]),
		("alien", ["aliens", "extraterrestrial", "extraterrestrials", "alien creature", "alien creatures", "alien race", "alien species"]),
		("alien invasion", ["alien invasion", "alien invaders", "aliens invade"]),
		("astronaut", ["astronaut", "astronauts"]),
		("nasa", ["nasa"]),
		("outer space", ["outer space"]),
		("space station", ["space station"]),
		("spaceship", ["spaceship", "spaceships", "starship"]),
		("spacecraft", ["spacecraft"]),
		("zombie", ["zombie", "zombies"]),
		("vampire", ["vampire", "vampires"]),
		("werewolf", ["werewolf", "werewolves"]),
		("haunted house", ["haunted house", "haunted mansion", "haunted hotel"]),
		("ghost", ["ghosts", "ghost story", "ghost hunters", "poltergeist"]),
		("exorcism", ["exorcism", "exorcisms"]),
		("exorcist", ["exorcist", "exorcists"]),
		("demonic possession", ["demonic possession", "possessed by a demon"]),
		("witch", ["witch", "witches"]),
		("witchcraft", ["witchcraft"]),
		("coven", ["coven"]),
		("wizard", ["wizard", "wizards"]),
		("sorcerer", ["sorcerer", "sorcerers"]),
		("dragon", ["dragons"]),
		("dinosaur", ["dinosaur", "dinosaurs"]),
		("kaiju", ["kaiju"]),
		("giant monster", ["giant monster", "giant monsters"]),
		("superhero", ["superhero", "superheroes", "super hero", "super heroes"]),
		("slasher", ["slasher"]),
		("found footage", ["found footage"]),
		("folk horror", ["folk horror"]),
		("body horror", ["body horror"]),
		("greek mythology", ["greek mythology", "greek gods", "mount olympus"]),
		("norse mythology", ["norse mythology", "norse gods"]),
		("martial arts", ["martial arts", "martial artist", "martial artists"]),
		("kung fu", ["kung fu"]),
		("samurai", ["samurai"]),
		("gladiator", ["gladiator", "gladiators"]),
		("viking", ["viking", "vikings"]),
		("ancient rome", ["ancient rome"]),
		("roman empire", ["roman empire"]),
		("middle ages", ["middle ages"]),
		("medieval", ["medieval"]),
		("victorian england", ["victorian england", "victorian london"]),
		("world war i", ["world war i", "first world war", "world war one"]),
		("world war ii", ["world war ii", "second world war", "world war two", "wwii"]),
		("holocaust", ["holocaust"]),
		("concentration camp", ["concentration camp", "concentration camps"]),
		("cold war", ["cold war"]),
		("vietnam war", ["vietnam war"]),
		("gunslinger", ["gunslinger", "gunslingers"]),
		("pirate", ["pirate", "pirates"]),
		("pirate ship", ["pirate ship"]),
		("archaeologist", ["archaeologist", "archaeologists", "archeologist"]),
		("lost city", ["lost city"]),
		("treasure hunt", ["treasure hunt", "treasure hunter", "treasure hunters"]),
		("shipwreck", ["shipwreck", "shipwrecked"]),
		("lost at sea", ["lost at sea"]),
		("shark attack", ["shark attack", "shark attacks"]),
		("great white shark", ["great white shark", "great white sharks"]),
		("earthquake", ["earthquake", "earthquakes"]),
		("volcano", ["volcano", "volcanoes"]),
		("tsunami", ["tsunami"]),
		("tornado", ["tornado", "tornadoes"]),
		("asteroid", ["asteroid", "asteroids"]),
		("hurricane", ["hurricane"]),
		("avalanche", ["avalanche"]),
		("road trip", ["road trip"]),
		("coming of age", ["coming of age"]),
		("high school", ["high school"]),
		("summer camp", ["summer camp"]),
		("small town", ["small town"]),
		("wedding planner", ["wedding planner"]),
		("bridesmaid", ["bridesmaid", "bridesmaids"]),
		("stand-up comedian", ["stand up comedian", "stand up comic"]),
		("stand-up comedy", ["stand up comedy", "stand up special"]),
		("mockumentary", ["mockumentary"]),
		("parody", ["parody", "spoof"]),
		("film noir", ["film noir"]),
		("stop motion", ["stop motion"]),
		("boxing", ["boxing", "boxer"]),
		("baseball", ["baseball"]),
		("basketball", ["basketball"]),
		("ballet", ["ballet"]),
		("ballerina", ["ballerina"]),
		("dance competition", ["dance competition", "dance contest"]),
		("rock band", ["rock band"]),
		("rock star", ["rock star"]),
		("music festival", ["music festival"]),
		("chef", ["chef", "chefs"]),
		("wildlife", ["wildlife"]),
		("based on true story", ["based on a true story", "based on the true story", "based on true events", "inspired by true events", "inspired by a true story"]),
		("christmas", ["christmas"]),
		("santa claus", ["santa claus"]),
		("halloween", ["halloween"]),
		("thanksgiving", ["thanksgiving"]),
	];

	// the lists as the summaries' matcher reads them (whole words, case aside, never across a sentence); a keyword the index
	// doesn't keep is left out
	private static readonly Lazy<TextWords> s_words = new(() => TextWords.Of(Said.Where(x => Keywords.Matchable.Contains(x.Keyword))
		.Select(x => new MicroGenre(x.Keyword, x.Keyword, IndexKind.Movie, "", null, new MicroGenreRule { TextAny = x.Words }, ""))));

	/// <summary>The keywords listed (a test checks each is one the index keeps).</summary>
	internal static IEnumerable<string> Listed => Said.Select(x => x.Keyword);

	/// <summary>The matchable keywords <paramref name="summary"/> says, in the list's order; none for a blank one.</summary>
	public static string[] Of(string? summary)
	{
		if (string.IsNullOrWhiteSpace(summary))
		{
			return [];
		}

		var found = new SortedSet<int>();
		var words = s_words.Value;
		words.Match(summary, found);
		return found.Count == 0 ? [] : [.. found.Select(x => words.Categories[x].Id)];
	}

	/// <summary>
	/// The facts just read, with the server's own keywords the index had (<paramref name="before"/>) for each title that came with
	/// none (<see cref="SiloFacts.KeywordCount"/> 0): a server that stops sending them takes nothing away.
	/// </summary>
	public static SiloIndex KeepKnown(SiloIndex now, SiloIndex? before)
	{
		if (before is not { Facts.Count: > 0 } || ReferenceEquals(now, before))
		{
			return now;
		}

		Dictionary<Guid, SiloFacts>? kept = null;
		foreach (var (id, facts) in now.Facts)
		{
			if (facts.KeywordCount == 0 && before.Facts.TryGetValue(id, out var had) && had.KeywordCount > 0)
			{
				(kept ??= new Dictionary<Guid, SiloFacts>(now.Facts))[id] = facts with { Keywords = had.Keywords, KeywordCount = had.KeywordCount };
			}
		}

		return kept is null ? now : now with { Facts = kept };
	}
}
