using System.Net;
using System.Text;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>The 2026-12-21 security review of the friend inbox (docs/SECURITY-REVIEW.md): one test for each thing it found and fixed in the client.</summary>
public sealed class FriendInboxSecurityTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);
	private static readonly InboxIdentity Alice = InboxIdentity.Create("Alice");
	private static readonly InboxIdentity Bob = InboxIdentity.Create("Bob");

	private static SuggestionPack Pack(DateTimeOffset? at = null) => SuggestionPack.Create([new PackTitle(PackTitle.Movie, "Film", 2000, Tmdb: "1000")], null, at ?? Now);

	private static InboxPoller Poller(Func<HttpRequestMessage, HttpResponseMessage> relay, InboxSeen? seen = null) =>
		new(Client(relay), Bob, () => [Alice.Me], new InboxSchedule(() => 0.5), () => Now, seen);

	private static InboxClient Client(Func<HttpRequestMessage, HttpResponseMessage> relay) =>
		new(new HttpClient(new Relay(relay)), new Uri("https://relay.example"), Bob, () => Now);

	private static HttpResponseMessage Answer(string body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(body) };

	private static HttpResponseMessage Rows(params (long Id, string Body)[] rows) =>
		Answer($"{{\"packs\":[{string.Join(",", rows.Select(r => $"{{\"id\":{r.Id},\"body\":\"{r.Body}\"}}"))}]}}");

	private sealed class Relay(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
	}

	[Fact]
	public void The_relays_copy_of_a_pack_does_not_say_who_sent_it()
	{
		var bytes = Base64Url.TryDecode(SealedPack.Seal(Pack(), Alice, Bob.Me)![SealedPack.Prefix.Length..])!;
		Assert.Equal(-1, bytes.AsSpan().IndexOf(Alice.Me.PublicKey));
	}

	[Fact]
	public async Task A_pack_the_relay_brings_back_is_dropped_also_after_a_restart()
	{
		var text = SealedPack.Seal(Pack(), Alice, Bob.Me, Now)!;
		long id = 0;
		HttpResponseMessage Again(HttpRequestMessage r) => r.Method == HttpMethod.Get ? Rows((++id, text)) : Answer("{}");

		var first = Poller(Again);
		Assert.Single((await first.PollAsync()).Received);
		Assert.Empty((await first.PollAsync()).Received);
		var restarted = await Poller(Again, new InboxSeen(first.Seen.Entries)).PollAsync();
		Assert.Empty(restarted.Received);
		Assert.Equal(1, restarted.Dropped);
	}

	[Fact]
	public void Old_and_future_packs_are_refused_and_what_is_remembered_stays_small()
	{
		static SealStamp Made(double days) => SealedPack.Open(SealedPack.Seal(Pack(), Alice, Bob.Me, Now.AddDays(days)), Bob, [Alice.Me]).Stamp!;
		var seen = new InboxSeen();
		Assert.False(seen.TryAdd(Made(-32), Now));
		Assert.False(seen.TryAdd(Made(2), Now));
		Assert.True(seen.TryAdd(Made(-30), Now));
		Assert.True(seen.TryAdd(Made(0), Now));
		Assert.True(seen.TryAdd(Made(5), Now.AddDays(5)));
		Assert.Equal(2, seen.Entries.Count); // the 35-day-old one is gone: its time alone refuses it now
	}

	[Fact]
	public void A_watch_code_that_comes_again_is_dropped_too()
	{
		var text = SealedPack.SealWatch("NXA1-abcd", Alice, Bob.Me, Now)!;
		var got = new List<InboxArrival>();
		var poller = Poller(_ => Answer("{}"));
		Assert.Equal(InboxTaken.Kept, poller.Take(new InboxPackRow(1, text), got.Add));
		Assert.Equal(InboxTaken.Dropped, poller.Take(new InboxPackRow(2, text), got.Add));
		Assert.Single(got);
	}

	[Fact]
	public async Task One_full_box_stops_neither_the_other_friends_nor_reading()
	{
		var full = InboxIdentity.Create("Full").Me;
		var text = SealedPack.Seal(Pack(), Alice, Bob.Me, Now)!;
		var poller = Poller(r => r.Method == HttpMethod.Get ? Rows((1, text))
			: r.RequestUri!.AbsolutePath == InboxRequests.BoxPath(full) ? Answer("{}", HttpStatusCode.TooManyRequests) : Answer("{\"id\":1}"));
		poller.Enqueue(full, Pack());
		poller.Enqueue(full, Pack());
		poller.Enqueue(Alice.Me, Pack());

		var result = await poller.PollAsync();
		Assert.Equal((1, 2, InboxFailure.None), (result.Sent, result.Waiting, result.Failure));
		Assert.Single(result.Received);
		Assert.Equal(TimeSpan.FromMinutes(30), result.NextIn);
	}

	private sealed class Endless : Stream
	{
		public long Given { get; private set; }
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => Given; set => throw new NotSupportedException(); }
		public override int Read(byte[] buffer, int offset, int count)
		{
			var n = (int)Math.Min(count, 64L * 1024 * 1024 - Given); // "endless", but a broken client must end too
			Array.Fill(buffer, (byte)' ', offset, n);
			Given += n;
			return n;
		}

		public override void Flush() { }
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	[Fact]
	public async Task An_answer_without_end_is_cut_off()
	{
		var body = new Endless();
		var list = await Client(_ => new HttpResponseMessage { Content = new StreamContent(body) }).ListAsync(0);
		Assert.Equal(InboxFailure.Failed, list.Failure);
		Assert.InRange(body.Given, 1, InboxClient.MaxAnswer * 2);
	}

	[Fact]
	public async Task More_rows_than_the_relay_may_send_are_not_read() =>
		Assert.Equal(InboxClient.MaxRows, (await Client(_ => Rows([.. Enumerable.Range(1, 500).Select(i => ((long)i, "x"))])).ListAsync(0)).Value!.Count);

	[Fact]
	public async Task A_redirect_is_not_followed_and_one_that_was_is_not_believed()
	{
		using var elsewhere = new HttpListener();
		var port = FreePort();
		elsewhere.Prefixes.Add($"http://127.0.0.1:{port}/");
		elsewhere.Start();
		var asked = 0;
		var serving = Task.Run(async () =>
		{
			while (true)
			{
				var c = await elsewhere.GetContextAsync();
				asked++;
				c.Response.StatusCode = 307;
				c.Response.RedirectLocation = $"http://127.0.0.1:{port}/elsewhere";
				c.Response.Close();
			}
		});
		using var http = InboxClient.NewHttp();
		var put = await new InboxClient(http, new Uri($"http://127.0.0.1:{port}"), Bob, () => Now).PutAsync(Alice.Me, "NXS1.x");
		Assert.Equal(InboxFailure.Failed, put.Failure);
		Assert.Equal(1, asked);
		var asSocket = await new InboxSocket(new Uri($"http://127.0.0.1:{port}"), Bob, () => Now).OpenAsync(default);
		Assert.False(asSocket.IsOk);
		Assert.Equal(2, asked);

		var followed = await Client(r =>
		{
			r.RequestUri = new Uri("https://evil.example/box"); // as HttpClient's own redirects leave it
			return Rows((1, "x"));
		}).ListAsync(0);
		Assert.Equal(InboxFailure.Failed, followed.Failure);
		elsewhere.Stop();
		await Assert.ThrowsAnyAsync<Exception>(() => serving);
	}

	private static int FreePort()
	{
		using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		return ((IPEndPoint)probe.LocalEndpoint).Port;
	}

	[Theory]
	[InlineData("http://relay.example")]
	[InlineData("ftp://relay.example")]
	public void A_relay_without_https_is_refused(string relay)
	{
		Assert.Throws<ArgumentException>(() => new InboxClient(new HttpClient(), new Uri(relay), Bob, () => Now));
		Assert.Throws<ArgumentException>(() => new InboxSocket(new Uri(relay), Bob, () => Now));
	}

	/// <summary>The small-order points: a signature by such a "key" needs no private half, so a friend added with one could be anybody.</summary>
	[Theory]
	[InlineData("0100000000000000000000000000000000000000000000000000000000000000")] // order 1
	[InlineData("ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f")] // order 2
	[InlineData("0000000000000000000000000000000000000000000000000000000000000000")] // order 4
	[InlineData("26e8958fc2b227b045c3f489f2ef98f0d5dfac05d3c63339b13802886d53fc05")] // order 8
	public void An_address_with_a_key_anyone_can_sign_for_is_refused(string hex)
	{
		var weak = new InboxAddress("Sam", Convert.FromHexString(hex));
		Assert.Null(InboxAddress.TryParse(weak.ToCode()));
		Assert.Null(FriendLink.TryParse(FriendLink.ToNixieLink(weak)));
		Assert.Null(SealedPack.Seal(Pack(), Alice, weak));
		Assert.Null(SealedPack.SealWatch("NXA1-abcd", Alice, weak));
	}

	[Fact]
	public void A_pack_with_an_id_nobody_would_make_is_dropped()
	{
		var text = SealedPack.Seal(Pack() with { Id = new string('a', 40_000) }, Alice, Bob.Me)!; // packs down to a few bytes
		Assert.False(SealedPack.Open(text, Bob, [Alice.Me]).IsOk);
	}

	[Fact]
	public void A_pack_that_unpacks_to_megabytes_is_dropped()
	{
		var text = SealedPack.Seal(Pack() with { Note = new string('a', 4 * 1024 * 1024) }, Alice, Bob.Me)!;
		Assert.True(text.Length <= SealedPack.MaxText);
		Assert.False(SealedPack.Open(text, Bob, [Alice.Me]).IsOk);
	}

	/// <summary>A box like the relay's: 50 rows after "since", and deletes that hold.</summary>
	private static Func<HttpRequestMessage, HttpResponseMessage> Box(SortedDictionary<long, string> box) => r =>
	{
		if (r.Method == HttpMethod.Delete)
		{
			box.Remove(long.Parse(r.RequestUri!.AbsolutePath.Split('/')[^1]));
			return Answer("{}");
		}

		var since = long.Parse(r.RequestUri!.Query.Split("since=")[1]);
		return Rows([.. box.Where(b => b.Key > since).Take(InboxClient.MaxRows).Select(b => (b.Key, b.Value))]);
	};

	[Fact]
	public async Task A_huge_id_from_the_relay_does_not_hide_later_packs()
	{
		var box = new SortedDictionary<long, string> { [long.MaxValue] = "junk" };
		var poller = Poller(Box(box));
		await poller.PollAsync();
		box[1] = SealedPack.Seal(Pack(), Alice, Bob.Me, Now)!;
		Assert.Single((await poller.PollAsync()).Received);
		Assert.Empty(box);
	}

	[Fact]
	public async Task A_pack_that_cannot_be_saved_stays_on_the_relay_and_hides_no_other()
	{
		var box = new SortedDictionary<long, string>();
		for (var id = 1; id <= InboxClient.MaxRows; id++)
		{
			box[id] = SealedPack.SealWatch("NXA1-bad", Alice, Bob.Me, Now)!;
		}

		box[60] = SealedPack.SealWatch("NXA1-good", Alice, Bob.Me, Now)!; // behind a whole page that fails
		var poller = Poller(Box(box));
		var saved = new List<string>();
		var step = await poller.ReadAsync(i => saved.Add(i.WatchCode == "NXA1-bad" ? throw new IOException("the disk is full") : i.WatchCode!));
		Assert.Equal((InboxFailure.None, 1, 0), (step.Failure, step.Count, step.Dropped));
		Assert.Equal(["NXA1-good"], saved);
		Assert.Equal(InboxClient.MaxRows, box.Count);

		Assert.Equal(InboxClient.MaxRows, (await poller.ReadAsync(i => saved.Add(i.WatchCode!))).Count); // the disk has room again
		Assert.Empty(box);
	}

	[Fact]
	public void A_links_fingerprint_comes_from_the_key_not_the_name()
	{
		var link = FriendLink.TryParse(Alice.Me.ToCode())!;
		Assert.Matches("^([A-HJ-NP-Z2-9]{4} ){3}[A-HJ-NP-Z2-9]{4}$", link.Fingerprint);
		Assert.Equal(Alice.Me.Fingerprint, link.Fingerprint);
		Assert.Equal(Alice.Me.Fingerprint, (Alice.Me with { Name = "Sam" }).Fingerprint);
		Assert.NotEqual(Alice.Me.Fingerprint, InboxIdentity.Create("Alice").Me.Fingerprint);
		Assert.Equal("8DV7 Q8ZB 7HA7 ZR88", KeyFingerprint.Of(new byte[32])); // what one Nixie shows, every other must
	}
}
