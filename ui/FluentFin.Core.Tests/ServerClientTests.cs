using System.Globalization;
using System.Reflection;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): <see cref="ServerClient"/>, the app's one client, sends every call, unchanged, to the client of the sign-in's kind
/// (<see cref="SessionInfo.Kind"/> at <see cref="ServerClient.Initialize"/>): <see cref="JellyfinClient"/> on Jellyfin, <see cref="SiloClient"/>
/// on a native Silo sign-in. On a Jellyfin server the server sees exactly the requests it saw without the router.
/// </summary>
[Collection(SessionInfoCollection.Name)] // one of its sign-ins is the real SiloClient's, which sets the static SessionInfo
public sealed class ServerClientTests
{
	/// <summary>Both of the router's interfaces, for a recording stand-in client.</summary>
	public interface IBoth : IJellyfinClient, IJournalServer;

	/// <summary>A client that records every call and answers with defaults (its <see cref="Name"/> as its address).</summary>
	public class Recorder : DispatchProxy
	{
		public string Name { get; set; } = "";

		public List<(MethodInfo Method, object?[] Args)> Calls { get; } = [];

		public EventHandler? ViewsChanged { get; set; }

		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
		{
			var method = targetMethod!;
			switch (method.Name)
			{
				case "add_UserViewsChanged":
					ViewsChanged += (EventHandler)args![0]!;
					return null;
				case "remove_UserViewsChanged":
					ViewsChanged -= (EventHandler)args![0]!;
					return null;
				case "get_BaseUrl":
					return Name;
			}

			Calls.Add((method, args ?? []));
			return Default(method.ReturnType);
		}

		private static object? Default(Type type)
		{
			if (type == typeof(Task))
			{
				return Task.CompletedTask;
			}

			if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
			{
				var result = type.GetGenericArguments()[0];
				return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(result).Invoke(null, [result.IsValueType ? Activator.CreateInstance(result) : null]);
			}

			return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
		}
	}

	private static (IBoth Client, Recorder Record) Stand(string name)
	{
		var client = DispatchProxy.Create<IBoth, Recorder>();
		var record = (Recorder)(object)client;
		record.Name = name;
		return (client, record);
	}

	// every method of the two interfaces (not the property getters or the event's add and remove)
	private static IEnumerable<MethodInfo> Members() =>
		typeof(IJellyfinClient).GetMethods().Concat(typeof(IJournalServer).GetMethods()).Where(x => !x.IsSpecialName);

	// an argument the call can be told by: a fresh object, a distinct number, a real token
	private static object? Sample(Type type, int i)
	{
		if (type == typeof(string))
		{
			return "arg" + i.ToString(CultureInfo.InvariantCulture);
		}

		if (type == typeof(Guid))
		{
			return Guid.NewGuid();
		}

		if (type == typeof(int))
		{
			return 7 + i;
		}

		if (type == typeof(long))
		{
			return 70L + i;
		}

		if (type == typeof(bool))
		{
			return true;
		}

		if (type == typeof(CancellationToken))
		{
			return new CancellationTokenSource().Token;
		}

		if (type == typeof(DateTimeOffset))
		{
			return DateTimeOffset.UnixEpoch.AddDays(i);
		}

		if (type == typeof(TimeSpan))
		{
			return TimeSpan.FromSeconds(i + 1);
		}

		if (type == typeof(CultureInfo))
		{
			return CultureInfo.GetCultureInfo("fr-FR");
		}

		if (type.IsValueType)
		{
			return Activator.CreateInstance(type);
		}

		return !type.IsAbstract && !type.IsInterface && type.GetConstructor(Type.EmptyTypes) is { } ctor ? ctor.Invoke(null) : null;
	}

	private static string Signature(MethodInfo m) =>
		$"{m.DeclaringType!.Name}.{m.Name}<{string.Join(",", m.GetGenericArguments().Select(x => x.Name))}>({string.Join(",", m.GetParameters().Select(p => p.ParameterType.FullName))})";

	private static MethodInfo Concrete(MethodInfo method) => method.IsGenericMethodDefinition ? method.MakeGenericMethod(typeof(SessionsMessage)) : method;

