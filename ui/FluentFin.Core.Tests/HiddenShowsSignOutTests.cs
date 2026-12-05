using System.Reactive.Linq;
using FluentFin.Core.Services;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.1: a sign-out takes the profile's hidden shows' note with it (<see cref="HiddenShows"/>). On a PC that never hid a show the
/// notes' folder was never made, and 1.12.0 logged a warning at each sign-out ("The hidden shows' note couldn't be removed
/// (DirectoryNotFoundException)"): no folder is no note, already removed.
/// </summary>
public sealed class HiddenShowsSignOutTests : IDisposable
{
	private const string Server = "http://silo.example.test:8290";
	private static readonly Guid User = Guid.Parse("11111111-2222-3333-4444-555555555555");
	private static readonly Guid Series = Guid.Parse("02c10303-0000-0000-0000-000000073587");

	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-hiddenshows-test-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (Exception ex) when (ex is DirectoryNotFoundException or IOException)
		{
		}
	}

	private HomeCache NewHomeCache() =>
		new(Path.Combine(_folder, "HomeCache"), Observable.Never<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);

	[Fact]
	public async Task ASignOut_WithNoNotesFolder_RemovesNothing_AndWarnsOfNothing()
	{
		var notes = Path.Combine(_folder, "HiddenShows");
		using var home = NewHomeCache();
		var log = new CoreListLogger<HiddenShows>();
		var hidden = new HiddenShows(notes, null, home, logger: log);
		var changed = 0;
		hidden.Changed += () => changed++;

		await home.Forget(Server, User);

		Assert.False(Directory.Exists(notes));
		Assert.DoesNotContain(log.Entries, e => e.Level >= LogLevel.Warning);
		Assert.Equal(1, changed);
	}

	[Fact]
	public async Task ASignOut_TakesTheProfilesNote_WithNoWarning()
	{
		var notes = Path.Combine(_folder, "HiddenShows");
		using var home = NewHomeCache();
		var log = new CoreListLogger<HiddenShows>();
		var hidden = new HiddenShows(notes, null, home, logger: log);
		hidden.Hid(Server, User, Series, Guid.NewGuid(), HomeSurface.NextUp, "A show");
		Assert.Single(Directory.GetFiles(notes));

		await home.Forget(Server, User);

		Assert.Empty(Directory.GetFiles(notes));
		Assert.Null(hidden.Of(Server, User, Series));
		Assert.DoesNotContain(log.Entries, e => e.Level >= LogLevel.Warning);
	}
}
