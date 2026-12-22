using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22: the libraries <see cref="TitleSeries"/> is judged by, written before its rules were settled: public films, with the genres,
/// studios and people a Silo list gives some of them. In each, the series that are there (each a "|" list), or none.
/// </summary>
internal static class TitleSeriesCases122
{
	public sealed record Case(string About, string Films, params string[] Series);

	/// <summary>Libraries with no series in them: any group made is wrong. "Title / year / genres / studios / people"; a leading * is a show.</summary>
	public static readonly Case[] Misleading =
	[
		// remakes with one title
		new("a remake of one title", "Halloween / 1978 / Horror / Compass / John Carpenter; Halloween / 2007 / Horror / Dimension / Rob Zombie; Halloween / 2018 / Horror / Blumhouse / David Gordon Green"),
		new("a remake, the same studio", "The Fly / 1958 / Horror,Science Fiction / 20th Century Fox / Vincent Price; The Fly / 1986 / Horror,Science Fiction / 20th Century Fox / Jeff Goldblum"),
		new("three versions of a play", "Hamlet / 1948 / Drama / Two Cities / Laurence Olivier; Hamlet / 1990 / Drama / Icon / Mel Gibson; Hamlet / 1996 / Drama / Castle Rock / Kenneth Branagh"),
		new("a remake by its own director", "Funny Games / 1997 / Thriller,Drama / Wega / Michael Haneke; Funny Games / 2008 / Thriller,Drama / Celluloid / Michael Haneke"),
		new("a remake with a longer title", "Suspiria / 1977 / Horror / Seda / Dario Argento; Suspiria: A Reimagining / 2018 / Horror / K Period / Luca Guadagnino"),
		// one title, two films that have nothing to do with each other
		new("one title, two stories", "Crash / 1996 / Drama / Alliance / David Cronenberg; Crash / 2004 / Drama / Bob Yari / Paul Haggis"),
		new("one word, two genres", "Twilight / 1998 / Crime,Drama / Paramount / Paul Newman; Twilight / 2008 / Fantasy,Romance / Summit / Kristen Stewart"),
		new("one word, a horror and a cartoon", "Frozen / 2010 / Horror,Thriller / A Bigger Boat / Adam Green; Frozen / 2013 / Animation,Family / Walt Disney / Jennifer Lee"),
		// sequels in name only
		new("a sequel in name only, another studio", "Troll / 1986 / Horror,Fantasy / Empire / John Carl Buechler; Troll 2 / 1990 / Horror / Filmirage / Claudio Fragasso"),
		new("a sequel in name only, years apart", "The Lost Boys of Sudan / 2003 / Documentary / Actual / Megan Mylan; Zombi 2 / 1979 / Horror / Variety / Lucio Fulci"),
		new("a number two of nothing here", "Troll 2 / 1990 / Horror / Filmirage / Claudio Fragasso; Zombi 2 / 1979 / Horror / Variety / Lucio Fulci"),
		new("a drama and a horror's second part", "The Gift / 2000 / Thriller / Lakeshore / Sam Raimi; The Gift 2 / 2017 / Romance,Comedy / Ivanhoe / A Stranger"),
		new("a documentary and a thriller's second part", "Open Water / 1999 / Documentary / Reef / A Diver; Open Water 2 / 2006 / Thriller / Orange / Hans Horn"),
		// numbers that aren't sequels
		new("Apollo 13", "Apollo / 2005 / Documentary / Nasa Films / A Pilot; Apollo 13 / 1995 / Drama,History / Imagine / Ron Howard; Apollo 11 / 2019 / Documentary / Neon / Todd Douglas Miller; Apollo 18 / 2011 / Horror / Bekmambetov / Gonzalo Lopez-Gallego"),
		new("two missions", "Apollo 11 / 2019 / Documentary / Neon / Todd Douglas Miller; Apollo 13 / 1995 / Documentary / Neon / Todd Douglas Miller"),
		new("District 9", "District / 2002 / Action,Science Fiction / Tristar / Neill Blomkamp; District 9 / 2009 / Action,Science Fiction / Tristar / Neill Blomkamp"),
		new("a place's number", "Area 51 / 2015 / Horror / Blumhouse / Oren Peli; Studio 54 / 2018 / Documentary / A24 / Matt Tyrnauer; Pier 5 / 1970 / Drama / Rank / A Sailor; Pier / 1968 / Drama / Rank / A Sailor"),
		new("a year in the title", "Blade Runner / 1982 / Science Fiction / Ladd / Ridley Scott; Blade / 1998 / Action,Horror / New Line / Wesley Snipes; Death Race 2000 / 1975 / Action,Science Fiction / New World / Paul Bartel; Airport 1975 / 1974 / Drama / Universal / Jack Smight"),
		new("a count, not a sequel", "The Magnificent Seven / 1960 / Western / Mirisch / Yul Brynner; The Magnificent / 1979 / Action / Fong Ming / A Fighter; Fantastic Four / 2005 / Action / Marvel / Tim Story; Fantastic / 2004 / Action / Marvel / A Hero"),
		new("kings", "Henry IV / 1984 / Drama,History / Rai / Marco Bellocchio; Henry V / 1989 / Drama,History / Renaissance / Kenneth Branagh; Henry / 1980 / Comedy / Small / A Man"),
		new("two kings, one stage", "Richard II / 2012 / Drama,History / Neal Street / Rupert Goold; Richard III / 1995 / Drama,History / United Artists / Ian McKellen"),
		new("two kings and a life", "Richard / 1972 / Comedy / Aurora / A President; Richard II / 1978 / Drama / BBC / Derek Jacobi; Richard III / 1955 / Drama,History / London / Laurence Olivier"),
		new("a letter that is a number", "Malcolm / 1986 / Comedy / Cascade / Nadia Tass; Malcolm X / 1992 / Drama,History / 40 Acres / Spike Lee"),
		new("a pope", "Pope John Paul / 1984 / Drama / Cooperman / Albert Finney; Pope John Paul II / 2005 / Drama / Lux Vide / Jon Voight"),
		new("a clock", "Cleo from 5 to 7 / 1962 / Drama / Rome-Paris / Agnes Varda; 9 / 2009 / Animation / Focus / Shane Acker; Nine / 2009 / Music,Romance / Weinstein / Rob Marshall; 48 Hrs / 1982 / Action,Comedy / Paramount / Walter Hill"),
		new("a floor", "Level / 2014 / Thriller / Harbor / A Clerk; Level 16 / 2019 / Science Fiction,Thriller / Markham / Danishka Esterhazy; Ward 4 / 2016 / Horror / Low / A Nurse; Ward / 2015 / Horror / High / A Doctor"),
		new("a road", "Route / 2010 / Drama / Dust / A Driver; Route 3 / 2019 / Drama / Dust / Another Driver"),
		new("a flight number", "Flight / 2012 / Drama / Paramount / Robert Zemeckis; Flight 7 / 2015 / Drama / Paramount / A Steward"),
		new("a football season", "Season 3 / 2010 / Documentary / League / A Coach; Season 2 / 2009 / Documentary / League / A Coach"),
		// shared first words
		new("the same first word", "Black Swan / 2010 / Drama,Thriller / Searchlight / Darren Aronofsky; Black Panther / 2018 / Action / Marvel / Ryan Coogler; Black Mass / 2015 / Crime / Warner / Scott Cooper"),
		new("the same first two words", "The Last Samurai / 2003 / Drama,Action / Warner / Edward Zwick; The Last Emperor / 1987 / Drama,History / Recorded / Bernardo Bertolucci; The Last Duel / 2021 / Drama,History / Scott Free / Ridley Scott"),
		new("the same three words", "Once Upon a Time in the West / 1968 / Western / Rafran / Sergio Leone; Once Upon a Time in America / 1984 / Crime,Drama / Ladd / Sergio Leone; Once Upon a Time in Hollywood / 2019 / Comedy,Drama / Sony / Quentin Tarantino; Once Upon a Time in Anatolia / 2011 / Drama,Crime / Zeyno / Nuri Bilge Ceylan"),
		new("a country's first word", "American Beauty / 1999 / Drama / DreamWorks / Sam Mendes; American Psycho / 2000 / Crime,Drama / Lionsgate / Mary Harron; American Hustle / 2013 / Crime,Drama / Columbia / David O. Russell"),
		new("the same words before a colon", "Untitled: A Portrait / 2001 / Drama / One / A Painter; Untitled: The End / 2011 / Drama / Two / A Poet; Untitled: Sea / 2016 / Drama / Three / A Swimmer"),
		new("a strand of documentaries", "Untold: The Match / 2021 / Documentary / Netflix / A Coach; Untold: The Fight / 2021 / Documentary / Netflix / A Coach; Untold: The Race / 2022 / Documentary / Netflix / A Coach"),
		new("a comedian's specials", "Dave Chappelle: Equanimity / 2017 / Comedy / Netflix / Dave Chappelle; Dave Chappelle: Sticks & Stones / 2019 / Comedy / Netflix / Dave Chappelle; Dave Chappelle: The Closer / 2021 / Comedy / Netflix / Dave Chappelle"),
		new("a comedian's specials, tagged a drama too", "Bo Burnham: Inside / 2021 / Comedy,Music,Drama / Netflix / Bo Burnham; Bo Burnham: Make Happy / 2016 / Comedy,Music / Netflix / Bo Burnham; Bo Burnham: What / 2013 / Comedy,Music / Netflix / Bo Burnham"),
		new("a singer's concerts", "Taylor Swift: Reputation / 2018 / Music / Netflix / Taylor Swift; Taylor Swift: The Eras Tour / 2023 / Music / AMC / Taylor Swift; Taylor Swift: Journey / 2011 / Music / Hub / Taylor Swift"),
		new("a channel's name", "National Geographic: Tigers / 1998 / Documentary / National Geographic / A Guide; National Geographic: Whales / 1999 / Documentary / National Geographic / A Guide; National Geographic: Bees / 2001 / Family / National Geographic / A Guide"),
		new("a day of the year", "Christmas: A Story / 2010 / Family,Romance / Hallmark / A Baker; Christmas: The Return / 2015 / Family,Romance / Hallmark / A Florist; Christmas: Home / 2018 / Family,Romance / Hallmark / A Vet"),
		new("one studio, one common word", "Gold / 1974 / Drama,Thriller / Hemdale / Roger Moore; Gold: The Last Vein / 1981 / Drama / Rank / A Miner"),
		new("a true person's lives", "Elvis / 1979 / Drama,Music / Dick Clark / John Carpenter; Elvis: The Early Years / 2005 / Drama,Music / Greenblatt / James Steven Sadwith; Elvis / 2022 / Drama,Music / Warner / Baz Luhrmann"),
		new("two Alices", "Alice / 1990 / Comedy,Fantasy / Orion / Woody Allen; Alice: A Journey / 2005 / Drama / Clap / Marco Martins"),
		new("a tale told by two studios", "Robin Hood / 1973 / Animation,Family / Walt Disney / Wolfgang Reitherman; Robin Hood: Prince of Thieves / 1991 / Adventure / Morgan Creek / Kevin Costner; Robin Hood: Men in Tights / 1993 / Comedy / Brooksfilms / Mel Brooks"),
		new("a hero and the thing, two makers", "Hercules and the Captive Women / 1961 / Adventure,Fantasy / Spa / Reg Park; Hercules and the Lost Kingdom / 1994 / Adventure,Fantasy / Renaissance / Kevin Sorbo; Hercules and the Princess / 1960 / Adventure / Other / Steve Reeves"),
		new("beauty and the beasts", "Beauty and the Beast / 1946 / Fantasy,Romance / DisCina / Jean Cocteau; Beauty and the Beast / 1991 / Animation,Family / Walt Disney / Gary Trousdale; Beauty and the Boss / 1932 / Comedy,Romance / Warner / Roy Del Ruth"),
		// a series and a film
		new("a show and a film", "Fargo / 1996 / Crime,Drama / PolyGram / Joel Coen; *Fargo / 2014 / Crime,Drama / FX / Noah Hawley"),
		new("a show with a number, and a film", "Heroes / 2006 / Drama,Action / Regal / A Hero; *Heroes 2 / 2010 / Drama,Action / Regal / A Hero; *Heroes: Reborn / 2015 / Drama,Action / Regal / A Hero"),
		new("a show and its two films' words", "*Star Trek: Picard / 2020 / Science Fiction / Paramount / Patrick Stewart; *Star Trek: Discovery / 2017 / Science Fiction / Paramount / Alex Kurtzman; Star Trek: The Motion Picture / 1979 / Science Fiction / Paramount / Robert Wise"),
		// thin data
		new("nothing known but the titles", "The Raid / 2011 / / / ; The Raid 2 / 2014 / / / "),
		new("no years", "Rocky / 0 / Drama / Chartoff / Sylvester Stallone; Rocky II / 0 / Drama / Chartoff / Sylvester Stallone"),
		new("the second before the first", "Taken / 2008 / Action,Thriller / EuropaCorp / Liam Neeson; Taken 2 / 1999 / Action,Thriller / EuropaCorp / A Stranger"),
		new("two firsts in one year", "Pinocchio / 2022 / Animation,Family / Netflix / Guillermo del Toro; Pinocchio / 2022 / Animation,Family / Walt Disney / Robert Zemeckis; Pinocchio 2 / 2024 / Family / Low / A Carver"),
	];

