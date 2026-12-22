namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.22 (collections): the matchable keywords a title's own summary says, for a Silo list card that came with none. From
/// 10 December 2026 a server's lists brought no keyword for any of 190,000 titles: the keyword themes went from 70 to 3 and the
/// categories from 262 to 129. The summary comes on the same card, so nothing more is asked.
/// <para>
/// These are guesses, kept apart from the server's own keywords (<see cref="SiloFacts.Guessed"/>, <see cref="IndexEntry.Guessed"/>):
/// they fill the keyword rows, the categories and the holiday rows, and nothing else reads them. A title missed is better than one
/// in the wrong row, so:
/// </para>
/// <list type="bullet">
/// <item>a phrase with one meaning in a summary is enough ("time loop", "serial killer");</item>
/// <item>a word with an everyday meaning too ("robots", "pirates", "Christmas Eve") needs a second sign: another such phrase, or a
/// genre that fits;</item>
/// <item>one that is denied, compared or acted counts for nothing ("not a heist", "like a robot", "dressed as Santa Claus"), nor one that
/// names something else ("vampire costume", "zombie movie", "the Pittsburgh Pirates");</item>
/// <item>a summary in another language is not read.</item>
/// </list>
/// The server's own keywords always win (<see cref="SiloCatalogRead.Card"/> asks here only when it sent none), and
/// <see cref="KeepKnown"/> keeps those it sent before when it stops sending any.
/// </summary>
internal static class SummaryKeywords
{
	// ---- the list ------------------------------------------------------------------------------------------------------------

	private static readonly string[] SciFi = ["science fiction", "sci-fi", "sci-fi & fantasy"];
	private static readonly string[] Fantastic = [.. SciFi, "fantasy"];
	private static readonly string[] Scary = ["horror", .. Fantastic];
	private static readonly string[] Crime = ["crime"];
	private static readonly string[] Spying = ["action", "thriller", "action & adventure"];
	private static readonly string[] Quest = ["adventure", "fantasy", "action & adventure", "sci-fi & fantasy"];
	private static readonly string[] Disaster = ["action", "action & adventure", "documentary", "science fiction"];
	private static readonly string[] Old = ["history", "adventure", "action & adventure", "fantasy", "war", "sci-fi & fantasy"];
	private static readonly string[] Wars = ["war", "history", "documentary", "war & politics"];
	private static readonly string[] Holiday = ["family", "tv movie", "romance"];

	/// <param name="Sure">Phrases enough on their own.</param>
	/// <param name="Weak">Phrases that need a second sign: another of these or of <paramref name="With"/>, or one of <paramref name="Genres"/>.</param>
	/// <param name="With">Words that say nothing alone, and back a weak phrase.</param>
	private sealed record Entry(string Keyword, string[] Sure, string[]? Weak = null, string[]? Genres = null, string[]? With = null)
	{
		/// <summary>A form ("slasher film") or an era: what comes after it doesn't make it something else.</summary>
		public bool Form { get; init; }

		/// <summary>Written with a capital in plain prose: a capital doesn't make it a name.</summary>
		public bool Proper { get; init; }

		/// <summary>Often said of something else when "of" follows ("a tsunami of debt").</summary>
		public bool Figure { get; init; }
	}

