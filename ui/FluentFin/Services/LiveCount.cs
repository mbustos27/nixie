namespace FluentFin.Services;

/// <summary>
/// Nixie 1.23: what the harness's leak check counts beside the pages (NIXIE_HARNESS_LEAKS=1, a dev build's run; never set in a
/// release, where <see cref="Note"/> does nothing): the pages' view models, the Watch together screen and its view model, an
/// invite's card. Held weakly; <see cref="Say"/> names what is still alive, by type, after the collection the page count ran.
/// </summary>
public static class LiveCount
{
	private static readonly bool On = NavigationService.CountsLeaks(Environment.GetEnvironmentVariable(NavigationService.LeaksVariable), Core.AppVersion.IsReleasePackage);

	private static readonly List<WeakReference<object>> Seen = [];

	public static void Note(object what)
	{
		if (On)
		{
			lock (Seen)
			{
				NavigationService.NoteSeen(Seen, what);
			}
		}
	}

	/// <summary>"SettingsViewModel 1, WatchTogetherDialog 1": what was noted and is still alive.</summary>
	public static string Say()
	{
		lock (Seen)
		{
			Seen.RemoveAll(x => !x.TryGetTarget(out _));
			return NavigationService.LivePages(Seen);
		}
	}
}