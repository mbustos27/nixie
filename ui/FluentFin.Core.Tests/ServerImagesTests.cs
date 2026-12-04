using System.Globalization;
using FluentFin.Core.Journal;
using FluentFin.Core.ViewModels;
using Flurl;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): every image URL comes from <see cref="ServerImages"/>. On Jellyfin it is byte for byte the URL each call site made
/// before 1.11: each test below holds a call site's shape against that site's pre-1.11 code (the <c>Before</c> functions, copied as they
/// were), over addresses with a sub-path and a "/" at the end, tags that need escaping, and fractional heights. On Silo it is the signed URL
/// Silo gave, or nothing. Revert check (2026-12-01): ServerImages' Jellyfin query with <c>tag</c> before <c>fillHeight</c> failed
/// <see cref="TheCards_AsBefore"/> and <see cref="TheHero_AsBefore"/>; restored, they pass.
/// </summary>
public sealed class ServerImagesTests
{
	private static readonly string[] Addresses = ["http://srv:8096", "http://srv:8096/", "https://host.example/jellyfin/", "https://host.example:8920/sub/path"];
	private static readonly string?[] Tags = [null, "", "abc123", "a b&c/d+e%=?"];
	private static readonly double[] Heights = [300, 450.5, 0.333, 252];
	private static readonly Guid Id = Guid.Parse("a1b2c3d4-0000-1111-2222-333344445555");
	private static readonly Guid Parent = Guid.Parse("0f0f0f0f-9999-8888-7777-666655554444");

	// ---- the pre-1.11 code of each call site, as it was ----

	private static class Before
	{
		// BaseItemDtoConverters.GetImage(BaseItemPerson, height)
		public static string Person(string baseUrl, Guid? id, double height) =>
			baseUrl.AppendPathSegment($"/Items/{id}/Images/Primary").SetQueryParam("fillHeight", height).ToUri().OriginalString;

		// BaseItemDtoConverters.GetImage(VirtualFolderInfo), JellyfinVirtualFolderImageConverter
		public static string Folder(string baseUrl, string? itemId) => baseUrl.AppendPathSegment($"/Items/{itemId}/Images/Primary").ToUri().OriginalString;

		// BaseItemDtoConverters.GetImage(BaseItemDto, type, height), after it picked the id and the tag
		public static string Card(string baseUrl, Guid id, ImageType imageType, double height, string tag)
		{
			var uri = baseUrl.AppendPathSegment($"/Items/{id}/Images/{imageType}");
			if (height is { } h)
			{
				uri.SetQueryParam("fillHeight", h);
			}

			if (!string.IsNullOrEmpty(tag))
			{
				uri.SetQueryParam("tag", tag);
			}

			return uri.ToUri().OriginalString;
		}

		// ItemArtwork.Url
		public static string Artwork(Guid owner, string kind, string tag, int maxWidth) =>
			$"/Items/{owner:D}/Images/{kind}?tag={Uri.EscapeDataString(tag)}&maxWidth={maxWidth.ToString(CultureInfo.InvariantCulture)}";

		// HeroSlide.BackdropUri, LogoUri
		public static string Hero(string baseUrl, Guid? id, string kind, int width, string? tag) =>
			baseUrl.AppendPathSegment($"/Items/{id}/Images/{kind}").SetQueryParam("fillWidth", width).SetQueryParam("tag", tag).ToUri().OriginalString;

		// CinematicArtwork.StillPath
		public static string Still(Guid item, string kind, string tag, int maxWidth) =>
			string.Create(CultureInfo.InvariantCulture, $"/Items/{item:D}/Images/{kind}?tag={Uri.EscapeDataString(tag)}&maxWidth={maxWidth}");

		// JournalImages.Primary
		public static string Journal(string serverUrl, Guid id, string? tag, int height)
		{
			var url = serverUrl.AppendPathSegments("Items", id.ToString("N"), "Images", "Primary").SetQueryParam("fillHeight", height);
			if (!string.IsNullOrEmpty(tag))
			{
				url.SetQueryParam("tag", tag);
			}

			return url.ToString();
		}
	}

	// ---- Jellyfin: byte for byte ----

