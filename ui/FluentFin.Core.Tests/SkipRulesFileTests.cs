using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.Core.ViewModels;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23 (the settings pass's second review): Find a setting reads the shows that have skip rules from the backend's file
/// and starts no backend for it. A word typed used to ask the backend, which started it and left it running until sign-out or
/// exit (1.16: an idle Home carries no backend). The file here is a fixture in a temp folder, in the shape the backend writes.
/// </summary>
public sealed class SkipRulesFileTests : IDisposable
{
	private const string Server = "5f0c1d2e-3a4b-4c5d-8e9f-0a1b2c3d4e5f";
	private const string User = "0123456789ABCDEF0123456789abcdef";
	private const string ServerKey = "5f0c1d2e3a4b4c5d8e9f0a1b2c3d4e5f";
	private const string UserKey = "0123456789abcdef0123456789abcdef";
	private const string OtherUserKey = "ffffffffffffffffffffffffffffffff";

	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-skip-rules-file-" + Guid.NewGuid().ToString("N"));

	private string FilePath => SkipRulesFile.PathIn(_folder);

	public SkipRulesFileTests() => Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (IOException)
		{
		}
	}

	// as skip_rules.py writes it: version, shows keyed "<server>:<user>:<series>", each with name, rules, intros, seasons, candidates, refused
	private static string Fixture() => """
		{
		 "legacyMigrated": true,
		 "shows": {
		  "@SERVER:@USER:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb": {
		   "candidates": [], "episodes": 3, "intros": {"1": {"start": 30.0, "end": 95.5, "undone": 0, "learned": 1, "moves": false}},
		   "last_item": null, "name": "Zebra Crossing", "refused": false,
		   "rules": [{"id": "r1", "anchor": "start", "start": 30, "end": 70, "action": null, "origin": "marked", "created": 0, "corrected": false},
		             {"id": "r2", "anchor": "end", "start": 60, "end": 0, "action": "always", "origin": "learned", "created": 0, "corrected": false}],
		   "seasons": {"1": {"skips": [[30.0, 95.5]], "moves": false}, "2": {"skips": [], "moves": true}}
		  },
		  "@SERVER:@USER:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa": {
		   "candidates": [], "episodes": 0, "intros": {}, "last_item": null, "name": "harbor Lights", "refused": true, "rules": [], "seasons": {}
		  },
		  "@SERVER:@USER:cccccccccccccccccccccccccccccccc": {
		   "candidates": [{"id": "c1", "anchor": "start", "start": 10, "end": 40, "items": ["x"], "asked": false}],
		   "episodes": 1, "intros": {}, "last_item": null, "name": "Only A Seek So Far", "refused": false, "rules": [], "seasons": {}
		  },
		  "@SERVER:@OTHER:dddddddddddddddddddddddddddddddd": {
		   "candidates": [], "intros": {}, "name": "Another Sign-in's Show", "refused": false,
		   "rules": [{"id": "r9", "anchor": "start", "start": 1, "end": 20, "action": null, "origin": "marked"}], "seasons": {}
		  },
		  "99999999999999999999999999999999:@USER:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee": {
		   "candidates": [], "intros": {}, "name": "Another Server's Show", "refused": false,
		   "rules": [{"id": "r8", "anchor": "start", "start": 1, "end": 20, "action": null, "origin": "marked"}], "seasons": {}
		  }
		 },
		 "version": 2
		}
		""".Replace("@SERVER", ServerKey).Replace("@USER", UserKey).Replace("@OTHER", OtherUserKey);

	[Fact]
	public void TheShowsOfThisSignIn_AreReadFromTheFile_ByName_AsTheBackendListsThem()
	{
		File.WriteAllText(FilePath, Fixture());

		// the ids as Jellyfin gives them (dashes, capitals): the backend keys them without dashes, in lower case
		var rows = SkipRulesFile.ShowsOf(FilePath, Server, User)!;

		Assert.Equal(["harbor Lights", "Zebra Crossing"], rows.Select(r => r.Title)); // by name, any case; not the show with only a seek kept
		Assert.All(rows, r => Assert.True(r.IsShow));
		Assert.Equal((new string('b', 32), "2 rules · 2 learned intros", "Forget everything for Zebra Crossing"), (rows[1].SeriesId, rows[1].Detail, rows[1].ForgetName));
		Assert.Equal("No suggestions (you said never)", rows[0].Detail);
		Assert.DoesNotContain(rows, r => r.Title.StartsWith("Another", StringComparison.Ordinal)); // nothing of another sign-in or server

		// and the other sign-in sees only its own
		Assert.Equal(["Another Sign-in's Show"], SkipRulesFile.ShowsOf(FilePath, Server, OtherUserKey)!.Select(r => r.Title));
		Assert.Empty(SkipRulesFile.ShowsOf(FilePath, Server, new string('7', 32))!);
	}

	[Fact]
	public void AFileThatIsMissing_Empty_TooLarge_OrOdd_IsNoRows_AndNeverThrows()
	{
		// no file yet (nothing was ever played with mpv): none, which the list may say ("No skip rules yet")
		Assert.Empty(SkipRulesFile.ShowsOf(FilePath, Server, User)!);
		Assert.Empty(SkipRulesFile.ShowsOf(Path.Combine(_folder, "no-such-folder", SkipRulesFile.Name), Server, User)!);
		// no folder known: nothing known (null), as for every file below that can't be read for what it holds
		Assert.Null(SkipRulesFile.ShowsOf(null, Server, User));
		Assert.Null(SkipRulesFile.ShowsOf("", Server, User));

		File.WriteAllText(FilePath, Fixture());
		Assert.Empty(SkipRulesFile.ShowsOf(FilePath, null, User)!); // signed out
		Assert.Empty(SkipRulesFile.ShowsOf(FilePath, Server, " ")!);

		foreach (var odd in new[] { "", "   ", "{", "not json at all", "[]", "null", "42", "\"shows\"", "{\"shows\": []}", "{\"shows\": null}", "{\"version\": 2}" })
		{
			File.WriteAllText(FilePath, odd);
			Assert.Null(SkipRulesFile.ShowsOf(FilePath, Server, User));
		}

		// the file's own shape is right and a show's is not: that show is left out
		foreach (var odd in new[]
		{
			$"{{\"shows\": {{\"{ServerKey}:{UserKey}:{new string('b', 32)}\": \"a string\"}}}}",
			$"{{\"shows\": {{\"{ServerKey}:{UserKey}:{new string('b', 32)}\": {{\"name\": 5, \"rules\": {{}}, \"intros\": [], \"seasons\": 1, \"refused\": \"yes\"}}}}}}",
			$"{{\"shows\": {{\"{ServerKey}:{UserKey}:\": {{\"name\": \"No Series Id\", \"refused\": true}}}}}}",
		})
		{
			File.WriteAllText(FilePath, odd);
			Assert.Empty(SkipRulesFile.ShowsOf(FilePath, Server, User)!);
		}

		// a show whose name is not text is still a show ("A show"), as the list says of one
		File.WriteAllText(FilePath, $"{{\"shows\": {{\"{ServerKey}:{UserKey}:{new string('b', 32)}\": {{\"name\": null, \"refused\": true}}}}}}");
		Assert.Equal(["A show"], SkipRulesFile.ShowsOf(FilePath, Server, User)!.Select(r => r.Title));

		using (var large = File.Create(FilePath))
		{
			large.SetLength(SkipRulesFile.MaxBytes + 1);
		}

		Assert.Null(SkipRulesFile.ShowsOf(FilePath, Server, User));
	}

	[Fact]
	public void AFileAnotherProgramHolds_IsNoRows_AndTheReaderIsInNobodysWay()
	{
		File.WriteAllText(FilePath, Fixture());

		using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			Assert.Null(SkipRulesFile.ShowsOf(FilePath, Server, User)); // held: no rows, no error
		}

		Assert.Equal(2, SkipRulesFile.ShowsOf(FilePath, Server, User)!.Count); // and read again once it is let go

		// The backend saves by putting a new file in this one's place (os.replace). Windows refuses that while any other handle
		// is open, whatever the handle shares (tried here on Windows 11: access denied also with FileShare.Delete), and the
		// backend then writes the file in place (durable.replace_file). With the reader's handle open that write goes through,
		// and so does the backend's renaming an unreadable file aside.
		using (SkipRulesFile.Open(FilePath))
		{
			File.WriteAllText(FilePath, "{\"version\": 2, \"shows\": {}}"); // in place, as Python's open(path, "w")
			File.Move(FilePath, FilePath + ".corrupt");
		}

		Assert.Empty(SkipRulesFile.ShowsOf(FilePath, Server, User)!); // set aside: no file, none
		File.Move(FilePath + ".corrupt", FilePath);
		Assert.Empty(SkipRulesFile.ShowsOf(FilePath, Server, User)!); // and what was written in place is what is read

		// what the share is for: a reader opened the plain way stops the backend's write in place too, so nothing could be saved
		using (File.OpenRead(FilePath))
		{
			Assert.ThrowsAny<IOException>(() => File.WriteAllText(FilePath, Fixture()));
		}
	}

	[Fact]
	public async Task TheFind_ReadsTheShowsFromTheFile_AndStartsNoBackend()
	{
		File.WriteAllText(FilePath, Fixture());
		var backend = new Mock<IMpvBackend>(MockBehavior.Strict); // any call to it fails the test
		var list = new SkipRulesList(backend.Object, () => (Server, User), () => FilePath);

		Assert.True(list.ShowFromFile());

		backend.Verify(x => x.StartAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
		backend.Verify(x => x.SendAsync(It.IsAny<string>(), It.IsAny<JsonObject?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Never);
		Assert.Equal(2, list.Rows.Count);
		Assert.True(list.HasRows);
		Assert.Equal("", list.Status);
		// found by a show's name, as the page's filter reads a list's rows
		Assert.Contains(list.Rows, row => SettingsFind.Matches(SettingsFind.Words("zebra"), SettingsFind.RowWords(row)));
		Assert.DoesNotContain(list.Rows, row => SettingsFind.Matches(SettingsFind.Words("another"), SettingsFind.RowWords(row)));

		// the person opens the list (or forgets a row): the backend is asked as before, and its answer is what shows from then on
		var asked = new Mock<IMpvBackend>();
		asked.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<JsonObject?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(System.Text.Json.JsonSerializer.SerializeToNode(new BridgeSkipRulesList([new BridgeSkipShow("s1", "From The Backend", [], [], true)]), Bridge.JsonOptions));
		var opened = new SkipRulesList(asked.Object, () => (Server, User), () => FilePath);
		Assert.True(opened.ShowFromFile());
		await opened.LoadAsync();
		asked.Verify(x => x.StartAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
		Assert.Equal(["From The Backend"], opened.Rows.Select(r => r.Title));
		Assert.False(opened.ShowFromFile()); // the file never replaces the backend's answer
		Assert.Equal(["From The Backend"], opened.Rows.Select(r => r.Title));
	}

	[Fact]
	public void TheFind_WithNoFile_NoSignIn_OrNoShows_ShowsNothing_AndSaysNothing()
	{
		var backend = new Mock<IMpvBackend>(MockBehavior.Strict);

		var noFile = new SkipRulesList(backend.Object, () => (Server, User));
		Assert.False(noFile.ShowFromFile());

		// no file yet: there are none, and the list says so if the find opens it (by its Forget all)
		var missing = new SkipRulesList(backend.Object, () => (Server, User), () => FilePath);
		Assert.False(missing.ShowFromFile());
		Assert.Empty(missing.Rows);
		Assert.Equal(SkipRulesList.Empty, missing.Status);
		Assert.False(missing.CanForgetAll);

		// a file that can't be read for what it holds: nothing is said, least of all an error
		File.WriteAllText(FilePath, "{ not json");
		var odd = new SkipRulesList(backend.Object, () => (Server, User), () => FilePath);
		Assert.False(odd.ShowFromFile());
		Assert.Empty(odd.Rows);
		Assert.Equal("", odd.Status);

		File.WriteAllText(FilePath, Fixture());
		var signedOut = new SkipRulesList(backend.Object, () => (null, null), () => FilePath);
		Assert.False(signedOut.ShowFromFile());
		Assert.Empty(signedOut.Rows);
		Assert.Equal("", signedOut.Status);

		var noFolder = new SkipRulesList(backend.Object, () => (Server, User), () => null);
		Assert.False(noFolder.ShowFromFile());
	}

	/// <summary>
	/// The page marked the file as read before it read it: one read that failed (the backend saving at that moment holds the file) hid every
	/// skip rule from Find a setting until Settings was left. The find is done with the file only once it was read; a file that stays
	/// unreadable is given up on after a few words, not read at every letter.
	/// </summary>
	[Fact]
	public void TheFind_ReadsTheFileAgain_AfterAReadThatFailed_AndIsDoneOnceItWasRead()
	{
		File.WriteAllText(FilePath, Fixture());
		var backend = new Mock<IMpvBackend>(MockBehavior.Strict);
		var list = new SkipRulesList(backend.Object, () => (Server, User), () => FilePath);

		using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // the first word typed, while the file is held
		{
			Assert.False(list.ReadForFind()); // not done: nothing is known yet
			Assert.Empty(list.Rows);
		}

		Assert.True(list.ReadForFind()); // the next word: read now
		Assert.Equal(["harbor Lights", "Zebra Crossing"], list.Rows.Select(r => r.Title));
		File.WriteAllText(FilePath, "{\"version\": 2, \"shows\": {}}");
		Assert.True(list.ReadForFind()); // done: not read again for this visit
		Assert.Equal(2, list.Rows.Count);

		// no file is "none yet", which is an answer: done at once
		File.Delete(FilePath);
		Assert.True(new SkipRulesList(backend.Object, () => (Server, User), () => FilePath).ReadForFind());

		// one that stays unreadable is tried a few times, then left alone
		File.WriteAllText(FilePath, "{ not json");
		var odd = new SkipRulesList(backend.Object, () => (Server, User), () => FilePath);
		Assert.Equal([false, false, true, true], Enumerable.Range(0, SkipRulesList.FindTries + 1).Select(_ => odd.ReadForFind()));
		Assert.Empty(odd.Rows);

		// and the page asks it that way
		var page = ClearPaths.Text("FluentFin", "Views", "SettingsPage.xaml.cs");
		Assert.Contains("_findReadSkipRules = SkipRulesExpander.IsExpanded || ViewModel.SkipRules.ReadForFind();", page, StringComparison.Ordinal);
	}
}
