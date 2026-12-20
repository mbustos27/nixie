using System.Collections.ObjectModel;
using System.Reactive.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.16.1 (hunt BH-1219-m1 and m2): removing a server goes from the list at once (it waited up to 5 s per saved user on the
/// network first), and forgets the sorts kept for it (re-adding it brought the old ones back).
/// </summary>
public sealed class ServerRemove1161Tests : IDisposable
{
	private const string Url = "https://tv.example";
	private static readonly Guid User = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");

	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-1161-remove-" + Guid.NewGuid().ToString("N"));

	static ServerRemove1161Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public void Dispose() => TestFolder.Delete(_root);

	private LocalSettingsService Local()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	[Fact]
	public void ForgetServer_DropsThatServersKeptChoices_AndOnlyThose()
	{
		var local = Local();
		KeptChoices.Save(local, Url, User, "library:1:sort", "DateCreated,descending");
		KeptChoices.Save(local, "https://other.example", User, "library:1:sort", "Name,ascending");

		KeptChoices.ForgetServer(local, Url, "", null);

		Assert.Null(KeptChoices.Read(local, Url, User, "library:1:sort"));
		Assert.Equal("Name,ascending", KeptChoices.Read(local, "https://other.example", User, "library:1:sort"));
		Assert.Null(KeptChoices.Read(Local(), Url, User, "library:1:sort")); // and on disk, for the next start
	}

	[Fact]
	public async Task SettingsRemoveServer_GoesFromTheList_BeforeTheSlowSessionsEnd_AndForgetsItsKeptChoices()
	{
		var server = new SavedServer { Id = "s1", DisplayName = "Den", PublicUrl = Url };
		server.Users.Add(new SavedUser { Username = "a" });
		server.Users.Add(new SavedUser { Username = "b" });
		server.Users.Add(new SavedUser { Username = "c" });
		var servers = new ObservableCollection<SavedServer>([server]);
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(servers);
		var backend = new Mock<IMpvBackend>();
		backend.SetupGet(x => x.StatusChanged).Returns(Observable.Never<MpvBackendStatus>());
		var offline = new TaskCompletionSource();
		var sessions = new Mock<IJellyfinAuthenticationService>();
		sessions.Setup(x => x.EndKeptSessions(server, It.IsAny<IEnumerable<SavedUser>>())).Returns(offline.Task);
		using var cache = new HomeCache(_root, new System.Reactive.Subjects.Subject<Jellyfin.Sdk.WebSockets.IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);
		var vm = new SettingsViewModel(settings.Object, backend.Object, Mock.Of<IJellyfinClient>(), cache, sessions: sessions.Object)
		{
			Confirm = _ => Task.FromResult(true),
		};

		var removing = vm.DeleteServerCommand.ExecuteAsync(server);
		await Task.Delay(200);

		Assert.Empty(servers); // gone while the network call hangs
		Assert.False(removing.IsCompleted);
		settings.Verify(x => x.ForgetKeptChoices(server), Times.Once);
		offline.SetResult();
		await removing;
		sessions.Verify(x => x.EndKeptSessions(server, It.Is<IEnumerable<SavedUser>>(u => u.Count() == 3)), Times.Once);
	}
}
