using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social;

/// <summary>
/// A friend's title as a card shows it: the name this profile may read, and the library's own item for it (its picture, its page, Play) once
/// that was looked up. Made only for a title that may be named (<see cref="SuggestionNames"/>): the picture says as much as the name.
/// </summary>
public sealed partial class FriendTitle(PackTitle title) : ObservableObject
{
	public PackTitle Title => title;

	public string Name => title.Name;

	/// <summary>"Heat (1995)".</summary>
	public string NameAndYear => title.Year is { } year ? $"{title.Name} ({year})" : title.Name;

	/// <summary>The item of the library in use; null until it was found, and when there is none.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanPlay), nameof(CanOpen), nameof(CanFind), nameof(IsMissing), nameof(OpenName))]
	public partial BaseItemDto? Item { get; private set; }

	/// <summary>Looked for in a library that was read whole: only then is "not in this library" true.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsMissing))]
	public partial bool IsKnown { get; private set; }

	/// <summary>A film: it plays from here. A show opens its page, where the episode is picked.</summary>
	public bool CanPlay => Item?.Type == BaseItemDto_Type.Movie;

	public bool CanOpen => Item is not null;

	/// <summary>Not found, or not looked for yet: a search for its name is what is left.</summary>
	public bool CanFind => Item is null;

	public bool IsMissing => IsKnown && Item is null;

	public string PlayName => $"Play {Name}";

	public string DetailsName => $"Details of {Name}";

	public string FindName => $"Search for {Name}";

	/// <summary>What pressing its picture does.</summary>
	public string OpenName => CanOpen ? DetailsName : FindName;

	internal void Found(BaseItemDto? item, bool whole)
	{
		// the item before what is known of it: the card never says "not in this library" of one that is
		if (item?.Id != Item?.Id)
		{
			Item = item;
		}

		IsKnown = item is not null || whole;
	}

	/// <summary>The same item as the server has it, with its wide picture, for the friend's card; null until it was read, and when it has none.</summary>
	internal BaseItemDto? Wide { get; set; }

	internal bool WideAsked { get; set; }

	/// <summary>The picture's address came (Silo): drawn again where it stands.</summary>
	internal void DrawAgain() => OnPropertyChanged(nameof(Item));

	public override string ToString() => IsMissing ? $"{NameAndYear}, not in this library" : NameAndYear;
}

/// <summary>
/// Friends' titles in the library in use, from the index already on this PC (<see cref="LibraryIndex.SavedAsync"/>): nothing about them is
/// asked of the server but the pictures (and, by the page, the one item a friend is watching now, for its wide picture). Never throws.
/// </summary>
public sealed class FriendTitles(Func<Task<IndexSnapshot?>> library)
{
	private readonly Lock _lock = new();
	private (IndexSnapshot Of, OutsideMatcher Matcher)? _matcher; // made once for each index: it goes over every title of the library

	/// <summary>Fills in what the library has for each of <paramref name="titles"/>, on the calling thread's screen.</summary>
	public async Task FillAsync(IReadOnlyList<FriendTitle> titles)
	{
		if (titles.Count == 0)
		{
			return;
		}

		if (await Task.Run(() => FindAsync([.. titles.Select(t => t.Title)])) is not { } answer)
		{
			return; // no library read yet: nothing is known, and nothing is said
		}

		for (var i = 0; i < titles.Count; i++)
		{
			titles[i].Found(answer.Items[i], answer.Whole);
		}
	}

	internal async Task<(IReadOnlyList<BaseItemDto?> Items, bool Whole)?> FindAsync(IReadOnlyList<PackTitle> titles)
	{
		try
		{
			if (await library().ConfigureAwait(false) is not { } snapshot)
			{
				return null;
			}

			var matcher = MatcherOf(snapshot);
			return ([.. titles.Select(t => t.HasId ? matcher.Match(t.ToRef())?.ToDto() : null)], snapshot.Reading is null);
		}
		catch (Exception)
		{
			return null;
		}
	}

	private OutsideMatcher MatcherOf(IndexSnapshot snapshot)
	{
		lock (_lock)
		{
			if (_matcher is not { } made || !ReferenceEquals(made.Of, snapshot))
			{
				_matcher = made = (snapshot, new OutsideMatcher(snapshot));
			}

			return made.Matcher;
		}
	}

	/// <summary>How many titles a search shows.</summary>
	public const int MostFound = 8;

	/// <summary>
	/// The library's films and shows whose name has every word of <paramref name="text"/>, the ones that begin with it first: to pick one for
	/// a friend. Only titles with an id every server shares, since nothing else can be sent. Under an age limit only what
	/// <paramref name="names"/> lets this profile read.
	/// </summary>
	public async Task<IReadOnlyList<PackTitle>> SearchAsync(string? text, SuggestionNames? names, CancellationToken cancellationToken = default)
	{
		var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (words.Length == 0)
		{
			return [];
		}

		try
		{
			var found = await Task.Run(async () => await library().ConfigureAwait(false) is { } snapshot
				? snapshot.Entries
					.Where(e => words.All(w => e.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
					.Select(Of).OfType<PackTitle>()
					.OrderByDescending(t => t.Name.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase)).ThenBy(t => t.Name.Length).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
					.Take(names is null || names.IsOpen ? MostFound : MostFound * 4).ToList()
				: [], cancellationToken).ConfigureAwait(false);
			if (found.Count == 0 || names is null || names.IsOpen)
			{
				return found;
			}

			var check = await names.CheckAsync(found, cancellationToken).ConfigureAwait(false);
			return [.. found.Where(t => check.Open || check.Names?.ContainsKey(t) == true).Take(MostFound)];
		}
		catch (Exception)
		{
			return [];
		}
	}

	private static PackTitle? Of(IndexEntry entry)
	{
		var title = new PackTitle(entry.Kind == IndexKind.Movie ? PackTitle.Movie : PackTitle.Show, SuggestionPack.CleanTitle(entry.Name), entry.Year,
			SuggestionPack.CleanId(entry.Tmdb), SuggestionPack.CleanId(entry.Imdb), SuggestionPack.CleanId(entry.Tvdb));
		return title.HasId && title.Name.Length > 0 ? title : null;
	}
}
