using System.Globalization;
using Flurl;

namespace FluentFin.Core;

/// <summary>
/// Nixie 1.11 (silo, S0): Silo's side of <see cref="ServerImages"/>: the signed URL of a picture. Silo hands every picture's URL out signed
/// and expiring with each answer (<c>poster_url</c>, <c>backdrop_url</c>…); Nixie never builds one and never adds a token to one. The
/// catalog's mappers (S2) note each URL they map under the Guid of the picture's owner and its kind, and S9 keeps them fresh.
/// </summary>
public interface ISiloArtwork
{
	/// <summary>
	/// The signed URL of <paramref name="owner"/>'s picture of <paramref name="kind"/> (<c>Primary</c>, <c>Backdrop</c>, <c>Logo</c>,
	/// <c>Thumb</c>), the one tagged <paramref name="tag"/> when given, about <paramref name="width"/> pixels wide (0: any): absolute, or
	/// root-relative (<c>/api/v2/artwork/…</c>) on the server's address. Null when none is known.
	/// </summary>
	string? Find(Guid owner, string kind, string? tag, int width);
}

/// <summary>
/// Nixie 1.11 (silo, S9): the caches' keeper of Silo's signed URLs (<see cref="Services.SiloArtKeeper"/>). <see cref="ServerImages"/> asks it
/// in place of <paramref name="store"/> alone: it hears every URL the store finds (so the picture is cached by its stable address, and an
/// expired one is signed again), and may answer one the store doesn't have this run (a saved page's picture, by its unsigned address).
/// </summary>
public interface ISiloArtworkKeeper
{
	/// <summary>
	/// As <see cref="ISiloArtwork.Find"/> on <paramref name="store"/>, for a picture drawn on the server at <paramref name="baseUrl"/> (a
	/// root-relative URL is joined to it).
	/// </summary>
	string? Find(ISiloArtwork store, string? baseUrl, Guid owner, string kind, string? tag, int width);

	/// <summary>1.21.1: whether the picture can be drawn with no read of its title: its file is on this PC, or its saved address needs no signature.</summary>
	bool HasSaved(string? baseUrl, Guid owner, string kind, string? tag) => false;
}

/// <summary>1.11 (S0): no Silo picture is known yet (until S2 notes them): every one is null, so a card shows its blur hash or its title.</summary>
public sealed class NoSiloArtwork : ISiloArtwork
{
	public static NoSiloArtwork Instance { get; } = new();

	public string? Find(Guid owner, string kind, string? tag, int width) => null;
}

/// <summary>
/// Nixie 1.11 (silo, S0): the one place Nixie makes an image's URL, for the session's kind (<see cref="SessionInfo.Kind"/>).
/// <list type="bullet">
/// <item><b>Jellyfin:</b> exactly the URL each call site built before 1.11, byte for byte (ServerImagesTests holds every shape): the
/// server's <c>/Items/{id}/Images/{kind}</c> with the call site's own query.</item>
/// <item><b>Silo:</b> the picture's signed URL as Silo gave it (<see cref="Silo"/>), never a path Nixie makes and never a token added.
/// None known: null (the card shows its blur hash or its title).</item>
/// </list>
/// The call sites (docs\SILO-NATIVE.md "Images"): the cards' and pages' pictures (<c>BaseItemDtoConverters</c>: an item's, a person's, a
/// library folder's; the library folder converter), <see cref="ItemArtwork"/> (backdrop, logo, wide picture, person), Home's hero (backdrop,
/// logo), the Cinematic theme's stills, the Journal's pictures, and the editor's <c>IJellyfinClient.GetImage</c> on Silo.
/// </summary>
public static class ServerImages
{
	/// <summary>Silo's signed URLs (S2 sets its own; until then none is known).</summary>
	public static ISiloArtwork Silo
	{
		get => s_scopedSilo.Value ?? s_silo;
		set => s_silo = value ?? NoSiloArtwork.Instance;
	}

	private static ISiloArtwork s_silo = NoSiloArtwork.Instance;

	// tests: Silo's URLs of their own flow only (SessionInfo.KindForTests is the kind's)
	private static readonly AsyncLocal<ISiloArtwork?> s_scopedSilo = new();

	/// <summary>Tests: <see cref="Silo"/> is <paramref name="artwork"/> for this flow only, until the scope is disposed.</summary>
	internal static IDisposable SiloForTests(ISiloArtwork artwork)
	{
		var before = s_scopedSilo.Value;
		s_scopedSilo.Value = artwork;
		return new Restore(() => s_scopedSilo.Value = before);
	}

	private sealed class Restore(Action restore) : IDisposable
	{
		public void Dispose() => restore();
	}

	// 1.11 (silo, S9)
	/// <summary>
	/// Nixie 1.11 (silo, S9): the caches' keeper of Silo's signed URLs (the app sets <see cref="Services.SiloArtKeeper"/>); null: the store
	/// alone. Only Silo's side asks it.
	/// </summary>
	public static ISiloArtworkKeeper? Keeper
	{
		get => s_scopedKeeper.Value ?? s_keeper;
		set => s_keeper = value;
	}

	private static ISiloArtworkKeeper? s_keeper;
	private static readonly AsyncLocal<ISiloArtworkKeeper?> s_scopedKeeper = new();

