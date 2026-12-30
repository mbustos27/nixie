using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>
/// friend-status.json when it can't be read. It was taken for "nothing there": the next save wrote a file without the lists and the choices.
/// </summary>
public sealed class FriendStatusFileTests : IDisposable
{
	private static readonly PackTitle Heat = new(PackTitle.Movie, "Heat", 1995, Tmdb: "949");

	private readonly StatusWorld _w = new() { FileRetry = TimeSpan.FromMilliseconds(50) };

	public void Dispose() => _w.Dispose();

	private static Task Until(Func<bool> what) => FriendInboxLiveTests.Until(what);

	private static string FileOf(StatusPc pc) => Path.Combine(pc.Folder, FileStatusStore.FileName);

	private static string[] Aside(StatusPc pc) => Directory.GetFiles(pc.Folder, FileStatusStore.FileName + "*.unreadable-*");

	/// <summary>Sam shares what he watches with Bob and keeps a list with him, and his Nixie is closed.</summary>
	private async Task<(StatusPc Sam, StatusPc Bob)> Closed()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching));
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		await Until(() => bob.Status.ListWith(sam.Me).State == OurListState.Invited);
		Assert.Null(await bob.Status.AcceptListAsync(sam.Me));
		await Until(() => sam.Status.ListWith(bob.Me).State == OurListState.Shared);
		await sam.Status.DisposeAsync();
		await sam.Inbox.DisposeAsync();
		return (sam, bob);
	}

	/// <summary>Started again, until it is connected and has had time for many steps.</summary>
	private async Task<StatusPc> Again(StatusPc pc)
	{
		var again = _w.Make("Sam", pc.Folder, pc.Settings);
		await again.Inbox.StartAsync();
		await Until(() => again.Inbox.State == InboxLiveState.Live);
		await Task.Delay(500);
		return again;
	}

	[Fact]
	public async Task In_use_by_another_program_it_is_left_alone_and_read_as_soon_as_it_can_be()
	{
		var (sam, bob) = await Closed();
		var before = File.ReadAllBytes(FileOf(sam));
		StatusPc again;
		using (File.Open(FileOf(sam), FileMode.Open, FileAccess.Read, FileShare.None))
		{
			again = await Again(sam);
			Assert.Equal((FriendPresence.BusyFileText, ShareLevel.Nothing, false), (again.Status.FileProblem, again.Status.ShareWith(bob.Me.Id), again.Status.CanList(bob.Me)));
			var page = again.Page();
			Assert.Equal((true, FriendPresence.BusyFileText), (page.ShowsInboxStatus, page.InboxStatus));
			page.Leave();
			Assert.Equal(FriendPresence.BusyFileText, await again.Status.Adds(bob.Me, Heat));
			Assert.Equal(FriendRequests.NotSavedText, await again.Status.ShareAsync(bob.Me, ShareLevel.Online)); // less than the file says, which isn't known here
		}

		await Until(() => again.Status.ListWith(bob.Me).State == OurListState.Shared);
		Assert.Equal(("", "Heat", ShareLevel.Online), (again.Status.FileProblem, again.Status.ListWith(bob.Me).Titles.Single().Title.Name, again.Status.ShareWith(bob.Me.Id)));
		Assert.Empty(Aside(sam));
		Assert.NotEmpty(before);
	}

	[Fact]
	public async Task In_use_nothing_is_written_over_it()
	{
		var (sam, bob) = await Closed();
		var before = File.ReadAllBytes(FileOf(sam));
		using (File.Open(FileOf(sam), FileMode.Open, FileAccess.Read, FileShare.Delete)) // it can't be read, and could be replaced
		{
			var again = await Again(sam);
			Assert.Equal(FriendPresence.NotKeptText, await again.Status.ShareAsync(bob.Me, ShareLevel.Nothing));
			await again.Status.DisposeAsync();
			await again.Inbox.DisposeAsync();
		}

		Assert.Equal(before, File.ReadAllBytes(FileOf(sam)));
	}

	[Fact]
	public async Task Damaged_it_is_moved_aside_and_its_copy_is_used()
	{
		var (sam, bob) = await Closed();
		File.WriteAllText(FileOf(sam), "{\"Box\":\"");
		var again = await Again(sam);
		Assert.Equal((OurListState.Shared, ShareLevel.Watching, ""), (again.Status.ListWith(bob.Me).State, again.Status.ShareWith(bob.Me.Id), again.Status.FileProblem));
		Assert.Equal("{\"Box\":\"", File.ReadAllText(Assert.Single(Aside(sam))));
	}

	[Fact]
	public async Task Damaged_with_no_copy_it_is_kept_aside_nobody_sees_anything_and_new_choices_are_saved()
	{
		var (sam, bob) = await Closed();
		File.WriteAllText(FileOf(sam), "not json");
		File.Delete(FileOf(sam) + ".bak");
		var again = await Again(sam);
		Assert.Equal((ShareLevel.Nothing, ""), (again.Status.ShareWith(bob.Me.Id), again.Status.FileProblem));
		Assert.Equal("not json", File.ReadAllText(Assert.Single(Aside(sam))));
		Assert.Null(await again.Status.ShareAsync(bob.Me, ShareLevel.Online));
		Assert.Single(new FileStatusStore(FileOf(sam)).Load()!.Shares);
	}

	[Fact]
	public async Task A_newer_Nixies_file_stays_as_it_is()
	{
		var (sam, bob) = await Closed();
		var newer = File.ReadAllText(FileOf(sam)).Replace("\"Format\":1", "\"Format\":2", StringComparison.Ordinal).Replace("\"Shares\":", "\"Shared\":", StringComparison.Ordinal);
		Assert.Contains("\"Format\":2", newer, StringComparison.Ordinal);
		File.WriteAllText(FileOf(sam), newer);
		var again = await Again(sam);
		Assert.Equal((FriendPresence.NewerFileText, ShareLevel.Nothing), (again.Status.FileProblem, again.Status.ShareWith(bob.Me.Id)));
		Assert.Equal(FriendRequests.NotSavedText, await again.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await again.Status.DisposeAsync();
		await again.Inbox.DisposeAsync();
		Assert.Equal(newer, File.ReadAllText(FileOf(sam)));
		Assert.Empty(Aside(sam));
	}

	[Fact]
	public async Task One_damaged_list_costs_that_list_alone_and_is_kept_aside()
	{
		var (sam, bob) = await Closed();
		var whole = File.ReadAllText(FileOf(sam));
		var file = whole.Replace("\"Lists\":[", "\"Lists\":[{\"Id\":5},{\"Id\":\"x\",\"Copy\":null},", StringComparison.Ordinal);
		Assert.NotEqual(whole, file);
		File.WriteAllText(FileOf(sam), file);
		var read = new FileStatusStore(FileOf(sam)).Read();
		Assert.Equal((1, 1, true), (read.Saved!.Lists!.Count, read.Saved.Shares.Count, read.SetAside));
		Assert.Equal(file, File.ReadAllText(Assert.Single(Aside(sam))));
		Assert.False(new FileStatusStore(FileOf(sam)).Read().SetAside); // once
		var again = await Again(sam);
		Assert.Equal((OurListState.Shared, ShareLevel.Watching), (again.Status.ListWith(bob.Me).State, again.Status.ShareWith(bob.Me.Id)));
	}

	/// <summary>1.25.1: the file is free again, and the wait for its next try is still a minute long: a title goes on the list at once, and Friends isn't said to be off.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)] // a page asked for what is shared in between, which read the file
	public async Task Freed_again_the_lists_work_at_once(bool pageAsked)
	{
		_w.FileRetry = TimeSpan.FromMinutes(1);
		var (sam, bob) = await Closed();
		StatusPc again;
		using (File.Open(FileOf(sam), FileMode.Open, FileAccess.Read, FileShare.None))
		{
			again = await Again(sam);
			Assert.Equal(FriendPresence.BusyFileText, again.Status.FileProblem);
		}

		if (pageAsked)
		{
			await Task.Delay(1100); // the page tries the file once a second at most
			Assert.Equal("", again.Status.FileProblem);
			await Until(() => again.Status.CanList(bob.Me)); // nobody pressed anything
		}

		Assert.Null(await again.Status.Adds(bob.Me, new PackTitle(PackTitle.Movie, "Ronin", 1998, Tmdb: "8195")));
		Assert.Equal((OurListState.Shared, 2), (again.Status.ListWith(bob.Me).State, again.Status.ListWith(bob.Me).Titles.Count));
	}

	/// <summary>1.25.1: one list's bytes are damaged and the copy of that very save is whole: nothing is lost.</summary>
	[Fact]
	public async Task One_damaged_list_is_taken_from_the_copy_of_the_same_save()
	{
		var (sam, bob) = await Closed();
		var whole = File.ReadAllText(FileOf(sam));
		var file = Damaged(whole);
		File.WriteAllText(FileOf(sam), file);
		var read = new FileStatusStore(FileOf(sam)).Read();
		Assert.Equal((1, true), (read.Saved!.Lists!.Count, read.SetAside));
		Assert.Equal(file, File.ReadAllText(Assert.Single(Aside(sam))));
		var again = await Again(sam);
		Assert.Equal((OurListState.Shared, ShareLevel.Watching), (again.Status.ListWith(bob.Me).State, again.Status.ShareWith(bob.Me.Id)));
	}

	private static string Damaged(string file)
	{
		var damaged = file.Replace("\"Lists\":[{\"Id\":\"", "\"Lists\":[{\"Id\":5,\"Was\":\"", StringComparison.Ordinal);
		Assert.NotEqual(file, damaged);
		return damaged;
	}

	/// <summary>1.25.1: a copy of any other save (put back by a backup program, say) gives back neither a list that was left nor a choice taken back.</summary>
	[Theory]
	[InlineData("a choice taken back")]
	[InlineData("a list left")]
	[InlineData("a list left, its note damaged too")]
	public async Task A_copy_of_another_save_gives_nothing_back(string what)
	{
		var (sam, bob) = await Closed();
		var older = File.ReadAllText(FileOf(sam));
		var again = await Again(sam);
		if (what == "a choice taken back")
		{
			Assert.Null(await again.Status.ShareAsync(bob.Me, ShareLevel.Nothing));
		}
		else
		{
			Assert.Null(await again.Status.LeaveListAsync(bob.Me));
		}

		await again.Status.DisposeAsync();
		await again.Inbox.DisposeAsync();
		var now = File.ReadAllText(FileOf(sam));
		File.WriteAllText(FileOf(sam), what switch
		{
			"a choice taken back" => Damaged(now),
			"a list left" => now.Contains("\"Lists\":null", StringComparison.Ordinal) ? now.Replace("\"Lists\":null", "\"Lists\":[{\"Id\":5}]", StringComparison.Ordinal) : throw new InvalidOperationException(now),
			_ => now.Replace("\"Left\":[{\"", "\"Left\":[{\"x", StringComparison.Ordinal),
		});
		File.WriteAllText(FileOf(sam) + ".bak", older);
		var read = new FileStatusStore(FileOf(sam)).Read();
		Assert.True(read.SetAside);
		Assert.Null(read.Saved!.Lists);
		Assert.Equal(what == "a choice taken back" ? 0 : 1, read.Saved.Shares.Count);
	}

	/// <summary>1.25.1: the file and its copy are both damaged: the page says that both start empty, until the person has chosen again.</summary>
	[Fact]
	public async Task Both_damaged_the_page_says_that_the_lists_and_choices_start_empty()
	{
		var (sam, bob) = await Closed();
		File.WriteAllText(FileOf(sam), "not json");
		File.WriteAllText(FileOf(sam) + ".bak", "{");
		var again = await Again(sam);
		using var screen = new TestScreen();
		var page = screen.On(() => again.Page());
		Assert.Equal((true, FriendPresence.LostFileText, ""), (page.ShowsInboxStatus, page.InboxStatus, again.Status.FileProblem));
		Assert.Contains("lists", page.InboxStatus, StringComparison.Ordinal);
		Assert.Null(await again.Status.ShareAsync(bob.Me, ShareLevel.Online));
		Assert.Equal("", again.Status.FileNotice);
		Assert.False(screen.On(() => page.ShowsInboxStatus));
		screen.On(() => { page.Leave(); return true; });
	}

	/// <summary>The copy is of the last save, not of the one before: from that one a friend would see again what was taken from them.</summary>
	[Fact]
	public async Task The_copy_never_gives_back_what_was_taken_from_a_friend()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching));
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Nothing));
		await sam.Status.DisposeAsync();
		await sam.Inbox.DisposeAsync();
		File.WriteAllText(FileOf(sam), "");
		Assert.Empty(new FileStatusStore(FileOf(sam)).Load()!.Shares);
	}
}
