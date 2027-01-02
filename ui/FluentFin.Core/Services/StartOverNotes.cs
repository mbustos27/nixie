using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.26: what a start over takes, kept in a file from before the reset is sent until its Undo is over: Nixie closed, or crashed, in the
/// middle of an Undo, and what wasn't back yet was lost for good. Ids and states, no titles.
/// </summary>
/// <param name="Pressed">Its Undo was pressed: the profile's next sign-in finishes it. One never pressed is nobody's wish, and goes.</param>
/// <param name="Made">When it was sent, by this PC's clock (Unix ms).</param>
/// <param name="Tried">The episodes the Undo has asked for.</param>
/// <param name="Held">What Next up had for the show (Silo).</param>
public sealed record StartOverNote(Guid Item, bool IsSeason, Guid? Show, bool Pressed, long Made, IReadOnlyList<EpisodeWatch> Before, IReadOnlyList<Guid> Tried, UpNextBefore? Held);

/// <summary>
/// Each profile's <see cref="StartOverNote"/>s. A sign-out doesn't take a pressed one away: what it puts back is on the server, and the same
/// profile's next sign-in goes on with it.
/// </summary>
public sealed class StartOverNotes
{
	/// <summary>An Undo cut off longer ago than this isn't finished any more.</summary>
	internal static readonly TimeSpan FinishWithin = TimeSpan.FromDays(1);

	private readonly ProfileNotes<StartOverNote> _notes;

	public StartOverNotes(KnownFolders folders, ILogger<StartOverNotes> logger) : this(Path.Combine(folders.ApplicationData, "StartOver"), logger)
	{
	}

	internal StartOverNotes(string folder, ILogger? logger = null) =>
		_notes = new(folder, 20, x => x is { Before: not null, Tried: not null } && x.Item != Guid.Empty, "The note of an Undo", logger);

	public IReadOnlyList<StartOverNote> All(string key) => _notes.All(key);

	public void Set(string key, StartOverNote note) => _notes.Change(key, list =>
	{
		list.RemoveAll(x => x.Item == note.Item);
		list.Insert(0, note);
		return true;
	});

	public void Remove(string key, Guid item) => _notes.Change(key, list => list.RemoveAll(x => x.Item == item) > 0);

	/// <summary>Older Undos don't reach what was reset or marked since.</summary>
	/// <returns>What was changed, as it was.</returns>
	public IReadOnlyList<StartOverNote> TakeOut(string key, Func<StartOverNote, StartOverNote?> without)
	{
		List<StartOverNote> were = [];
		_notes.Change(key, list =>
		{
			for (var i = list.Count - 1; i >= 0; i--)
			{
				var note = list[i];
				var left = note.Pressed ? without(note) : note;
				if (ReferenceEquals(left, note))
				{
					continue;
				}

				were.Add(note);
				if (left is null)
				{
					list.RemoveAt(i);
				}
				else
				{
					list[i] = left;
				}
			}

			return were.Count > 0;
		});
		return were;
	}

	/// <summary>The ones to finish, the newest first; the others go, but for those whose Undo is there now (<paramref name="open"/>).</summary>
	public IReadOnlyList<StartOverNote> Unfinished(string key, DateTimeOffset now, IEnumerable<Guid> open)
	{
		var there = open.ToHashSet();
		_notes.Change(key, list => list.RemoveAll(x => x.Pressed ? x.Made < (now - FinishWithin).ToUnixTimeMilliseconds() : !there.Contains(x.Item)) > 0);
		return [.. _notes.All(key).Where(x => x.Pressed)];
	}
}