	/// <summary>Libraries with series in them, some beside films that look like theirs.</summary>
	public static readonly Case[] True =
	[
		new("numbers", "Toy Story / 1995 / Animation,Family / Pixar / John Lasseter; Toy Story 2 / 1999 / Animation,Family / Pixar / John Lasseter; Toy Story 3 / 2010 / Animation,Family / Pixar / Lee Unkrich; Toy Story 4 / 2019 / Animation,Family / Pixar / Josh Cooley",
			"Toy Story|Toy Story 2|Toy Story 3|Toy Story 4"),
		new("Roman numbers", "Rocky / 1976 / Drama / Chartoff / Sylvester Stallone; Rocky II / 1979 / Drama / Chartoff / Sylvester Stallone; Rocky III / 1982 / Drama / Chartoff / Sylvester Stallone; Rocky IV / 1985 / Drama / Chartoff / Sylvester Stallone; Rocky V / 1990 / Drama / Chartoff / Sylvester Stallone",
			"Rocky|Rocky II|Rocky III|Rocky IV|Rocky V"),
		new("parts", "The Godfather / 1972 / Crime,Drama / Paramount / Francis Ford Coppola; The Godfather Part II / 1974 / Crime,Drama / Paramount / Francis Ford Coppola; The Godfather: Part III / 1990 / Crime,Drama / Paramount / Francis Ford Coppola",
			"The Godfather|The Godfather Part II|The Godfather: Part III"),
		new("volumes", "Kill Bill: Vol. 1 / 2003 / Action,Crime / A Band Apart / Quentin Tarantino; Kill Bill: Vol. 2 / 2004 / Action,Crime / A Band Apart / Quentin Tarantino", "Kill Bill: Vol. 1|Kill Bill: Vol. 2"),
		new("a chapter, and an older film", "It / 1990 / Horror / Lorimar / Tim Curry; It / 2017 / Horror / New Line / Andy Muschietti; It Chapter Two / 2019 / Horror / New Line / Andy Muschietti", "It 2017|It Chapter Two"),
		new("a part, and an older film", "Dune / 1984 / Science Fiction / De Laurentiis / David Lynch; Dune / 2021 / Science Fiction / Legendary / Denis Villeneuve; Dune: Part Two / 2024 / Science Fiction / Legendary / Denis Villeneuve", "Dune 2021|Dune: Part Two"),
		new("the later of two Frozens", "Frozen / 2010 / Horror,Thriller / A Bigger Boat / Adam Green; Frozen / 2013 / Animation,Family / Walt Disney / Jennifer Lee; Frozen II / 2019 / Animation,Family / Walt Disney / Jennifer Lee", "Frozen 2013|Frozen II"),
		new("two series of one name", "Halloween / 1978 / Horror / Compass / John Carpenter; Halloween II / 1981 / Horror / De Laurentiis / John Carpenter; Halloween / 2007 / Horror / Dimension / Rob Zombie; Halloween II / 2009 / Horror / Dimension / Rob Zombie",
			"Halloween 1978|Halloween II 1981", "Halloween 2007|Halloween II 2009"),
		new("numbers and names", "Home Alone / 1990 / Comedy,Family / Hughes / Chris Columbus; Home Alone 2: Lost in New York / 1992 / Comedy,Family / Hughes / Chris Columbus; Home Alone 3 / 1997 / Comedy,Family / Hughes / Raja Gosnell", "Home Alone|Home Alone 2: Lost in New York|Home Alone 3"),
		new("numbers, then names", "Mission: Impossible / 1996 / Action / Cruise-Wagner / Tom Cruise; Mission: Impossible II / 2000 / Action / Cruise-Wagner / Tom Cruise; Mission: Impossible III / 2006 / Action / Cruise-Wagner / Tom Cruise; Mission: Impossible - Ghost Protocol / 2011 / Action / Bad Robot / Tom Cruise; Mission: Impossible - Fallout / 2018 / Action / Bad Robot / Tom Cruise",
			"Mission: Impossible|Mission: Impossible II|Mission: Impossible III|Mission: Impossible - Ghost Protocol|Mission: Impossible - Fallout"),
		new("names alone", "The Lord of the Rings: The Fellowship of the Ring / 2001 / Adventure,Fantasy / WingNut / Peter Jackson; The Lord of the Rings: The Two Towers / 2002 / Adventure,Fantasy / WingNut / Peter Jackson; The Lord of the Rings: The Return of the King / 2003 / Adventure,Fantasy / WingNut / Peter Jackson; The Lord of the Rings / 1978 / Animation,Fantasy / Bakshi / Ralph Bakshi",
			"The Lord of the Rings: The Fellowship of the Ring|The Lord of the Rings: The Two Towers|The Lord of the Rings: The Return of the King"),
		new("and the", "Harry Potter and the Goblet of Fire / 2005 / Adventure,Fantasy / Heyday / Mike Newell; Harry Potter and the Half-Blood Prince / 2009 / Adventure,Fantasy / Heyday / David Yates; Harry Potter and the Prisoner of Azkaban / 2004 / Adventure,Fantasy / Heyday / Alfonso Cuaron",
			"Harry Potter and the Goblet of Fire|Harry Potter and the Half-Blood Prince|Harry Potter and the Prisoner of Azkaban"),
		new("a caribbean", "Pirates of the Caribbean: The Curse of the Black Pearl / 2003 / Adventure,Fantasy / Bruckheimer / Johnny Depp; Pirates of the Caribbean: Dead Man's Chest / 2006 / Adventure,Fantasy / Bruckheimer / Johnny Depp; Pirates of the Caribbean: At World's End / 2007 / Adventure,Fantasy / Bruckheimer / Johnny Depp",
			"Pirates of the Caribbean: The Curse of the Black Pearl|Pirates of the Caribbean: Dead Man's Chest|Pirates of the Caribbean: At World's End"),
		new("a film and its second, by name", "John Wick / 2014 / Action,Thriller / Thunder Road / Chad Stahelski; John Wick: Chapter 2 / 2017 / Action,Thriller / Thunder Road / Chad Stahelski; John Wick: Chapter 3 - Parabellum / 2019 / Action,Thriller / Thunder Road / Chad Stahelski",
			"John Wick|John Wick: Chapter 2|John Wick: Chapter 3 - Parabellum"),
		new("a gap of one", "Saw / 2004 / Horror / Twisted / James Wan; Saw III / 2006 / Horror / Twisted / Darren Lynn Bousman; Saw IV / 2007 / Horror / Twisted / Darren Lynn Bousman", "Saw|Saw III|Saw IV"),
		new("genres alone, soon after", "Paddington / 2014 / Comedy,Family / / ; Paddington 2 / 2017 / Comedy,Family / / ", "Paddington|Paddington 2"),
		new("a long wait, one star", "Top Gun / 1986 / Action,Drama / Bruckheimer / Tom Cruise; Top Gun: Maverick / 2022 / Action,Drama / Bruckheimer / Tom Cruise", "Top Gun|Top Gun: Maverick"),
		new("a space crew", "Star Trek: The Motion Picture / 1979 / Science Fiction / Century / William Shatner; Star Trek II: The Wrath of Khan / 1982 / Science Fiction / Century / William Shatner; Star Trek III: The Search for Spock / 1984 / Science Fiction / Century / William Shatner; Star Trek IV: The Voyage Home / 1986 / Science Fiction / Century / William Shatner; Star Trek / 2009 / Science Fiction / Bad Robot / J.J. Abrams",
			"Star Trek: The Motion Picture|Star Trek II: The Wrath of Khan|Star Trek III: The Search for Spock|Star Trek IV: The Voyage Home"),
		new("a film and one named after it", "The Hunger Games / 2012 / Adventure,Science Fiction / Color Force / Jennifer Lawrence; The Hunger Games: Catching Fire / 2013 / Adventure,Science Fiction / Color Force / Jennifer Lawrence", "The Hunger Games|The Hunger Games: Catching Fire"),
		new("an archaeologist", "Indiana Jones and the Temple of Doom / 1984 / Adventure,Action / Lucasfilm / Harrison Ford; Indiana Jones and the Last Crusade / 1989 / Adventure,Action / Lucasfilm / Harrison Ford; Indiana Jones and the Kingdom of the Crystal Skull / 2008 / Adventure,Action / Lucasfilm / Harrison Ford",
			"Indiana Jones and the Temple of Doom|Indiana Jones and the Last Crusade|Indiana Jones and the Kingdom of the Crystal Skull"),
	];