	[Fact]
	public void APersonsAndAFoldersPicture_AsBefore()
	{
		foreach (var address in Addresses)
		{
			foreach (var height in Heights)
			{
				// BaseItemDtoConverters.GetImage(BaseItemPerson): ItemImage(SessionInfo.BaseUrl, personDto.Id?.ToString(), "Primary", fillHeight: height)
				Assert.Equal(Before.Person(address, Id, height), ServerImages.ItemImage(address, ((Guid?)Id)?.ToString(), "Primary", fillHeight: height)!.OriginalString);
				Assert.Equal(Before.Person(address, null, height), ServerImages.ItemImage(address, ((Guid?)null)?.ToString(), "Primary", fillHeight: height)!.OriginalString);
			}

			foreach (var folder in new[] { Id.ToString("N"), "f00d", null })
			{
				// GetImage(VirtualFolderInfo) and the folder converter: ItemImage(baseUrl, info.ItemId, "Primary")
				Assert.Equal(Before.Folder(address, folder), ServerImages.ItemImage(address, folder, "Primary")!.OriginalString);
			}
		}
	}

	[Fact]
	public void TheCards_AsBefore()
	{
		foreach (var address in Addresses)
		{
			foreach (var type in new[] { ImageType.Primary, ImageType.Backdrop, ImageType.Thumb, ImageType.Logo })
			{
				foreach (var height in Heights)
				{
					foreach (var tag in Tags.Select(x => x ?? ""))
					{
						// GetImage(BaseItemDto, type, height): ItemImage(SessionInfo.BaseUrl, id.ToString(), imageType.ToString(), fillHeight: height, tag: empty ? null : tag)
						var now = ServerImages.ItemImage(address, Id.ToString(), type.ToString(), fillHeight: height, tag: string.IsNullOrEmpty(tag) ? null : tag);
						Assert.Equal(Before.Card(address, Id, type, height, tag), now!.OriginalString);
					}
				}
			}
		}
	}

	[Fact]
	public void TheItemPagesArtwork_AsBefore()
	{
		foreach (var tag in Tags.Where(x => !string.IsNullOrEmpty(x)).Cast<string>())
		{
			foreach (var width in new[] { 1920, 600, 1 })
			{
				var film = new BaseItemDto { Id = Id, Type = BaseItemDto_Type.Movie, ImageTags = new BaseItemDto_ImageTags(), BackdropImageTags = [tag] };
				film.ImageTags.AdditionalData["Logo"] = tag;
				film.ImageTags.AdditionalData["Thumb"] = tag;
				Assert.Equal(Before.Artwork(Id, "Backdrop", tag, width), ItemArtwork.BackdropPath(film, width));
				Assert.Equal(Before.Artwork(Id, "Logo", tag, width), ItemArtwork.LogoPath(film, width));
				Assert.Equal(Before.Artwork(Id, "Thumb", tag, width), ItemArtwork.ThumbPath(film, width));

				// an episode: its series' backdrop and logo
				var episode = new BaseItemDto { Id = Id, Type = BaseItemDto_Type.Episode, ParentBackdropItemId = Parent, ParentBackdropImageTags = [tag], ParentLogoItemId = Parent, ParentLogoImageTag = tag };
				Assert.Equal(Before.Artwork(Parent, "Backdrop", tag, width), ItemArtwork.BackdropPath(episode, width));
				Assert.Equal(Before.Artwork(Parent, "Logo", tag, width), ItemArtwork.LogoPath(episode, width));

				var person = new BaseItemPerson { Id = Id, PrimaryImageTag = tag };
				Assert.Equal(Before.Artwork(Id, "Primary", tag, width), ItemArtwork.PersonPath(person, width));
			}
		}
	}

	[Fact]
	public void TheHero_AsBefore()
	{
		foreach (var address in Addresses)
		{
			foreach (var tag in Tags.Select(x => x ?? ""))
			{
				var slide = new HeroSlide(new BaseItemDto { Id = Id }, "Heat", "", "", false, Id, tag, Parent, string.IsNullOrEmpty(tag) ? "logo" : tag);
				Assert.Equal(Before.Hero(address, Id, "Backdrop", 1920, tag), slide.BackdropUri(address, 1920)!.OriginalString);
				Assert.Equal(Before.Hero(address, Parent, "Logo", 600, slide.LogoTag), slide.LogoUri(address, 600)!.OriginalString);
			}
		}
	}