	private static readonly Entry[] Said =
	[
		// crime
		new("heist", ["heist", "heists"]) { Figure = true },
		new("bank robbery", ["bank robbery", "bank robberies", "bank robber", "bank robbers"]),
		new("train robbery", ["train robbery", "train robbers"]),
		new("hitman", ["hitman", "hitmen"], ["hit man", "hit men"], Crime),
		new("contract killer", ["contract killer", "contract killers"]),
		new("assassin", ["trained assassin", "professional assassin", "assassins guild", "elite assassin", "deadly assassin"], ["assassin", "assassins"], [.. Spying, "crime", "fantasy", "history", "adventure"]),
		new("serial killer", ["serial killer", "serial killers"]),
		new("mafia", ["mafia boss", "mafia family", "mafia don", "mafioso", "cosa nostra", "sicilian mafia"], ["mafia"], Crime),
		new("mobster", ["mobster", "mobsters", "mob boss"]),
		new("gangster", [], ["gangster", "gangsters"], Crime),
		new("crime boss", ["crime boss", "crime lord", "crime kingpin"]),
		new("crime family", ["crime family"]),
		new("organized crime", ["organized crime", "organised crime"]),
		new("drug cartel", ["drug cartel", "drug cartels"]),
		new("drug lord", ["drug lord", "drug lords", "drug kingpin"]),
		new("drug dealer", ["drug dealer", "drug dealers"]),
		new("drug trafficking", ["drug trafficking", "drug traffickers", "drug smuggling", "drug smugglers"]),
		new("bounty hunter", ["bounty hunter", "bounty hunters"]),
		new("street racing", ["street racing", "street racer", "street racers"]),
		new("private detective", ["private detective"], ["private eye"], [.. Crime, "mystery"]),
		new("private investigator", ["private investigator", "private investigators"]),
		new("murder mystery", ["murder mystery"]),
		new("whodunit", ["whodunit", "whodunnit"]),
		new("home invasion", ["home invasion", "home invaders"]),

		// spies, courts, politics
		new("espionage", ["espionage"]),
		new("spy", ["double agent", "master spy", "spy ring", "spy agency", "undercover spy", "russian spy", "soviet spy", "british spy", "american spy", "german spy", "enemy spy", "cia spy", "cia agent", "cia agents", "cia operative", "cia operatives"], ["a spy"], Spying),
		new("secret agent", ["secret agent", "secret agents"]),
		new("whistleblower", ["whistleblower", "whistleblowers"]),
		new("government conspiracy", ["government conspiracy"]),
		new("political campaign", ["presidential campaign"], ["political campaign"], ["documentary", "war & politics"], ["candidate", "election", "senator", "governor", "president"]),
		new("white house", ["white house staff", "white house aide", "white house chief of staff", "white house press secretary", "west wing of the white house"], ["the white house"], null, ["president", "presidential", "oval office", "first lady"]) { Proper = true },
		new("courtroom", ["courtroom drama", "courtroom battle"], ["courtroom"], Crime, ["trial", "jury", "judge", "lawyer", "attorney", "murder"]),
		new("law firm", [], ["law firm"], null, ["lawyer", "lawyers", "attorney", "attorneys", "lawsuit", "courtroom", "trial", "client", "clients"]),

		// science fiction
		new("time travel", ["time travel", "time travels", "time traveler", "time travelers", "time traveller", "time travellers", "time traveling", "travel through time", "travels through time"],
			["time machine", "travels back in time", "travel back in time", "sent back in time", "transported back in time", "travels back to"], Fantastic),
		new("time loop", ["time loop"]),
		new("parallel world", ["parallel dimension"], ["parallel world", "parallel worlds", "parallel universe", "parallel universes"], [.. Fantastic, "horror", "animation"]),
		new("virtual reality", ["virtual reality"]) { Form = true },
		new("dystopia", ["dystopia", "dystopian"]) { Form = true },
		new("cyberpunk", ["cyberpunk"]) { Form = true },
		new("post-apocalyptic future", ["post apocalyptic", "postapocalyptic"]) { Form = true },
		new("artificial intelligence (a.i.)", ["artificial intelligence"]) { Form = true },
		new("robot", ["killer robot", "killer robots", "giant robot", "giant robots", "humanoid robot", "humanoid robots", "robot uprising", "sentient robot"], ["robot", "robots"], [.. SciFi, "animation"]),
		new("android", [], ["androids", "an android"], SciFi),
		new("cyborg", ["cyborg", "cyborgs"]),
		new("alien", ["alien creature", "alien creatures", "alien race", "alien spacecraft", "alien spaceship", "alien invasion", "alien invaders", "extraterrestrial being", "extraterrestrial beings"], ["alien species", "alien planet", "extraterrestrial", "extraterrestrials"], SciFi),
		new("alien invasion", ["alien invasion", "alien invaders"]),
		new("astronaut", ["nasa astronaut", "nasa astronauts", "stranded astronaut"], ["astronaut", "astronauts"], [.. SciFi, "documentary"], ["nasa", "moon", "mars", "orbit", "spacecraft", "space station"]),
		new("nasa", [], ["nasa"], [.. SciFi, "documentary"], ["astronaut", "astronauts", "moon", "mars", "orbit", "rocket", "spacecraft"]) { Proper = true },
		new("outer space", [], ["outer space"], [.. SciFi, "animation", "documentary"]),
		new("space station", ["space station"]),
		new("spaceship", ["alien spaceship"], ["spaceship", "spaceships", "starship"], SciFi),
		new("spacecraft", ["alien spacecraft"], ["spacecraft"], [.. SciFi, "documentary"]),

		// monsters and the supernatural
		new("zombie", ["zombie apocalypse", "zombie outbreak", "zombie virus", "zombie horde", "flesh eating zombies"], ["zombie", "zombies"], ["horror", .. SciFi]) { Figure = true },
		new("vampire", ["vampire hunter", "vampire hunters", "vampire slayer", "count dracula"], ["vampire", "vampires"], Scary) { Figure = true },
		new("werewolf", [], ["werewolf", "werewolves"], Scary),
		new("haunted house", ["haunted house", "haunted mansion"], ["haunted hotel"], ["horror"]),
		new("ghost", ["vengeful ghost", "vengeful ghosts", "ghost hunters", "poltergeist"], ["ghost story", "ghosts haunt", "the ghost of a"], ["horror"]),
		new("exorcism", ["performs an exorcism", "perform an exorcism"], ["exorcism", "exorcisms"], ["horror"]),
		new("exorcist", [], ["exorcist", "exorcists"], ["horror", "fantasy"]),
		new("demonic possession", ["demonic possession", "possessed by a demon"]),
		new("witch", [], ["witch", "witches"], Scary),
		new("witchcraft", [], ["witchcraft"], [.. Scary, "history"], ["witch", "witches", "coven", "spell", "spells"]),
		new("coven", [], ["coven"], Scary, ["witch", "witches", "witchcraft"]),
		new("wizard", [], ["wizard", "wizards"], ["fantasy", "sci-fi & fantasy"], ["spell", "spells", "sorcerer", "magical"]) { Figure = true },
		new("sorcerer", ["evil sorcerer", "powerful sorcerer"], ["sorcerer", "sorcerers"], ["fantasy", "sci-fi & fantasy"]),
		new("dragon", ["fire breathing dragon", "dragon rider"], ["dragon", "dragons"], ["fantasy", "sci-fi & fantasy"]) { Figure = true },
		new("dinosaur", [], ["dinosaur", "dinosaurs"], [.. SciFi, "adventure", "animation", "documentary"], ["prehistoric", "jurassic", "extinct"]) { Figure = true },
		new("kaiju", ["kaiju"]),
		new("giant monster", ["giant monster", "giant monsters"]),
		new("superhero", ["superhero team", "masked superhero", "team of superheroes"], ["superhero", "superheroes", "super hero", "super heroes"], ["action", .. SciFi, "animation", "action & adventure"]),
		new("slasher", [], ["slasher"], ["horror"]) { Form = true },
		new("found footage", ["found footage"]) { Form = true },
		new("folk horror", ["folk horror"]) { Form = true },
		new("body horror", ["body horror"]) { Form = true },
		new("greek mythology", ["greek mythology"], ["greek gods", "mount olympus"], Quest, ["zeus", "hercules", "hades", "titans"]) { Form = true, Proper = true },
		new("norse mythology", ["norse mythology"], ["norse gods"], Quest, ["odin", "thor", "loki", "asgard"]) { Form = true, Proper = true },

		// fighting, the past, war
		new("martial arts", ["martial arts", "martial artist", "martial artists"]),
		new("kung fu", ["kung fu"]) { Proper = true },
		new("samurai", [], ["samurai"], ["action", "history", "war", "adventure", "action & adventure"], ["feudal japan", "shogun", "ronin", "edo"]),
		new("gladiator", [], ["gladiator", "gladiators"], ["history", "adventure"], ["rome", "roman", "arena", "colosseum", "emperor"]) { Figure = true },
		new("viking", ["viking warrior", "viking warriors", "viking chieftain", "viking king", "viking raiders", "viking age"]) { Proper = true },
		new("ancient rome", ["ancient rome"]) { Proper = true },
		new("roman empire", ["roman empire"]) { Proper = true },
		new("middle ages", ["the middle ages"]) { Proper = true },
		new("medieval", ["medieval england", "medieval europe", "medieval france", "medieval japan", "medieval kingdom"], ["medieval"], Old),
		new("victorian england", ["victorian england", "victorian london"]) { Proper = true },
		new("world war i", ["during world war i", "during the first world war", "trenches of world war i"], ["world war i", "first world war", "world war one"], Wars) { Proper = true },
		new("world war ii", ["during world war ii", "during the second world war", "during wwii", "in world war ii"], ["world war ii", "second world war", "world war two", "wwii"], Wars, ["nazi", "nazis", "soldier", "soldiers", "front", "occupied", "allied"]) { Proper = true },
		new("holocaust", ["the holocaust", "holocaust survivor", "holocaust survivors"]) { Proper = true },
		new("concentration camp", ["concentration camp", "concentration camps"]),
		new("cold war", ["height of the cold war", "during the cold war", "cold war era", "cold war berlin"], ["cold war"], Wars, ["soviet", "kgb", "cia", "nuclear"]) { Proper = true },
		new("vietnam war", ["during the vietnam war"], ["vietnam war"], Wars) { Proper = true },
		new("gunslinger", [], ["gunslinger", "gunslingers"], ["western"]),

		// adventure and disaster
		new("pirate", ["pirate captain", "somali pirates", "pirate treasure", "bloodthirsty pirates"], ["pirate", "pirates"], Quest) { Figure = true },
		new("pirate ship", [], ["pirate ship"], Quest, ["pirates", "pirate captain", "high seas"]),
		new("archaeologist", ["archaeologist", "archaeologists", "archeologist"]),
		new("lost city", ["legendary lost city", "ancient lost city", "fabled lost city"], ["lost city"], ["adventure", "action & adventure", "documentary"]),
		new("treasure hunt", ["treasure hunter", "treasure hunters"], ["treasure hunt"], ["adventure", "action & adventure"]),
		new("shipwreck", ["shipwrecked"], ["shipwreck"], ["adventure", "documentary", "history", "action & adventure"]) { Figure = true },
		new("lost at sea", [], ["lost at sea"], ["adventure", "documentary"], ["boat", "ship", "raft", "sailor", "sailors", "fisherman", "fishermen", "yacht", "crew"]),
		new("shark attack", ["shark attack", "shark attacks"]),
		new("great white shark", ["great white shark", "great white sharks"]) { Figure = true },
		new("earthquake", ["devastating earthquake", "massive earthquake", "earthquake strikes", "earthquake hits", "powerful earthquake", "deadly earthquake"], ["earthquake", "earthquakes"], Disaster) { Figure = true },
		new("volcano", ["volcano erupts", "erupting volcano", "active volcano"], ["volcano", "volcanoes"], [.. Disaster, "adventure"]) { Figure = true },
		new("tsunami", ["tsunami strikes", "tsunami hits", "deadly tsunami", "devastating tsunami"], ["tsunami"], Disaster) { Figure = true },
		new("tornado", ["deadly tornado", "tornado hits", "tornado strikes", "storm chasers"], ["tornado", "tornadoes"], Disaster) { Figure = true },
		new("asteroid", ["asteroid hurtling", "asteroid headed", "asteroid heading", "giant asteroid", "killer asteroid"], ["asteroid", "asteroids"], [.. SciFi, "documentary"]),
		new("hurricane", ["hurricane katrina", "hurricane strikes", "hurricane hits", "deadly hurricane"]) { Figure = true },
		new("avalanche", ["deadly avalanche", "avalanche strikes", "buried by an avalanche", "avalanche buries"]) { Figure = true },

		// growing up, home, work
		new("road trip", ["road trip"]),
		new("coming of age", ["coming of age"]) { Form = true },
		new("high school", ["high school student", "high school students", "high school senior", "high school seniors", "high school freshman", "high school junior", "high school prom", "high school girl", "high school boy", "senior year of high school"], ["in high school"], null, ["student", "students", "teenager", "teenagers", "teenage", "prom", "classmates"]) { Form = true },
		new("summer camp", ["at summer camp", "at a summer camp", "summer camp counselor", "summer camp counselors", "to summer camp"]),
		new("small town", ["quiet small town", "small town sheriff", "small town secrets", "residents of a small town", "sleepy small town"]),
		new("wedding planner", [], ["wedding planner"], ["romance", "comedy"]),
		new("bridesmaid", [], ["bridesmaid", "bridesmaids"], ["romance", "comedy"]),

		// stage, screen, sport
		new("stand-up comedian", ["stand up comedian", "stand up comic"]),
		new("stand-up comedy", ["stand up special", "stand up comedy"]) { Form = true },
		new("mockumentary", ["mockumentary"]) { Form = true },
		new("parody", ["affectionate parody", "parody film", "hilarious parody", "hilarious spoof", "spoof of"]) { Form = true },
		new("film noir", ["film noir"]) { Form = true },
		new("stop motion", ["stop motion"]) { Form = true },
		new("boxing", ["boxing champion", "boxing match", "boxing gym", "boxing trainer", "boxing career", "professional boxer", "amateur boxer", "aspiring boxer", "young boxer", "former boxer", "retired boxer", "prizefighter", "heavyweight champion", "heavyweight boxer"]),
		new("baseball", ["baseball team", "baseball player", "baseball players", "baseball league", "baseball coach", "major league baseball", "professional baseball", "baseball season"]),
		new("basketball", ["basketball team", "basketball player", "basketball players", "basketball coach", "professional basketball", "basketball season", "basketball star"]),
		new("ballet", ["ballet dancer", "ballet dancers", "ballet company", "ballet school", "ballet academy"]),
		new("ballerina", ["prima ballerina", "young ballerina", "aspiring ballerina"]),
		new("dance competition", ["dance competition", "dance contest"]),
		new("rock band", ["rock band"]),
		new("rock star", ["aging rock star", "famous rock star", "fading rock star", "washed up rock star", "former rock star"], ["rock star"], ["music"]),
		new("music festival", [], ["music festival"], ["music", "documentary"]),
		new("chef", ["head chef", "celebrity chef", "aspiring chef", "pastry chef", "renowned chef", "talented chef", "star chef"]),
		new("wildlife", ["wildlife photographer", "wildlife sanctuary", "wildlife reserve"], ["wildlife"], ["documentary"]),
		new("based on true story", ["based on a true story", "based on the true story", "based on true events", "inspired by true events", "inspired by a true story"]) { Form = true },

		// holidays
		new("christmas", ["christmas spirit", "spirit of christmas", "save christmas", "saves christmas", "saving christmas", "home for christmas", "magic of christmas", "meaning of christmas", "christmas miracle", "christmas pageant"],
			["christmas eve", "christmas day", "christmas tree", "christmas holiday", "christmas holidays", "at christmas", "for christmas"], Holiday, ["santa", "santa claus", "north pole", "reindeer", "mistletoe"]) { Form = true, Proper = true },
		new("santa claus", ["santa claus"]) { Proper = true },
		new("halloween", ["halloween night", "on halloween"], ["halloween"], ["horror", "family"]) { Proper = true },
		new("thanksgiving", ["thanksgiving dinner", "thanksgiving day", "thanksgiving weekend", "thanksgiving parade", "thanksgiving holiday"]) { Proper = true },
	];