	/// <summary>A second set, written after the rules were settled on the first and before they were run on it.</summary>
	public static readonly Case[] Fresh =
	[
		new("a hero's two makers, one studio", "Batman / 1989 / Action,Fantasy / Warner Bros. / Tim Burton; Batman: Mask of the Phantasm / 1993 / Animation,Action / Warner Bros. / Eric Radomski"),
		new("a hero's cartoons, each its own story", "Batman: Year One / 2011 / Animation,Action / DC / Sam Liu; Batman: Gotham by Gaslight / 2018 / Animation,Action / DC / Sam Liu; Batman: The Killing Joke / 2016 / Animation,Action / DC / Sam Liu"),
		new("two monsters, one studio, 21 years", "Godzilla / 1998 / Action,Science Fiction / TriStar / Roland Emmerich; Godzilla: King of the Monsters / 2019 / Action,Science Fiction / Legendary / Michael Dougherty"),
		new("a shark's count", "Jaws / 1975 / Horror,Thriller / Universal / Steven Spielberg; Cruel Jaws / 1995 / Horror / Bruno / Bruno Mattei; Jaws of the Dragon / 1976 / Action / Pacific / A Fighter"),
		new("a space station's number", "Babylon / 2022 / Drama,Comedy / Paramount / Damien Chazelle; Babylon 5: In the Beginning / 1998 / Science Fiction / Warner Bros. / Michael Vejar; Babylon A.D. / 2008 / Science Fiction,Action / 20th Century Fox / Mathieu Kassovitz"),
		new("an age", "Eighth Grade / 2018 / Comedy,Drama / A24 / Bo Burnham; Class of 1984 / 1982 / Action,Drama / Guerilla / Mark L. Lester; Under 18 / 1931 / Drama / Warner Bros. / Archie Mayo"),
		new("a room's number", "Room / 2015 / Drama,Thriller / Element / Lenny Abrahamson; Room 6 / 2006 / Horror / Nu Image / Michael Hurst; Room 2 / 2018 / Horror / Low / A Guest"),
		new("a war's number", "World War III / 2022 / Drama / Namava / Houman Seyyedi; World War II: The Last Day / 2005 / War,History / Bbc / A Soldier; World War Z / 2013 / Action,Horror / Paramount / Marc Forster"),
		new("a queen and a king", "Elizabeth / 1998 / Drama,History / Working Title / Cate Blanchett; Elizabeth II: A Reign / 2012 / Drama,History / Itn / A Narrator; Edward II / 1991 / Drama,History / Working Title / Derek Jarman"),
		new("a team's number", "Seal Team / 2021 / Animation,Family / Triggerfish / Greig Cameron; Seal Team Six / 2012 / Action,War / Voltage / John Stockwell; Seal Team 8: Behind Enemy Lines / 2014 / Action,War / 20th Century Fox / Roel Reine"),
		new("a wedding, two studios", "The Wedding Planner / 2001 / Comedy,Romance / Columbia / Adam Shankman; The Wedding / 1998 / Drama,Romance / Harpo / Charles Burnett; The Wedding: A Family Story / 2004 / Drama,Romance / Polsat / Wojciech Smarzowski"),
		new("love and the rest", "Love and the Frenchwoman / 1960 / Comedy,Romance / Pathe / Rene Clair; Love and the City / 1953 / Drama,Romance / Faro / Federico Fellini; Love / 2015 / Drama,Romance / Wild Bunch / Gaspar Noe"),
		new("one director's subjects", "The Trial: A Record / 1990 / Drama / Kinopravda / Sergei Loznitsa; The Trial / 1962 / Drama,Thriller / Astor / Orson Welles; The Trial / 1993 / Drama / Bbc / David Jones"),
		new("a studio's retellings", "Cinderella / 1950 / Animation,Family / Walt Disney / Clyde Geronimi; Cinderella / 2015 / Family,Fantasy / Walt Disney / Kenneth Branagh; Cinderella and the Secret Prince / 2018 / Animation,Family / Gold Valley / Lynne Southerland"),
		new("a studio's two jungles", "The Jungle Book / 1967 / Animation,Family / Walt Disney / Wolfgang Reitherman; The Jungle Book / 2016 / Adventure,Family / Walt Disney / Jon Favreau; The Jungle Book: Mowgli's Story / 1998 / Adventure,Family / Walt Disney / Nick Marck"),
		new("a wrestler's events", "WrestleMania: The Movie / 2011 / Action / WWE / A Wrestler; WrestleMania 2 / 1986 / Action / WWE / A Wrestler; WrestleMania IV / 1988 / Action / WWE / A Wrestler"),
		new("a case of the week", "Murder Mystery: A True Story / 2010 / Crime,Drama / Lifetime / A Detective; Murder Mystery: Second Wife / 2012 / Crime,Drama / Lifetime / Another; Murder Mystery: Lake House / 2014 / Crime,Drama / Lifetime / A Third"),
		new("a sequel to another film of that name", "The Mummy / 1932 / Horror / Universal / Karl Freund; The Mummy / 1999 / Adventure,Action / Universal / Stephen Sommers; The Mummy Returns / 2001 / Adventure,Action / Universal / Stephen Sommers; The Mummy / 2017 / Action,Fantasy / Universal / Alex Kurtzman; The Mummy: Tomb of the Dragon Emperor / 2008 / Adventure,Action / Universal / Rob Cohen", "The Mummy 1999|The Mummy: Tomb of the Dragon Emperor"),
		new("a cook's street", "10 Cloverfield Lane / 2016 / Thriller,Science Fiction / Paramount / Dan Trachtenberg; Cloverfield / 2008 / Science Fiction,Thriller / Paramount / Matt Reeves; Lane / 2004 / Drama / Paramount / A Walker; Lane 2 / 2010 / Comedy / Paramount / A Bowler"),
		// series
		new("three men in a hangover", "The Hangover / 2009 / Comedy / Legendary / Todd Phillips; The Hangover Part II / 2011 / Comedy / Legendary / Todd Phillips; The Hangover Part III / 2013 / Comedy / Legendary / Todd Phillips", "The Hangover|The Hangover Part II|The Hangover Part III"),
		new("a detective's pair", "Sherlock Holmes / 2009 / Action,Mystery / Silver / Guy Ritchie; Sherlock Holmes: A Game of Shadows / 2011 / Action,Mystery / Silver / Guy Ritchie; Sherlock Holmes / 1922 / Mystery / Goldwyn / Albert Parker", "Sherlock Holmes 2009|Sherlock Holmes: A Game of Shadows"),
		new("a wardrobe", "The Chronicles of Narnia: The Lion, the Witch and the Wardrobe / 2005 / Adventure,Fantasy / Walden / Andrew Adamson; The Chronicles of Narnia: Prince Caspian / 2008 / Adventure,Fantasy / Walden / Andrew Adamson; The Chronicles of Narnia: The Voyage of the Dawn Treader / 2010 / Adventure,Fantasy / Walden / Michael Apted",
			"The Chronicles of Narnia: The Lion, the Witch and the Wardrobe|The Chronicles of Narnia: Prince Caspian|The Chronicles of Narnia: The Voyage of the Dawn Treader"),
		new("a cop and a cop", "Lethal Weapon / 1987 / Action,Crime / Silver / Richard Donner; Lethal Weapon 2 / 1989 / Action,Crime / Silver / Richard Donner; Lethal Weapon 3 / 1992 / Action,Crime / Silver / Richard Donner; Lethal Weapon 4 / 1998 / Action,Crime / Silver / Richard Donner", "Lethal Weapon|Lethal Weapon 2|Lethal Weapon 3|Lethal Weapon 4"),
		new("a far galaxy", "Guardians of the Galaxy / 2014 / Action,Science Fiction / Marvel / James Gunn; Guardians of the Galaxy Vol. 2 / 2017 / Action,Science Fiction / Marvel / James Gunn; Guardians of the Galaxy Vol. 3 / 2023 / Action,Science Fiction / Marvel / James Gunn", "Guardians of the Galaxy|Guardians of the Galaxy Vol. 2|Guardians of the Galaxy Vol. 3"),
		new("a replicant, decades later", "Blade Runner / 1982 / Science Fiction,Drama / Ladd / Harrison Ford; Blade Runner 2049 / 2017 / Science Fiction,Drama / Alcon / Harrison Ford", "Blade Runner|Blade Runner 2049"),
		new("a blind man's house", "Don't Breathe / 2016 / Horror,Thriller / Ghost House / Stephen Lang; Don't Breathe 2 / 2021 / Horror,Thriller / Ghost House / Stephen Lang", "Don't Breathe|Don't Breathe 2"),
	];

