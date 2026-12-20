using FluentFin.Core.Outside;
using FluentFin.Core.Social;
using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social): friend codes, signed suggestion packs and the inbox, all on this PC
public sealed class SocialPackTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-social-" + Guid.NewGuid().ToString("N"));
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
	private readonly SocialIdentity _sam = SocialIdentity.Create("Sam");
	private readonly SocialIdentity _alex = SocialIdentity.Create("Alex");

	public void Dispose()
	{
		_sam.Dispose();
		_alex.Dispose();
		if (Directory.Exists(_dir))
		{
			Directory.Delete(_dir, true);
		}
	}

	private SocialStore Store() => new(Path.Combine(_dir, "social.json"), b => b, b => b);

	private static SuggestionPack Pack(string? note = "Watch this") => SuggestionPack.Create(
		[new PackTitle(PackTitle.Show, "Severance", 2022, Tmdb: "95396", Imdb: "tt11280740", Tvdb: "371980"), new PackTitle(PackTitle.Movie, "Heat", 1995, Imdb: "tt0113277")], note, Now);

	[Fact]
	public void FriendCode_RoundTrips_AndCarriesNoServerOrSecret()
	{
		var code = _sam.Me.ToCode();
		var back = Friend.TryParse("  " + code[..20] + "\n" + code[20..] + " ");
		Assert.NotNull(back);
		Assert.Equal(("Sam", _sam.Me.Id), (back!.Name, back.Id));
		Assert.StartsWith("NXF1-", code);
		Assert.True(code.Length < 200);
		Assert.DoesNotContain(Convert.ToBase64String(_sam.ExportPrivate())[..16], code);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("hello")]
	[InlineData("NXF1-")]
	[InlineData("NXF1-!!!!")]
	[InlineData("NXF1-AAAA")]
	public void FriendCode_Garbage_IsRefused(string? code) => Assert.Null(Friend.TryParse(code));

	[Fact]
	public void FriendCode_NotOnTheCurve_OrTruncated_IsRefused()
	{
		var code = _sam.Me.ToCode();
		Assert.Null(Friend.TryParse(code[..^4]));
		var bytes = new byte[1 + 3 + 64];
		bytes[0] = 3;
		System.Text.Encoding.ASCII.GetBytes("Sam").CopyTo(bytes, 1);
		Assert.Null(Friend.TryParse("NXF1-" + Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'))); // all zeros: no such point
	}

	[Fact]
	public void Pack_RoundTrips_FromAFriend()
	{
		var text = Pack().Encode(_sam);
		var result = SuggestionPack.Decode(text, [_sam.Me]);
		Assert.True(result.IsOk);
		Assert.Equal("Sam", result.From!.Name);
		Assert.Equal("Watch this", result.Pack!.Note);
		Assert.Equal(["Severance", "Heat"], result.Pack.Titles.Select(t => t.Name));
		Assert.DoesNotContain("http", text);
	}

	[Fact]
	public void Pack_ChangedOrFromSomeoneElse_IsRefused()
	{
		var text = Pack().Encode(_sam);
		var parts = text.Split('.');
		var body = Convert.FromBase64String(parts[1].Replace('-', '+').Replace('_', '/').PadRight((parts[1].Length + 3) / 4 * 4, '='));
		body[10] ^= 1;
		var tampered = parts[0] + "." + Convert.ToBase64String(body).TrimEnd('=').Replace('+', '-').Replace('/', '_') + "." + parts[2];
		var bad = SuggestionPack.Decode(tampered, [_sam.Me]);
		Assert.False(bad.IsOk);
		Assert.NotNull(bad.Error);

		var unknown = SuggestionPack.Decode(text, [_alex.Me]);
		Assert.False(unknown.IsOk);
		Assert.True(unknown.IsUnknown);
		Assert.Contains("Add their friend code", unknown.Error);

		// Alex signs a pack that says it is from Sam's id: Sam's key doesn't verify it
		var forged = SuggestionPack.Decode(Pack().Encode(_alex), [new Friend("Sam", _alex.Me.PublicKey)]);
		Assert.True(forged.IsOk); // the key is the person: a friend named Sam holding Alex's key IS Alex
		Assert.Equal(_alex.Me.Id, forged.From!.Id);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("NXP1.")]
	[InlineData("NXP1.abc")]
	[InlineData("NXP1.e30.AAAA")]
	[InlineData("NXP9.e30.AAAA")]
	public void Pack_Garbage_NeverThrows(string? text)
	{
		var result = SuggestionPack.Decode(text, [_sam.Me]);
		Assert.False(result.IsOk);
		Assert.False(string.IsNullOrEmpty(result.Error));
	}

	[Fact]
	public void Pack_Limits_AreEnforced()
	{
		var many = Enumerable.Range(0, 80).Select(i => new PackTitle(PackTitle.Movie, "Film " + i, Tmdb: i.ToString()));
		var pack = SuggestionPack.Create([.. many, new PackTitle(PackTitle.Movie, "No ids")], new string('x', 500) + "\n", Now);
		Assert.Equal(SuggestionPack.MaxTitles, pack.Titles.Count);
		Assert.Equal(SuggestionPack.MaxNote, pack.Note!.Length);
		Assert.Null(SuggestionPack.Create([], "  \t ", Now).Note);
		Assert.False(SuggestionPack.Decode(new string('A', SuggestionPack.MaxText + 1), [_sam.Me]).IsOk);
	}

	[Fact]
	public void Titles_MatchAcrossServers_ByProviderIds()
	{
		var title = Pack().Titles[0];
		Assert.Equal(new OutsideRef("95396", "tt11280740", "371980", IndexKind.Series), title.ToRef());
		Assert.Equal(IndexKind.Movie, Pack().Titles[1].ToRef().Kind);
	}

	[Fact]
	public void Store_AddsFriends_ReceivesOnce_AndKeepsDismissals()
	{
		var store = Store();
		Assert.False(store.AddFriend("nope"));
		Assert.False(store.AddFriend(_sam.Me.ToCode(), _sam.Me)); // not yourself
		Assert.False(store.Receive(Pack().Encode(_sam), Now).IsOk); // not a friend yet
		Assert.True(store.AddFriend(_sam.Me.ToCode()));
		var text = Pack("one").Encode(_sam);
		Assert.True(store.Receive(text, Now).IsOk);
		Assert.True(store.Receive(text, Now.AddMinutes(1)).IsOk);
		Assert.Single(store.Inbox());
		Assert.Equal(1, store.NewCount());

		var again = Store(); // a restart
		Assert.Single(again.Friends());
		Assert.Single(again.Inbox());
		again.Dismiss(again.Inbox()[0].PackId);
		Assert.Empty(Store().Inbox());
		Assert.Single(Store().Inbox(includeDismissed: true));
		Assert.Equal(0, Store().NewCount());
	}

	[Fact]
	public void Store_RemovingAFriend_RemovesTheirPacks_AndOldPacksAreKept200()
	{
		var store = Store();
		store.AddFriend(_sam.Me.ToCode());
		for (var i = 0; i < SocialStore.MaxInbox + 5; i++)
		{
			store.Receive(Pack("n" + i).Encode(_sam), Now.AddMinutes(i));
		}

		Assert.Equal(SocialStore.MaxInbox, store.Inbox().Count);
		store.RemoveFriend(_sam.Me.Id);
		Assert.Empty(store.Friends());
		Assert.Empty(store.Inbox(true));
	}

	[Fact]
	public void Store_Identity_IsKept_AndADamagedFileStartsEmpty()
	{
		var store = Store();
		var first = store.Identity("Me");
		Assert.Equal(first.Me.Id, Store().Identity("Other").Me.Id);
		File.WriteAllText(Path.Combine(_dir, "social.json"), "{ not json");
		Assert.Empty(Store().Friends());
		Assert.Empty(Store().Inbox());
	}
}
