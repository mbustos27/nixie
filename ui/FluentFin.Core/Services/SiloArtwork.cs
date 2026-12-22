using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S2): the signed picture URLs the catalog's answers carry (<c>poster_url</c>, <c>backdrop_url</c>, <c>logo_url</c>,
/// <c>still_url</c>, <c>photo_url</c>…), noted under the Guid of the picture's owner and its kind (<c>Primary</c>, <c>Backdrop</c>,
/// <c>Logo</c>, <c>Thumb</c>, <c>Banner</c>), for <see cref="ServerImages"/> to find (<see cref="ISiloArtwork"/>). A URL is kept exactly
/// as Silo gave it: never built, never given a token.
/// <list type="bullet">
/// <item><b>The tag</b> (what <c>ImageTags</c> carry) is a hash of the URL's path with its size step left out (<c>w500</c>, <c>w1920</c>,
/// <c>original</c>): the same picture at another size, or signed again, has the same tag; a new picture has a new one.</item>
/// <item><b>The size:</b> Silo's path names its width (<c>/poster/w500.…</c>); <see cref="Find"/> answers the narrowest one at least as
/// wide as asked, else the widest kept (a list's medium pictures, a detail page's large ones).</item>
/// <item><b>Bounded:</b> two generations of at most <see cref="GenerationMost"/> owner pictures each; a picture found in the older one
/// comes forward, the rest are dropped when the newer one fills (the next read of their page notes them again).</item>
/// </list>
/// Signed URLs expire; S9 keeps them fresh. Thread-safe.
/// </summary>
public sealed partial class SiloArtwork : ISiloArtwork
{
	/// <summary>The most owner pictures (an owner and a kind) one generation keeps.</summary>
	public const int GenerationMost = 150_000;

	/// <summary>The most URLs one owner picture keeps (sizes and older pictures together).</summary>
	public const int SizesMost = 8;

	// a picture's sizes: (width, tag, url); width int.MaxValue for an original or a path that names none
	private sealed record Sized(int Width, string Tag, string Url);

	// one owner picture's URLs, newest first
	private sealed class Entry
	{
		private readonly Lock _gate = new();
		private List<Sized> _sizes = [];

		public List<Sized> Sizes
		{
			get
			{
				lock (_gate)
				{
					return _sizes;
				}
			}
		}

		// one URL per tag and width: a newer signature replaces the older one; the newest goes first (a new picture's tag is the one Find
		// answers without a tag), at most SizesMost kept
		public void Add(Sized sized)
		{
			lock (_gate)
			{
				var sizes = _sizes.Where(x => !(x.Tag == sized.Tag && x.Width == sized.Width)).ToList();
				sizes.Insert(0, sized);
				_sizes = sizes.Count > SizesMost ? sizes[..SizesMost] : sizes;
			}
		}
	}

	private ConcurrentDictionary<(Guid Owner, string Kind), Entry> _now = new();
	private ConcurrentDictionary<(Guid Owner, string Kind), Entry> _before = new();
	private readonly Lock _rolling = new();

	/// <summary>How many owner pictures are kept now (both generations).</summary>
	public int Count => _now.Count + _before.Count;

	/// <summary>
	/// Keeps <paramref name="url"/> as <paramref name="owner"/>'s picture of <paramref name="kind"/>; its tag. Null (nothing kept) for an
	/// empty URL or no owner.
	/// </summary>
	public string? Note(Guid owner, string kind, string? url)
	{
		if (owner == Guid.Empty || string.IsNullOrWhiteSpace(url))
		{
			return null;
		}

		var tag = TagOf(url);
		var width = WidthOf(url);
		EntryFor(owner, kind, create: true)!.Add(new Sized(width, tag, url));
		return tag;
	}

	/// <summary>The tag of the picture <paramref name="owner"/> has of <paramref name="kind"/> (the newest noted); null when none.</summary>
	public string? TagOf(Guid owner, string kind)
	{
		return EntryFor(owner, kind, create: false)?.Sizes is { Count: > 0 } sizes ? sizes[0].Tag : null;
	}

	/// <inheritdoc/>
	public string? Find(Guid owner, string kind, string? tag, int width)
	{
		if (EntryFor(owner, kind, create: false)?.Sizes is not { Count: > 0 } sizes)
		{
			return null;
		}

		// the tag asked for when it is known; else the newest picture (a tag from an older read: the picture changed since)
		var newest = sizes[0].Tag;
		var pick = tag is not null && sizes.Any(x => x.Tag == tag) ? tag : newest;
		var same = sizes.Where(x => x.Tag == pick).OrderBy(x => x.Width).ToList();
		return (width > 0 ? same.FirstOrDefault(x => x.Width >= width) : null)?.Url ?? same[^1].Url;
	}

	/// <summary>1.21: up to <paramref name="most"/> pictures' URLs, the widest known of each owner: something the server already serves, for the speed check.</summary>
	public IReadOnlyList<string> SomeUrls(int most) =>
		[.. _now.Values.Concat(_before.Values).Select(e => e.Sizes.MaxBy(s => s.Width)).OfType<Sized>().OrderByDescending(s => s.Width).Select(s => s.Url).Distinct(StringComparer.Ordinal).Take(most)];

	/// <summary>1.21: up to <paramref name="most"/> of the titles and people whose pictures are kept, for the speed check.</summary>
	public IReadOnlyList<Guid> SomeOwners(int most) => [.. _now.Keys.Concat(_before.Keys).Select(x => x.Owner).Distinct().Take(most)];

	/// <summary>Everything is forgotten (another sign-in).</summary>
	public void Clear()
	{
		lock (_rolling)
		{
			_now = new();
			_before = new();
		}
	}

	private Entry? EntryFor(Guid owner, string kind, bool create)
	{
		var key = (owner, kind);
		var now = _now;
		if (now.TryGetValue(key, out var found))
		{
			return found;
		}

		if (_before.TryRemove(key, out var older))
		{
			now[key] = older; // found again: kept forward
			Roll();
			return older;
		}

		if (!create)
		{
			return null;
		}

		var made = now.GetOrAdd(key, _ => new Entry());
		Roll();
		return made;
	}

	private void Roll()
	{
		if (_now.Count < GenerationMost)
		{
			return;
		}

		lock (_rolling)
		{
			if (_now.Count >= GenerationMost)
			{
				_before = _now;
				_now = new();
			}
		}
	}

	/// <summary>
	/// A picture's tag: the first 16 hex digits of SHA-256 over its URL's path with the size step taken out, so the same picture at another
	/// size or with another signature has the same one.
	/// </summary>
	public static string TagOf(string url)
	{
		var path = url;
		var query = path.IndexOfAny(['?', '#']);
		if (query >= 0)
		{
			path = path[..query];
		}

		if (Uri.TryCreate(path, UriKind.Absolute, out var absolute))
		{
			path = absolute.AbsolutePath;
		}

		path = SizeStep().Replace(path, "/");
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..16];
	}

	/// <summary>The width a picture's path names (<c>/w500.</c>); <see cref="int.MaxValue"/> for an original or none named.</summary>
	public static int WidthOf(string url)
	{
		var query = url.IndexOfAny(['?', '#']);
		var path = query >= 0 ? url[..query] : url;
		return SizeStep().Match(path) is { Success: true } m && m.Groups[1].Success
			&& int.TryParse(m.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var w) && w > 0 ? w : int.MaxValue;
	}

	// "/w500." or "/original." in an artwork path
	[GeneratedRegex(@"/(?:w(\d{1,5})|original)(?=\.)")]
	private static partial Regex SizeStep();
}
