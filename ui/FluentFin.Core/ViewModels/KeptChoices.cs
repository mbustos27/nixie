using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12.3: one kept choice: whose (the user's id), where (the view) and what, on which server (<see cref="HomeCache.ServerKey"/>:
/// a choice saved before the server was kept has none, until its user's first read or save claims it for the server signed in then).
/// </summary>
public sealed record KeptChoice(string User, string View, string Value, string? Server = null);

/// <summary>
/// Nixie 1.12.3 (the restart sweep, 2026-12-07: choices Nixie forgot when it closed): the choices a user makes on a page that
/// outlive Nixie closing, kept on this PC per server, user and view in one setting (<see cref="Key"/>). Today each library's sort
/// (<see cref="LibrarySorts"/>) and each Collections See all grid's direction and order (<see cref="SortDirections.ForGrid"/>).
/// Built so more can join (1.13 keeps each library's filters here): a view is a short name ("library:{id:N}:sort"), its value a
/// short string its owner reads back. The newest <see cref="MostKept"/> are kept. A setting that can't be read is as if
/// nothing was kept, and is never saved over (a choice is the page's for the run then); a write that fails leaves the choice on the
/// page for this run. Without a settings service (tests) nothing
/// is kept.
/// </summary>
/// <remarks>
/// The server is part of the key (the review's Minor, 1.12.3): a native Silo library "1" has the same id on every Silo server
/// (<see cref="SiloIds"/>' numeric ids) and a profile's user id is made from its account and profile ids, so two Silo servers could
/// open each other's libraries in the other's sort. Choices kept before the key (no server) are read by the first server their user
/// reads or saves one on, and saved with its key then: once.
/// </remarks>
public static class KeptChoices
{
	public const string Key = "KeptChoices";

	/// <summary>How many choices are kept, the newest (a server, a user, a view and a value each).</summary>
	public const int MostKept = 500;

	private static readonly Lock s_lock = new();

	/// <summary>The value kept for the user's view on the server at <paramref name="serverUrl"/>, or null when none is.</summary>
	public static string? Read(ILocalSettingsService? settings, string? serverUrl, Guid user, string view)
	{
		if (settings is null || user == Guid.Empty)
		{
			return null;
		}

		var (server, who) = (HomeCache.ServerKey(serverUrl), user.ToString("N"));
		lock (s_lock)
		{
			if (Mine(settings) is not { } all)
			{
				return null; // can't be read: as if nothing was kept
			}

			if (all.Exists(x => x.Server is null && x.User == who))
			{
				// kept before the server was: this server's from now on, saved with its key (never over a file's value that can't be read)
				var (disk, unreadable) = OnDisk(settings);
				all = disk ?? all;
				if (Claim(all, server, who) && !unreadable)
				{
					Write(settings, all);
				}
			}

			return all.FindLast(x => x.Server == server && x.User == who && x.View == view)?.Value;
		}
	}

	/// <summary>Keeps <paramref name="value"/> for the user's view on the server at <paramref name="serverUrl"/>, as the newest; null forgets the view's (its default again).</summary>
	public static void Save(ILocalSettingsService? settings, string? serverUrl, Guid user, string view, string? value)
	{
		if (settings is null || user == Guid.Empty)
		{
			return;
		}

		var (server, who) = (HomeCache.ServerKey(serverUrl), user.ToString("N"));
		lock (s_lock)
		{
			var mine = Mine(settings);
			if (mine is not null && !mine.Exists(x => x.Server is null && x.User == who) && mine.FindLast(x => x.Server == server && x.User == who && x.View == view)?.Value == value)
			{
				return; // nothing new: no write
			}

			// as the file holds them now: another window of Nixie (its own process, its own copy of the settings) may have kept one since.
			// 1.12.3 (the review's Minor: one pick over a value that couldn't be read wiped every kept choice): a value that can't be read,
			// the file's or this window's, is never saved over; the choice is the page's for this run
			var (disk, unreadable) = OnDisk(settings);
			if (unreadable || (disk ?? mine) is not { } all)
			{
				return;
			}

			Claim(all, server, who);
			all.RemoveAll(x => x.Server == server && x.User == who && x.View == view);
			if (value is not null)
			{
				all.Add(new KeptChoice(who, view, value, server));
			}

			if (all.Count > MostKept)
			{
				all.RemoveRange(0, all.Count - MostKept);
			}

			Write(settings, all);
		}
	}

	/// <summary>
	/// 1.16.1 (hunt BH-1219-m2): a server removed from this PC forgets the sorts and filters kept for it (every address it was saved
	/// with); re-adding it starts from the defaults, as the Remove prompt says.
	/// </summary>
	public static void ForgetServer(ILocalSettingsService? settings, params string?[] serverUrls)
	{
		if (settings is null)
		{
			return;
		}

		var keys = serverUrls.Where(x => !string.IsNullOrWhiteSpace(x)).Select(HomeCache.ServerKey).ToHashSet();
		if (keys.Count == 0)
		{
			return;
		}

		lock (s_lock)
		{
			var (disk, unreadable) = OnDisk(settings);
			if (unreadable || (disk ?? Mine(settings)) is not { } all || all.RemoveAll(x => x.Server is { } key && keys.Contains(key)) == 0)
			{
				return;
			}

			Write(settings, all);
		}
	}

	// the user's choices kept before the server was (none): the server's now, each where it was in the list (its age); one the server has
	// kept since (with its key) is the newer and stays. True when any was
	private static bool Claim(List<KeptChoice> all, string server, string who)
	{
		var claimed = false;
		for (var i = all.Count - 1; i >= 0; i--)
		{
			if (all[i] is { Server: null } old && old.User == who)
			{
				claimed = true;
				if (all.Exists(x => x.Server == server && x.User == who && x.View == old.View))
				{
					all.RemoveAt(i);
				}
				else
				{
					all[i] = old with { Server = server };
				}
			}
		}

		return claimed;
	}

	private static void Write(ILocalSettingsService settings, List<KeptChoice> all)
	{
		try
		{
			settings.SaveSetting(Key, all);
		}
		catch (Exception)
		{
			// a choice that can't be kept is still the page's for this run
		}
	}

	// the choices as this window holds them; null when they can't be read (a hand-edited value, or one of the wrong kind): as if nothing was
	// kept, and never saved over
	private static List<KeptChoice>? Mine(ILocalSettingsService settings)
	{
		try
		{
			return Sound(settings.ReadSetting<List<KeptChoice>?>(Key, new List<KeptChoice>()));
		}
		catch (Exception)
		{
			return null;
		}
	}

	// the file's: null when it can't say (none written yet, mid-replace, or a settings service with no file); Unreadable when it holds a
	// value that can't be read
	private static (List<KeptChoice>? Kept, bool Unreadable) OnDisk(ILocalSettingsService settings)
	{
		JsonNode? node;
		try
		{
			node = settings.ReadSettingFromDisk(Key);
		}
		catch (Exception)
		{
			return (null, false);
		}

		try
		{
			return node is null ? (null, false) : (Sound(node.Deserialize<List<KeptChoice>?>()), false);
		}
		catch (Exception)
		{
			return (null, true);
		}
	}

	private static List<KeptChoice> Sound(List<KeptChoice>? kept) => [.. (kept ?? []).Where(x => x is { User: not null, View: not null, Value: not null })];
}

/// <summary>
/// Nixie 1.12.3 (the restart sweep): each library's sort, kept per user and library across restarts (<see cref="KeptChoices"/>),
/// so a library opened anew opens in the sort its user left it in. Its filters start clear (Back and R put them back too:
/// <see cref="LibraryPlaces"/>), and a playlist opens in its own order. Kept from the user's press only (the Sort menu, the
/// direction button, the letter row's directions, Recently added), never from a page's default or a fallback: a kept sort that
/// Sort doesn't offer now ("My rating" after a Silo sign-in, the watchlist's on another server) opens by title and stays kept.
/// </summary>
public static class LibrarySorts
{
	public static string ViewOf(Guid library) => $"library:{library:N}:sort";

	/// <summary>"DateCreated,descending": the SDK's names, not its numbers (a newer SDK may number its sorts anew).</summary>
	public static string Encode(ItemSortBy sortBy, SortOrder order) =>
		$"{Token(sortBy)},{(order == SortOrder.Descending ? "descending" : "ascending")}";

	/// <summary>A kept sort read back: one of the keys a Sort menu can offer, and a direction; else null.</summary>
	public static (ItemSortBy SortBy, SortOrder Order)? Decode(string? text)
	{
		var parts = (text ?? "").Split(',');
		if (parts.Length != 2)
		{
			return null;
		}

		SortOrder? order = parts[1] switch
		{
			"ascending" => SortOrder.Ascending,
			"descending" => SortOrder.Descending,
			_ => null,
		};
		foreach (var key in LibraryBrowse.SortKeysWith(watchlist: true, myRating: true))
		{
			if (Token(key) == parts[0] && order is { } o)
			{
				return (key, o);
			}
		}

		return null;
	}

	private static string Token(ItemSortBy sortBy) => sortBy switch
	{
		LibraryBrowse.MyRating => "my-rating",
		LibraryBrowse.WatchlistOrder => "watchlist",
		_ => sortBy.ToString(),
	};

	public static (ItemSortBy SortBy, SortOrder Order)? Read(ILocalSettingsService? settings, string? serverUrl, Guid user, Guid library) =>
		Decode(KeptChoices.Read(settings, serverUrl, user, ViewOf(library)));

	public static void Save(ILocalSettingsService? settings, string? serverUrl, Guid user, Guid library, ItemSortBy sortBy, SortOrder order) =>
		KeptChoices.Save(settings, serverUrl, user, ViewOf(library), Encode(sortBy, order));
}

/// <summary>
/// Nixie 1.13 (qol #16, the QOL pass of 2026-12-07): each library's filters, kept per server, user and library across restarts
/// (<see cref="KeptChoices"/>), beside its sort (<see cref="LibrarySorts"/>) and its view (<see cref="LibraryViews"/>, since 1.4.0): a
/// library opened anew opens with the filters its user left on. Kept from the user's change only (the Filter menu, the strip, a chip's
/// X, Clear filters), never from a load, Back or R. A Nixie collection picked in the strip is the page's alone. No filter on: nothing kept.
/// </summary>
public static class LibraryFilterKeep
{
	public static string ViewOf(Guid library) => $"library:{library:N}:filters";

	/// <summary>The filters on, as kept: the switches and each list's values.</summary>
	public sealed record Kept(bool Unwatched, bool Favorites, bool Watchlist, IReadOnlyList<string> Genres, IReadOnlyList<string> Tags,
		IReadOnlyList<string> Years, IReadOnlyList<string> OfficialRatings)
	{
		public bool IsEmpty => !Unwatched && !Favorites && !Watchlist && Genres.Count == 0 && Tags.Count == 0 && Years.Count == 0 && OfficialRatings.Count == 0;
	}

	public static Kept Of(LibraryFilter filter) =>
		new(filter.Unwatched, filter.Favorites, filter.Watchlist, [.. filter.Genres], [.. filter.Tags], [.. filter.Years], [.. filter.OfficialRatings]);

	private sealed record Stored(bool? U, bool? F, bool? W, string[]? G, string[]? T, string[]? Y, string[]? R);

	/// <summary>A short JSON value; null when no filter is on (the view is forgotten).</summary>
	public static string? Encode(Kept? kept) => kept is null || kept.IsEmpty ? null : JsonSerializer.Serialize(new Stored(
		kept.Unwatched ? true : null, kept.Favorites ? true : null, kept.Watchlist ? true : null,
		kept.Genres.Count > 0 ? [.. kept.Genres] : null, kept.Tags.Count > 0 ? [.. kept.Tags] : null,
		kept.Years.Count > 0 ? [.. kept.Years] : null, kept.OfficialRatings.Count > 0 ? [.. kept.OfficialRatings] : null), Options);

	/// <summary>A kept value read back; null for none, or one that can't be read (the library opens with no filter, as before).</summary>
	public static Kept? Decode(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}

		try
		{
			if (JsonSerializer.Deserialize<Stored>(text, Options) is not { } s)
			{
				return null;
			}

			static IReadOnlyList<string> Clean(string[]? values) => [.. (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal)];
			var kept = new Kept(s.U == true, s.F == true, s.W == true, Clean(s.G), Clean(s.T), Clean(s.Y), Clean(s.R));
			return kept.IsEmpty ? null : kept;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	public static Kept? Read(ILocalSettingsService? settings, string? serverUrl, Guid user, Guid library) =>
		Decode(KeptChoices.Read(settings, serverUrl, user, ViewOf(library)));

	public static void Save(ILocalSettingsService? settings, string? serverUrl, Guid user, Guid library, Kept kept) =>
		KeptChoices.Save(settings, serverUrl, user, ViewOf(library), Encode(kept));

	private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
}