	[Fact]
	public void TheCinematicStills_AsBefore()
	{
		foreach (var tag in Tags.Where(x => !string.IsNullOrEmpty(x)).Cast<string>())
		{
			var film = new BaseItemDto { Id = Id, Type = BaseItemDto_Type.Movie, ImageTags = new BaseItemDto_ImageTags(), BackdropImageTags = [tag] };
			Assert.Equal(Before.Still(Id, "Backdrop", tag, 640), CinematicArtwork.StillPath(film, 640));
			film.ImageTags.AdditionalData["Thumb"] = tag;
			Assert.Equal(Before.Still(Id, "Thumb", tag, 640), CinematicArtwork.StillPath(film, 640));
		}
	}

	[Fact]
	public void TheJournalsPictures_AsBefore()
	{
		foreach (var address in Addresses)
		{
			foreach (var tag in Tags)
			{
				var still = new DiaryEntry { ItemId = Id, ImageTag = "still", SeriesId = Parent, SeriesImageTag = tag };
				Assert.Equal(Before.Journal(address, Id, "still", 180), JournalImages.ForEntry(address, still, 180));
				var poster = still with { ImageTag = null };
				Assert.Equal(Before.Journal(address, Parent, tag, 180), JournalImages.ForEntry(address, poster, 180));
			}
		}
	}

	[Fact]
	public void APath_IsJoinedAsBefore_AndAnAbsoluteUrl_IsTakenAsItIs()
	{
		foreach (var address in Addresses)
		{
			var path = Before.Artwork(Id, "Backdrop", "t", 400);
			Assert.Equal(ServerAddress.Join(address, path), ServerImages.Resolve(address, path));
			Assert.False(ServerImages.IsAbsolute(path));
		}

		Assert.Equal("https://cdn.example/art/w500.webp?exp=1&sig=x", ServerImages.Resolve("http://srv:8090", "https://cdn.example/art/w500.webp?exp=1&sig=x")!.OriginalString);
		Assert.True(ServerImages.IsAbsolute("https://cdn.example/a.webp"));
		Assert.Null(ServerImages.Resolve("http://srv", null));
	}

	// ---- Silo: the signed URL Silo gave, never a path Nixie makes ----

	private sealed class Signed(Dictionary<(Guid, string), string> urls) : ISiloArtwork
	{
		public List<(Guid Owner, string Kind, string? Tag, int Width)> Asked { get; } = [];

		public string? Find(Guid owner, string kind, string? tag, int width)
		{
			Asked.Add((owner, kind, tag, width));
			return urls.GetValueOrDefault((owner, kind));
		}
	}

	private const string Poster = "/api/v2/artwork/tmdb/movies/603/poster/w500.abc.webp?exp=1796270400&sig=N-9GS9mM5PZA";
	private const string Backdrop = "https://cdn.example/api/v2/artwork/tmdb/movies/603/backdrop/w1920.def.webp?exp=1796270400&sig=Q";

	[Fact]
	public void OnSilo_EverySite_IsTheSignedUrl_OrNothing()
	{
		var signed = new Signed(new() { [(Id, "Primary")] = Poster, [(Parent, "Backdrop")] = Backdrop });
		using var kind = SessionInfo.KindForTests(ServerSessionKind.Silo);
		using var art = ServerImages.SiloForTests(signed);
		const string silo = "http://127.0.0.1:8290";

		Assert.Equal(silo + Poster, ServerImages.ItemImage(silo, Id.ToString(), "Primary", fillHeight: 300, tag: "p")!.OriginalString);
		Assert.Equal(Backdrop, ServerImages.ItemImage(silo, Parent.ToString(), "Backdrop", fillWidth: 1920, tag: "b")!.OriginalString);
		Assert.Null(ServerImages.ItemImage(silo, Id.ToString(), "Logo", fillWidth: 600, tag: "l")); // none known
		Assert.Null(ServerImages.ItemImage(silo, "not-a-guid", "Primary"));
		Assert.Equal(Poster, ServerImages.ItemImagePath(Id, "Primary", "p", 500));
		Assert.Equal(silo + Poster, ServerImages.JournalPrimary(silo, Id, "p", 180));
		Assert.Contains((Id, "Primary", (string?)"p", 300), signed.Asked);
		Assert.Contains((Parent, "Backdrop", (string?)"b", 1920), signed.Asked);

		// the pages' own: a backdrop of the series, a missing Thumb tries the Primary, a missing still tries the series' poster
		var episode = new BaseItemDto { Id = Id, Type = BaseItemDto_Type.Episode, ImageTags = new BaseItemDto_ImageTags(), ParentBackdropItemId = Parent, ParentBackdropImageTags = ["b"] };
		episode.ImageTags.AdditionalData["Thumb"] = "t";
		episode.ImageTags.AdditionalData["Primary"] = "p";
		Assert.Equal(Backdrop, ItemArtwork.BackdropPath(episode, 1920));
		Assert.Equal(Poster, ItemArtwork.ThumbPath(episode, 400));
		Assert.Null(ItemArtwork.LogoPath(episode, 600));
		Assert.False(ItemArtwork.HasLogo(episode));
		Assert.Equal(silo + Poster, JournalImages.ForEntry(silo, new DiaryEntry { ItemId = Guid.NewGuid(), ImageTag = "still", SeriesId = Id, SeriesImageTag = "p" }, 180));
		Assert.Equal(Poster, CinematicArtwork.StillPath(new BaseItemDto { Id = Id, Type = BaseItemDto_Type.Movie, ImageTags = episode.ImageTags }, 640));

		// the signed URL as it is: no Jellyfin path, no token added
		var hero = new HeroSlide(new BaseItemDto { Id = Id }, "Heat", "", "", false, Parent, "b", null, null);
		Assert.Equal(Backdrop, hero.BackdropUri(silo, 1920)!.OriginalString);
		Assert.Null(hero.LogoUri(silo, 600));
	}

