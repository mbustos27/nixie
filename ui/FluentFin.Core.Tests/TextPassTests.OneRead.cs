using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Tests;

/// <summary>
/// 1.12.3 logs (briefs: one read, one summaries pass): on 4 Dec one read of a big library ran its summaries pass twice, five
/// minutes apart, the second right after the index's titles were in (41 extra requests, its pages four times slower); a sign-in
/// came during the first read. These count the summaries requests of one read, with a sign-in or the server's check in it.
/// </summary>
public sealed partial class TextPassTests
{
	private Func<CancellationToken, Task> _indexWait = _ => Task.CompletedTask;

	private static readonly MicroGenreCatalogue Changed = new(
		[new MicroGenre("tv-farm", "Farm TV Shows", IndexKind.Series, "farm", null, new MicroGenreRule { TextAny = ["farm"] }, "Farm")], []);

	// a first start: the index and its matches saved; then the next day
	private async Task<ManualClock> ADayAgoAsync()
	{
		var time = new ManualClock();
		using (var first = Index(time))
		{
			using var pass = Pass(first, time);
			await first.GetAsync();
			await Settle(first, pass);
		}

		time.Advance(TimeSpan.FromDays(1.5));
		return time;
	}

	// the next start's read held at its first index page until the returned source is set
	private TaskCompletionSource HoldTheIndex()
	{
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_indexWait = token => release.Task.WaitAsync(token);
		return release;
	}

	private int IndexRequests() => _asked.Count(x => x == "index");

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AnOrdinaryDaysRead_WithASignInDuringIt_AsksNoSummaryAgain(bool signIn)
	{
		var time = await ADayAgoAsync();
		var before = TextRequests();
		var release = HoldTheIndex();
		var index = Index(time);
		var pass = Pass(index, time);

		await index.GetAsync(); // the saved index at once; the day's read begins behind it
		var indexBefore = IndexRequests();
		await Until(() => IndexRequests() > indexBefore, "the day's read asks its first page");
		if (signIn)
		{
			_homeCache.SignedIn(Url, User, "server", "alice"); // Sign in again, the same user, during the read
		}

		release.SetResult();
		await Settle(index, pass);
		await Task.Delay(300);
		await Settle(index, pass);

		Assert.Equal(before, TextRequests()); // nothing new: changes only, so nothing asked
	}

	[Theory]
	[InlineData("none")]
	[InlineData("sign-in")]
	[InlineData("R")]
	[InlineData("sign-in during the pass")]
	public async Task OneRead_RunsItsSummariesPassOnce(string during)
	{
		// an update changed the word lists: every show's summary is read again, once (250 shows: two pages)
		var time = await ADayAgoAsync();
		var before = TextRequests();
		var logBefore = _log.Entries.Count;
		var release = HoldTheIndex();
		var index = Index(time);
		var textHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var textReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		if (during == "sign-in during the pass")
		{
			_textWait = async (_, token) =>
			{
				textReached.TrySetResult();
				await textHeld.Task.WaitAsync(token);
			};
		}

		var pass = Pass(index, time, catalogue: Changed);

		await index.GetAsync();
		var indexBefore = IndexRequests();
		await Until(() => IndexRequests() > indexBefore, "the day's read asks its first page");
		switch (during)
		{
			case "sign-in":
				_homeCache.SignedIn(Url, User, "server", "alice");
				break;
			case "R":
				_ = index.RefreshAsync();
				break;
		}

		release.SetResult();
		if (during == "sign-in during the pass")
		{
			await textReached.Task.WaitAsync(TimeSpan.FromSeconds(20));
			_homeCache.SignedIn(Url, User, "server", "alice");
			await Task.Delay(100);
			textHeld.SetResult();
		}

		await Settle(index, pass);
		await Task.Delay(300);
		await Settle(index, pass);

		Assert.Equal(2, TextRequests() - before); // one pass: the shows' two pages, never a second pass behind it
		Assert.True(pass.Current.Has("tv-farm", ShowId(2)));
		Assert.Equal(1, _log.Entries.Skip(logBefore).Count(x => x.Message.StartsWith("Summaries: ", StringComparison.Ordinal) && x.Message.Contains(" titles read (", StringComparison.Ordinal)));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task APassThatStopped_IsNotAskedAgainByTheSameReadsTitles_ASignInOfTheSameUserOrNot(bool signIn)
	{
		// the pass's page fails every try: it stops with what came, and is tried again no sooner than RetryAfter. A sign-in of the same
		// user during the read (4 Dec) let the next index change start a second pass at once, right after the titles
		var time = await ADayAgoAsync();
		var before = TextRequests();
		var logBefore = _log.Entries.Count;
		var failing = true;
		_textFails = start => failing && start > 0; // the shows' second page never comes
		var index = Index(time);
		var pass = Pass(index, time, catalogue: Changed);
		await index.GetAsync();
		await Settle(index, pass);
		await Until(() => _log.Entries.Skip(logBefore).Any(x => x.Message.StartsWith("Summaries: the pass stopped", StringComparison.Ordinal)), "the pass stopped");
		var firstPass = TextRequests() - before;

		var release = HoldTheIndex();
		var indexBefore = IndexRequests();
		_ = index.RefreshAsync(); // the next read of the titles (a library change, R)
		await Until(() => IndexRequests() > indexBefore, "the read asks its first page");
		if (signIn)
		{
			_homeCache.SignedIn(Url, User, "server", "alice"); // Sign in again as the same user, during the read
		}

		failing = false;
		release.SetResult();
		await Settle(index, pass);
		await Task.Delay(300);
		await Settle(index, pass);

		Assert.Equal(firstPass, TextRequests() - before); // within RetryAfter: no second pass for the read's titles

		time.Advance(TextPass.RetryAfter + TimeSpan.FromMinutes(1)); // later: the rest, by id
		Assert.NotNull(await index.RefreshAsync());
		await Settle(index, pass);
		Assert.Contains(Asked(), x => x.StartsWith("text ids", StringComparison.Ordinal));
	}

	/// <summary>
	/// 1.12.3 (the logs review's Minor 3): the backoff of a pass that stopped is its user's while their matches are kept. A sign-out
	/// deletes them; the same user signing in again and reading the library gets the pass at once, not up to RetryAfter later.
	/// </summary>
	[Fact]
	public async Task APassThatStopped_ThenASignOut_TheNextSignInsReadRunsThePassAtOnce()
	{
		var time = await ADayAgoAsync();
		var logBefore = _log.Entries.Count;
		var failing = true;
		_textFails = start => failing && start > 0; // the shows' second page never comes: the pass stops with what came
		var index = Index(time);
		var pass = Pass(index, time, catalogue: Changed);
		await index.GetAsync();
		await Settle(index, pass);
		await Until(() => _log.Entries.Skip(logBefore).Any(x => x.Message.StartsWith("Summaries: the pass stopped", StringComparison.Ordinal)), "the pass stopped");

		await _homeCache.Forget(Url, User); // Sign out: the user's matches deleted
		await Until(() => SavedFiles().Length == 0, "the matches deleted at sign-out");
		Assert.Equal(0, pass.Current.Count);
		failing = false;
		_homeCache.SignedIn(Url, User, "server", "alice"); // the same user, again, within RetryAfter
		var before = TextRequests();
		Assert.NotNull(await index.RefreshAsync());
		await Settle(index, pass);
		await Task.Delay(300);
		await Settle(index, pass);

		Assert.True(TextRequests() > before, "no summaries asked after the sign-in: the stopped pass's backoff outlived the sign-out");
		Assert.True(pass.Current.Has("tv-farm", ShowId(2)));
	}
}
