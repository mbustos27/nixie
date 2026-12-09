using CommunityToolkit.Mvvm.ComponentModel;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Journal;

/// <summary>
/// "Your rating" on the episode, season and series pages: half-stars stored 1-10 in the journal of whoever is signed in
/// (sent to Jellyfin as well only with that setting on). Hidden for anything else (movies come later) and when nobody is
/// signed in or the journal is off. Nixie 1.12 (silo, B4): on a server that keeps ratings (a native Silo sign-in) a film's page has it
/// too, and a film's or a show's rating is Silo's (<see cref="JournalService.SetRatingAsync"/>).
/// </summary>
public sealed partial class JournalRatingViewModel(JournalService journal, ILogger<JournalRatingViewModel> logger) : ObservableObject
{
	private RatedItem? _item;
	private int _loads;
	private bool _loading;

	[ObservableProperty]
	public partial int Value { get; set; }

	[ObservableProperty]
	public partial bool IsAvailable { get; set; }

	/// <summary>Nixie 1.13 (clear): where this rating is kept (<see cref="KeptWhereFor"/>): the stars' tooltip and Narrator's help text.</summary>
	[ObservableProperty]
	public partial string KeptWhere { get; private set; } = "";

	/// <summary>
	/// Nixie 1.13 (clear; the 1.12 review's "the stars don't say where a rating is kept"): on Silo, a film's or a show's rating is Silo's and
	/// a season's or an episode's stays on this PC; on Jellyfin every rating is the Journal's on this PC, sent to the server too only with
	/// "Send my star ratings to Jellyfin" on. Each server's own name only (Silo's words never say Jellyfin).
	/// </summary>
	public static string KeptWhereFor(RatedItemKind kind, bool onSilo, bool sentToJellyfin) => onSilo
		? ServerRatingsOf.Keeps(kind) ? "Kept on Silo." : "Kept on this PC: Silo keeps ratings of films and shows only."
		: sentToJellyfin ? "Kept on this PC, in the Journal, and sent to the server." : "Kept on this PC, in the Journal.";

	public RatedItem? Item => _item;

	/// <summary>The save the latest change started (the control does not wait for it; the tests do).</summary>
	public Task LastSave { get; private set; } = Task.CompletedTask;

	/// <summary>Null for items the journal does not rate.</summary>
	public static RatedItem? From(BaseItemDto? dto) => From(dto, films: false);

	/// <summary>Nixie 1.12 (silo, B4): with <paramref name="films"/> (a server that keeps ratings: Silo), a film is rated too.</summary>
	public static RatedItem? From(BaseItemDto? dto, bool films) => dto switch
	{
		{ Id: { } id, Type: BaseItemDto_Type.Movie } when films => new RatedItem(id, RatedItemKind.Movie, null, dto.Name),
		{ Id: { } id, Type: BaseItemDto_Type.Episode } => new RatedItem(id, RatedItemKind.Episode, dto.SeriesId, dto.Name),
		{ Id: { } id, Type: BaseItemDto_Type.Season } => new RatedItem(id, RatedItemKind.Season, dto.SeriesId, dto.Name),
		{ Id: { } id, Type: BaseItemDto_Type.Series } => new RatedItem(id, RatedItemKind.Series, id, dto.Name),
		_ => null,
	};

	/// <summary>Shows the rating of this item (a newer call wins over one still reading).</summary>
	public async Task LoadAsync(BaseItemDto? dto)
	{
		var load = ++_loads;
		var item = journal.CurrentProfile is null ? null : From(dto, films: journal.ServerRatings is not null); // 1.12 (silo, B4)
		var value = 0;
		var kept = "";
		if (item is not null)
		{
			try
			{
				(value, kept) = await Task.Run(() => (journal.GetRating(item.Id),
					KeptWhereFor(item.Kind, journal.OnSilo, journal.Store.GetSettings().MirrorRatingToJellyfin))); // 1.13 (clear)
			}
			catch (JournalUnavailableException ex)
			{
				logger.LogDebug("Journal: no rating shown: {Message}", ex.Message);
				item = null;
			}
		}

		if (load != _loads)
		{
			return;
		}

		_item = item;
		_loading = true;
		Value = value;
		_loading = false;
		KeptWhere = item is null ? "" : kept;
		IsAvailable = item is not null;
	}

	partial void OnValueChanged(int value)
	{
		if (!_loading && _item is { } item)
		{
			LastSave = Save(item, value);
		}
	}

	// 1.12 (silo, B4; the review's 6): one save of a title at a time; a click made while one is under way is saved when it ends (the latest
	// of them), so two quick clicks can't be written, nor sent, in the other order
	private readonly Lock _saves = new();
	private readonly Dictionary<Guid, Task> _saving = [];
	private readonly Dictionary<Guid, (RatedItem Item, int Value)> _next = [];

	private Task Save(RatedItem item, int value)
	{
		lock (_saves)
		{
			if (_saving.TryGetValue(item.Id, out var running))
			{
				_next[item.Id] = (item, value);
				return running;
			}

			var save = SaveInTurnAsync(item, value);
			if (!save.IsCompleted)
			{
				_saving[item.Id] = save;
			}

			return save;
		}
	}

	private async Task SaveInTurnAsync(RatedItem item, int value)
	{
		while (true)
		{
			await SaveAsync(item, value);
			lock (_saves)
			{
				if (!_next.Remove(item.Id, out var next))
				{
					_saving.Remove(item.Id);
					return;
				}

				(item, value) = next;
			}
		}
	}

	private async Task SaveAsync(RatedItem item, int value)
	{
		try
		{
			// the write (and a mirror to Jellyfin) never on the UI thread a click came from
			await Task.Run(() => journal.SetRatingAsync(item, value));
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Journal: the rating of {ItemId} could not be saved", item.Id);
		}
	}
}
