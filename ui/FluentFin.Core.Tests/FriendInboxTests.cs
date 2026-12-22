using System.Net;
using System.Text;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (friend inbox, docs/FRIEND-INBOX.md): addresses and links, sealing and opening, request signing against the Worker, the poll schedule and one poll.</summary>
public sealed class FriendInboxTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);

	private static SuggestionPack Pack(int titles = 2, string? note = "Try these") =>
		SuggestionPack.Create(Enumerable.Range(1, titles).Select(i => new PackTitle(PackTitle.Movie, $"Film {i}", 2000 + i % 20, Tmdb: (1000 + i).ToString())), note, Now);

	// ---- the Worker's own test of the same bytes: seed 1..32, signed by node's WebCrypto (tools/friend-inbox)
	[Fact]
	public void A_request_is_signed_exactly_as_the_Worker_checks_it()
	{
		var me = InboxIdentity.Load([.. Enumerable.Range(1, 32).Select(i => (byte)i)], "Sam")!;
		Assert.Equal("ebVWLo_mVPlAeLES6KmLp5AfhTrmlb7X4OORC60ElmQ", Base64Url.Encode(me.Me.PublicKey));
		Assert.Equal("65b60673d6ed884bf01c2c222d82ada0740f29ac3355d6a925c81f17f47a27b8", me.Me.BoxHash);
		var box = new Uri("https://relay.example" + InboxRequests.BoxPath(me.Me));
		var headers = InboxRequests.Sign(me, "GET", new Uri(box, "?since=5"), 1_800_000_000_000);
		Assert.Equal("1gzId7SOeBXvYeVKIxqaIKtXkSIfBqaYaBv2kxlVknYfv9d47d6KHzjWVgBVTTSo-1YSzAc8Ig2q-mOga5DmDg", headers["X-Sig"]);
		Assert.Equal("kGM_QT8wCyraB4B6pY9Ck5IRvc5WM0Zu4fp2SdPRKmtV8LPal8yKACU03eX_pjJxkU7M6PwRoKgSIqH560naDA",
			InboxRequests.Sign(me, "PUT", box, 1_800_000_000_000, Encoding.ASCII.GetBytes("NXS1.AAAA"))["X-Sig"]);
		Assert.Equal("1800000000000", headers["X-Ts"]);
		Assert.Equal("ebVWLo_mVPlAeLES6KmLp5AfhTrmlb7X4OORC60ElmQ", headers["X-Key"]);
	}

	[Fact]
	public void An_address_round_trips_and_bad_ones_are_none()
	{
		var me = InboxIdentity.Create("Sam").Me;
		var back = InboxAddress.TryParse("  " + me.ToCode() + "\n");
		Assert.Equal("Sam", back!.Name);
		Assert.Equal(me.PublicKey, back.PublicKey);
		Assert.Null(InboxAddress.TryParse(null));
		Assert.Null(InboxAddress.TryParse("NXI1-"));
		Assert.Null(InboxAddress.TryParse("NXI1-AAAA"));
		Assert.Null(InboxAddress.TryParse(me.ToCode()[..^4]));
		Assert.Null(InboxAddress.TryParse("NXF1-" + me.ToCode()[5..]));
	}

	[Fact]
	public void Links_give_the_person_from_either_form_and_nothing_else()
	{
		var me = InboxIdentity.Create("Sam").Me;
		Assert.Equal(me.PublicKey, FriendLink.TryParse(FriendLink.ToNixieLink(me))!.Inbox!.PublicKey);
		Assert.Equal("Sam", FriendLink.TryParse(FriendLink.ToPageLink(FriendLink.Site + "/", me))!.Name);
		Assert.Equal("Sam", FriendLink.TryParse(me.ToCode())!.Name);

		var old = new Friend("Pat", SocialIdentity.Create("Pat").Me.PublicKey);
		var linked = FriendLink.TryParse($"nixie://friend?code={Uri.EscapeDataString(old.ToCode())}")!;
		Assert.Null(linked.Inbox);
		Assert.Equal("Pat", linked.Friend!.Name);

		Assert.Null(FriendLink.TryParse("nixie://play?code=" + me.ToCode()));
		Assert.Null(FriendLink.TryParse("https://x.pages.dev/other#" + me.ToCode()));
		Assert.Null(FriendLink.TryParse("nixie://friend?code=junk"));
		Assert.Null(FriendLink.TryParse(new string('a', 700)));
		Assert.Null(FriendLink.TryParse(""));
	}

	/// <summary>1.21.1: any page can write a link, so only Nixie's own two forms are read, and nothing in them is decoded.</summary>
	[Fact]
	public void A_link_is_read_to_the_letter()
	{
		var code = InboxIdentity.Create("Sam").Me.ToCode();
		foreach (var good in new[] { code, $" {code}\r\n", $"NIXIE://Friend?code={code}", $"nixie://friend/?code={code}", $"https://nixie-app.pages.dev/f#{code}" })
		{
			Assert.Equal("Sam", FriendLink.TryParse(good)?.Name);
		}

		var look = code.Replace('N', '\u039D'); // a Greek Nu
		foreach (var bad in new[]
		{
			$"nixie://friend?code={code[..^1]}%{(int)code[^1]:X2}", // an escaped last letter
			$"nixie://friend?code={code}&x=1", $"nixie://friend?x=1&code={code}", $"nixie://friend?code={code}/", $"nixie://friend@x?code={code}",
			$"https://nixie-app.pages.dev.example/f#{code}", $"https://nixie\u2010app.pages.dev/f#{code}", $"https://x@nixie-app.pages.dev/f#{code}", $"http://nixie-app.pages.dev/f#{code}",
			$"https://nixie-app.pages.dev/f?c=1#{code}", look, $"nixie://friend?code={look}", $"nixie://friend?code={code[..9]}\u200B{code[9..]}", $"\u00A0{code}", $"{code[..9]} {code[9..]}", code + "\0", code + "=",
		})
		{
			Assert.True(FriendLink.TryParse(bad) is null, bad);
		}

		Assert.Null(FriendLink.TryParse(new string(' ', 5_000_000) + code)); // too long is told by its length
	}

	[Theory]
	[InlineData("ab\r\ncd\n ef", "abcdef")]
	[InlineData("\tab cd ", "abcd")]
	[InlineData(null, "")]
	public void A_pasted_code_is_whole_however_it_was_broken(string? pasted, string code) => Assert.Equal(code, PastedCode.Join(pasted));

	[Fact]
	public void A_sealed_pack_opens_for_the_recipient_only()
	{
		var alice = InboxIdentity.Create("Alice");
		var bob = InboxIdentity.Create("Bob");
		var carol = InboxIdentity.Create("Carol");
		var sealedText = SealedPack.Seal(Pack(), alice, bob.Me)!;

		Assert.StartsWith(SealedPack.Prefix, sealedText);
		Assert.DoesNotContain("Film", sealedText);
		var opened = SealedPack.Open(sealedText, bob, [alice.Me]);
		Assert.True(opened.IsOk);
		Assert.Equal("Alice", opened.From!.Name);
		Assert.Equal(["Film 1", "Film 2"], opened.Pack!.Titles.Select(t => t.Name));
		Assert.Equal("Try these", opened.Pack.Note);
		Assert.False(SealedPack.Open(sealedText, carol, [alice.Me]).IsOk); // not sealed to her
	}

	[Fact]
	public void A_pack_from_someone_not_added_is_dropped_as_unknown()
	{
		var alice = InboxIdentity.Create("Alice");
		var bob = InboxIdentity.Create("Bob");
		var text = SealedPack.Seal(Pack(), alice, bob.Me)!;
		var result = SealedPack.Open(text, bob, [InboxIdentity.Create("Dan").Me]);
		Assert.False(result.IsOk);
		Assert.True(result.IsUnknownSender);
	}

	[Fact]
	public void A_forged_or_changed_pack_is_dropped()
	{
		var alice = InboxIdentity.Create("Alice");
		var mallory = InboxIdentity.Create("Mallory");
		var bob = InboxIdentity.Create("Bob");
		var good = SealedPack.Seal(Pack(), alice, bob.Me)!;
		var bytes = Base64Url.TryDecode(good[SealedPack.Prefix.Length..])!;

		// Mallory knows Bob's public key, so she can seal a whole valid pack that names Alice as the sender; only the signature gives her away
		var forged = SealedPack.SealAll(Pack(), mallory, bob.Me, claimedSender: alice.Me.PublicKey);
		Assert.False(SealedPack.Open(forged, bob, [alice.Me]).IsOk);

		// one flipped bit in the ciphertext
		var flipped = (byte[])bytes.Clone();
		flipped[100] ^= 1;
		Assert.False(SealedPack.Open(SealedPack.Prefix + Base64Url.Encode(flipped), bob, [alice.Me]).IsOk);

		// sealed to Bob, replayed into Carol's box: her key isn't the one signed
		var carol = InboxIdentity.Create("Carol");
		Assert.False(SealedPack.Open(good, carol, [alice.Me]).IsOk);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("NXS1.")]
	[InlineData("NXS1.AAAA")]
	[InlineData("hello")]
	public void Junk_is_dropped_without_throwing(string? text) =>
		Assert.False(SealedPack.Open(text, InboxIdentity.Create("Bob"), [InboxIdentity.Create("A").Me]).IsOk);

	[Fact]
	public void A_full_pack_of_fifty_titles_fits_the_relays_sixteen_kilobytes()
	{
		var alice = InboxIdentity.Create("Alice");
		var bob = InboxIdentity.Create("Bob");
		var big = SuggestionPack.Create(Enumerable.Range(1, 50).Select(i =>
			new PackTitle(PackTitle.Show, $"Long title no. {i} with words", 2010, Tmdb: (900000 + i * 7919).ToString(), Imdb: "tt" + (1000000 + i * 104729), Tvdb: (300000 + i * 31).ToString())), "n", Now);
		var text = SealedPack.Seal(big, alice, bob.Me)!;
		Assert.True(text.Length <= SealedPack.MaxText);
		var opened = SealedPack.Open(text, bob, [alice.Me]);
		Assert.True(opened.IsOk);
		Assert.Equal(50, opened.Pack!.Titles.Count); // at 4 KB this was cut to about a dozen
		Assert.Equal("Long title no. 1 with words", opened.Pack.Titles[0].Name);
	}

	[Fact]
	public void A_pack_whose_note_alone_cannot_fit_is_not_sealed()
	{
		var huge = SuggestionPack.Create([], new string('x', 140), Now) with { Id = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16000)) };
		Assert.Null(SealedPack.Seal(huge, InboxIdentity.Create("A"), InboxIdentity.Create("B").Me));
	}

	[Fact]
	public void A_sealed_pack_is_ordinary_text_the_relay_counts_in_characters()
	{
		var text = SealedPack.Seal(Pack(), InboxIdentity.Create("A"), InboxIdentity.Create("B").Me)!;
		Assert.All(text, c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'));
	}

	// ---- schedule
	[Fact]
	public void The_pace_is_thirty_minutes_and_backs_off_to_six_hours()
	{
		var s = new InboxSchedule(() => 0.5); // no spread
		Assert.Equal(TimeSpan.FromMinutes(30), s.Succeeded());
		Assert.Equal(TimeSpan.FromHours(1), s.Failed());
		Assert.Equal(TimeSpan.FromHours(2), s.Failed());
		Assert.Equal(TimeSpan.FromHours(4), s.Failed());
		Assert.Equal(TimeSpan.FromHours(6), s.Failed());
		Assert.Equal(TimeSpan.FromHours(6), s.Failed());
		Assert.Equal(TimeSpan.FromMinutes(30), s.Succeeded());
		Assert.Equal(0, s.Failures);
	}

	[Fact]
	public void The_relays_Retry_After_is_never_undercut_but_capped_at_six_hours()
	{
		var s = new InboxSchedule(() => 0.5);
		Assert.Equal(TimeSpan.FromHours(3), s.Failed(TimeSpan.FromHours(3)));
		Assert.Equal(TimeSpan.FromHours(6), new InboxSchedule(() => 0.5).Failed(TimeSpan.FromDays(2)));
	}

	[Fact]
	public void The_spread_stays_within_ten_percent_and_never_polls_faster_than_27_minutes()
	{
		Assert.Equal(TimeSpan.FromMinutes(27), new InboxSchedule(() => 0).Succeeded());
		Assert.Equal(TimeSpan.FromMinutes(33), new InboxSchedule(() => 1).Succeeded());
		Assert.Equal(TimeSpan.FromMinutes(27), new InboxSchedule(() => -5).Succeeded());
	}

	[Fact]
	public void A_reset_after_sleep_clears_the_backoff()
	{
		var s = new InboxSchedule(() => 0.5);
		s.Failed();
		s.Failed();
		s.Reset();
		Assert.Equal(0, s.Failures);
	}

	// ---- one poll against a stand-in relay
	[Fact]
	public async Task A_poll_sends_the_queue_reads_the_box_keeps_friends_drops_strangers_and_deletes_all()
	{
		var alice = InboxIdentity.Create("Alice");
		var bob = InboxIdentity.Create("Bob");
		var stranger = InboxIdentity.Create("Eve");
		var relay = new FakeRelay(bob.Me);
		relay.Boxed.Add((7, SealedPack.Seal(Pack(1), alice, bob.Me)!));
		relay.Boxed.Add((9, SealedPack.Seal(Pack(1), stranger, bob.Me)!));
		relay.Boxed.Add((12, "garbage"));

		var poller = new InboxPoller(Client(relay, bob), bob, () => [alice.Me], new InboxSchedule(() => 0.5));
		Assert.True(poller.Enqueue(alice.Me, Pack(1)));
		var result = await poller.PollAsync();

		Assert.Equal(InboxFailure.None, result.Failure);
		Assert.Equal(1, result.Sent);
		Assert.Equal(0, result.Waiting);
		Assert.Single(result.Received);
		Assert.Equal("Alice", result.Received[0].From.Name);
		Assert.Equal(2, result.Dropped);
		Assert.Equal([7L, 9L, 12L], relay.Deleted);
		Assert.Equal(TimeSpan.FromMinutes(30), result.NextIn);
		Assert.Equal(1, relay.PutCount);
		Assert.True(relay.AllSignedAndFresh); // every call carried a good signature and a clock inside the Worker's 5 minutes

		// the next poll asks for the whole box again: what was read is gone from it
		relay.Boxed.Clear();
		await poller.PollAsync();
		Assert.Contains("since=0", relay.LastQuery);
	}

	[Fact]
	public async Task A_busy_or_offline_relay_keeps_the_queue_and_backs_off()
	{
		var alice = InboxIdentity.Create("Alice");
		var bob = InboxIdentity.Create("Bob");
		var relay = new FakeRelay(bob.Me) { PutStatus = HttpStatusCode.TooManyRequests, RetryAfter = TimeSpan.FromHours(3) };
		var poller = new InboxPoller(Client(relay, bob), bob, () => [alice.Me], new InboxSchedule(() => 0.5));
		poller.Enqueue(alice.Me, Pack(1));

		var busy = await poller.PollAsync();
		Assert.Equal(InboxFailure.Busy, busy.Failure);
		Assert.Equal(1, busy.Waiting);
		Assert.Equal(TimeSpan.FromHours(3), busy.NextIn);
		Assert.Empty(busy.Received);

		relay.Offline = true;
		var offline = await poller.PollAsync();
		Assert.Equal(InboxFailure.Offline, offline.Failure);
		Assert.Equal(1, offline.Waiting);
		Assert.Equal(TimeSpan.FromHours(2), offline.NextIn); // the second failure in a row
	}

	[Fact]
	public async Task A_pack_the_relay_refuses_as_bad_is_not_tried_again()
	{
		var alice = InboxIdentity.Create("Alice");
		var bob = InboxIdentity.Create("Bob");
		var relay = new FakeRelay(bob.Me) { PutStatus = HttpStatusCode.RequestEntityTooLarge };
		var poller = new InboxPoller(Client(relay, bob), bob, () => [alice.Me], new InboxSchedule());
		poller.Enqueue(alice.Me, Pack(1));
		var result = await poller.PollAsync();
		Assert.Equal(0, result.Waiting);
		Assert.Equal(0, result.Sent);
	}

	[Fact]
	public async Task A_refused_signature_stops_and_says_so()
	{
		var bob = InboxIdentity.Create("Bob");
		var relay = new FakeRelay(bob.Me) { ListStatus = HttpStatusCode.Unauthorized };
		var result = await new InboxPoller(Client(relay, bob), bob, () => [], new InboxSchedule()).PollAsync();
		Assert.Equal(InboxFailure.Refused, result.Failure);
	}

	private static InboxClient Client(FakeRelay relay, InboxIdentity me) =>
		new(new HttpClient(relay), new Uri("https://relay.example"), me, () => Now);

	/// <summary>Acts like the Worker for one box: lists, deletes, takes writes, and checks each request's signature the way the Worker does.</summary>
	private sealed class FakeRelay(InboxAddress owner) : HttpMessageHandler
	{
		public List<(long Id, string Body)> Boxed { get; } = [];
		public List<long> Deleted { get; } = [];
		public int PutCount { get; private set; }
		public string LastQuery { get; private set; } = "";
		public HttpStatusCode PutStatus { get; set; } = HttpStatusCode.Created;
		public HttpStatusCode ListStatus { get; set; } = HttpStatusCode.OK;
		public TimeSpan? RetryAfter { get; set; }
		public bool Offline { get; set; }
		public bool AllSignedAndFresh { get; private set; } = true;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (Offline)
			{
				throw new HttpRequestException("offline");
			}

			var key = Base64Url.TryDecode(request.Headers.GetValues("X-Key").Single())!;
			var ts = request.Headers.GetValues("X-Ts").Single();
			var sig = Base64Url.TryDecode(request.Headers.GetValues("X-Sig").Single())!;
			var sent = request.Content is { } content ? content.ReadAsByteArrayAsync(cancellationToken).GetAwaiter().GetResult() : [];
			var signed = Encoding.UTF8.GetBytes($"nixie-inbox-v1\nrelay.example\n{request.Method.Method}\n{request.RequestUri!.PathAndQuery}\n{ts}\n{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(sent))}");
			AllSignedAndFresh &= InboxKeys.Verify(key, signed, sig) && Math.Abs(Now.ToUnixTimeMilliseconds() - long.Parse(ts)) < 5 * 60 * 1000;
			LastQuery = request.RequestUri.Query;

			HttpResponseMessage Reply(HttpStatusCode code, string body = "{}")
			{
				var r = new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
				if (RetryAfter is { } wait)
				{
					r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(wait);
				}

				return r;
			}

			if (request.Method == HttpMethod.Put)
			{
				if (PutStatus != HttpStatusCode.Created)
				{
					return Task.FromResult(Reply(PutStatus));
				}

				PutCount++;
				return Task.FromResult(Reply(PutStatus, "{\"id\":99}"));
			}

			if (request.Method == HttpMethod.Get)
			{
				Assert.Equal($"/box/{owner.BoxHash}", request.RequestUri.AbsolutePath);
				var since = long.Parse(request.RequestUri.Query.Split("since=")[1]);
				var rows = Boxed.Where(b => b.Id > since).Select(b => $"{{\"id\":{b.Id},\"body\":\"{b.Body}\",\"created\":1}}");
				return Task.FromResult(ListStatus == HttpStatusCode.OK ? Reply(HttpStatusCode.OK, $"{{\"packs\":[{string.Join(",", rows)}]}}") : Reply(ListStatus));
			}

			Deleted.Add(long.Parse(request.RequestUri.AbsolutePath.Split('/')[^1]));
			return Task.FromResult(Reply(HttpStatusCode.OK, "{\"ok\":true}"));
		}
	}
}
