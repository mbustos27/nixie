namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S2; the review's Major 3): Silo said this Nixie is too old for its API (<c>410</c> or <c>426</c> with the problem
/// <c>client_upgrade_required</c>; a bare <c>426</c> too). Any native read that gets that answer calls <see cref="Notice"/>; the first one of
/// the run raises <see cref="Required"/>, once, and S1's shell shows its "update Nixie" message. Nothing here shows words or makes a
/// request. Thread-safe.
/// </summary>
public static class SiloUpgrade
{
	private static int s_raised;

	/// <summary>Silo asked for a newer Nixie: raised once a run, on the thread of the read that heard it (never with a token or a URL).</summary>
	public static event EventHandler? Required;

	/// <summary>Whether <see cref="Required"/> was raised this run.</summary>
	public static bool Raised => Volatile.Read(ref s_raised) != 0;

	/// <summary>Whether a refusal is Silo asking for a newer Nixie.</summary>
	public static bool IsUpgrade(SiloException? refusal) =>
		refusal is not null && (refusal.Code == "client_upgrade_required" || refusal.Status == 426);

	/// <summary>A refusal heard: when it asks for a newer Nixie, <see cref="Required"/> is raised (the first time this run). True when it asks.</summary>
	public static bool Notice(SiloException? refusal)
	{
		if (!IsUpgrade(refusal))
		{
			return false;
		}

		if (Interlocked.Exchange(ref s_raised, 1) == 0)
		{
			Required?.Invoke(null, EventArgs.Empty);
		}

		return true;
	}

	/// <summary>Tests: not raised yet, for this test; the state before comes back when the scope is disposed.</summary>
	internal static IDisposable ForTests()
	{
		var before = Interlocked.Exchange(ref s_raised, 0);
		return new Restore(() => Interlocked.Exchange(ref s_raised, before));
	}

	private sealed class Restore(Action restore) : IDisposable
	{
		public void Dispose() => restore();
	}
}
