using FluentFin.Core.Hints;
using FluentFin.Core.Services;
using FluentFin.Core.Tests.Outside;
using FluentFin.Core.ViewModels;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.13 (clear): a hidden show's notice is Home's removal kind (<see cref="NoticeKinds.HomeRemoved"/>): off, the hide is done and nothing is said.</summary>
public sealed partial class SiloHomeHideTests
{
	[Fact]
	public async Task WithTheKindOff_AHideIsDone_AndNothingIsSaid_ButARefusalIs()
	{
		var settings = new MemoryStore();
		NoticeKinds.Hide(settings, NoticeKinds.HomeRemoved);
		var home = new HomeViewModel(_client, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()),
			_cache, settings, _clock);
		await home.OnNavigatedTo(null!);

		await home.HideShow(Of(home.NextUpItems, "Severance"));

		Assert.Equal(["Breaking Bad"], Names(home.NextUpItems));
		Assert.Equal([$"PUT /api/v2/home/dismissals/next_up/{Severance}"], Writes);
		Assert.True(home.Notice is { Silent: true }); // 1.14.1 (BH-1141-m1): not drawn or said (the pages), its Undo kept for Ctrl+Z

		_refusePut = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");
		await home.HideShow(Of(home.NextUpItems, "Breaking Bad"));
		Assert.Equal($"Couldn't hide Breaking Bad: {LoadMessages.ServerName()} refused it.", home.Notice!.Message);
	}

	/// <summary>Nixie 1.14.1 (BH-1141-m1): with the kind off, a hide still has its Undo (Ctrl+Z, the gamepad's X), which sends the DELETE.</summary>
	[Fact]
	public async Task WithTheKindOff_Undo_StillPutsTheShowBack()
	{
		var settings = new MemoryStore();
		NoticeKinds.Hide(settings, NoticeKinds.HomeRemoved);
		var home = new HomeViewModel(_client, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()),
			_cache, settings, _clock);
		await home.OnNavigatedTo(null!);
		var continuing = home.ContinueItems.ToList();
		await home.HideShow(Of(home.ContinueItems, "The Twilight Zone"));
		Assert.True(home.Notice is { Silent: true, CanUndo: true });

		await home.UndoRemoval();

		Assert.Equal(continuing, home.ContinueItems);
		Assert.Equal([$"PUT /api/v2/home/dismissals/continue_watching/{Zone}", $"DELETE /api/v2/home/dismissals/continue_watching/{Zone}"], Writes);
	}
}
