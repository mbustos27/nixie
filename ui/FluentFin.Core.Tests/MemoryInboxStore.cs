using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>An <see cref="IInboxStore"/> in memory, with the two ways a real one fails.</summary>
internal sealed class MemoryInboxStore : IInboxStore
{
	public InboxSaved? Saved { get; set; }
	public bool Unreadable { get; set; }
	public bool Full { get; set; }
	public int Saves { get; private set; }

	public InboxLoad Load() => Unreadable ? new(null, true) : new(Saved);

	public bool SetAside()
	{
		(Unreadable, Saved) = (false, null);
		return true;
	}

	public bool Save(InboxSaved saved)
	{
		if (Full)
		{
			return false;
		}

		Saved = saved;
		Saves++;
		return true;
	}
}