	// ---- the words around a phrase ---------------------------------------------------------------------------------------------

	// up to three words before, in the same clause: denied, compared, named, acted
	private static readonly HashSet<string> Before = new(StringComparer.Ordinal)
	{
		"not", "no", "never", "without", "nor", "neither", "nothing", "cannot", "than", "isn't", "aren't", "wasn't", "weren't", "doesn't", "don't", "didn't", "can't", "won't",
		"like", "called", "titled", "nicknamed", "dubbed", "named", "dressed", "dresses", "disguised", "pretends", "pretending", "pretend", "imaginary", "fake", "proverbial", "metaphorical", "wannabe", "since", "plays", "playing", "toy", "model", "cardboard", "plastic", "stuffed", "inflatable",
	};

	// the word after: something about it, not it
	private static readonly HashSet<string> After = new(StringComparer.Ordinal)
	{
		"costume", "costumes", "costumed", "movie", "movies", "film", "films", "novel", "novels", "novelist", "book", "books", "comic", "comics", "toy", "toys", "fan", "fans", "party", "parties", "themed",
		"convention", "mascot", "museum", "exhibit", "exhibition", "attraction", "makeup", "mask", "doll", "dolls", "sword", "swords", "rap", "radio", "camera", "cameras", "glass", "hole", "hunt", "game", "games", "weekend",
		"veteran", "veterans", "vet", "memorial", "memorabilia", "monument", "reenactor", "reenactors", "reenactment", "island", "quarterback", "brand", "logo", "documentary", "actor", "actress", "tattoo", "tattoos",
	};

