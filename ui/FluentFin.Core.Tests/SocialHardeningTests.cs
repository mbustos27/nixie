using System.Net.Http;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social): the reviewer's findings 5 and 7 to 11. Port closing, packs, names and the key's file.
[Collection("PortOpeningStatic")]
public sealed class PortOpeningHardeningTests
{
	private sealed class Recording : IPortOpener
	{
		private int _inside;
		private readonly object _gate = new();
		public int MostAtOnce { get; private set; }
		public List<string> Calls { get; } = [];
		public Func<string, Task<bool>> Behave { get; set; } = _ => Task.FromResult(true);

		private async Task<bool> Run(string what)
		{
			lock (_gate)
			{
				Calls.Add(what);
				MostAtOnce = Math.Max(MostAtOnce, ++_inside);
			}

			try
			{
				await Task.Delay(40);
				return await Behave(what);
			}
			finally
			{
				lock (_gate)
				{
					_inside--;
				}
			}
		}

		public async Task<int?> OpenAsync(int port, int outside, CancellationToken cancel) => await Run("open") ? outside : null;

		public Task<bool> CloseAsync(int port, int outside, CancellationToken cancel) => Run("close");
	}

	private static string Note() => Path.Combine(Path.GetTempPath(), $"portmap-{Guid.NewGuid():N}.json");

	[Fact]
	public async Task AClose_AndTheNextPartysOpen_NeverTalkToTheRouterAtTheSameTime()
	{
		var rec = new Recording();
		var note = Note();
		using var opening = new PortOpening(rec, note, () => true);
		Assert.True(await opening.OpenAsync(47820));
		opening.CloseInBackground(); // Leave...
		Assert.True(await opening.OpenAsync(47821)); // ...then Make an invite at once
		opening.Close();
		Assert.Equal(1, rec.MostAtOnce);
		Assert.Equal((2, 2), (rec.Calls.Count(c => c == "open"), rec.Calls.Count(c => c == "close")));
		Assert.Null(opening.OpenPort);
		Assert.False(File.Exists(note));
	}

	[Fact]
	public async Task ACloseForTheEarlierParty_NeverTakesDownTheNextPartysMapping_OnTheSamePort()
	{
		var rec = new Recording();
		var note = Note();
		using var opening = new PortOpening(rec, note, () => true);
		await opening.OpenAsync(47820);
		opening.CloseInBackground(); // the first party ends...
		await opening.OpenAsync(47820); // ...and the next one makes an invite on the same port
		await Task.Delay(600); // the earlier close has had its turn
		Assert.Equal(47820, opening.OpenPort);
		Assert.True(File.Exists(note));
		opening.Close();
		Assert.Null(opening.OpenPort);
	}

	[Fact]
	public async Task AClose_WhileTheRouterIsStillBeingAsked_ClosesThatPortOnceItIsOpen()
	{
		var rec = new Recording();
		var asked = new TaskCompletionSource();
		var answer = new TaskCompletionSource<bool>();
		rec.Behave = what => { if (what == "open") { asked.TrySetResult(); return answer.Task; } return Task.FromResult(true); };
		var note = Note();
		using var opening = new PortOpening(rec, note, () => true);
		var open = opening.OpenAsync(47820);
		await asked.Task;
		opening.CloseInBackground(); // the friend is in before the router answers
		answer.SetResult(true);
		await open;
		for (var i = 0; i < 100 && opening.OpenPort is not null; i++)
		{
			await Task.Delay(50);
		}

		Assert.Null(opening.OpenPort);
		Assert.Contains("close", rec.Calls);
	}

	[Fact]
	public async Task ACloseThatThrows_EscapesNothing_KeepsTheNote_AndALaterCloseTriesAgain()
	{
		var rec = new Recording();
		var note = Note();
		using var opening = new PortOpening(rec, note, () => true);
		await opening.OpenAsync(47820);
		rec.Behave = what => what == "close" ? throw new HttpRequestException("router said no") : Task.FromResult(true);
		opening.Close(); // does not throw
		Assert.True(File.Exists(note)); // the next start removes it
		Assert.Equal(47820, opening.OpenPort); // still believed open: the next close tries again
		rec.Behave = _ => Task.FromResult(true);
		opening.Close();
		Assert.False(File.Exists(note));
		Assert.Null(opening.OpenPort);
	}

	[Fact]
	public async Task ACloseThatSaysNoOnce_IsTriedOnceMoreInTheBackground()
	{
		var rec = new Recording();
		var note = Note();
		using var opening = new PortOpening(rec, note, () => true);
		await opening.OpenAsync(47820);
		var closes = 0;
		rec.Behave = what => Task.FromResult(what != "close" || ++closes > 1);
		opening.CloseInBackground();
		for (var i = 0; i < 200 && File.Exists(note); i++)
		{
			await Task.Delay(50);
		}

		Assert.False(File.Exists(note));
		Assert.Equal(2, closes);
	}

