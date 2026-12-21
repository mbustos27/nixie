using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Anchors;
using FluentFin.Core.SmartCollections.Builders;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B2): Silo's recommendations as candidates Nixie re-ranks. Its "because you watched" and "similar" cards join More
/// like, ranked by Nixie's likeness and quality, the reason saying what is shared; its "For you" rows become taste clusters named by the
/// played titles nearest them ("For fans of X and Y"), with the played titles inside, ordered Best for you, made only with two played titles
/// inside; the lineup's "For fans of" row holds the week and puts first the clusters that hold what no category of the row holds. A title
/// marked Not interested is in none of them. Without Silo's recommendations, every row is as before.
/// </summary>
[Collection(TimedAloneCollection.Name)] // the placement is timed at real shape, twice
public sealed class SiloRecsBuildTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 1, 20, 0, 0, TimeSpan.FromHours(-8));
	private static int s_next;

	private static IndexEntry Show(string name, string genre, string star, string? studio = null, double rating = 7.0, int year = 2015) => new()
	{
		Id = Guid.Parse($"{Interlocked.Increment(ref s_next):D8}-0000-0000-0000-000000000b21"),
		Name = name,
		Kind = IndexKind.Series,
		Year = year,
		Genres = [genre],
		Studios = [studio ?? $"{name} Studio"],
		Rating = rating,
		Unplayed = 20,
		PrimaryTag = "p",
		People = [new IndexPerson(star, null, "Actor"), new IndexPerson($"{name} Lead", null, "Actor")],
	};

	// shows no likeness picks out: their own studio and lead, comedies and dramas
	private static List<IndexEntry> Filler(int count) =>
		[.. Enumerable.Range(0, count).Select(i => Show($"Filler {i}", i % 2 == 0 ? "Comedy" : "Drama", $"Filler Star {i}", rating: 6.5, year: 1990 + (i % 30)))];

	private sealed class Library
	{
		public List<IndexEntry> Sitcoms { get; } = [.. Enumerable.Range(0, 12).Select(i => Show($"Sitcom {i}", "Comedy", "Sit Star", "Peacock Lane"))];
		public List<IndexEntry> Crime { get; } = [.. Enumerable.Range(0, 12).Select(i => Show($"Crime {i}", "Crime", "Crime Star", "Dark Harbor"))];
		public List<IndexEntry> Anime { get; } = [.. Enumerable.Range(0, 12).Select(i => Show($"Anime {i}", "Animation", "Voice Star", "Studio Ghost"))];
		public IndexEntry S1 { get; } = Show("Office Days", "Comedy", "Sit Star", "Peacock Lane");
		public IndexEntry S2 { get; } = Show("Parks Days", "Comedy", "Sit Star", "Peacock Lane");
		public IndexEntry S3 { get; } = Show("Nine Nine", "Comedy", "Sit Star", "Peacock Lane");
		public IndexEntry C1 { get; } = Show("Wire Taps", "Crime", "Crime Star", "Dark Harbor");
		public IndexEntry C2 { get; } = Show("Corner Boys", "Crime", "Crime Star", "Dark Harbor");
		public IndexEntry A1 { get; } = Show("Bebop Space", "Animation", "Voice Star", "Studio Ghost");
		public List<IndexEntry> Fill { get; } = Filler(300);

		public Dictionary<Guid, SeriesPlays> Plays => new()
		{
			[S1.Id] = new(20, Now.AddDays(-5)),
			[S2.Id] = new(8, Now.AddDays(-1)),
			[S3.Id] = new(3, Now.AddDays(-2)),
			[C1.Id] = new(10, Now.AddDays(-3)),
			[C2.Id] = new(4, Now.AddDays(-20)),
			[A1.Id] = new(6, Now.AddDays(-4)),
		};

		public List<IndexEntry> All => [.. Sitcoms, .. Crime, .. Anime, S1, S2, S3, C1, C2, A1, .. Fill];

		public SiloRecs Recs(Dictionary<Guid, SiloLikes>? likes = null, IReadOnlyList<Guid>? notInterested = null) => new()
		{
			ReadAt = Now,
			TriedAt = Now,
			Rows =
			[
				new SiloTasteRow { Key = "0", Label = "Because you enjoy Comedy", Titles = [.. Sitcoms.Select(x => x.Id)] },
				new SiloTasteRow { Key = "1", Label = "Because you enjoy Crime", Titles = [.. Crime.Select(x => x.Id)] },
				new SiloTasteRow { Key = "2", Label = "Because you enjoy Animation", Titles = [.. Anime.Select(x => x.Id)] },
			],
			Likes = likes ?? new Dictionary<Guid, SiloLikes>(),
			NotInterested = notInterested ?? [],
		};

		public IndexSnapshot Index(SiloRecs? recs) =>
			new([], [.. All], Plays, HasPeople: true, Now) { Silo = recs is null ? null : new SiloIndex { WholeAt = Now, Recs = recs } };
	}

	private static List<SmartCollection> Clusters(IndexSnapshot index) => [.. new TasteClusterBuilder().Build(BuildContext.For(index, Now))];

	private static List<SmartCollection> MoreLikes(IndexSnapshot index) => [.. new MoreLikeBuilder().Build(BuildContext.For(index, Now))];

	// ---- taste clusters

	[Fact]
	public void ATasteCluster_IsNamedByItsTwoWeightiestPlayedTitles_HoldsThemAfterTheUnwatched_AndSaysWhatItsTitlesShare()
	{
		var lib = new Library();

		var made = Clusters(lib.Index(lib.Recs()));

		var comedy = Assert.Single(made, x => x.ItemIds.Contains(lib.Sitcoms[0].Id));
		Assert.Equal("For fans of Office Days and Parks Days", comedy.Title); // 20 and 8 episodes before 3
		Assert.Equal(SmartCollectionKind.TasteCluster, comedy.Kind);
		Assert.Equal("Made by Nixie · Taste", comedy.Eyebrow);
		// the twelve not started first, then the three played (each part best for you)
		Assert.Equal(lib.Sitcoms.Select(x => x.Id).Order(), comedy.ItemIds.Take(12).Order());
		Assert.Equal(new[] { lib.S1.Id, lib.S2.Id, lib.S3.Id }.Order(), comedy.ItemIds.Skip(12).Order());
		// what they share in Nixie's words, then the other played title inside; the count says how many aren't started
		Assert.Equal("Shares Sit Star, comedy and the 2010s · With “Nine Nine” · 15 shows, 12 unwatched", comedy.ReasonText);
		Assert.Null(NixieTitles.Check(comedy.Title));
		Assert.Equal(lib.S2.Id is var s2 && lib.Plays[s2].LastPlayed is var when ? when : default, comedy.AnchoredAt);
		Assert.Equal($"taste:{string.Join("+", new[] { lib.S1.Id, lib.S2.Id }.Select(x => x.ToString("N")).Order(StringComparer.Ordinal))}", comedy.Id);
		Assert.Equal(SmartCollectionKind.TasteCluster, SmartCollectionCatalog.KindOf(comedy.Id));

		var crime = Assert.Single(made, x => x.ItemIds.Contains(lib.Crime[0].Id));
		Assert.Equal("For fans of Wire Taps and Corner Boys", crime.Title);
		Assert.Equal("Shares Crime Star, crime and the 2010s · 14 shows, 12 unwatched", crime.ReasonText); // no other played title inside
	}

	[Fact]
	public void ARow_WithOnePlayedTitleNearIt_IsNoCluster_NeverNamedBySilosLabel()
	{
		var lib = new Library();

		var made = Clusters(lib.Index(lib.Recs()));

		Assert.Equal(2, made.Count);
		Assert.DoesNotContain(made, x => x.ItemIds.Contains(lib.Anime[0].Id)); // one played anime: not two to name it by
		Assert.DoesNotContain(made, x => x.Title.Contains("Because you enjoy", StringComparison.Ordinal) || x.ReasonText.Contains("Because you enjoy", StringComparison.Ordinal));
	}

	[Fact]
	public void TheSameNamedTitles_MakeTheSameCluster_WhateverSilosRowOrderAndKeys()
	{
		var lib = new Library();
		var recs = lib.Recs();
		var swapped = recs with { Rows = [.. recs.Rows.Reverse().Select((x, i) => x with { Key = $"k{i}" })] };

		var first = Clusters(lib.Index(recs)).Select(x => (x.Id, x.Title)).Order().ToList();
		var again = Clusters(lib.Index(swapped)).Select(x => (x.Id, x.Title)).Order().ToList();

		Assert.Equal(first, again); // the week holds a cluster by its named titles, not by Silo's index
	}

	[Fact]
	public void ATitleWhoseNameSpeaksOfTheViewer_NamesNoCluster()
	{
		var lib = new Library();
		var you = lib.S1 with { Name = "You" };
		var entries = lib.All.Select(x => x.Id == lib.S1.Id ? you : x).ToList();
		var index = new IndexSnapshot([], entries, lib.Plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs() } };

		var comedy = Assert.Single(Clusters(index), x => x.ItemIds.Contains(lib.Sitcoms[0].Id));

		Assert.Equal("For fans of Parks Days and Nine Nine", comedy.Title);
		Assert.Contains(you.Id, comedy.ItemIds); // still inside
	}

	// at the fake's 190,000 titles about 46,000 films are played: the placement is bounded (PlacedMost) and made once an index read
	[Fact]
	public void ThePlacement_IsBounded_AndMadeOnceAnIndexRead()
	{
		var lib = new Library();
		var many = Enumerable.Range(0, 6000).Select(i => Show($"Seen {i}", i % 3 == 0 ? "Comedy" : "Drama", $"Seen Star {i % 50}", year: 1960 + (i % 60))).ToList();
		var plays = lib.Plays;
		foreach (var (show, i) in many.Select((x, i) => (x, i)))
		{
			plays[show.Id] = new(2, Now.AddDays(-30 - i));
		}

		var index = new IndexSnapshot([], [.. lib.All, .. many], plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs() } };
		var first = System.Diagnostics.Stopwatch.StartNew();
		var made = Clusters(index);
		first.Stop();
		var again = System.Diagnostics.Stopwatch.StartNew();
		var second = Clusters(index);
		again.Stop();

		Assert.Equal(made.Select(x => (x.Id, x.Title, string.Join(",", x.ItemIds))), second.Select(x => (x.Id, x.Title, string.Join(",", x.ItemIds))));
		Assert.Contains(made, x => x.Title == "For fans of Office Days and Parks Days"); // the latest played still name them
		Assert.InRange(first.ElapsedMilliseconds, 0, 3000);
		Assert.True(again.ElapsedMilliseconds <= Math.Max(50, first.ElapsedMilliseconds / 2), $"{again.ElapsedMilliseconds} ms again, {first.ElapsedMilliseconds} ms first");
	}

	[Fact]
	public void AClusterHoldsItsNearestThirtyPlayedTitles_AfterItsPicks()
	{
		var lib = new Library();
		var more = Enumerable.Range(0, 40).Select(i => Show($"More Sitcom {i}", "Comedy", "Sit Star", "Peacock Lane")).ToList();
		var plays = lib.Plays;
		foreach (var show in more)
		{
			plays[show.Id] = new(2, Now.AddDays(-40));
		}

		var index = new IndexSnapshot([], [.. lib.All, .. more], plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs() } };

		var comedy = Assert.Single(Clusters(index), x => x.ItemIds.Contains(lib.Sitcoms[0].Id));

		Assert.Equal(12 + TasteClusterBuilder.PlayedMost, comedy.ItemIds.Count); // its twelve picks, then thirty of the 43 played
		Assert.Equal("For fans of Office Days and Parks Days", comedy.Title); // the weightiest still name it
		Assert.EndsWith("42 shows, 12 unwatched", comedy.ReasonText, StringComparison.Ordinal);
	}

	[Fact]
	public void APlayedTitleSharingOnlyACommonDecade_JoinsNoCluster()
	{
		var lib = new Library();
		// a documentary of the 2010s, as every sitcom and crime show is, with nothing else in common
		var doc = Show("Plain Documentary", "Documentary", "Plain Narrator");
		var plays = lib.Plays;
		plays[doc.Id] = new(9, Now.AddDays(-1));
		var index = new IndexSnapshot([], [.. lib.All, doc], plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs() } };

		var made = Clusters(index);

		Assert.Equal(2, made.Count);
		Assert.All(made, x => Assert.DoesNotContain(doc.Id, x.ItemIds));
	}

	[Fact]
	public void ARowWithFewerThanEightNotStarted_IsNoCluster()
	{
		var lib = new Library();
		var recs = lib.Recs();
		recs = recs with { Rows = [recs.Rows[0] with { Titles = [.. lib.Sitcoms.Take(7).Select(x => x.Id)] }, recs.Rows[1]] };

		var made = Clusters(lib.Index(recs));

		Assert.DoesNotContain(made, x => x.ItemIds.Contains(lib.Sitcoms[0].Id));
		Assert.Single(made);
	}

	[Fact]
	public void WithoutSilosRows_ThereIsNoCluster()
	{
		var lib = new Library();

		Assert.Empty(Clusters(lib.Index(null)));
		Assert.Empty(Clusters(lib.Index(SiloRecs.Empty)));
	}

	[Fact]
	public void ALongerNameThanATileHolds_NamesTheFirstTitleAlone()
	{
		Assert.Equal("For fans of Office Days and Parks Days", NixieTitles.ForFansOf("Office Days", "Parks Days"));
		Assert.Equal("For fans of Star Trek: Strange New Worlds", NixieTitles.ForFansOf("Star Trek: Strange New Worlds", "Star Wars: The Clone Wars Remastered"));
	}

	// ---- More like

	[Fact]
	public void SilosCards_JoinMoreLike_RankedByNixiesLikenessAndQuality_AndTheReasonSaysSo()
	{
		var lib = new Library();
		// Silo's because-watched for Parks Days (played lately, 8 episodes): a crime show Nixie sees nothing alike in, a sitcom it does, a
		// film (another kind), one started (Nine Nine), and an unknown id
		var film = new IndexEntry { Id = Guid.NewGuid(), Name = "A Film", Kind = IndexKind.Movie, Genres = ["Comedy"], Year = 2015 };
		var likes = new Dictionary<Guid, SiloLikes>
		{
			[lib.S2.Id] = new() { Because = [lib.Crime[0].Id, lib.Sitcoms[0].Id, film.Id, lib.S3.Id, Guid.NewGuid()], Similar = [lib.Sitcoms[0].Id], AskedAt = Now },
		};
		var entries = lib.All.Append(film).ToList();
		var index = new IndexSnapshot([], entries, lib.Plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs(likes) } };
		var without = new IndexSnapshot([], entries, lib.Plays, true, Now);

		var parks = Assert.Single(MoreLikes(index), x => x.Title == "More like Parks Days");
		var before = Assert.Single(MoreLikes(without), x => x.Title == "More like Parks Days");

		Assert.Contains(lib.Crime[0].Id, parks.ItemIds); // Silo's pick joins, though Nixie's likeness alone left it out
		Assert.DoesNotContain(lib.Crime[0].Id, before.ItemIds);
		Assert.DoesNotContain(film.Id, parks.ItemIds); // another kind
		Assert.DoesNotContain(lib.S3.Id, parks.ItemIds); // started
		Assert.Equal(lib.Sitcoms[0].Id, parks.ItemIds[0]); // both of Silo's lists and alike: lifted first
		// the first eight are Nixie's own likes: the reason is its words alone (Silo's pick is further on)
		Assert.Equal(before.ReasonText.Replace("12 shows", "13 shows", StringComparison.Ordinal), parks.ReasonText);
		Assert.DoesNotContain(MoreLikeBuilder.WithSiloPicks, parks.ReasonText, StringComparison.Ordinal);
	}

	[Fact]
	public void AnAnchorNixieFindsTooFewLikesFor_GetsItsMoreLike_FromSilosPicks_AndItsReasonSaysSo()
	{
		var lib = new Library();
		// a lone documentary played lately: nothing in the index is like it in Nixie's eyes; Silo's similar names eight crime shows
		var doc = Show("Lone Documentary", "Documentary", "Lone Narrator");
		var plays = lib.Plays;
		plays[doc.Id] = new(6, Now.AddDays(-1));
		var likes = new Dictionary<Guid, SiloLikes> { [doc.Id] = new() { Similar = [.. lib.Crime.Take(8).Select(x => x.Id)], AskedAt = Now } };
		var entries = lib.All.Append(doc).ToList();
		var with = new IndexSnapshot([], entries, plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs(likes) } };
		var without = new IndexSnapshot([], entries, plays, true, Now);

		Assert.DoesNotContain(MoreLikes(without), x => x.Title == "More like Lone Documentary");
		var like = Assert.Single(MoreLikes(with), x => x.Title == "More like Lone Documentary");

		Assert.Equal(lib.Crime.Take(8).Select(x => x.Id).Order(), like.ItemIds.Order());
		Assert.Equal("Silo's picks · 8 shows", like.ReasonText); // they share nothing with it Nixie may name
	}

	[Fact]
	public void WithoutSilosCards_MoreLikeIsAsBefore()
	{
		var lib = new Library();
		var plain = MoreLikes(lib.Index(null));
		var empty = MoreLikes(lib.Index(SiloRecs.Empty));

		Assert.NotEmpty(plain);
		Assert.Equal(plain.Select(x => (x.Id, x.Title, x.ReasonText, string.Join(",", x.ItemIds))), empty.Select(x => (x.Id, x.Title, x.ReasonText, string.Join(",", x.ItemIds))));
	}

	// ---- Not interested

	[Fact]
	public void ATitleMarkedNotInterested_IsInNoClusterNorMoreLikeNorCategory()
	{
		var lib = new Library();
		var marked = lib.Sitcoms[3];
		var index = lib.Index(lib.Recs(notInterested: [marked.Id]));
		var context = BuildContext.For(index, Now);
		var category = new MicroGenreBuilder(new MicroGenreCatalogue([new MicroGenre("sit", "Sit Star Sitcoms", IndexKind.Series, "comedy", null, new MicroGenreRule { GenresAll = ["Comedy"], StudiosAny = ["Peacock Lane"] }, "Comedies of Peacock Lane")], []));

		var made = new ISmartCollectionBuilder[] { new TasteClusterBuilder(), new MoreLikeBuilder(), category }.SelectMany(x => x.Build(context)).ToList();

		Assert.Contains(made, x => x.Kind == SmartCollectionKind.TasteCluster);
		Assert.Contains(made, x => x.Kind == SmartCollectionKind.MoreLike);
		Assert.Contains(made, x => x.Kind == SmartCollectionKind.MicroGenre);
		Assert.All(made, x => Assert.DoesNotContain(marked.Id, x.ItemIds));
		// without the mark, it is in them
		var unmarked = new ISmartCollectionBuilder[] { new TasteClusterBuilder(), category }.SelectMany(x => x.Build(BuildContext.For(lib.Index(lib.Recs()), Now))).Where(x => x.ItemIds.Contains(lib.Sitcoms[0].Id)).ToList();
		Assert.Equal(2, unmarked.Count);
		Assert.All(unmarked, x => Assert.Contains(marked.Id, x.ItemIds));
	}

	// the review's Minor 4: every kind the pages publish leaves a title marked Not interested out (here Acclaimed), its count with it
	[Fact]
	public void ATitleMarkedNotInterested_IsInNoPublishedKind_AcclaimedAmongThem_ItsCountOneLess()
	{
		var lib = new Library();
		var acclaimed = lib.Sitcoms.Select(x => x.Id).ToHashSet();
		var entries = lib.All.Select(x => acclaimed.Contains(x.Id) ? x with { Rating = 8.6 } : x).ToList();
		IndexSnapshot With(params Guid[] marked) => new([], entries, lib.Plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs(notInterested: marked) } };

		var before = Assert.Single(SmartCollectionCatalog.BuildAll(With(), Now), x => x.Kind == SmartCollectionKind.HighlyRated);
		var after = Assert.Single(SmartCollectionCatalog.BuildAll(With(lib.Sitcoms[2].Id), Now), x => x.Kind == SmartCollectionKind.HighlyRated);

		Assert.Contains(lib.Sitcoms[2].Id, before.ItemIds);
		Assert.Equal(before.ItemIds.Where(x => x != lib.Sitcoms[2].Id), after.ItemIds);
		Assert.Equal(before.Reason!.Count.Count - 1, after.Reason!.Count.Count);
		Assert.DoesNotContain(after.Cover, x => x.Id == lib.Sitcoms[2].Id);
		Assert.All(SmartCollectionCatalog.BuildAll(With(lib.Sitcoms[2].Id), Now), x => Assert.DoesNotContain(lib.Sitcoms[2].Id, x.ItemIds)); // none of the kinds
	}

	[Fact]
	public void NotInterested_LeavesOutEveryCopy_AndAWatchedCountsWhole()
	{
		var a = Show("Twin Copy", "Comedy", "Twin Star") with { Tmdb = "4242" };
		var b = a with { Id = Guid.NewGuid(), LibraryId = Guid.NewGuid() };
		var index = new IndexSnapshot([], [a, b, .. Filler(20)], new Dictionary<Guid, SeriesPlays>(), true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = new SiloRecs { NotInterested = [b.Id] } } };

		Assert.Contains(a.Id, NotInterestedTitles.Of(index)); // marked through one copy, the other too
		Assert.Equal([a.Id, b.Id], NotInterestedTitles.CopiesOf(index, a.Id).Order());
		var next = new SmartCollection("next:franchise:1", SmartCollectionKind.NextIn, "Next in Twins", "", true, [a.Id, Filler(1)[0].Id])
		{
			Reason = ReasonLine.Of("Next: Twin Copy", ReasonCount.Watched(0, 2, IndexKind.Series)),
		};
		var without = NotInterestedTitles.Without([next], index).Single();
		Assert.Equal("0 of 1 show watched", without.Reason!.Count.Text);
	}

	// ---- 1.12 (silo, B4): the profile's ratings

	// the ratings beside Silo's recommendations (SiloIndex.Ratings); recs: null, none of them (More like and For fans of off: the review's 4)
	private static IndexSnapshot Rated(Library lib, params (IndexEntry Title, int Rating, DateTimeOffset? At)[] ratings) => Rated(lib, lib.Recs(), ratings);

	private static IndexSnapshot Rated(Library lib, SiloRecs? recs, params (IndexEntry Title, int Rating, DateTimeOffset? At)[] ratings) =>
		new([], [.. lib.All], lib.Plays, HasPeople: true, Now)
		{
			Silo = new SiloIndex { WholeAt = Now, Recs = recs, Ratings = Scores(ratings) },
		};

	private static SiloRatings Scores(params (IndexEntry Title, int Rating, DateTimeOffset? At)[] ratings) => new()
	{
		Scores = ratings.ToDictionary(x => x.Title.Id, x => x.Rating),
		At = ratings.Where(x => x.At is not null).ToDictionary(x => x.Title.Id, x => x.At!.Value),
	};

	[Fact]
	public void ATitleRatedFourStarsOrMore_Anchors_DatedByItsRating_FirstWhenRatedLately_ItsReasonSayingTheStars()
	{
		var lib = new Library();
		var liked = lib.Sitcoms[5]; // never played here (watched elsewhere, say)
		var index = Rated(lib, (liked, 9, Now.AddHours(-1)));
		var context = BuildContext.For(index, Now);

		var anchors = AnchorFinder.Of(context, IndexAnchorSource.For(context));
		var anchor = Assert.Single(anchors, x => x.Title.Id == liked.Id);

		Assert.Equal(AnchorWhy.Liked, anchor.Why);
		Assert.Equal(Now.AddHours(-1), anchor.When);
		Assert.Equal(9, anchor.Rating);
		Assert.Equal("You gave Sitcom 5 4½ stars", anchor.Said);
		Assert.Equal(liked.Id, Hold.Order(anchors, Now)[0].Title.Id); // rated today: first, as one finished today is
		Assert.Contains(MoreLikes(index), x => x.Title == "More like Sitcom 5");
		Assert.DoesNotContain(MoreLikes(lib.Index(lib.Recs())), x => x.Title == "More like Sitcom 5"); // unrated: no anchor

		// a title played (8 episodes, yesterday) and rated four stars a month ago: dated by its play, the later, and says the stars
		var played = BuildContext.For(Rated(lib, (lib.S2, 8, Now.AddDays(-30))), Now);
		var parks = Assert.Single(AnchorFinder.Of(played, IndexAnchorSource.For(played)), x => x.Title.Id == lib.S2.Id);
		Assert.Equal(AnchorWhy.Liked, parks.Why);
		Assert.Equal("You gave Parks Days 4 stars", parks.Said);
		Assert.Equal(lib.Plays[lib.S2.Id].LastPlayed, parks.When);
	}

	[Fact]
	public void ATitleRatedTwoStarsOrLess_AnchorsNothing_AndEveryMadeByNixieCollectionLeavesItOut()
	{
		var lib = new Library();
		var plain = lib.Index(lib.Recs());
		var index = Rated(lib, (lib.S2, 2, Now), (lib.Sitcoms[2], 4, Now));
		var context = BuildContext.For(index, Now);

		Assert.Contains(MoreLikes(plain), x => x.Title == "More like Parks Days");
		Assert.DoesNotContain(MoreLikes(index), x => x.Title == "More like Parks Days"); // played yesterday, yet no anchor
		Assert.DoesNotContain(AnchorFinder.Of(context, IndexAnchorSource.For(context)), x => x.Title.Id == lib.S2.Id);

		var all = SmartCollectionCatalog.BuildAll(index, Now);
		Assert.NotEmpty(all);
		Assert.All(all, x => Assert.DoesNotContain(lib.Sitcoms[2].Id, x.ItemIds));
		Assert.All(all, x => Assert.DoesNotContain(lib.S2.Id, x.ItemIds));
		Assert.Contains(SmartCollectionCatalog.BuildAll(plain, Now), x => x.ItemIds.Contains(lib.Sitcoms[2].Id)); // unrated, it is in them

		// a kind with no Silo picks of its own (Acclaimed) leaves it out too, its count one less
		var acclaimed = lib.Sitcoms.Select(x => x.Id).ToHashSet();
		var entries = lib.All.Select(x => acclaimed.Contains(x.Id) ? x with { Rating = 8.6 } : x).ToList();
		IndexSnapshot With(params (Guid Id, int Rating)[] ratings) =>
			new([], entries, lib.Plays, true, Now) { Silo = new SiloIndex { WholeAt = Now, Recs = lib.Recs(), Ratings = new SiloRatings { Scores = ratings.ToDictionary(x => x.Id, x => x.Rating) } } };
		var before = Assert.Single(SmartCollectionCatalog.BuildAll(With(), Now), x => x.Kind == SmartCollectionKind.HighlyRated);
		var after = Assert.Single(SmartCollectionCatalog.BuildAll(With((lib.Sitcoms[4].Id, 3)), Now), x => x.Kind == SmartCollectionKind.HighlyRated);
		Assert.Contains(lib.Sitcoms[4].Id, before.ItemIds);
		Assert.Equal(before.ItemIds.Where(x => x != lib.Sitcoms[4].Id), after.ItemIds);
		Assert.Equal(before.Reason!.Count.Count - 1, after.Reason!.Count.Count);
	}

	[Fact]
	public void TheScoresBetween_ChangeNothing()
	{
		var lib = new Library();
		static string Of(IndexSnapshot index) => string.Join(" | ", SmartCollectionCatalog.BuildAll(index, Now).Select(x => $"{x.Id} {x.Title} {x.ReasonText} {string.Join(",", x.ItemIds)}"));

		Assert.Equal(Of(lib.Index(lib.Recs())), Of(Rated(lib, (lib.S2, 6, Now), (lib.Sitcoms[2], 5, Now), (lib.Crime[1], 7, Now))));
	}

	// ---- the lineup

	private static (Lineup Lineup, List<SmartCollection> Clusters) Lineup(Library lib, IReadOnlyDictionary<string, CategoryWeek>? history = null, IEnumerable<SmartCollection>? extra = null)
	{
		var index = lib.Index(lib.Recs());
		var clusters = Clusters(index);
		var data = LineupData.Of(lib.All, lib.Plays) with { CategoryHistory = history ?? new Dictionary<string, CategoryWeek>(StringComparer.Ordinal) };
		return (CollectionLineup.Assemble(CollectionLineup.Candidates([.. clusters, .. extra ?? []]), data, Now), clusters);
	}

	[Fact]
	public void TheForFansOfRow_HoldsEveryClusterPastTheGates_FirstThoseAddingPlayedTitles_AndHomeShowsNone()
	{
		var lib = new Library();

		var (lineup, clusters) = Lineup(lib);

		Assert.Equal(clusters.Select(x => x.Id).Order(), lineup.Clusters.Order());
		Assert.Equal(clusters.Single(x => x.Title.Contains("Office", StringComparison.Ordinal)).Id, lineup.Clusters[0]); // three played inside, then two
		Assert.Equal(new ClusterCounts(2, 2, 0, 5, 5), lineup.ClusterCounts);
		Assert.Single(lineup.Picks, x => x.Slot == LineupSlot.Cluster); // This week: one at most
		Assert.DoesNotContain(lineup.ForHome(CollectionLineup.HomeMost), x => x.Kind == SmartCollectionKind.TasteCluster);
		Assert.Equal(lineup.Clusters, lineup.CategoryWeek!.Clusters); // kept with the week
		Assert.Equal(LineupSlot.Cluster, CollectionLineup.SlotOf(clusters[0]));
	}

	[Fact]
	public void AClusterHoldingOnlyWhatTheCategoriesHold_ComesAfterOneThatAddsPlayedTitles()
	{
		var lib = new Library();
		// a category holding the three played sitcoms: the crime cluster adds what it doesn't
		var sitcoms = new SmartCollection("micro:sit", SmartCollectionKind.MicroGenre, "Peacock Lane Comedies", "", false, [.. lib.Sitcoms.Select(x => x.Id), lib.S1.Id, lib.S2.Id, lib.S3.Id]) { Only = IndexKind.Series };

		var (lineup, clusters) = Lineup(lib, extra: [sitcoms]);

		Assert.Contains("micro:sit", lineup.Categories.Select(x => x.Id));
		Assert.Equal(clusters.Single(x => x.Title.Contains("Wire", StringComparison.Ordinal)).Id, lineup.Clusters[0]);
		Assert.Equal(2, lineup.ClusterCounts!.PlayedBeyond);
	}

	[Fact]
	public void TheWeekKept_HoldsItsClustersOrder()
	{
		var lib = new Library();
		var (first, clusters) = Lineup(lib);
		var reversed = first.Clusters.Reverse().ToList();
		var week = SpotlightWeek.Of(Now).Seed;

		var (held, _) = Lineup(lib, new Dictionary<string, CategoryWeek>(StringComparer.Ordinal) { [week] = new CategoryWeek([]) { Clusters = reversed } });

		Assert.Equal(reversed, held.Clusters);
	}

	// ---- the review's Minors 5 and 6: ten clusters over the weeks, and the first posters' rule

	private static IndexEntry Film(string name, int year, bool played = false, string? tag = "p") => new()
	{
		Id = Guid.Parse($"{Interlocked.Increment(ref s_next):D8}-0000-0000-0000-0000000b2105"),
		Name = name,
		Kind = IndexKind.Movie,
		Year = year,
		Genres = ["Drama"],
		Rating = 7,
		PrimaryTag = tag,
		Played = played,
		LastPlayed = played ? Now.AddDays(-200) : null,
	};

	// ten taste clusters of twelve picks and two played films each, nothing alike between them
	private static (List<SmartCollection> Clusters, List<IndexEntry> Entries) TenClusters()
	{
		var clusters = new List<SmartCollection>();
		var entries = new List<IndexEntry>();
		for (var i = 0; i < 10; i++)
		{
			var picks = Enumerable.Range(0, 12).Select(j => Film($"Pick {i}-{j}", 1910 + (i * 10))).ToList();
			var seen = Enumerable.Range(0, 2).Select(j => Film($"Seen {i}-{j}", 1910 + (i * 10), played: true)).ToList();
			entries.AddRange([.. picks, .. seen]);
			clusters.Add(new SmartCollection($"taste:c{i}", SmartCollectionKind.TasteCluster, $"For fans of Seen {i}-0 and Seen {i}-1", "", false, [.. picks.Select(x => x.Id), .. seen.Select(x => x.Id)])
			{
				Only = IndexKind.Movie,
			});
		}

		return (clusters, entries);
	}

	private static Lineup LineupOf(List<SmartCollection> collections, List<IndexEntry> entries, Dictionary<string, CategoryWeek>? history = null) =>
		CollectionLineup.Assemble(CollectionLineup.Candidates(collections), LineupData.Of(entries) with { CategoryHistory = history ?? new Dictionary<string, CategoryWeek>(StringComparer.Ordinal) }, Now);

	[Fact]
	public void TenClusters_TheRowHoldsEight_TheThreeWeeksBeforeRotate_SixOfTheirsCarriedAtMost()
	{
		var (clusters, entries) = TenClusters();
		var first = LineupOf(clusters, entries);
		Assert.Equal(CollectionLineup.ClusterRow, first.Clusters.Count); // eight of ten
		var shown = first.Clusters.ToList();
		var left = clusters.Select(x => x.Id).Except(shown).ToList();

		// shown last week: six of them carried over (none played lately: the first by id), the other two rotate out for the two left
		foreach (var weeks in new[] { 1, 2, 3 })
		{
			var history = new Dictionary<string, CategoryWeek>(StringComparer.Ordinal) { [SpotlightWeek.Of(Now).Before(weeks).Seed] = new CategoryWeek([]) { Clusters = shown } };
			var later = LineupOf(clusters, entries, history);

			Assert.Equal(CollectionLineup.ClusterRow, later.Clusters.Count);
			Assert.Equal(CollectionLineup.CarriedMost, later.ClusterCounts!.Carried);
			Assert.All(left, x => Assert.Contains(x, later.Clusters)); // the two not shown come in
			Assert.Equal(CollectionLineup.CarriedMost, later.Clusters.Count(shown.Contains));
		}

		// four weeks before: no longer held against them (CategoryWeeksApart)
		var old = new Dictionary<string, CategoryWeek>(StringComparer.Ordinal) { [SpotlightWeek.Of(Now).Before(CollectionLineup.CategoryWeeksApart).Seed] = new CategoryWeek([]) { Clusters = shown } };
		Assert.Equal(0, LineupOf(clusters, entries, old).ClusterCounts!.Carried);
	}

	[Fact]
	public void ACluster_OpeningOnACategorysPosters_IsNotInTheRow_AndMoreLike_NotOnAClustersPosters()
	{
		var (clusters, entries) = TenClusters();
		var two = clusters.Take(2).ToList();
		// a category whose first posters are cluster 0's (its picks), with a played film of its own
		var played = Film("Seen by the category", 1900, played: true);
		entries.Add(played);
		var category = new SmartCollection("micro:same-posters", SmartCollectionKind.MicroGenre, "Same Posters", "", false, [.. two[0].ItemIds.Take(12), played.Id]) { Only = IndexKind.Movie };
		// a More like whose first posters are cluster 1's, and one of other films
		var other = Enumerable.Range(0, 10).Select(j => Film($"Other like {j}", 2020)).ToList();
		entries.AddRange(other);
		var likeSame = new SmartCollection("like:same", SmartCollectionKind.MoreLike, "More like Same", "", false, [.. two[1].ItemIds.Take(10)]) { InListOrder = true, AnchoredAt = Now.AddDays(-1) };
		var likeOther = new SmartCollection("like:other", SmartCollectionKind.MoreLike, "More like Other", "", false, [.. other.Select(x => x.Id)]) { InListOrder = true, AnchoredAt = Now.AddDays(-2) };

		var lineup = LineupOf([.. two, category, likeSame, likeOther], entries);

		Assert.Contains(category.Id, lineup.Categories.Select(x => x.Id));
		Assert.Equal([two[1].Id], lineup.Clusters); // cluster 0 opens on the category's posters: left out
		Assert.Equal(["like:other"], lineup.MoreLike); // More like opening on cluster 1's: left out
	}

	[Fact]
	public void TheThreeWeeksBefore_RotateTheirClusters_ButCarrySixOfTheUsersTaste()
	{
		var lib = new Library();
		var (first, _) = Lineup(lib);
		var lastWeek = SpotlightWeek.Of(Now).Before(1).Seed;

		var (next, _) = Lineup(lib, new Dictionary<string, CategoryWeek>(StringComparer.Ordinal) { [lastWeek] = new CategoryWeek([]) { Clusters = first.Clusters } });

		Assert.Equal(first.Clusters.Order(), next.Clusters.Order()); // both hold two played titles: carried (two of six)
		Assert.Equal(2, next.ClusterCounts!.Carried);
	}
}