	// words of other languages no English summary has often, against those every English one does
	private static readonly HashSet<string> Foreign = new(StringComparer.Ordinal)
	{
		"le", "la", "les", "des", "du", "une", "est", "dans", "qui", "et", "und", "der", "das", "ein", "eine", "einen", "ist", "mit", "von", "zu", "el", "los", "las", "una", "que", "por", "con", "il", "che", "di", "della", "och", "att", "het", "een", "van",
	};

	private static readonly HashSet<string> English = new(StringComparer.Ordinal)
	{
		"the", "and", "of", "a", "an", "to", "his", "her", "their", "with", "who", "from", "is", "in", "on", "for", "when", "by",
	};

	// ---- the matcher -----------------------------------------------------------------------------------------------------------

	private enum Sign { Sure, Weak, With }

	private sealed record Phrase(string[] Words, int Entry, Sign Sign);

	// a word of a summary: case-folded, whether it began with a capital, whether a sentence (or a clause) ended before it
	private readonly record struct Word(string Text, bool Capital, bool Sentence, bool Clause);

	// each phrase by its first word; an entry whose keyword the index doesn't keep is left out
	private static readonly Lazy<Dictionary<string, Phrase[]>> s_phrases = new(() => Said
		.SelectMany((x, i) => !Keywords.Matchable.Contains(x.Keyword) ? [] : x.Sure.Select(w => new Phrase(w.Split(' '), i, Sign.Sure))
			.Concat((x.Weak ?? []).Select(w => new Phrase(w.Split(' '), i, Sign.Weak))).Concat((x.With ?? []).Select(w => new Phrase(w.Split(' '), i, Sign.With))))
		.GroupBy(x => x.Words[0], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal));