	[Fact]
	public async Task AnOpenThatThrows_IsSaidAsNo_AndTheMappingItMayHaveMadeIsStillClosed()
	{
		var rec = new Recording { Behave = what => what == "open" ? throw new System.Net.Sockets.SocketException() : Task.FromResult(true) };
		var note = Note();
		using var opening = new PortOpening(rec, note, () => true);
		Assert.False(await opening.OpenAsync(47820));
		Assert.True(File.Exists(note));
		rec.Behave = _ => Task.FromResult(true);
		opening.Close();
		Assert.False(File.Exists(note));
	}

	[Fact]
	public async Task TheMappingIsAskedForAgainBeforeTheRoutersLeaseRunsOut()
	{
		var rec = new Recording();
		using var opening = new PortOpening(rec, Note(), () => true, TimeSpan.FromMilliseconds(150));
		await opening.OpenAsync(47820);
		for (var i = 0; i < 100 && rec.Calls.Count(c => c == "open") < 2; i++)
		{
			await Task.Delay(50);
		}

		Assert.True(rec.Calls.Count(c => c == "open") >= 2);
		opening.Close();
	}
}

// the packs and the friends
public sealed class SocialHardeningTests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-social-h-" + Guid.NewGuid().ToString("N"));
	private readonly SocialIdentity _sam = SocialIdentity.Create("Sam");
	private readonly SocialIdentity _kim = SocialIdentity.Create("Kim");

	public void Dispose()
	{
		_sam.Dispose();
		_kim.Dispose();
		if (Directory.Exists(_dir))
		{
			Directory.Delete(_dir, true);
		}
	}

	private SocialStore Store(Func<byte[], byte[]?>? unprotect = null) => new(Path.Combine(_dir, "social.json"), b => b, unprotect ?? (b => b));

	private static SuggestionPack PackOf(params PackTitle[] titles) => new(SuggestionPack.CurrentVersion, Guid.NewGuid().ToString("N"), Now, null, titles);

	[Fact]
	public void TheSameTitlesFromTheSameFriend_UnderANewPackId_AreAlreadyHad_AndAnotherFriendsPackWithTheSameIdIsKept()
	{
		var store = Store();
		store.AddFriend(_sam.Me.ToCode());
		store.AddFriend(_kim.Me.ToCode());
		var heat = new PackTitle(PackTitle.Movie, "Heat", Imdb: "tt0113277");
		var first = store.Receive(PackOf(heat).Encode(_sam), Now);
		Assert.False(first.Duplicate);
		var again = store.Receive(PackOf(heat).Encode(_sam), Now.AddMinutes(1)); // a new id, the same titles
		Assert.True(again.Duplicate);
		Assert.Single(store.Inbox());

		// a pack id seen in a group chat can't be used to shut out the real pack from someone else
		var shared = PackOf(new PackTitle(PackTitle.Movie, "Alien", Imdb: "tt0078748"));
		store.Receive(shared.Encode(_sam), Now.AddMinutes(2));
		var kims = store.Receive((shared with { Titles = [new PackTitle(PackTitle.Movie, "Aliens", Imdb: "tt0090605")] }).Encode(_kim), Now.AddMinutes(3));
		Assert.False(kims.Duplicate);
		Assert.Equal(3, store.Inbox().Count);
	}

	[Fact]
	public void FriendsViewModel_SaysAlreadyHadThese_OnARepeat()
	{
		var store = Store();
		store.AddFriend(_sam.Me.ToCode());
		var vm = new FriendsViewModel(store, null, new FixedTime(Now));
		vm.Load();
		var text = PackOf(new PackTitle(PackTitle.Movie, "Heat", Imdb: "tt0113277")).Encode(_sam);
		vm.PasteCommand.Execute(text);
		Assert.StartsWith("Got 1 title", vm.Notice);
		vm.PasteCommand.Execute(text);
		Assert.Equal("Already had these from Sam.", vm.Notice);
	}

	private sealed class FixedTime(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	[Fact]
	public void ATitleOfAnUnknownKind_OrWithLongOrOddIds_IsDropped_AndTheRestKept()
	{
		var store = Store();
		store.AddFriend(_sam.Me.ToCode());
		var result = store.Receive(PackOf(
			new PackTitle("music", "Not a film", Tmdb: "1"), // matched against both tables if kept
			new PackTitle("", "No kind", Tmdb: "2"),
			new PackTitle(PackTitle.Movie, "Long id", Tmdb: new string('9', 5000)),
			new PackTitle(PackTitle.Movie, "Odd id", Imdb: "tt1; DROP"),
			new PackTitle(PackTitle.Movie, "Fine", Year: 1999, Tmdb: "603", Imdb: "tt0133093 ")).Encode(_sam), Now);
		var titles = result.Pack!.Titles;
		Assert.Equal(["Fine"], titles.Select(t => t.Name));
		Assert.Equal("603", titles[0].Tmdb);
		Assert.Null(titles[0].Imdb); // the id with a space is no id; the other id still matches
	}

	[Fact]
	public void NamesAndNotes_LoseBidiOverrides_ZeroWidthCharacters_AndAreCutBetweenCharacters()
	{
		Assert.Equal("Sam", Friend.CleanName("\u202eSam\u200b\u2066"));
		Assert.Equal("Sam Lee", Friend.CleanName("Sam\u2028 Lee").Replace("  ", " "));
		Assert.Equal("ab", SuggestionPack.CleanNote("a\u200db\u202e"));
		var emoji = new string('a', 31) + "\U0001F600\U0001F600"; // a surrogate pair straddles the 32-unit cut
		var cut = Friend.CleanName(emoji);
		Assert.True(cut.Length <= Friend.MaxName);
		Assert.DoesNotContain('\uFFFD', cut);
		Assert.All(cut.Where(char.IsSurrogate), c => Assert.True(cut.Count(char.IsHighSurrogate) == cut.Count(char.IsLowSurrogate), "a half of a pair was left"));
		Assert.Equal(new string('a', 31), Friend.CleanName(new string('a', 31) + "e\u0301x")); // an e with its accent is one character: both or neither
	}

	[Fact]
	public void AFriendId_IsAtLeast128Bits()
	{
		Assert.Equal(32, _sam.Me.Id.Length);
		Assert.NotEqual(_sam.Me.Id, _kim.Me.Id);
	}

	[Fact]
	public void ADamagedFile_IsKept_TheIdentityIsRemade_AndTheUserIsToldOnce()
	{
		Directory.CreateDirectory(_dir);
		var file = Path.Combine(_dir, "social.json");
		File.WriteAllText(file, "{ this is not json");
		var store = Store();
		using var made = store.Identity("Me");
		Assert.Single(Directory.GetFiles(_dir, "social.json.damaged-*")); // the old file is still there
		Assert.Equal("Your friend code changed. Send your friends the new one.", store.TakeIdentityNotice());
		Assert.Null(store.TakeIdentityNotice()); // once
		using var again = store.Identity("Me");
		Assert.Equal(made.Me.Id, again.Me.Id); // and the new one is kept
	}

	[Fact]
	public void AKeyThatCantBeOpenedAnyMore_KeepsTheFile_AndTellsTheUser_NotASilentNewKey()
	{
		var first = Store();
		using var original = first.Identity("Me");
		first.AddFriend(_sam.Me.ToCode());
		var afterReset = Store(unprotect: _ => null); // a profile reset: Windows can't open what it protected
		using var remade = afterReset.Identity("Me");
		Assert.NotEqual(original.Me.Id, remade.Me.Id);
		Assert.Equal("Your friend code changed. Send your friends the new one.", afterReset.TakeIdentityNotice());
		Assert.NotEmpty(Directory.GetFiles(_dir, "social.json.damaged-*"));
		Assert.Single(afterReset.Friends()); // the friends stay
		var vm = new FriendsViewModel(Store(unprotect: _ => null), null, new FixedTime(Now));
		_ = vm; // (the page shows the notice through Load; covered below)
	}

	[Fact]
	public void FriendsPage_ShowsTheChangedCodeNotice_OnLoad()
	{
		var first = Store();
		using var original = first.Identity("Me");
		var vm = new FriendsViewModel(Store(unprotect: _ => null), null, new FixedTime(Now));
		vm.Load();
		Assert.Equal("Your friend code changed. Send your friends the new one.", vm.Notice);
	}

	[Fact]
	public void ASaveThatFails_IsSaid_NotThrown()
	{
		var blocked = Path.Combine(_dir, "social.json");
		Directory.CreateDirectory(blocked); // the file's name is a folder: every write fails
		var store = new SocialStore(blocked, b => b, b => b);
		Assert.True(store.AddFriend(_sam.Me.ToCode())); // in memory, until Nixie closes
		Assert.True(store.SaveFailed);
		var vm = new FriendsViewModel(store, null, new FixedTime(Now));
		vm.PasteCommand.Execute(_kim.Me.ToCode());
		Assert.Contains("couldn't save", vm.Notice);
	}
}