	private static void CallEveryMember(ServerClient router, Recorder active, Recorder idle)
	{
		foreach (var member in Members())
		{
			var method = Concrete(member);
			var args = method.GetParameters().Select((p, i) => Sample(p.ParameterType, i)).ToArray();
			active.Calls.Clear();
			idle.Calls.Clear();
			method.Invoke(router, args);

			Assert.True(active.Calls.Count == 1, $"{Signature(method)} reached the client in use {active.Calls.Count} times");
			var call = active.Calls[0];
			Assert.Equal(Signature(method), Signature(call.Method));
			Assert.Equal(args, call.Args); // the same arguments, the same objects
			Assert.Empty(idle.Calls);
		}
	}

	[Fact]
	public async Task EveryMember_GoesToTheClientOfTheSignInsKind_Unchanged()
	{
		var (jellyfin, jellyfinRecord) = Stand("http://jellyfin");
		var (silo, siloRecord) = Stand("http://silo");
		var router = new ServerClient(jellyfin, silo);

		// before any sign-in: the Jellyfin client, as before 1.11
		Assert.Equal(ServerSessionKind.Jellyfin, router.Kind);
		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin)) // (Initialize among them: a sign-in of the same kind)
		{
			CallEveryMember(router, jellyfinRecord, siloRecord);
		}

		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			await router.Initialize("http://silo", new AuthenticationResult());
			Assert.Equal(ServerSessionKind.Silo, router.Kind);
			Assert.Equal("http://silo", router.BaseUrl);
			CallEveryMember(router, siloRecord, jellyfinRecord);
		}

		// the next sign-in is a Jellyfin one: back to it
		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
		{
			await router.Initialize("http://jellyfin", new AuthenticationResult());
			Assert.Equal(ServerSessionKind.Jellyfin, router.Kind);
			Assert.Equal("http://jellyfin", router.BaseUrl);
			CallEveryMember(router, jellyfinRecord, siloRecord);
		}
	}

	[Fact]
	public async Task TheViewsChanging_IsPassedOn_OnlyFromTheClientInUse()
	{
		var (jellyfin, jellyfinRecord) = Stand("http://jellyfin");
		var (silo, siloRecord) = Stand("http://silo");
		var router = new ServerClient(jellyfin, silo);
		var heard = new List<object?>();
		router.UserViewsChanged += (sender, _) => heard.Add(sender);

		// the review's Minor 2: one client at a time, so a check that let the other one through would show
		jellyfinRecord.ViewsChanged!.Invoke(jellyfin, EventArgs.Empty); // in use
		Assert.Equal([router], heard);
		siloRecord.ViewsChanged!.Invoke(silo, EventArgs.Empty); // not in use: a sign-in that isn't this one
		Assert.Single(heard);

		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			await router.Initialize("http://silo", new AuthenticationResult());
		}

		heard.Clear();
		jellyfinRecord.ViewsChanged!.Invoke(jellyfin, EventArgs.Empty); // no longer in use
		Assert.Empty(heard);
		siloRecord.ViewsChanged!.Invoke(silo, EventArgs.Empty); // in use now
		Assert.Equal([router], heard);
	}

	[Fact]
	public async Task TheJournal_GoesToTheSameClient()
	{
		var (jellyfin, jellyfinRecord) = Stand("http://jellyfin");
		var (silo, siloRecord) = Stand("http://silo");
		IJournalServer router = new ServerClient(jellyfin, silo);

		await router.GetUserDataAsync(Guid.NewGuid());
		Assert.Equal(nameof(IJournalServer.GetUserDataAsync), Assert.Single(jellyfinRecord.Calls).Method.Name);

		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			await ((ServerClient)router).Initialize("http://silo", new AuthenticationResult());
		}

		await router.MarkPlayedAsync(Guid.NewGuid(), DateTimeOffset.UnixEpoch);
		Assert.Equal(nameof(IJournalServer.MarkPlayedAsync), siloRecord.Calls.Last().Method.Name);
	}

	[Fact]
	public async Task OnSilo_TheRealSiloClient_TakesTheSignIn_AndNamesTheStreamOfWhatIsNotNativeYet()
	{
		var (jellyfin, jellyfinRecord) = Stand("http://jellyfin");
		var router = new ServerClient(jellyfin, new SiloClient());
		var user = Guid.NewGuid();
		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			await router.Initialize("http://127.0.0.1:8290", new AuthenticationResult { User = new UserDto { Id = user } });
		}

		Assert.Equal("http://127.0.0.1:8290", router.BaseUrl);
		Assert.Equal(user, router.UserId);
		Assert.Null(await router.GetItem(Guid.NewGuid())); // 1.11 (S2): native; before the catalog's session, nothing (and no request)
		Assert.Null(await router.GetMediaSegments(new BaseItemDto())); // 1.11 (S5): native; no plays before the session, nothing
		// 1.11 (S10): with S3's index reads merged every stream's member is native: none says "not native yet" (S5's segments were S0's
		// example, then S3's reads); before the session, an index read asks nothing and throws nothing of the kind
		var read = await Record.ExceptionAsync(() => router.GetUserDataByIds([Guid.NewGuid()], CancellationToken.None));
		Assert.False(read is SiloNotNativeYet, read?.GetType().Name);
		Assert.False(await router.Restart()); // an administrator's: stubbed
		Assert.Empty(jellyfinRecord.Calls); // nothing reached the Jellyfin client
	}
}