	/// <summary>The keywords listed (a test checks each is one the index keeps).</summary>
	internal static IEnumerable<string> Listed => Said.Select(x => x.Keyword);

	/// <summary>A phrase that gives <paramref name="keyword"/> on its own, or null when it needs a second sign (tests).</summary>
	internal static string? SureOf(string keyword) => Said.First(x => x.Keyword == keyword).Sure.FirstOrDefault();

	/// <summary>A phrase that gives <paramref name="keyword"/> with a genre or another word, and those (tests).</summary>
	internal static (string Phrase, string? Genre, string? With) WeakOf(string keyword) =>
		Said.First(x => x.Keyword == keyword) is { Weak: [var phrase, ..] } x ? (phrase, x.Genres?.FirstOrDefault(), x.With?.FirstOrDefault()) : ("", null, null);

	/// <summary>The matchable keywords <paramref name="summary"/> says, in the list's order; none for a blank one.</summary>
	/// <param name="genres">The title's genres: the second sign of a word with an everyday meaning.</param>
	public static string[] Of(string? summary, IReadOnlyCollection<string>? genres = null)
	{
		if (string.IsNullOrWhiteSpace(summary))
		{
			return [];
		}

		var words = Split(summary);
		if (words.Count(x => Foreign.Contains(x.Text)) > words.Count(x => English.Contains(x.Text)))
		{
			return [];
		}

		SortedDictionary<int, (bool Sure, HashSet<string> Weak, HashSet<string> With)>? found = null;
		var phrases = s_phrases.Value;
		for (var i = 0; i < words.Count; i++)
		{
			if (!phrases.TryGetValue(words[i].Text, out var starts))
			{
				continue;
			}

			foreach (var phrase in starts)
			{
				if (!At(words, i, phrase.Words) || !Meant(words, i, phrase))
				{
					continue;
				}

				found ??= [];
				if (!found.TryGetValue(phrase.Entry, out var signs))
				{
					signs = (false, [], []);
				}

				// "robot" and "robots" are one sign
				var text = string.Join(' ', phrase.Words).TrimEnd('s');
				_ = phrase.Sign switch { Sign.Weak => signs.Weak.Add(text), Sign.With => signs.With.Add(text), _ => true };
				found[phrase.Entry] = signs with { Sure = signs.Sure || phrase.Sign == Sign.Sure };
			}
		}

		string[] said = found is null ? [] : [.. found.Where(x => x.Value.Sure || (x.Value.Weak.Count > 0 && (x.Value.Weak.Count + x.Value.With.Count > 1 || Fits(Said[x.Key], genres)))).Select(x => Said[x.Key].Keyword)];
		return !said.Contains("world war ii") && InWorldWarTwo(words, genres) ? [.. said, "world war ii"] : said;
	}

