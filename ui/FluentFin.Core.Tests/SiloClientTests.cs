using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): <see cref="SiloClient"/> is the skeleton the 1.11 streams fill in. Each member is either stubbed for good (what a
/// non-administrator gets from Silo's Jellyfin layer: empty, false, nothing; never a throw, never a request) or throws
/// <see cref="SiloNotNativeYet"/> naming its stream, exactly as docs\SILO-NATIVE.md's table says, so the streams don't collide.
/// </summary>
[Collection(SessionInfoCollection.Name)] // 1.11 (S1): Initialize sets the session's statics, as JellyfinClient's does
public sealed partial class SiloClientTests
{
	private static string FindUp(params string[] parts)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine([dir.FullName, .. parts]);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(Path.Combine(parts));
	}

	// 1.11 (S2): a stream marks the members it made native in a row of its own, "S2 native"; "local" is S0's (answered on this PC)
	[GeneratedRegex(@"^\|\s*(S\d+(?: native)?|stub|local)\s*\|(.*)\|\s*$")]
	private static partial Regex Row();

	[GeneratedRegex("`([^`]+)`")]
	private static partial Regex Quoted();

	/// <summary>docs\SILO-NATIVE.md's table: each member and its owner ("S1"…, "S2 native" once its stream made it native, "stub", or "local": answered on this PC).</summary>
	private static Dictionary<string, string> Table()
	{
		var owners = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var line in File.ReadLines(FindUp("docs", "SILO-NATIVE.md")))
		{
			if (Row().Match(line) is { Success: true } row)
			{
				foreach (Match member in Quoted().Matches(row.Groups[2].Value))
				{
					Assert.True(owners.TryAdd(member.Groups[1].Value, row.Groups[1].Value), $"{member.Groups[1].Value} is in the table twice");
				}
			}
		}

		return owners;
	}

	private static IReadOnlyList<MethodInfo> Members() =>
		[.. typeof(IJellyfinClient).GetMethods().Concat(typeof(IJournalServer).GetMethods()).Where(x => !x.IsSpecialName)];

	/// <summary>A member's name in the table: an overload carries its parameters (<c>Stop(PlaybackStopInfo)</c>, <c>GetScheduledTasks(bool?)</c>).</summary>
	private static string Key(MethodInfo method, IReadOnlyList<MethodInfo> all) =>
		all.Count(x => x.Name == method.Name) > 1 ? $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => Short(p.ParameterType)))})" : method.Name;

	private static string Short(Type type) => Nullable.GetUnderlyingType(type) is { } inner ? Short(inner) + "?" : type switch
	{
		_ when type == typeof(string) => "string",
		_ when type == typeof(int) => "int",
		_ when type == typeof(bool) => "bool",
		_ when type == typeof(long) => "long",
		{ IsGenericType: true } => type.Name[..type.Name.IndexOf('`')],
		_ => type.Name,
	};

	private static object? Default(Type type) => type.IsValueType ? Activator.CreateInstance(type) : null;

	/// <summary>Calls a member with default arguments: what it threw (synchronously or in its task), and what it returned.</summary>
	private static async Task<(Exception? Thrown, object? Value)> Call(SiloClient client, MethodInfo member)
	{
		var method = member.IsGenericMethodDefinition ? member.MakeGenericMethod(typeof(SessionsMessage)) : member;
		object? returned;
		try
		{
			returned = method.Invoke(client, [.. method.GetParameters().Select(p => Default(p.ParameterType))]);
		}
		catch (TargetInvocationException ex)
		{
			return (ex.InnerException, null);
		}

		if (returned is Task task)
		{
			try
			{
				await task;
			}
			catch (Exception ex)
			{
				return (ex, null);
			}

			return (null, method.ReturnType.IsGenericType ? task.GetType().GetProperty("Result")!.GetValue(task) : null);
		}

		return (null, returned);
	}

	[Fact]
	public async Task EveryMember_IsStubbedOrNamesItsStream_AsTheTableSays()
	{
		var table = Table();
		var members = Members();
		var keys = members.Select(x => Key(x, members)).ToList();
		Assert.Equal(keys.Order(StringComparer.Ordinal), table.Keys.Order(StringComparer.Ordinal)); // every member once, nothing else

		var client = new SiloClient();
		var native = NativeNow();
		foreach (var (member, key) in members.Zip(keys))
		{
			var owner = table[key];
			if (key == nameof(IJellyfinClient.Initialize))
			{
				continue; // S1's; S0 keeps the address and the user (below)
			}

			var (thrown, value) = await Call(client, member);
			if (owner.EndsWith(" native", StringComparison.Ordinal))
			{
				// native: before a session it answers nothing and asks nothing (it never names a stream again)
				Assert.False(thrown is SiloNotNativeYet, $"{key} is marked native but isn't");
				continue;
			}

			if (owner == "stub")
			{
				Assert.True(thrown is null, $"{key} is a stub but threw {thrown?.GetType().Name}");
				Assert.True(IsNothing(key, value), $"{key} is a stub but answered {value}");
			}
			else if (owner == "local")
			{
				Assert.True(thrown is null, $"{key} is answered on this PC but threw {thrown?.GetType().Name}");
				Assert.True(value is ICollection { Count: > 0 }, $"{key} is answered on this PC but answered nothing");
			}
			else if (native.TryGetValue(key, out var madeBy))
			{
				// 1.11: made native by its stream (its own SiloClientTests.Sn.cs lists it): it never says "not native yet"
				Assert.Equal(owner, madeBy);
				Assert.False(thrown is SiloNotNativeYet, $"{key} is native ({madeBy}) but still says it isn't");
			}
			else
			{
				var notYet = Assert.IsType<SiloNotNativeYet>(thrown);
				Assert.Equal(owner, notYet.Stream);
				Assert.Equal(key, notYet.Member);
				Assert.Contains(owner, notYet.Message, StringComparison.Ordinal);
			}
		}
	}

	/// <summary>
	/// 1.11: the members each stream has made native, from its own part of this class (<c>SiloClientTests.Sn.cs</c>: a static field
	/// <c>Native&lt;stream&gt;</c> of the members' table names), so the streams don't edit one list.
	/// </summary>
	private static Dictionary<string, string> NativeNow()
	{
		var native = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var field in typeof(SiloClientTests).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Where(f => f.Name.StartsWith("Native", StringComparison.Ordinal)))
		{
			if (field.GetValue(null) is string[] members)
			{
				foreach (var member in members)
				{
					Assert.True(native.TryAdd(member, field.Name["Native".Length..]), $"{member} is made native twice");
				}
			}
		}

		return native;
	}

	/// <summary>What a non-administrator gets from the layer for an administrator's or a Jellyfin-only member: the pages hide it.</summary>
	private static bool IsNothing(string key, object? value) => key switch
	{
		nameof(IJellyfinClient.UpdateCapabilities) => value is true, // nothing to tell Silo: never "couldn't tell the server"
		nameof(IJellyfinClient.StartSyncPlayGroup) => value is string refusal && refusal == JellyfinClient.SyncPlayRefused,
		nameof(IJellyfinClient.SyncTime) => value is DateTimeOffset,
		nameof(IJellyfinClient.CreatePlaylist) => value is PlaylistCreation { Created: false },
		nameof(IJellyfinClient.GetPlaylists) => value is BaseItemDtoQueryResult { Items.Count: 0, TotalRecordCount: 0 },
		nameof(IJournalServer.GetPlaybackHistoryAsync) => value is PlaybackHistory { Available: false, Plays.Count: 0 },
		nameof(IJellyfinClient.GetXbmcMetadata) => value is XbmcMetadata { UserId: null },
		nameof(IJellyfinClient.GetMetadata) => value is Metadata { UseFileCreationTimeForDateAdded: false },
		nameof(IJellyfinClient.GetImage) => value is Uri { OriginalString: "about:blank" },
		nameof(IJellyfinClient.ObserveWebSocket) => value is IObservable<SessionsMessage>,
		nameof(IJellyfinClient.GetUsers) => value is List<UserDto> { Count: <= 1 }, // the layer lists a non-administrator only themselves
		_ => value is null or false or 0 || value is ICollection { Count: 0 },
	};

	[Fact]
	public async Task Initialize_KeepsTheAddressAndTheUser_ForTheRouter()
	{
		var client = new SiloClient();
		var user = Guid.NewGuid();
		await client.Initialize("http://127.0.0.1:8290", new AuthenticationResult { User = new UserDto { Id = user } });
		Assert.Equal("http://127.0.0.1:8290", client.BaseUrl);
		Assert.Equal(user, client.UserId);
	}

	[Fact]
	public void TheStubs_AreAboutSeventy_AndEveryStreamOwnsSomething()
	{
		var owners = Table().Values.ToList();
		Assert.InRange(owners.Count(x => x == "stub"), 60, 95);
		Assert.Equal([nameof(IJellyfinClient.GetCultures)], Table().Where(x => x.Value == "local").Select(x => x.Key));
		foreach (var stream in new[] { SiloStreams.S1, SiloStreams.S2, SiloStreams.S3, SiloStreams.S4, SiloStreams.S5 })
		{
			Assert.Contains(owners, x => x == stream || x == stream + " native");
		}

		// the index's reads are S3's 14, and its journal read
		Assert.Equal(15, owners.Count(x => x == SiloStreams.S3 || x == SiloStreams.S3 + " native"));
	}

	[Fact]
	public async Task TheLanguages_AreMadeOnThisPc_InJellyfinsShape_ForSettingsPlaybackPickers()
	{
		// the review's Minor 7: Settings > Playback's audio and subtitle pickers list these (SettingsViewModel.LoadPlaybackPreferences)
		var cultures = await new SiloClient().GetCultures();
		Assert.True(cultures.Count > 100, $"{cultures.Count} languages");
		Assert.All(cultures, x =>
		{
			Assert.False(string.IsNullOrEmpty(x.DisplayName));
			Assert.Equal(3, x.ThreeLetterISOLanguageName!.Length);
			Assert.Equal(x.ThreeLetterISOLanguageName, x.ThreeLetterISOLanguageNames![0]);
		});
		Assert.Equal(cultures.Count, cultures.Select(x => x.ThreeLetterISOLanguageNames!.Last()).Distinct().Count()); // one per language

		// as Jellyfin's list: the bibliographic code first (the one video files carry), then the terminological one
		var french = Assert.Single(cultures, x => x.TwoLetterISOLanguageName == "fr");
		Assert.Equal("fre", french.ThreeLetterISOLanguageName);
		Assert.Equal(["fre", "fra"], french.ThreeLetterISOLanguageNames!);
		Assert.Equal("French", french.DisplayName);
		Assert.Equal("ger", Assert.Single(cultures, x => x.TwoLetterISOLanguageName == "de").ThreeLetterISOLanguageName);
		Assert.Equal(["eng"], Assert.Single(cultures, x => x.TwoLetterISOLanguageName == "en").ThreeLetterISOLanguageNames!);

		// each call is its own list: a page that changes it changes nothing for the next
		cultures.Clear();
		Assert.NotEmpty(await new SiloClient().GetCultures());
	}

	[Fact]
	public void TheViewsChanging_IsRaisedByTheClient()
	{
		var client = new SiloClient();
		var heard = 0;
		client.UserViewsChanged += (_, _) => heard++;
		client.RaiseUserViewsChanged();
		Assert.Equal(1, heard);
	}
}
