namespace FluentFin.Core.Journal;

/// <summary>
/// Nixie 1.12 (silo, B4): the user's own ratings for the "My rating" order of the Library's Sort and the Collection page's Order menus.
/// Offered only on a server that keeps ratings (a native Silo sign-in), where a film's and a show's rating is Silo's (the Journal's,
/// synced); a Jellyfin server's menus are as before.
/// </summary>
public interface IMyRatings
{
	/// <summary>Whether "My rating" is offered now: a sign-in whose server keeps ratings, its journal open.</summary>
	bool Offered { get; }

	/// <summary>The user's rating of a title, 1-10; 0 when it has none.</summary>
	int RatingOf(Guid id);

	/// <summary>Every rating of the user now, by title id (1-10): one read for a whole sort, not one a comparison.</summary>
	IReadOnlyDictionary<Guid, int> Now();

	/// <summary>A rating changed (here, or a sync brought Silo's), from any thread.</summary>
	event EventHandler? Changed;
}

/// <summary>Nixie 1.12 (silo, B4): <see cref="IMyRatings"/> over the Journal (its store, read once a change).</summary>
public sealed class MyRatings : IMyRatings, IDisposable
{
	private readonly JournalService _journal;
	private readonly IDisposable _changes;
	private readonly Lock _lock = new();
	private (JournalProfile Profile, IReadOnlyDictionary<Guid, int> Ratings)? _known;
	private int _version;

	public MyRatings(JournalService journal)
	{
		_journal = journal;
		_changes = journal.Changed.Subscribe(new Observer(this));
	}

	public event EventHandler? Changed;

	public bool Offered => _journal.CurrentProfile is not null && _journal.ServerRatings is not null;

	public int RatingOf(Guid id) => Ratings().TryGetValue(id, out var rating) ? rating : 0;

	public IReadOnlyDictionary<Guid, int> Now() => Ratings();

	// the current journal's ratings, read once a change (a journal that can't be read has none)
	private IReadOnlyDictionary<Guid, int> Ratings()
	{
		if (_journal.CurrentProfile is not { } profile)
		{
			return new Dictionary<Guid, int>();
		}

		int version;
		lock (_lock)
		{
			if (_known is { } known && known.Profile == profile)
			{
				return known.Ratings;
			}

			version = _version;
		}

		IReadOnlyDictionary<Guid, int> ratings;
		try
		{
			ratings = _journal.Store.GetRatings(profile).ToDictionary(x => x.ItemId, x => x.Value);
		}
		catch (JournalUnavailableException)
		{
			ratings = new Dictionary<Guid, int>();
		}

		lock (_lock)
		{
			if (version == _version)
			{
				_known = (profile, ratings); // not one read before a change that came while it read
			}
		}

		return ratings;
	}

	private void OnChanged()
	{
		lock (_lock)
		{
			_known = null;
			_version++;
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	public void Dispose() => _changes.Dispose();

	private sealed class Observer(MyRatings owner) : IObserver<JournalProfile>
	{
		public void OnCompleted()
		{
		}

		public void OnError(Exception error)
		{
		}

		public void OnNext(JournalProfile value) => owner.OnChanged();
	}
}