	// a war film's own words for the Second World War: the Nazis, and a year of it ("In 1943, …")
	private const int WorldWarTwoFrom = 1939;
	private const int WorldWarTwoTo = 1945;

	private static bool InWorldWarTwo(List<Word> words, IReadOnlyCollection<string>? genres) =>
		genres?.Any(x => x?.Trim().ToLowerInvariant() is "war" or "war & politics") == true && words.Any(x => x.Text is "nazi" or "nazis")
		&& words.Any(x => x.Text.Length == 4 && int.TryParse(x.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var year) && year is >= WorldWarTwoFrom and <= WorldWarTwoTo);

	private static bool Fits(Entry entry, IReadOnlyCollection<string>? genres) =>
		entry.Genres is { } fitting && genres?.Any(x => x is not null && fitting.Contains(x.Trim().ToLowerInvariant())) == true;

	private static bool At(List<Word> words, int at, string[] phrase)
	{
		if (at + phrase.Length > words.Count)
		{
			return false;
		}

		for (var k = 0; k < phrase.Length; k++)
		{
			if (words[at + k].Text != phrase[k] || (k > 0 && words[at + k].Clause))
			{
				return false;
			}
		}

		return true;
	}

	// whether the words around it leave it its meaning
	private static bool Meant(List<Word> words, int at, Phrase phrase)
	{
		// "travels back to 1955", "to the 14th century"; "to Mars" is a trip
		if (phrase.Words is ["travels", "back", "to"] && !words.Skip(at + 3).TakeWhile(x => !x.Sentence).Take(4).Any(x => x.Text is "century" or "centuries" || (x.Text.TrimEnd('s') is { Length: 4 } year && year.All(char.IsAsciiDigit))))
		{
			return false;
		}

		var entry = Said[phrase.Entry];
		if (phrase.Sign == Sign.With)
		{
			return true;
		}

		for (var k = at; k > at - 3 && k > 0 && !words[k].Clause; k--)
		{
			if (Before.Contains(words[k - 1].Text))
			{
				return false;
			}
		}

		// a capital inside a sentence: a name ("the Pittsburgh Pirates", "Dr. Wizard")
		if (!entry.Proper && phrase.Words.Length == 1 && words[at].Capital && !words[at].Sentence && at > 0)
		{
			return false;
		}

		if (at + phrase.Words.Length is var next && next < words.Count && !words[next].Clause)
		{
			return !(entry.Figure && words[next].Text == "of") && (entry.Form || !After.Contains(words[next].Text));
		}

		return true;
	}