	/// <summary>A third set, written after the second's wrong groups were put right and before the rules were run on it.</summary>
	public static readonly Case[] Fresher =
	[
		new("a circus's shows", "Cirque du Soleil: Varekai / 2003 / Family,Fantasy / Cirque du Soleil / Dave St-Pierre; Cirque du Soleil: Alegria / 2001 / Family,Fantasy / Cirque du Soleil / Nick Morris; Cirque du Soleil: Corteo / 2006 / Family,Fantasy / Cirque du Soleil / Jonathan Tetelman"),
		new("a producer's name", "Stephen King: The Shed / 1997 / Horror / Trimark / Mark Pavia; Stephen King: The Well / 2002 / Horror / Trimark / Craig Baxley; Stephen King: Night / 2006 / Horror / Trimark / Mick Garris"),
		new("a hero's film and its cartoon", "Wonder Woman / 2017 / Action,Adventure / Warner Bros. / Patty Jenkins; Wonder Woman: Bloodlines / 2019 / Animation,Action / Warner Bros. / Justin Copeland"),
		new("a studio's two of one word", "Alien / 1979 / Horror,Science Fiction / 20th Century Fox / Ridley Scott; Alien: Origin / 2012 / Horror,Science Fiction / The Asylum / Mark Atkins; Alien 2: On Earth / 1980 / Horror,Science Fiction / GPS / Ciro Ippolito"),
		new("a copy's sequel", "Titanic / 1997 / Drama,Romance / Paramount / James Cameron; Titanic II / 2010 / Drama,Action / The Asylum / Shane Van Dyke; Titanic 666 / 2022 / Horror / The Asylum / Nick Lyon"),
		new("a tale's many tellings", "Dracula / 1931 / Horror / Universal / Tod Browning; Dracula / 1979 / Horror,Romance / Universal / John Badham; Dracula: Dead and Loving It / 1995 / Comedy,Horror / Castle Rock / Mel Brooks; Dracula 2000 / 2000 / Horror / Dimension / Patrick Lussier; Dracula and the Bride / 1960 / Horror / Hammer / Terence Fisher"),
		new("a tale's second part, elsewhere", "Pride / 2007 / Drama / Lionsgate / Sunu Gonera; Pride and the Passion / 1957 / Adventure,War / Kramer / Stanley Kramer; Pride / 2014 / Comedy,Drama / Pathe / Matthew Warchus"),
		new("a city's stories by one man", "New York: A Love Story / 1999 / Romance,Drama / Miramax / A Poet; New York / 2009 / Drama,Thriller / Yash Raj / Kabir Khan; New York: The Subway / 2004 / Drama / Hbo / Another"),
		new("a fort's number", "Fort / 2003 / War / Gaumont / A Scout; Fort 2 / 2012 / Documentary / Gaumont / A Guide"),
		new("a formula", "Formula 1 / 2005 / Drama / Lira / A Racer; Formula 2 / 2011 / Comedy / Other / A Chemist"),
		new("a channel number", "Channel 2 / 1999 / Horror / Low / A Host; Channel 3 / 2004 / Horror / Low / A Host; Channel 5 / 2008 / Comedy / High / A Clown"),
		new("a season's tales", "A Christmas Wish: Home / 2011 / Family,Romance / Hallmark / A Baker; A Christmas Wish: Snow / 2013 / Family,Romance / Hallmark / A Florist; A Christmas Wish: Bells / 2016 / Family,Romance / Hallmark / A Vet"),
		new("a war's battles", "Operation: Overlord / 1994 / War,Action / Republic / A Major; Operation: Mincemeat / 2022 / War,Drama / See-Saw / John Madden; Operation: Daybreak / 1975 / War,Drama / Warner Bros. / Lewis Gilbert"),
		new("a number that is a name", "Seven / 1995 / Crime,Thriller / New Line / David Fincher; 8 / 2010 / Drama / Lde / Jane Campion; 8 2 / 2015 / Drama / Other / A Poet; 28 / 2014 / Drama / Bay / Prasanna Jayakody"),
		// series
		new("the end in two parts", "Harry Potter and the Order of the Phoenix / 2007 / Adventure,Fantasy / Heyday / David Yates; Harry Potter and the Half-Blood Prince / 2009 / Adventure,Fantasy / Heyday / David Yates; Harry Potter and the Deathly Hallows: Part 1 / 2010 / Adventure,Fantasy / Heyday / David Yates; Harry Potter and the Deathly Hallows: Part 2 / 2011 / Adventure,Fantasy / Heyday / David Yates",
			"Harry Potter and the Order of the Phoenix|Harry Potter and the Half-Blood Prince|Harry Potter and the Deathly Hallows: Part 1|Harry Potter and the Deathly Hallows: Part 2"),
		new("a saga's end in two parts", "The Hunger Games / 2012 / Adventure,Science Fiction / Color Force / Jennifer Lawrence; The Hunger Games: Catching Fire / 2013 / Adventure,Science Fiction / Color Force / Jennifer Lawrence; The Hunger Games: Mockingjay - Part 1 / 2014 / Adventure,Science Fiction / Color Force / Jennifer Lawrence; The Hunger Games: Mockingjay - Part 2 / 2015 / Adventure,Science Fiction / Color Force / Jennifer Lawrence",
			"The Hunger Games|The Hunger Games: Catching Fire|The Hunger Games: Mockingjay - Part 1|The Hunger Games: Mockingjay - Part 2"),
		new("episodes", "Star Wars: Episode I - The Phantom Menace / 1999 / Adventure,Science Fiction / Lucasfilm / George Lucas; Star Wars: Episode II - Attack of the Clones / 2002 / Adventure,Science Fiction / Lucasfilm / George Lucas; Star Wars: Episode III - Revenge of the Sith / 2005 / Adventure,Science Fiction / Lucasfilm / George Lucas; Star Wars: The Force Awakens / 2015 / Adventure,Science Fiction / Lucasfilm / J.J. Abrams",
			"Star Wars: Episode I - The Phantom Menace|Star Wars: Episode II - Attack of the Clones|Star Wars: Episode III - Revenge of the Sith|Star Wars: The Force Awakens"),
		new("three colors", "Three Colors: Blue / 1993 / Drama / MK2 / Krzysztof Kieslowski; Three Colors: White / 1994 / Drama / MK2 / Krzysztof Kieslowski; Three Colors: Red / 1994 / Drama / MK2 / Krzysztof Kieslowski", "Three Colors: Blue|Three Colors: White|Three Colors: Red"),
		new("a bear and his third", "Kung Fu Panda / 2008 / Animation,Family / DreamWorks / Mark Osborne; Kung Fu Panda 2 / 2011 / Animation,Family / DreamWorks / Jennifer Yuh Nelson; Kung Fu Panda 3 / 2016 / Animation,Family / DreamWorks / Jennifer Yuh Nelson", "Kung Fu Panda|Kung Fu Panda 2|Kung Fu Panda 3"),
		new("a car's two", "Cars / 2006 / Animation,Family / Pixar / John Lasseter; Cars 2 / 2011 / Animation,Family / Pixar / John Lasseter; Cars 3 / 2017 / Animation,Family / Pixar / Brian Fee", "Cars|Cars 2|Cars 3"),
	];

