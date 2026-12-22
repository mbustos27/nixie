using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Plugins.Jellyseer.Models;
using FluentFin.Plugins.Jellyseer.Request;
using Flurl;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;

namespace FluentFin.Plugins.Jellyseer;

public interface IJellyseerClient
{
	string BaseUrl { get; }
	Task<bool> Login();

	/// <summary>
	/// The question to ask before anything is sent to the Jellyseerr address set up for this server
	/// (<see cref="JellyseerrAsk"/>: an unencrypted address, not this PC, on a network not remembered for it); null: none.
	/// </summary>
	string? Question { get; }

	/// <summary>The person's press (the question's button, or Connect in the form): the sign-in is made, and once it worked this network is remembered for the address.</summary>
	Task<bool> LoginByChoice();
	Task<RequestGetResponse?> GetRequests();
	Task<MediaRequest?> ApproveRequest(MediaRequest request);
	Task<MediaRequest?> DeclineRequest(MediaRequest request);
	Task<MovieDetails?> GetMovieDetails(MediaRequest request);
	Task<TvDetails?> GetSeriesDetails(MediaRequest request);
}

public class JellyseerClient(ILocalSettingsService settingsService) : IJellyseerClient
{
	private ApiClient _apiClient = null!;
	private string _loggedInAs = "";

	public string BaseUrl { get; private set; } = "";

	/// <summary>What Windows says of the network now; the app sets it at its start. Unset: no name, so every unencrypted address asks.</summary>
	public static Func<NetworkFacts> Network { get; set; } = () => new NetworkFacts(false, []);

	/// <summary>The requests' adapter for an address (a seam for tests).</summary>
	public Func<string, IRequestAdapter> CreateAdapter { get; init; } = Adapter;

	private static string? AddressNow() =>
		JellyseerOptions.Current is { } options && options.ServerMapping.TryGetValue(SessionInfo.ServerId, out var url) ? url : null;

	// nothing may be sent to the address now: the sign-in's password, and after it every request's session cookie
	private static bool Held(string? url) => JellyseerrAsk.AsksFirst(url, JellyseerOptions.Current?.RememberedNetworks, Network());

	// (with no password to hand over, a Quick Connect sign-in, there is nothing to ask about: Requests stays empty as before)
	public string? Question => SessionInfo.CurrentUserCrendentials is not null && AddressNow() is { } url && Held(url) ? JellyseerrAsk.Question(url, Network()) : null;

	public Task<bool> Login() => Login(byChoice: false);

	public Task<bool> LoginByChoice() => Login(byChoice: true);

	private async Task<bool> Login(bool byChoice)
	{
		var options = JellyseerOptions.Current;

		if (!options.ServerMapping.TryGetValue(SessionInfo.ServerId, out string? url))
		{
			return false;
		}

		// the Jellyfin password is not posted by itself to an unencrypted address on a network that isn't remembered for it
		// (another device may have that address here); the page asks, and the press comes back as byChoice
		if (!byChoice && Held(url))
		{
			return false;
		}

		// QuickConnect logins have no password to hand to Jellyseerr
		if (SessionInfo.CurrentUserCrendentials is not { } credentials)
		{
			return false;
		}

		// this client is a singleton, so log in again when the server, url or user changed
		var loginKey = $"{SessionInfo.ServerId}|{url}|{credentials.Username}";
		if (!byChoice && _apiClient is not null && _loggedInAs == loginKey)
		{
			return true;
		}

		BaseUrl = url;

		_loggedInAs = ""; // (a sign-in that fails below leaves no session to go on with)
		_apiClient = new ApiClient(CreateAdapter(url));

		await _apiClient.Auth.Jellyfin.PostAsync(new Auth.Jellyfin.JellyfinPostRequestBody
		{
			Username = credentials.Username,
			Password = credentials.Password.Unprotect(settingsService.GetEntropyBytes())
		});

		_loggedInAs = loginKey;
		if (byChoice && JellyseerrAsk.Remember(url, options.RememberedNetworks, Network()))
		{
			options.Save?.Invoke(); // only now: the sign-in worked
		}

		return true;
	}

	// a request after the sign-in carries its session: not from a network the address isn't remembered on (the PC moved)
	private bool MaySend() => _apiClient is not null && !Held(BaseUrl);

	/// <summary>
	/// The first update after 1.21.1 (redirects): Jellyseerr's sign-in sends the Jellyfin password in its body, and Kiota's
	/// client sent the body again to wherever a redirect named. A redirect is followed only on the same host, port and scheme
	/// (<see cref="FluentFin.Core.Services.RetryAfterHeader.SameServer"/>), as for the Jellyfin clients.
	/// </summary>
	public static IRequestAdapter Adapter(string url) => AdapterFor(url);

	private static HttpClientRequestAdapter AdapterFor(string url) =>
		new(new AnonymousAuthenticationProvider(), httpClient: KiotaClientFactory.Create(optionsForHandlers: [FluentFin.Core.Services.RetryAfterHeader.SameServer]))
		{
			BaseUrl = url.AppendPathSegment("/api/v1/")
		};

	public async Task<RequestGetResponse?> GetRequests()
	{
		if (!MaySend())
		{
			return null;
		}

		var result = await _apiClient.Request.GetAsRequestGetResponseAsync();
		return result;
	}

	public async Task<MediaRequest?> ApproveRequest(MediaRequest request)
	{
		return MaySend() ? await _apiClient.Request[$"{request.Id}"]["approve"].PostAsync() : null;
	}

	public async Task<MediaRequest?> DeclineRequest(MediaRequest request)
	{
		return MaySend() ? await _apiClient.Request[$"{request.Id}"]["decline"].PostAsync() : null;
	}

	public async Task<MovieDetails?> GetMovieDetails(MediaRequest request)
	{
		if(request.Media?.TmdbId is not { } id || !MaySend())
		{
			return null;
		}

		return await _apiClient.Movie[id].GetAsync();
	}
	public async Task<TvDetails?> GetSeriesDetails(MediaRequest request)
	{
		if (request.Media?.TmdbId is not { } id || !MaySend())
		{
			return null;
		}

		return await _apiClient.Tv[id].GetAsync();
	}
}