	[Fact]
	public void OnSilo_WithNoSignedUrlKnown_ThereIsNoPicture()
	{
		using var kind = SessionInfo.KindForTests(ServerSessionKind.Silo);
		var film = new BaseItemDto { Id = Id, Type = BaseItemDto_Type.Movie, ImageTags = new BaseItemDto_ImageTags(), BackdropImageTags = ["b"] };
		film.ImageTags.AdditionalData["Primary"] = "p";
		Assert.Null(ItemArtwork.BackdropPath(film, 1920));
		Assert.Null(CinematicArtwork.StillPath(film, 640));
		Assert.Null(ServerImages.ItemImage("http://127.0.0.1:8290", Id.ToString(), "Primary", fillHeight: 300, tag: "p"));
	}

	[Fact]
	public async Task TheKind_ForATest_IsItsFlowsOnly()
	{
		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			// what the code under test starts sees it, sets included
			Assert.Equal(ServerSessionKind.Silo, await Task.Run(() => SessionInfo.Kind));
			await Task.Run(() => SessionInfo.Kind = ServerSessionKind.Jellyfin);
			Assert.Equal(ServerSessionKind.Jellyfin, SessionInfo.Kind);
			SessionInfo.Kind = ServerSessionKind.Silo;

			// another flow (a test beside this one) sees the app's own kind, untouched
			Task<ServerSessionKind> beside;
			using (ExecutionContext.SuppressFlow())
			{
				beside = Task.Run(() => SessionInfo.Kind);
			}

			Assert.Equal(ServerSessionKind.Jellyfin, await beside);
		}

		Assert.Equal(ServerSessionKind.Jellyfin, SessionInfo.Kind);
	}

	// ---- every call site goes through the helper ----

	private static string FindUp(params string[] parts)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine([dir.FullName, .. parts]);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(Path.Combine(parts));
	}

	[Fact]
	public void NoCodeOutsideTheHelper_BuildsAnImagePath()
	{
		var ui = Path.GetDirectoryName(FindUp("ui", "FluentFin.sln"))!;
		var offenders = new List<string>();
		foreach (var project in new[] { "FluentFin", "FluentFin.Core", "FluentFin.Plugins", "FluentFin.UI.Core" })
		{
			foreach (var file in Directory.EnumerateFiles(Path.Combine(ui, project), "*.cs", SearchOption.AllDirectories))
			{
				var name = Path.GetFileName(file);
				if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
					|| file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
					|| name == "ServerImages.cs" || name.StartsWith("JellyfinClient", StringComparison.Ordinal))
				{
					continue;
				}

				foreach (var (line, number) in File.ReadLines(file).Select((x, i) => (x, i + 1)))
				{
					var code = line.TrimStart();
					if (!code.StartsWith("//", StringComparison.Ordinal) && (code.Contains("/Images/", StringComparison.Ordinal) || code.Contains("\"Images\"", StringComparison.Ordinal)))
					{
						offenders.Add($"{Path.GetRelativePath(ui, file)}:{number}");
					}
				}
			}
		}

		Assert.Empty(offenders);
	}
}