	/// <summary>The independent review's: its ten traps, and the series its own list missed.</summary>
	public static readonly Case[] Reviewed =
	[
		new("The Thing", "The Thing / 1982 / Horror,Science Fiction / Universal / Kurt Russell; The Thing / 2011 / Horror,Science Fiction / Universal / Joel Edgerton"),
		new("Ocean's Eleven", "Ocean's Eleven / 1960 / Crime,Comedy / Warner Bros. / Frank Sinatra; Ocean's Eleven / 2001 / Crime,Thriller / Warner Bros. / George Clooney,Steven Soderbergh; Ocean's Twelve / 2004 / Crime,Thriller / Warner Bros. / George Clooney,Steven Soderbergh; Ocean's Thirteen / 2007 / Crime,Thriller / Warner Bros. / George Clooney,Steven Soderbergh"),
		new("The Italian Job", "The Italian Job / 1969 / Crime,Action / Paramount / Michael Caine; The Italian Job / 2003 / Crime,Action / Paramount / Mark Wahlberg"),
		new("rooms", "Room / 2015 / Drama,Thriller / Element / Brie Larson; The Room / 2003 / Drama,Romance / Wiseau / Tommy Wiseau; Panic Room / 2002 / Thriller,Crime / Columbia / Jodie Foster; Room 237 / 2012 / Documentary / Highland Park / Rodney Ascher"),
		new("28 days", "28 Days / 2000 / Drama,Comedy / Columbia / Sandra Bullock; 28 Days Later / 2002 / Horror,Thriller / DNA / Cillian Murphy; 28 Weeks Later / 2007 / Horror,Thriller / Fox Atomic / Robert Carlyle"),
		new("a Friday", "Friday the 13th / 1980 / Horror / Paramount / Betsy Palmer; Friday the 13th Part 2 / 1981 / Horror / Paramount / Betsy Palmer; Friday the 13th / 2009 / Horror / Platinum Dunes / Jared Padalecki", "Friday the 13th 1980|Friday the 13th Part 2"),
		new("houses", "House / 1977 / Horror,Comedy / Toho / Nobuhiko Obayashi; House / 1985 / Horror,Comedy / New World / William Katt; House II: The Second Story / 1987 / Horror,Comedy / New World / Arye Gross", "House 1985|House II: The Second Story"),
		new("piranhas", "Piranha / 1978 / Horror / New World / Joe Dante; Piranha II: The Spawning / 1981 / Horror / Brouwersgracht / James Cameron; Piranha 3D / 2010 / Horror,Comedy / Dimension / Alexandre Aja"),
		new("princes and paupers", "The Prince and the Pauper / 1937 / Adventure,Drama / Warner Bros. / Errol Flynn; The Prince and the Pauper / 1977 / Adventure / International / Oliver Reed; The Prince and the Pauper / 1990 / Animation,Family / Walt Disney / George Scribner; The Prince and the Pauper / 2000 / Adventure,Family / Hallmark / Aidan Quinn"),
		new("plays in a cinema", "National Theatre Live: Frankenstein / 2011 / Drama / National Theatre / Benedict Cumberbatch,Danny Boyle; National Theatre Live: Hamlet / 2015 / Drama / National Theatre / Benedict Cumberbatch,Lyndsey Turner; National Theatre Live: King Lear / 2014 / Drama / National Theatre / Simon Russell Beale; National Theatre Live: Fleabag / 2019 / Comedy,Drama / National Theatre / Phoebe Waller-Bridge"),
		new("two plays in a cinema, one actor's", "National Theatre Live: Frankenstein / 2011 / Drama / National Theatre / Benedict Cumberbatch; National Theatre Live: Hamlet / 2015 / Drama / National Theatre / Benedict Cumberbatch"),
		new("plays in a cinema, one actor's", "National Theatre Live: Frankenstein / 2011 / Drama / National Theatre / Benedict Cumberbatch; National Theatre Live: Hamlet / 2015 / Drama / National Theatre / Benedict Cumberbatch; National Theatre Live: King Lear / 2014 / Drama / National Theatre / Simon Russell Beale"),
		// the owner of a name, and words anyone may begin with
		new("a director's name", "Tyler Perry's Madea Goes to Jail / 2009 / Comedy,Drama / Lionsgate / Tyler Perry; Tyler Perry's Daddy's Little Girls / 2007 / Comedy,Drama / Lionsgate / Tyler Perry; Tyler Perry's Good Deeds / 2012 / Comedy,Drama / Lionsgate / Tyler Perry"),
		new("a director's favorite opening", "Once Upon a Time in the West / 1968 / Western / Rafran / Sergio Leone; Once Upon a Time in America / 1984 / Western,Crime / Rafran / Sergio Leone"),
		new("an actor's two dirty films", "Dirty Harry / 1971 / Action,Crime / Warner Bros. / Clint Eastwood; Dirty Dancing / 1987 / Romance,Drama / Vestron / Patrick Swayze; Little Big Man / 1970 / Western / Cinema Center / Dustin Hoffman; Little Big League / 1994 / Comedy,Family / Castle Rock / Luke Edwards"),
		new("one lead, two great films", "Great White Hope / 1970 / Drama / Fox / James Earl Jones; Great White Hype / 1996 / Comedy,Drama / Fox / James Earl Jones; Great White Shark / 2000 / Drama / Other / A Diver"),
		new("an author's name", "Stephen King's Thinner / 1996 / Horror / Paramount / Stephen King; Stephen King's Silver Bullet / 1985 / Horror / De Laurentiis / Stephen King; Stephen King's Cat's Eye / 1985 / Horror / De Laurentiis / Stephen King"),
		new("a magazine's name", "National Lampoon's Animal House / 1978 / Comedy,Romance / Universal / John Belushi; National Lampoon's Vacation / 1983 / Comedy,Adventure / Warner Bros. / Chevy Chase; National Lampoon's Van Wilder / 2002 / Comedy,Romance / Artisan / Ryan Reynolds"),
		// series
		new("two dudes", "Bill & Ted's Excellent Adventure / 1989 / Comedy,Science Fiction / Nelson / Keanu Reeves,Alex Winter; Bill & Ted's Bogus Journey / 1991 / Comedy,Science Fiction / Orion / Keanu Reeves,Alex Winter; Bill & Ted Face the Music / 2020 / Comedy,Science Fiction / Hammerstone / Keanu Reeves,Alex Winter",
			"Bill & Ted's Excellent Adventure|Bill & Ted's Bogus Journey|Bill & Ted Face the Music"),
		new("a cabin", "The Evil Dead / 1981 / Horror / Renaissance / Bruce Campbell,Sam Raimi; Evil Dead II / 1987 / Horror,Comedy / De Laurentiis / Bruce Campbell,Sam Raimi; Evil Dead / 2013 / Horror / Ghost House / Jane Levy; Evil Dead Rise / 2023 / Horror / New Line / Lily Sullivan", "The Evil Dead|Evil Dead II|Evil Dead|Evil Dead Rise"),
		new("a diary", "Bridget Jones's Diary / 2001 / Comedy,Romance / Working Title / Renee Zellweger; Bridget Jones: The Edge of Reason / 2004 / Comedy,Romance / Working Title / Renee Zellweger; Bridget Jones's Baby / 2016 / Comedy,Romance / Working Title / Renee Zellweger",
			"Bridget Jones's Diary|Bridget Jones: The Edge of Reason|Bridget Jones's Baby"),
		new("a cube", "Cube / 1997 / Horror,Science Fiction / Cube Libre / Vincenzo Natali; Cube Zero / 2004 / Horror,Science Fiction / Lionsgate / Ernie Barbarash", "Cube|Cube Zero"),
		new("a trilogy of hours", "Before Sunrise / 1995 / Romance,Drama / Castle Rock / Ethan Hawke,Richard Linklater; Before Sunset / 2004 / Romance,Drama / Castle Rock / Ethan Hawke,Richard Linklater; Before Midnight / 2013 / Romance,Drama / Castle Rock / Ethan Hawke,Richard Linklater", "Before Sunrise|Before Sunset|Before Midnight"),
		new("a board game", "Jumanji / 1995 / Adventure,Family / TriStar / Robin Williams; Jumanji: Welcome to the Jungle / 2017 / Adventure,Comedy / Columbia / Dwayne Johnson; Jumanji: The Next Level / 2019 / Adventure,Comedy / Columbia / Dwayne Johnson", "Jumanji|Jumanji: Welcome to the Jungle|Jumanji: The Next Level"),
	];

	/// <summary>A case's titles, with ids of their own.</summary>
	public static List<IndexEntry> Library(Case x) => [.. x.Films.Split(';').Select(line =>
	{
		var part = line.Split(" / ").Select(p => p.Trim().TrimEnd('/').Trim()).Concat(["", "", "", ""]).ToArray();
		static string[] List(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return new IndexEntry
		{
			Id = Guid.NewGuid(),
			Name = part[0].TrimStart('*'),
			Kind = part[0][0] == '*' ? IndexKind.Series : IndexKind.Movie,
			Year = int.Parse(part[1]) is > 0 and var year ? year : null,
			Genres = List(part[2]),
			Studios = List(part[3]),
			People = [.. List(part[4]).Select(p => new IndexPerson(p, null, "Director"))],
		};
	})];

	/// <summary>Whether a film is the one a case's series names ("Halloween 1978" where the title alone is two films').</summary>
	public static bool Is(IndexEntry film, string named) => film.Name == named || $"{film.Name} {film.Year}" == named;
}