	/// <summary>Tests: <see cref="Keeper"/> is <paramref name="keeper"/> for this flow only, until the scope is disposed.</summary>
	internal static IDisposable KeeperForTests(ISiloArtworkKeeper keeper)
	{
		var before = s_scopedKeeper.Value;
		s_scopedKeeper.Value = keeper;
		return new Restore(() => s_scopedKeeper.Value = before);
	}

	// Silo's signed URL of a picture: the keeper's answer when there is one, else the store's
	private static string? FindSilo(string? baseUrl, Guid owner, string kind, string? tag, int width) =>
		Keeper is { } keeper ? keeper.Find(Silo, baseUrl, owner, kind, tag, width) : Silo.Find(owner, kind, tag, width);
	// end 1.11 (silo, S9)

	// the kind the URLs follow: the session's
	private static bool OnSilo => SessionInfo.Kind == ServerSessionKind.Silo;

	/// <summary>
	/// An item's picture on the server at <paramref name="baseUrl"/>: <c>/Items/{owner}/Images/{kind}</c>, then <c>fillHeight</c>,
	/// <c>fillWidth</c> and <c>tag</c>, each only when not null (the cards, the hero, the folders; an empty tag is set, as the hero always
	/// set its own). <paramref name="owner"/> as the call site writes it (a Guid's default form, or a library folder's id). On Silo: the
	/// signed URL, or null.
	/// </summary>
	public static Uri? ItemImage(string baseUrl, string? owner, string kind, double? fillHeight = null, int? fillWidth = null, string? tag = null)
	{
		if (OnSilo)
		{
			return SiloUri(baseUrl, Guid.TryParse(owner, out var id) ? id : null, kind, string.IsNullOrEmpty(tag) ? null : tag,
				fillWidth ?? (fillHeight is { } h ? (int)Math.Ceiling(h) : 0));
		}

		var url = baseUrl.AppendPathSegment($"/Items/{owner}/Images/{kind}");
		if (fillHeight is { } height)
		{
			url.SetQueryParam("fillHeight", height);
		}

		if (fillWidth is { } width)
		{
			url.SetQueryParam("fillWidth", width);
		}

		if (tag is not null)
		{
			url.SetQueryParam("tag", tag);
		}

		return url.ToUri();
	}

	/// <summary>
	/// An item's picture as a path on the server (<see cref="ItemArtwork"/>, the Cinematic stills):
	/// <c>/Items/{owner}/Images/{kind}?tag=…&amp;maxWidth=…</c>, joined to the address where it is drawn (<see cref="Resolve"/>). On Silo:
	/// the signed URL as Silo gave it (root-relative or absolute), or null.
	/// </summary>
	public static string? ItemImagePath(Guid owner, string kind, string tag, int maxWidth) => OnSilo
		? FindSilo(SessionInfo.BaseUrl, owner, kind, string.IsNullOrEmpty(tag) ? null : tag, maxWidth) // 1.11 (S9): the keeper's; joined to SessionInfo.BaseUrl where drawn
		: string.Create(CultureInfo.InvariantCulture, $"/Items/{owner:D}/Images/{kind}?tag={Uri.EscapeDataString(tag)}&maxWidth={maxWidth}");

	/// <summary>
	/// The Journal's picture: <c>Items/{id N}/Images/Primary?fillHeight=…</c> and the tag when given, as text. On Silo: the signed URL
	/// (absolute), or null.
	/// </summary>
	public static string? JournalPrimary(string serverUrl, Guid id, string? tag, int height)
	{
		if (OnSilo)
		{
			return SiloUri(serverUrl, id, "Primary", string.IsNullOrEmpty(tag) ? null : tag, height)?.ToString();
		}

		var url = serverUrl.AppendPathSegments("Items", id.ToString("N"), "Images", "Primary").SetQueryParam("fillHeight", height);
		if (!string.IsNullOrEmpty(tag))
		{
			url.SetQueryParam("tag", tag);
		}

		return url.ToString();
	}

	/// <summary>
	/// A picture's path from <see cref="ItemImagePath"/> on the server at <paramref name="baseUrl"/>: an absolute URL (Silo may give one)
	/// as it is, else joined as every path is (<see cref="ServerAddress.Join"/>). Null when either is missing.
	/// </summary>
	public static Uri? Resolve(string? baseUrl, string? pathOrUrl) =>
		pathOrUrl is not null && IsAbsoluteWeb(pathOrUrl, out var absolute) ? absolute : ServerAddress.Join(baseUrl, pathOrUrl);

	/// <summary>
	/// Silo's side alone, whatever the session's kind (<see cref="Services.SiloClient"/>'s own): the signed URL of <paramref name="owner"/>'s
	/// picture on the server at <paramref name="baseUrl"/>, or null.
	/// </summary>
	public static Uri? SiloImage(string? baseUrl, Guid? owner, string kind, string? tag, int width) => SiloUri(baseUrl, owner, kind, string.IsNullOrEmpty(tag) ? null : tag, width);

	/// <summary>Whether a picture's path is an absolute web URL (a Silo picture's signed URL can be), to use as it is.</summary>
	public static bool IsAbsolute(string? pathOrUrl) => pathOrUrl is not null && IsAbsoluteWeb(pathOrUrl, out _);

	private static Uri? SiloUri(string? baseUrl, Guid? owner, string kind, string? tag, int width) =>
		owner is { } id && FindSilo(baseUrl, id, kind, tag, width) is { } signed ? Resolve(baseUrl, signed) : null; // 1.11 (S9): the keeper's

	private static bool IsAbsoluteWeb(string text, out Uri? uri) =>
		Uri.TryCreate(text, UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