/// <summary>
/// 1.11 (S0): on a Jellyfin server, the router changes nothing the server sees: the same sign-in and the same reads, through
/// <see cref="ServerClient"/> and straight to <see cref="JellyfinClient"/>, send the same requests (method, path, query, body, headers).
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class ServerClientJellyfinRequestTests
{
	private static readonly Guid UserId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000001111");
	private static readonly Guid ItemId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000001111");

	// one clock for both runs (Next Up asks from a year before now)
	private sealed class Fixed : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
	}

	private static JellyfinClient NewClient() => new(new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(),
		Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), TestHomeCache.Unused()) { Time = new Fixed() };

	private static async Task<List<string>> Run(Func<JellyfinClient, IJellyfinClient> wrap)
	{
		using var server = new FakeJellyfin();
		server.Start();
		var jellyfin = NewClient();
		var client = wrap(jellyfin);
		try
		{
			using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
			{
				await client.Initialize(server.BaseUrl, new AuthenticationResult { AccessToken = "token-1111", ServerId = "fake-server", User = new UserDto { Id = UserId, Name = "alice" } });
			}

			await client.GetItem(ItemId);
			await client.GetItems(new BaseItemDto { Id = ItemId, Type = BaseItemDto_Type.Season });
			await client.SetPlayed(new BaseItemDto { Id = ItemId }, true);
			await client.GetContinueWatching();
			await client.GetNextUp();
			await ((IJournalServer)client).GetUserDataAsync(ItemId);
		}
		finally
		{
			jellyfin.StopWebSocket();
		}

		// the server's address differs per run (its own port), and a mark's datePlayed is the wall clock's: the rest of each request, in a
		// stable order (the sign-in asks three at once)
		return [.. server.ApiRequests.Select(x => System.Text.RegularExpressions.Regex.Replace($"{x.Method} {x.Path} {x.Url.Replace(server.BaseUrl, "", StringComparison.Ordinal)} {x.Body} {x.Authorization} {x.UserAgent}", @"datePlayed=[^&\s]*", "datePlayed=*"))
			.Order(StringComparer.Ordinal)];
	}

	[Fact]
	public async Task OnJellyfin_TheServerSees_TheSameRequests_ThroughTheRouter()
	{
		var straight = await Run(client => client);
		var routed = await Run(client => new ServerClient(client, new SiloClient()));
		Assert.NotEmpty(straight);
		Assert.True(straight.SequenceEqual(routed), string.Join("\n", straight.Except(routed).Select(x => "only straight: " + x).Concat(routed.Except(straight).Select(x => "only routed: " + x))));
	}
}