	private static List<Word> Split(string text)
	{
		text = text.Normalize();
		var words = new List<Word>(text.Length / 5);
		var start = -1;
		var (sentence, clause) = (true, true);
		for (var i = 0; i <= text.Length; i++)
		{
			var c = i < text.Length ? text[i] : ' ';
			// an apostrophe inside a word is of it ("isn't"); a possessive's is taken off below ("the pirate's")
			if (char.IsLetterOrDigit(c) || (c is '\'' or '’' && start >= 0 && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1])))
			{
				start = start < 0 ? i : start;
				continue;
			}

			if (start >= 0)
			{
				var word = text[start..i].ToLowerInvariant().Replace('’', '\'');
				words.Add(new Word(word.EndsWith("'s", StringComparison.Ordinal) ? word[..^2] : word, char.IsUpper(text[start]), sentence, clause));
				start = -1;
				(sentence, clause) = (false, false);
			}

			var ends = c is '.' or '!' or '?' or ';' or ':' or '\n' or '\r' or '…' or '(' or ')' or '"' or '“' or '”';
			sentence |= ends;
			clause |= ends || c is ',' or '–' or '—';
		}

		return words;
	}

	// ---- what the server sent before -------------------------------------------------------------------------------------------

	/// <summary>
	/// The share of a read's titles that had keywords, and now came with none, from which the server is taken to have stopped sending them:
	/// that many at once is an outage. Under it, those few are corrections, and their keywords go.
	/// </summary>
	public const double OutageShare = 0.2;

	/// <summary>With <see cref="OutageShare"/>: the titles that lost them, or (a small read) more than half of those that had any.</summary>
	public const int OutageLeast = 20;

	/// <summary>
	/// The facts just read, with the server's own keywords the index had (<paramref name="before"/>) for each title that came with none, when
	/// so many of those that had some lost them at once (<see cref="OutageShare"/>): a server that stops sending them, for all or for most
	/// titles, takes nothing away, and a title that lost its own alone loses them here too. A small read of what was added can't always
	/// tell the two apart; the day's whole read settles it.
	/// </summary>
	/// <param name="read">The titles the read brought; null: those whose facts are new.</param>
	public static SiloIndex KeepKnown(SiloIndex now, SiloIndex? before, IReadOnlyCollection<Guid>? read = null)
	{
		if (before is not { Facts.Count: > 0 } || ReferenceEquals(now, before))
		{
			return now;
		}

		var had = 0;
		var lost = new List<(Guid Id, SiloFacts Had)>();
		foreach (var id in read ?? now.Facts.Keys)
		{
			if (!now.Facts.TryGetValue(id, out var facts) || !before.Facts.TryGetValue(id, out var was) || was.KeywordCount == 0 || (read is null && ReferenceEquals(facts, was)))
			{
				continue; // it had none, or isn't of this read
			}

			had++;
			if (facts.KeywordCount == 0)
			{
				lost.Add((id, was));
			}
		}

		if (lost.Count == 0 || lost.Count < OutageShare * had || (lost.Count < OutageLeast && lost.Count * 2 <= had))
		{
			return now;
		}

		var kept = new Dictionary<Guid, SiloFacts>(now.Facts);
		foreach (var (id, was) in lost)
		{
			var facts = kept[id] with { Keywords = was.Keywords, KeywordCount = was.KeywordCount, Guessed = null };
			kept[id] = facts.Same(was) ? was : facts;
		}

		return now with { Facts = kept };
	}
}
