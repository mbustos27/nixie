using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.9.1 (silo, audit-desktop.md section 4, item 1): a server that caps its pages (Silo: 1,000 rows, jellycompat-api.md
/// 267-277) answers the box-set read's 2,000-row page with 1,000, which is "short" but not the end: the read goes on while the
/// server's total says there is more. From the contract, not yet a live Silo.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class Silo191SetsTests : IDisposable
{
	private const int Held = 2500;
	private const int Cap = 1000;
	private readonly FakeJellyfin _server = new();

	public Silo191SetsTests() => CollectionNames.ForgetBoxSets();

	public void Dispose()
	{
		_server.Dispose();
		CollectionNames.ForgetBoxSets();
	}

	private Task<JellyfinClient> SignedIn() => SiloFake.SignIn(_server);

	/// <summary>A server holding <paramref name="held"/> box sets that never answers a page longer than <paramref name="cap"/>.</summary>
	private void ServerCapsAt(int held, int cap, bool withTotal = true) =>
		_server.Respond("/Items", request =>
		{
			var start = int.Parse(request.Query["startIndex"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
			var asked = int.Parse(request.Query["limit"] ?? "24", System.Globalization.CultureInfo.InvariantCulture);
			var rows = Enumerable.Range(start, Math.Max(0, Math.Min(Math.Min(asked, cap), held - start)))
				.Select(i => $$"""{"Id":"{{new Guid(i + 1, 0, 0, new byte[8]):N}}","Name":"Set {{i:D5}}","Type":"BoxSet"}""");
			return (200, $$"""{"Items":[{{string.Join(",", rows)}}],"TotalRecordCount":{{(withTotal ? held : 0)}},"StartIndex":{{start}}}""", null);
		});

	[Fact]
	public async Task BoxSets_OnAServerThatCapsAt1000_AreAllRead_PageAfterPage()
	{
		var client = await SignedIn();
		ServerCapsAt(Held, Cap);

		var read = await client.GetBoxSets();

		Assert.Equal(Held, read!.Items!.Count);
		Assert.Equal(Held, read.Items.Select(x => x.Id).Distinct().Count());
		Assert.Equal(Held, read.TotalRecordCount);
		var pages = _server.ApiRequests.Where(x => x.Path.Equals("/Items", StringComparison.OrdinalIgnoreCase)).ToList();
		Assert.Equal(["0", "1000", "2000"], pages.Select(x => x.Query["startIndex"]));
	}

	[Fact]
	public async Task BoxSets_OnAServerWithNoCap_StayOneRequest_AndAnEmptyPageEndsTheRead()
	{
		var client = await SignedIn();
		ServerCapsAt(150, 5000);

		var read = await client.GetBoxSets();

		Assert.Equal(150, read!.Items!.Count);
		Assert.Single(_server.ApiRequests, x => x.Path.Equals("/Items", StringComparison.OrdinalIgnoreCase));

		// a total that claims more than a short page gave (not a round number of rows: no cap): it ends there, as it always did
		_server.Respond("/Items", request =>
			(200, request.Query["startIndex"] == "0" ? """{"Items":[{"Id":"00000000000000000000000000000001","Type":"BoxSet","Name":"A"}],"TotalRecordCount":50}""" : """{"Items":[],"TotalRecordCount":50}""", null));
		var before = _server.ApiRequests.Count;
		var lying = await client.GetBoxSets();
		Assert.Single(lying!.Items!);
		Assert.Equal(1, _server.ApiRequests.Count - before);

		// a round short page with more behind it is a cap; a total that is never reached ends on the empty page (no endless asking)
		_server.Respond("/Items", request => (200, request.Query["startIndex"] == "0" ? $$"""{"Items":[{{string.Join(",", Enumerable.Range(0, 100).Select(i => $$$"""{"Id":"{{{SiloFake.Id(i):N}}}","Type":"BoxSet","Name":"S{{{i}}}"}"""))}}],"TotalRecordCount":5000}""" : """{"Items":[],"TotalRecordCount":5000}""", null));
		before = _server.ApiRequests.Count;
		Assert.Equal(100, (await client.GetBoxSets())!.Items!.Count);
		Assert.Equal(2, _server.ApiRequests.Count - before);
	}

	[Fact]
	public async Task BoxSets_WithNoTotal_StillEndOnAShortPage()
	{
		var client = await SignedIn();
		ServerCapsAt(150, 5000, withTotal: false);
		// TotalRecordCount 0 is a total (the server counted none): the rows that came are what it has
		var read = await client.GetBoxSets();
		Assert.Equal(150, read!.Items!.Count);
		Assert.Single(_server.ApiRequests, x => x.Path.Equals("/Items", StringComparison.OrdinalIgnoreCase));
	}
}

/// <summary>Nixie 1.9.1 (silo): a signed-in client against <see cref="FakeJellyfin"/>, and a server that answers as Silo's pages do.</summary>
internal static class SiloFake
{
	public const string Token = "fake-token-silo-0123456789";
	public static readonly Guid UserId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000191");

	public static async Task<JellyfinClient> SignIn(FakeJellyfin server, CoreListLogger<JellyfinClient>? log = null)
	{
		server.Start();
		var client = new JellyfinClient(log ?? new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), TestHomeCache.Unused());
		await client.Initialize(server.BaseUrl, new AuthenticationResult { AccessToken = Token, ServerId = "fake-server", User = new UserDto { Id = UserId, Name = "alice" } });
		return client;
	}

	public static Guid Id(int i) => new(i + 1, 0, 0, new byte[8]);
}
