using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>Nixie 1.12.3: one kept choice: whose (the user's id), where (the view) and what.</summary>
public sealed record KeptChoice(string User, string View, string Value);

/// <summary>
/// Nixie 1.12.3 (the restart sweep, 2026-12-07: choices Nixie forgot when it closed): the choices a user makes on a page that
/// outlive Nixie closing, kept on this PC per user and view in one setting (<see cref="Key"/>). Today each library's sort
/// (<see cref="LibrarySorts"/>) and each Collections See all grid's direction and order (<see cref="SortDirections.ForGrid"/>).
/// Built so more can join (1.13 keeps each library's filters here): a view is a short name ("library:{id:N}:sort"), its value a
/// short string its owner reads back. The newest <see cref="MostKept"/> are kept. A setting that can't be read is as if
/// nothing was kept; a write that fails leaves the choice on the page for this run. Without a settings service (tests) nothing
/// is kept.
/// </summary>
public static class KeptChoices
{
	public const string Key = "KeptChoices";

	/// <summary>How many choices are kept, the newest (a user, a view, a value each).</summary>
	public const int MostKept = 500;

	private static readonly Lock s_lock = new();

	/// <summary>The value kept for the user's view, or null when none is.</summary>
	public static string? Read(ILocalSettingsService? settings, Guid user, string view)
	{
		if (settings is null || user == Guid.Empty)
		{
			return null;
		}

		var who = user.ToString("N");
		lock (s_lock)
		{
			return All(settings).FindLast(x => x.User == who && x.View == view)?.Value;
		}
	}

	/// <summary>Keeps <paramref name="value"/> for the user's view, as the newest; null forgets the view's (its default again).</summary>
	public static void Save(ILocalSettingsService? settings, Guid user, string view, string? value)
	{
		if (settings is null || user == Guid.Empty)
		{
			return;
		}

		var who = user.ToString("N");
		lock (s_lock)
		{
			if (All(settings).FindLast(x => x.User == who && x.View == view)?.Value == value)
			{
				return; // nothing new: no write
			}

			// as the file holds them now: another window of Nixie (its own process, its own copy of the settings) may have kept one since
			var all = OnDisk(settings) ?? All(settings);
			all.RemoveAll(x => x.User == who && x.View == view);
			if (value is not null)
			{
				all.Add(new KeptChoice(who, view, value));
			}

			if (all.Count > MostKept)
			{
				all.RemoveRange(0, all.Count - MostKept);
			}

			try
			{
				settings.SaveSetting(Key, all);
			}
			catch (Exception)
			{
				// a choice that can't be kept is still the page's for this run
			}
		}
	}

	private static List<KeptChoice> All(ILocalSettingsService settings)
	{
		try
		{
			return Sound(settings.ReadSetting<List<KeptChoice>?>(Key, new List<KeptChoice>()));
		}
		catch (Exception)
		{
			return []; // a hand-edited value, or one of the wrong kind: as if nothing was kept
		}
	}

	// null when the file can't say (none written yet, unreadable, or a settings service with no file)
	private static List<KeptChoice>? OnDisk(ILocalSettingsService settings)
	{
		try
		{
			return settings.ReadSettingFromDisk(Key) is { } node ? Sound(node.Deserialize<List<KeptChoice>?>()) : null;
		}
		catch (Exception)
		{
			return null;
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

	public static (ItemSortBy SortBy, SortOrder Order)? Read(ILocalSettingsService? settings, Guid user, Guid library) =>
		Decode(KeptChoices.Read(settings, user, ViewOf(library)));

	public static void Save(ILocalSettingsService? settings, Guid user, Guid library, ItemSortBy sortBy, SortOrder order) =>
		KeptChoices.Save(settings, user, ViewOf(library), Encode(sortBy, order));
}
