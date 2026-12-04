using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): the Guid of a native Silo id is the very Guid Silo's Jellyfin layer gives it (docs\SILO-NATIVE.md "Ids"), so what
/// Nixie keyed by the layer's Guids carries over to the native path. The fixture is the local QA server's own answers (2026-12-01): every
/// native id (8290) beside the layer's Guid for it (8296).
/// </summary>
public sealed class SiloIdsTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-siloids-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (DirectoryNotFoundException)
		{
		}
	}

	public static TheoryData<SiloIdKind, string, string> QaServer => new()
	{
		{ SiloIdKind.Item, "movie-tmdb-194", "02c00103-c201-0000-0000-000000000000" },
		{ SiloIdKind.Item, "movie-tmdb-10378", "02c00105-8a51-0000-0000-000000000000" },
		{ SiloIdKind.Item, "movie-tmdb-604", "02c00103-dc04-0000-0000-000000000000" },
		{ SiloIdKind.Item, "movie-tmdb-603", "02c00103-db04-0000-0000-000000000000" },
		{ SiloIdKind.Item, "movie-tmdb-10331", "02c00105-db50-0000-0000-000000000000" },
		{ SiloIdKind.Item, "movie-tmdb-45745", "02c00105-b1e5-0200-0000-000000000000" },
		{ SiloIdKind.Item, "movie-tmdb-133701", "02c00106-c594-0800-0000-000000000000" },
		{ SiloIdKind.Item, "series-tvdb-73587", "02c10305-f3be-0400-0000-000000000000" },
		{ SiloIdKind.Item, "series-tvdb-405920", "02c10306-a0e3-1800-0000-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-73587-0-1", "02c30305-f3be-0400-0100-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-73587-1-1", "02c30305-f3be-0401-0100-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-73587-1-2", "02c30305-f3be-0401-0200-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-73587-1-3", "02c30305-f3be-0401-0300-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-73587-2-1", "02c30305-f3be-0402-0100-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-73587-2-2", "02c30305-f3be-0402-0200-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-405920-1-1", "02c30306-a0e3-1801-0100-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-405920-1-2", "02c30306-a0e3-1801-0200-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-405920-1-13", "02c30306-a0e3-1801-0d00-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-405920-1-14", "02c30306-a0e3-1801-0e00-000000000000" },
		{ SiloIdKind.Item, "episode-tvdb-405920-2-1", "02c30306-a0e3-1802-0100-000000000000" },
		{ SiloIdKind.Season, "season-tvdb-73587-0", "04c20305-f3be-0400-0000-000000000000" },
		{ SiloIdKind.Season, "season-tvdb-73587-1", "04c20305-f3be-0401-0000-000000000000" },
		{ SiloIdKind.Season, "season-tvdb-73587-2", "04c20305-f3be-0402-0000-000000000000" },
		{ SiloIdKind.Season, "season-tvdb-405920-1", "04c20306-a0e3-1801-0000-000000000000" },
		{ SiloIdKind.Season, "season-tvdb-405920-2", "04c20306-a0e3-1802-0000-000000000000" },
		{ SiloIdKind.Library, "1", "01000000-0000-0000-0000-000000000001" },
		{ SiloIdKind.Library, "2", "01000000-0000-0000-0000-000000000002" },
		{ SiloIdKind.Library, "3", "01000000-0000-0000-0000-000000000003" },
		{ SiloIdKind.Person, "154015671959727213", "08000000-0000-0000-0223-2c700900ac6d" },
		{ SiloIdKind.Person, "154015671959792749", "08000000-0000-0000-0223-2c700901ac6d" },
		{ SiloIdKind.Person, "154015671959858285", "08000000-0000-0000-0223-2c700902ac6d" },
		{ SiloIdKind.Person, "154015671959923821", "08000000-0000-0000-0223-2c700903ac6d" },
		{ SiloIdKind.Person, "154015671960054893", "08000000-0000-0000-0223-2c700905ac6d" },
		{ SiloIdKind.Person, "154015672248740973", "08000000-0000-0000-0223-2c701a3aac6d" },
		{ SiloIdKind.Genre, "Action", "9e69c42d-b5b1-5dfe-813a-cf37c162c200" },
		{ SiloIdKind.Genre, "Science Fiction", "24e573e1-abb8-5da1-8816-768ffeca4a76" },
		{ SiloIdKind.Studio, "Village Roadshow Pictures", "484235c0-6f89-5677-80e4-82a37f2bcc49" },
		{ SiloIdKind.Studio, "Groucho II Film Partnership", "ed9bc71b-65db-5d3c-a3c0-e255751d25a3" },
		{ SiloIdKind.Studio, "Silver Pictures", "c0390c82-d758-5496-8265-0f248a91ebc9" },
		{ SiloIdKind.Studio, "Warner Bros. Pictures", "4d2b32d2-1813-544b-bf96-46e786571d08" },
		// a version's media source: the layer sends it in the 32-digit form
		{ SiloIdKind.MediaSource, "2", "03000000000000000000000000000002" },
	};

	[Theory]
	[MemberData(nameof(QaServer))]
	public void ANativeId_IsTheLayersGuid_OnTheQaServer(SiloIdKind kind, string nativeId, string layerGuid) =>
		Assert.Equal(Guid.Parse(layerGuid), SiloIds.Compat(kind, nativeId));

	[Theory]
	[MemberData(nameof(QaServer))]
	public void TheLayersGuid_DecodesToTheNativeId_UnlessItIsNameBased(SiloIdKind kind, string nativeId, string layerGuid)
	{
		var decoded = SiloIds.Decode(Guid.Parse(layerGuid));
		if (kind is SiloIdKind.Genre or SiloIdKind.Studio)
		{
			Assert.Null(decoded); // a name: only the saved map knows it
		}
		else
		{
			Assert.Equal((kind, nativeId), decoded);
		}
	}

	[Fact]
	public void AProfilesUser_IsTheLayersUserId() =>
		Assert.Equal(Guid.Parse("1ae3c117f47c56338adcca34dccff020"), SiloIds.ProfileUser("2", "564f6caf-9315-4506-b50c-17f78cfd7ffb"));

	[Theory]
	// an IMDb id keeps its leading zero (the digit count), and comes back with its "tt"
	[InlineData(SiloIdKind.Item, "movie-imdb-tt0944947", "02c00207-b3d6-3900-0000-000000000000")]
	// a local title: its 14 hash bytes as they are
	[InlineData(SiloIdKind.Item, "local-0123456789abcdef0123456789ab", "02c40123-4567-89ab-cdef-0123456789ab")]
	// an episode number over 127 takes two varint bytes
	[InlineData(SiloIdKind.Item, "episode-tvdb-81189-1-200", "02c30305-a5fa-0401-c801-000000000000")]
	// a TMDb season
	[InlineData(SiloIdKind.Season, "season-tmdb-1399-0", "04c20104-f70a-0000-0000-000000000000")]
	// a legacy numeric content id: the number form
	[InlineData(SiloIdKind.Item, "12345", "02000000-0000-0000-0000-000000003039")]
	public void TheOtherForms_PackAndComeBack(SiloIdKind kind, string nativeId, string guid)
	{
		Assert.Equal(Guid.Parse(guid), SiloIds.Compat(kind, nativeId));
		Assert.Equal((kind, nativeId), SiloIds.Decode(Guid.Parse(guid)));
	}

	[Theory]
	// a provider id over 64 bits, and one that packs past 15 bytes, fall back to the name-based form. The review's Minor 6: these values
	// come from a second, separate implementation of the rule (in JavaScript), not from Silo: the QA server has no such id, and Silo
	// never writes one (its ids always pack). The name-based mechanism itself is checked live through the genres and studios above.
	[InlineData("movie-tmdb-99999999999999999999", "d1bc130e-36eb-5a79-b402-1955873ed02e")]
	[InlineData("episode-tvdb-1000000000000000000-300-300", "447c4661-096f-5b9d-a5d7-4287441a8e56")]
	// another form, and a provider in capitals (Silo's are lowercase), too
	[InlineData("movie:heat-1995", "7f8ad541-99ff-5684-87ca-7458b33157ac")]
	[InlineData("movie-TMDB-603", "87c05431-fd93-5db2-8cd9-fc13906f0ae2")]
	public void WhatDoesNotPack_IsNameBased_AndNeedsTheMap(string nativeId, string guid)
	{
		var id = SiloIds.Compat(SiloIdKind.Item, nativeId);
		Assert.Equal(Guid.Parse(guid), id);
		Assert.Null(SiloIds.Decode(id));
	}

	[Fact]
	public void ACollection_IsANumberOrAName_AsSilosCodecTakesEveryKind()
	{
		// the review's Minor 6: a number is the numeric form, whatever the kind (the OpenAPI's collection example "1")
		var numbered = SiloIds.Compat(SiloIdKind.Collection, "1");
		Assert.Equal(Guid.Parse("0a000000-0000-0000-0000-000000000001"), numbered);
		Assert.Equal((SiloIdKind.Collection, "1"), SiloIds.Decode(numbered));

		// a ULID (the OpenAPI's other examples) is name-based under the collection's namespace: only the map knows it
		var ulid = SiloIds.Compat(SiloIdKind.Collection, "01J9Z8C3W4R5T6Y7U8I9O0P1Q2");
		Assert.Equal(5, ulid.Version);
		Assert.Null(SiloIds.Decode(ulid));
		Assert.NotEqual(SiloIds.Compat(SiloIdKind.Genre, "01J9Z8C3W4R5T6Y7U8I9O0P1Q2"), ulid); // each kind has its own namespace
		var ids = new SiloIds(_folder, "server-a");
		Assert.Equal(ulid, ids.Remember(SiloIdKind.Collection, "01J9Z8C3W4R5T6Y7U8I9O0P1Q2"));
		Assert.Equal("01J9Z8C3W4R5T6Y7U8I9O0P1Q2", ids.ToNative(ulid, SiloIdKind.Collection));
	}

	[Theory]
	// the review's Minor 11: what Silo writes (strconv.Itoa numbers, lowercase "tt" and hex, a provider id's digits as they are) comes back as it is
	[InlineData(SiloIdKind.Item, "movie-tmdb-007")]
	[InlineData(SiloIdKind.Item, "series-imdb-tt0944947")]
	[InlineData(SiloIdKind.Item, "episode-tvdb-73587-0-10")]
	[InlineData(SiloIdKind.Season, "season-tvdb-73587-12")]
	[InlineData(SiloIdKind.Item, "local-00ff00ff00ff00ff00ff00ff00ff")]
	public void ACanonicalId_ComesBackAsItIs(SiloIdKind kind, string canonical) =>
		Assert.Equal((kind, canonical), SiloIds.Decode(SiloIds.Compat(kind, canonical)));

	[Theory]
	// a hand-made form Silo never writes packs as its canonical form, and comes back as that form, as Silo's own codec does
	[InlineData("episode-tvdb-73587-01-02", "episode-tvdb-73587-1-2")]
	[InlineData("movie-imdb-TT0944947", "movie-imdb-tt0944947")]
	[InlineData("local-00FF00FF00FF00FF00FF00FF00FF", "local-00ff00ff00ff00ff00ff00ff00ff")]
	public void ANonCanonicalForm_IsItsCanonicalFormsGuid(string handMade, string canonical)
	{
		Assert.Equal(SiloIds.Compat(SiloIdKind.Item, canonical), SiloIds.Compat(SiloIdKind.Item, handMade));
		Assert.Equal((SiloIdKind.Item, canonical), SiloIds.Decode(SiloIds.Compat(SiloIdKind.Item, handMade)));
		// a provider id's leading zero is not such a form: it is kept, so it is another id
		Assert.NotEqual(SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-007"), SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-7"));
	}

	[Fact]
	public void TheQaServersIds_AreAllCanonical() =>
		Assert.All(QaServer, row => Assert.Equal(((SiloIdKind)row[0], (string)row[1]), SiloIds.Decode(Guid.Parse((string)row[2])) ?? ((SiloIdKind)row[0], (string)row[1])));

	[Fact]
	public void AContentId_IsReadTrimmed_AsSiloReadsIt() =>
		Assert.Equal(SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-603"), SiloIds.Compat(SiloIdKind.Item, " movie-tmdb-603 "));

	[Fact]
	public void AGuidThatIsNotSilos_DecodesToNothing()
	{
		Assert.Null(SiloIds.Decode(Guid.Parse("aaaaaaaa-1111-0000-0000-000000000110")));
		Assert.Null(SiloIds.Decode(Guid.NewGuid()));
		// a name-based item id whose bytes would read as a packed one is not taken for one: it packs back to itself or nothing
		Assert.Null(SiloIds.Decode(SiloIds.Compat(SiloIdKind.Item, "movie:heat-1995")));
	}

	[Fact]
	public void TheNameBasedIds_AreSavedPerServer_AndReadBackAfterARestart()
	{
		var first = new SiloIds(_folder, "server-a");
		var action = first.Remember(SiloIdKind.Genre, "Action");
		var studio = first.Remember(SiloIdKind.Studio, "Silver Pictures");
		var film = first.Remember(SiloIdKind.Item, "movie-tmdb-603"); // decodes by itself: not kept
		Assert.Equal(2, first.Count);
		first.Flush();

		var again = new SiloIds(_folder, "server-a"); // the next start
		Assert.Equal(2, again.Count);
		Assert.Equal("Action", again.ToNative(action, SiloIdKind.Genre));
		Assert.Equal("Silver Pictures", again.ToNative(studio, SiloIdKind.Studio));
		Assert.Equal("movie-tmdb-603", again.ToNative(film, SiloIdKind.Item));
		Assert.Null(again.ToNative(action, SiloIdKind.Studio)); // another kind's

		var other = new SiloIds(_folder, "server-b"); // another server's map is its own
		Assert.Equal(0, other.Count);
		Assert.Null(other.ToNative(action));
		Assert.Equal("movie-tmdb-603", other.ToNative(film, SiloIdKind.Item)); // a packed id needs no map
	}

	[Fact]
	public void TheMapsFile_NamesNothingAboutTheServer_AndAnEntryThatIsNotItsOwnId_IsLeftOut()
	{
		var ids = new SiloIds(_folder, "https://silo.example:8090");
		var action = ids.Remember(SiloIdKind.Genre, "Action");
		ids.Remember(SiloIdKind.Genre, "Comedy");
		ids.Flush();
		var file = Assert.Single(Directory.GetFiles(_folder));
		Assert.DoesNotContain("silo", Path.GetFileName(file), StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("example", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);

		// a damaged entry: Comedy's name under Action's id
		File.WriteAllText(file, File.ReadAllText(file).Replace("\"Action\"", "\"Drama\"", StringComparison.Ordinal));
		var read = new SiloIds(_folder, "https://silo.example:8090");
		Assert.Equal(1, read.Count);
		Assert.Null(read.ToNative(action));
	}

	[Fact]
	public void AnUnreadableMap_IsAnEmptyOne_AndIsMadeAgain()
	{
		var ids = new SiloIds(_folder, "server-a");
		ids.Remember(SiloIdKind.Genre, "Action");
		ids.Flush();
		File.WriteAllText(Assert.Single(Directory.GetFiles(_folder)), "{ not json");

		var read = new SiloIds(_folder, "server-a");
		Assert.Equal(0, read.Count);
		var action = read.Remember(SiloIdKind.Genre, "Action");
		read.Flush();
		Assert.Equal("Action", new SiloIds(_folder, "server-a").ToNative(action, SiloIdKind.Genre));
	}

	[Theory]
	// the review's Minor 3: a null entry, and others that aren't an id's, are left out; the rest of the map still reads
	[InlineData("null")]
	[InlineData("""{"K":6}""")]
	[InlineData("""{"K":99,"V":"Drama"}""")]
	public void ADamagedEntry_IsLeftOut_AndTheRestOfTheMapReads(string damaged)
	{
		var ids = new SiloIds(_folder, "server-a");
		var action = ids.Remember(SiloIdKind.Genre, "Action");
		ids.Flush();
		var file = Assert.Single(Directory.GetFiles(_folder));
		File.WriteAllText(file, File.ReadAllText(file).Replace("\"Ids\":{", "\"Ids\":{\"00000000000000000000000000000001\":" + damaged + ",", StringComparison.Ordinal));

		var read = new SiloIds(_folder, "server-a");
		Assert.Equal(1, read.Count);
		Assert.Equal("Action", read.ToNative(action, SiloIdKind.Genre));
	}

	[Fact]
	public async Task TwoFlushesAtOnce_NeverLoseANameOnDisk()
	{
		// the review's Minor 4: a flush that copied the map earlier must not write over one that copied it later
		var ids = new SiloIds(_folder, "server-a");
		ids.Remember(SiloIdKind.Genre, "Action");
		using var copied = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		ids.BeforeWrite = () =>
		{
			ids.BeforeWrite = null; // only the first flush waits
			copied.Set();
			release.Wait(TimeSpan.FromSeconds(10));
		};

		var first = Task.Run(ids.Flush); // copies {Action}, then waits before writing
		Assert.True(copied.Wait(TimeSpan.FromSeconds(10)));
		var comedy = ids.Remember(SiloIdKind.Genre, "Comedy");
		var second = Task.Run(ids.Flush); // copies {Action, Comedy}: with no lock it writes first, and the first flush then writes over it
		await Task.WhenAny(second, Task.Delay(300));
		release.Set();
		await Task.WhenAll(first, second);

		Assert.Equal("Comedy", new SiloIds(_folder, "server-a").ToNative(comedy, SiloIdKind.Genre));
	}

	[Fact]
	public void AFlushWithNothingNew_WritesNothing()
	{
		var ids = new SiloIds(_folder, "server-a");
		ids.Remember(SiloIdKind.Item, "movie-tmdb-603");
		ids.Flush();
		Assert.False(Directory.Exists(_folder) && Directory.GetFiles(_folder).Length > 0);
	}
}
