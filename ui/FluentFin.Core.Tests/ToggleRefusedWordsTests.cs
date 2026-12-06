using System.Net;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (KNOWN-ISSUES, 1.12's "Words"): a Watched or Favourite toggle that sprang back said "Check this PC's connection" whenever the
/// server's answer wasn't a 5xx, on Jellyfin and on Silo: a 404, 409 or 422 (the server answered no) and a 429 or 503 (it was busy) too. Now
/// a refusal says "refused it", a busy server "is busy just now" (1.12's words), and the connection's words come only when a request got no
/// answer. The words never say "Jellyfin" on Silo's path, nor "your server".
/// </summary>
[Collection(SignInStateCollection.Name)] // an ended sign-in changes the words (SignInState is static)
public sealed class ToggleRefusedWordsTests : IDisposable
{
	private readonly List<string> _said = [];
	private readonly string _name = "Toggle " + Guid.NewGuid().ToString("N")[..8]; // the words of this test's title only (Refused is static)

	public ToggleRefusedWordsTests()
	{
		SignInState.SignedIn();
		ItemUserData.Refused += OnRefused;
	}

	public void Dispose() => ItemUserData.Refused -= OnRefused;

	private void OnRefused(object? sender, string message)
	{
		if (message.Contains(_name, StringComparison.Ordinal))
		{
			lock (_said)
			{
				_said.Add(message);
			}
		}
	}

	public enum Said { RefusedIt, Busy, ItsOwnProblem, TheConnection }

	private static string Words(string what, Said said)
	{
		var server = LoadMessages.ServerName();
		return said switch
		{
			Said.RefusedIt => $"{what}: {server} refused it.",
			Said.Busy => $"{what}: {server} is busy just now. Try again in a minute.",
			Said.ItsOwnProblem => $"{what}: {server} had a problem answering just now. Try again; if it keeps happening, its owner may need to know.",
			_ => $"{what}: {AppIdentity.Name} couldn't reach {server} just now. Check this PC's connection, then try again.",
		};
	}

	private void AssertSaid(string what, Said said)
	{
		var words = Assert.Single(_said);
		Assert.Equal(Words(what, said), words);
		Assert.Equal(said == Said.TheConnection, words.Contains("connection", StringComparison.Ordinal));
		Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
	}

	// ---- Jellyfin: the SDK's request, its answer noted in the toggle's trace as AnswerWatch notes it ----

	[Theory]
	[InlineData(400, Said.RefusedIt)]
	[InlineData(403, Said.RefusedIt)]
	[InlineData(404, Said.RefusedIt)]
	[InlineData(409, Said.RefusedIt)]
	[InlineData(422, Said.RefusedIt)]
	[InlineData(429, Said.Busy)]
	[InlineData(503, Said.Busy)]
	[InlineData(500, Said.ItsOwnProblem)]
	[InlineData(408, Said.TheConnection)] // no answer in time
	[InlineData(0, Said.TheConnection)] // no answer
	public async Task OnJellyfin_AToggleTheServerDidntTake_SaysWhy_TheConnectionOnlyWhenThereWasNoAnswer(int status, Said said)
	{
		var client = new Mock<IJellyfinClient>();
		var film = new BaseItemDto { Id = Guid.NewGuid(), Name = _name, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { Played = false, IsFavorite = false } };
		Task<UserItemDataDto?> Fail()
		{
			if (status == 0)
			{
				AnswerTrace.Current?.NoAnswer();
			}
			else
			{
				AnswerTrace.Current?.Answered((HttpStatusCode)status, "application/json");
			}

			return Task.FromResult<UserItemDataDto?>(null);
		}

		client.Setup(x => x.SetIsFavorite(film, true)).Returns(() => Fail());
		client.Setup(x => x.SetPlayed(film, true)).Returns(() => Fail());

		Assert.False(await ItemUserData.SetFavoriteAsync(client.Object, film, true));
		AssertSaid(ItemUserData.FavoriteNotTaken(film, true), said);
		Assert.False(film.UserData!.IsFavorite); // it sprang back

		_said.Clear();
		Assert.False(await ItemUserData.SetPlayedAsync(client.Object, film, true));
		AssertSaid(ItemUserData.PlayedNotTaken(film, true), said);
	}

	// ---- Silo: SiloClient's own write, Silo's answer as its session gives it ----

	[Theory]
	[InlineData(404, Said.RefusedIt)]
	[InlineData(409, Said.RefusedIt)]
	[InlineData(422, Said.RefusedIt)]
	[InlineData(503, Said.Busy)]
	[InlineData(500, Said.ItsOwnProblem)]
	[InlineData(0, Said.TheConnection)] // no answer
	public async Task OnSilo_AFavouriteSiloDidntTake_SaysWhy_TheConnectionOnlyWhenThereWasNoAnswer_AndNeverJellyfin(int status, Said said)
	{
		var silo = new FakeHomeSession
		{
			Answer = (_, _, _) => status == 0
				? throw new SiloException(SiloFailure.Unreachable)
				: new(status, $$"""{"type":"https://siloserver.org/docs/api/v2/problems/x","status":{{status}}}"""),
		};
		var client = new SiloClient(NullLogger<SiloClient>.Instance) { HomeSessionForTests = silo };
		var film = new BaseItemDto
		{
			Id = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-949"), Name = _name, Type = BaseItemDto_Type.Movie,
			UserData = new UserItemDataDto { IsFavorite = false },
		};

		Assert.False(await ItemUserData.SetFavoriteAsync(client, film, true));

		Assert.NotEmpty(silo.Sent); // asked: not a request withheld
		AssertSaid(ItemUserData.FavoriteNotTaken(film, true), said);
		Assert.DoesNotContain("Jellyfin", _said[0], StringComparison.Ordinal);
	}

	[Fact]
	public async Task OnSilo_AWatchedMarkSiloRefused_SaysItRefusedIt()
	{
		var silo = new FakeHomeSession { Answer = (_, _, _) => new(404, """{"type":"https://siloserver.org/docs/api/v2/problems/not_found","status":404}""") };
		var client = new SiloClient(NullLogger<SiloClient>.Instance) { HomeSessionForTests = silo };
		var film = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-949"), Name = _name, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto() };

		Assert.False(await ItemUserData.SetPlayedAsync(client, film, true));

		AssertSaid(ItemUserData.PlayedNotTaken(film, true), Said.RefusedIt);
		Assert.DoesNotContain("Jellyfin", _said[0], StringComparison.Ordinal);
	}
}
