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
		Assert.Null(home.Notice);

		_refusePut = new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""");
		await home.HideShow(Of(home.NextUpItems, "Breaking Bad"));
		Assert.Equal($"Couldn't hide Breaking Bad: {LoadMessages.ServerName()} refused it.", home.Notice!.Message);
	}
}
