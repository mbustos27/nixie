using System.Net;
using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 review (Minor): B8's words for a removal Silo refused ("refused it", a 5xx's "had a problem") are Silo's only. The trace under
/// every request counts any 4xx, and a Jellyfin server's 404 or 400 on Remove from Continue watching (or its Undo) said "refused it", a 5xx
/// new words. A Jellyfin server keeps 1.11.2's words exactly: "didn't answer", whatever it answered; a request never sent keeps its own.
/// </summary>
[Collection(SignInStateCollection.Name)] // the words change once a sign-in has ended (SignInState is static)
public sealed class JellyfinRemovalWordsTests : IDisposable
{
	static JellyfinRemovalWordsTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-112-words-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;

	public JellyfinRemovalWordsTests()
	{
		SignInState.SignedIn();
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
	}

	public void Dispose()
	{
		_cache.Dispose();
		TestFolder.Delete(_folder);
	}

	private BaseItemDto Item(string name) => new()
	{
		Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie,
		UserData = new UserItemDataDto { PlaybackPositionTicks = 5_000, LastPlayedDate = _clock.GetUtcNow() - TimeSpan.FromDays(1) },
	};

	/// <summary>
	/// Home over a client whose resume-point write fails as <paramref name="answer"/> says (noted in the work's trace as the shared handler
	/// notes it: a status, or no answer); <paramref name="silo"/>: the client is Silo's own (it keeps Home's hides).
	/// </summary>
	private async Task<(HomeViewModel Home, BaseItemDto Item)> Home(bool silo, HttpStatusCode? answer, bool undoFails = false)
	{
		var client = new Mock<IJellyfinClient>();
		if (silo)
		{
			client.As<IHomeDismissals>();
		}

		var item = Item("Heat");
		client.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example");
		client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000112"));
		client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
		client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [item] });
		client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>())).Returns((Guid _, long ticks) =>
		{
			if (ticks != 0 && !undoFails)
			{
				return Task.FromResult(true);
			}

			if (ticks == 0 && undoFails)
			{
				return Task.FromResult(true); // the removal is taken; its Undo fails
			}

			if (answer is { } status)
			{
				AnswerTrace.Current?.Answered(status, "application/json"); // as AnswerWatch notes it
			}
			else
			{
				AnswerTrace.Current?.NoAnswer();
			}

			return Task.FromResult(false);
		});
		var settings = new Mock<ILocalSettingsService>();
		settings.Setup(x => x.ReadSetting(ContinueWatchingRules.HideAfterDays.Name, It.IsAny<int>())).Returns(0);
		var home = new HomeViewModel(client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Object, Mock.Of<INavigationViewServiceCore>(),
			Mock.Of<Settings.ISettings>()), _cache, settings.Object, _clock);
		await home.OnNavigatedTo(null!);
		return (home, item);
	}

	[Theory]
	[InlineData(HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.BadRequest)]
	[InlineData(HttpStatusCode.Forbidden)]
	[InlineData(HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.InternalServerError)]
	[InlineData(HttpStatusCode.ServiceUnavailable)]
	[InlineData(HttpStatusCode.TooManyRequests)] // the bug hunt's Busy words are Silo's only
	[InlineData(null)]
	public async Task OnJellyfin_ARemovalNotTaken_SaysExactly1112sWords_WhateverTheServerAnswered(HttpStatusCode? answer)
	{
		var (home, item) = await Home(silo: false, answer);

		await home.RemoveFromContinueWatching(item);

		Assert.Equal($"Couldn't remove Heat: {LoadMessages.ServerName()} didn't answer", home.Notice!.Message);
	}

	[Theory]
	[InlineData(HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.BadRequest)]
	[InlineData(HttpStatusCode.InternalServerError)]
	public async Task OnJellyfin_AnUndoNotTaken_SaysExactly1112sWords(HttpStatusCode answer)
	{
		var (home, item) = await Home(silo: false, answer, undoFails: true);
		await home.RemoveFromContinueWatching(item);

		await home.UndoRemoval();

		Assert.Equal($"Couldn't put Heat back: {LoadMessages.ServerName()} didn't answer", home.Notice!.Message);
	}

	[Theory]
	[InlineData(HttpStatusCode.NotFound, "refused it.")]
	[InlineData(HttpStatusCode.BadRequest, "refused it.")]
	[InlineData(HttpStatusCode.InternalServerError, "had a problem with it just now. Try again in a minute; if it keeps happening, its owner may need to know.")]
	[InlineData(HttpStatusCode.TooManyRequests, "is busy just now. Try again in a minute.")] // the bug hunt's m1: never "didn't answer"
	[InlineData(HttpStatusCode.ServiceUnavailable, "is busy just now. Try again in a minute.")]
	[InlineData(null, "didn't answer.")] // the bug hunt's m1: a full stop
	public async Task OnSilo_TheRemovalKeeps12sWords(HttpStatusCode? answer, string ending)
	{
		var (home, item) = await Home(silo: true, answer);

		await home.RemoveFromContinueWatching(item);

		Assert.Equal($"Couldn't remove Heat: {LoadMessages.ServerName()} {ending}", home.Notice!.Message);
	}

	[Fact]
	public void NotDone_ARequestNeverSent_SaysWhy_OnBoth()
	{
		var trace = new AnswerTrace();
		trace.Withhold(AnswerWithheld.Paused);
		trace.Answered(HttpStatusCode.NotFound, "application/json");

		Assert.Equal($"Couldn't remove Heat: {LoadMessages.NotAsked(AnswerWithheld.Paused)}", HomeViewModel.NotDone("Couldn't remove Heat", trace, silo: false));
		Assert.Equal($"Couldn't remove Heat: {LoadMessages.NotAsked(AnswerWithheld.Paused)}", HomeViewModel.NotDone("Couldn't remove Heat", trace, silo: true));
	}
}
