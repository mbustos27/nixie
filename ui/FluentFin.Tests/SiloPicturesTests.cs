using System.Text.RegularExpressions;
using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S9): Silo's pictures drawn from Nixie's own cache (<see cref="SiloPictures"/> over <see cref="SiloArtKeeper"/>), and
/// nothing changed on Jellyfin: every place that makes a picture asks SiloPictures first, which answers only a Silo picture ServerImages
/// handed out; a Jellyfin picture, or any other address, loads through WinINet as before. Season stills asked ahead are remembered by the
/// picture, not its signature.
/// </summary>
public sealed class SiloPicturesTests : IDisposable
{
	private const string Server = "http://localhost:8290";
	private static readonly Guid Film = Guid.Parse("02c00103-0000-0000-0000-000000000603");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silopictures-test-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (Exception ex) when (ex is DirectoryNotFoundException or IOException)
		{
		}
	}

	private sealed class Store(string url) : ISiloArtwork
	{
		public string Url { get; set; } = url;

		public string? Find(Guid owner, string kind, string? tag, int width) => owner == Film ? Url : null;
	}

	private SiloArtKeeper Keeper(Store store) =>
		new(_folder, homeCache: null, new HttpClient(), ownsHttp: true, () => store, (_, _) => Task.CompletedTask, () => null, () => (Server, Guid.Empty),
			() => DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), NullLogger.Instance);

	private const string Signed1 = "/api/v2/artwork/tmdb/movies/603/still/w400.abc.webp?exp=1800003600&sig=one";
	private const string Signed2 = "/api/v2/artwork/tmdb/movies/603/still/w400.abc.webp?exp=1800007200&sig=two";

	[Fact]
	public void OnlyASiloPicture_HandedOutThisRun_IsDrawnFromNixiesCache()
	{
		var store = new Store(Signed1);
		using var keeper = Keeper(store);
		using var keeping = ServerImages.KeeperForTests(keeper);
		using var art = ServerImages.SiloForTests(store);
		var known = new Uri(Server + Signed1);

		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			Assert.Null(SiloPictures.Bitmap(known)); // not handed out yet: as before
			Assert.Null(SiloPictures.KeyOf(known.OriginalString));
			Assert.Equal(known, ServerImages.ItemImage(Server, Film.ToString(), "Thumb", fillWidth: 400, tag: "t"));
			Assert.Equal(SiloArtKeeper.KeyOf(known), SiloPictures.KeyOf(known.OriginalString));
			Assert.Equal(SiloArtKeeper.KeyOf(known), SiloPictures.KeyOf(Server + Signed2)); // signed again: the same picture
			Assert.NotNull(SiloPictures.Bytes(known));
			Assert.Null(SiloPictures.Bytes(new Uri("https://image.tmdb.org/t/p/w500/a.jpg"))); // an outside picture: as before
			Assert.Null(SiloPictures.KeyOf("https://image.tmdb.org/t/p/w500/a.jpg"));
		}

		// on Jellyfin nothing is Silo's, whatever the keeper heard
		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
		{
			Assert.Null(SiloPictures.Bitmap(known));
			Assert.Null(SiloPictures.Bytes(known));
			Assert.Null(SiloPictures.KeyOf(known.OriginalString));
			Assert.Null(SiloPictures.Bitmap(new Uri($"{Server}/Items/{Film}/Images/Primary?fillHeight=302&tag=t")));
		}
	}

	[Fact]
	public void SeasonStillsAskedAhead_AreRememberedByThePicture_NotItsSignature()
	{
		var store = new Store(Signed1);
		using var keeper = Keeper(store);
		using var keeping = ServerImages.KeeperForTests(keeper);
		using var art = ServerImages.SiloForTests(store);
		using var silo = SessionInfo.KindForTests(ServerSessionKind.Silo);
		var episode = new BaseItemDto { Id = Film, Type = BaseItemDto_Type.Episode, IndexNumber = 1, ImageTags = new BaseItemDto_ImageTags() };
		episode.ImageTags.AdditionalData["Thumb"] = "t";
		var asked = new HashSet<string>();
		var order = new Queue<string>();
		// as ItemArtwork.ThumbPath asks it on a server at Server (SessionInfo.BaseUrl, which tests running beside this one set)
		string? Still(BaseItemDto e) => keeper.Find(store, Server, e.Id!.Value, "Thumb", "t", 400);
		string KeyOf(string url) => SiloPictures.KeyOf(url) ?? url;

		var first = StillsAhead.Plan([episode], Still, Server, asked, order, StillsAhead.MostPerSeason, StillsAhead.MostRemembered, KeyOf);
		Assert.Equal([Server + Signed1], first);

		store.Url = Signed2; // the season read again: its stills signed again
		Assert.Empty(StillsAhead.Plan([episode], Still, Server, asked, order, StillsAhead.MostPerSeason, StillsAhead.MostRemembered, KeyOf));
		Assert.Single(asked);

		// as before 1.11 (no key: the URL), a new signature would have been asked again
		var byUrl = new HashSet<string>();
		var urls = new Queue<string>();
		store.Url = Signed1;
		StillsAhead.Plan([episode], Still, Server, byUrl, urls, StillsAhead.MostPerSeason, StillsAhead.MostRemembered);
		store.Url = Signed2;
		Assert.Single(StillsAhead.Plan([episode], Still, Server, byUrl, urls, StillsAhead.MostPerSeason, StillsAhead.MostRemembered));
	}

	[Fact]
	public void AShownPictureThatFailed_GivesWayToTheSamePictureSignedAgain()
	{
		// review m3: Keep (the item pages' backdrop and logo, the heroes) keeps what is shown when the next is the same picture; a
		// shown Silo picture that failed (empty: its link had expired) must not stay over the freshly signed one
		Assert.False(SiloPictures.StillTheSame(samePicture: true, shownPixelWidth: 0, SiloPictures.Filling.Failed));
		Assert.True(SiloPictures.StillTheSame(samePicture: true, shownPixelWidth: 0, SiloPictures.Filling.Loading));  // still coming
		Assert.True(SiloPictures.StillTheSame(samePicture: true, shownPixelWidth: 1920, SiloPictures.Filling.Shown));
		Assert.False(SiloPictures.StillTheSame(samePicture: false, shownPixelWidth: 1920, SiloPictures.Filling.Shown)); // another picture
	}

	// ---- every place that makes a picture from an address asks SiloPictures first ----

	private static string UiFolder()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, "ui", "FluentFin");
			if (File.Exists(Path.Combine(candidate, "App.xaml.cs")))
			{
				return candidate;
			}
		}

		throw new DirectoryNotFoundException("ui\\FluentFin");
	}

	// the places that make a picture from an address and may not ask (each with why)
	private static readonly (string File, string Line)[] NotSilos =
	[
		("Services\\SiloPictures.cs", "var bitmap = new BitmapImage();"),                 // SiloPictures' own
		("Dialogs\\Views\\EditMetadataDialog.xaml.cs", "=> new BitmapImage();"),          // no address
		("Converters\\Converters.cs", "return new BitmapImage(new Uri(uri));"),           // a text address: the dashboard's icons (Jellyfin administrators)
		("Controls\\MpvPlayerControls.xaml.cs", "UriSource = preview.Sheet,"),            // the seek bar's trickplay sheets (S5: signed with the play's plan)
		("Services\\SiloPictures.cs", ": shown.UriSource == next.UriSource;"),             // a comparison
	];

	[Fact]
	public void EveryPictureMadeFromAnAddress_AsksSiloPicturesFirst()
	{
		var root = UiFolder();
		var missing = new List<string>();
		foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
		{
			var relative = Path.GetRelativePath(root, file);
			if (relative.StartsWith("obj", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("bin", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			var lines = File.ReadAllLines(file);
			for (var i = 0; i < lines.Length; i++)
			{
				if (!Regex.IsMatch(lines[i], @"new BitmapImage\b|\bUriSource\s*=|RandomAccessStreamReference\.CreateFromUri"))
				{
					continue;
				}

				var near = string.Join("\n", lines[Math.Max(0, i - 4)..(i + 1)]);
				if (near.Contains("SiloPictures.", StringComparison.Ordinal)
					|| NotSilos.Any(x => relative.Equals(x.File, StringComparison.OrdinalIgnoreCase) && lines[i].Contains(x.Line, StringComparison.Ordinal)))
				{
					continue;
				}

				missing.Add($"{relative}:{i + 1}: {lines[i].Trim()}");
			}
		}

		Assert.True(missing.Count == 0, "a picture made from an address without asking SiloPictures first (a Silo picture would load through WinINet, "
			+ "by its signature, and break when it expires):\n" + string.Join("\n", missing));
	}

	[Fact]
	public void LoadingImage_AsksSiloPictures_ForAnAddressItIsGiven()
	{
		var code = File.ReadAllText(Path.Combine(UiFolder(), "Controls", "LoadingImage.cs"));
		Assert.Contains("override Task<Microsoft.UI.Xaml.Media.ImageSource> ProvideCachedResourceAsync(Uri imageUri, CancellationToken token)", code);
		Assert.Contains("Services.SiloPictures.Bitmap(imageUri)", code);
		Assert.Contains("base.ProvideCachedResourceAsync(imageUri, token)", code);
		Assert.Contains("<Setter Property=\"IsCacheEnabled\" Value=\"True\" />", File.ReadAllText(Path.Combine(UiFolder(), "Styles", "ImageEx.xaml")));
	}
}
