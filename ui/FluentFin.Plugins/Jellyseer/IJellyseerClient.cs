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

	public async Task<bool> Login()
	{
		var options = JellyseerOptions.Current;

		if (!options.ServerMapping.TryGetValue(SessionInfo.ServerId, out string? url))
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
		if (_apiClient is not null && _loggedInAs == loginKey)
		{
			return true;
		}

		BaseUrl = url;

		_apiClient = new ApiClient(Adapter(url));

		await _apiClient.Auth.Jellyfin.PostAsync(new Auth.Jellyfin.JellyfinPostRequestBody
		{
			Username = credentials.Username,
			Password = credentials.Password.Unprotect(settingsService.GetEntropyBytes())
		});

		_loggedInAs = loginKey;
		return true;
	}

	/// <summary>
	/// The first update after 1.21.1 (redirects): Jellyseerr's sign-in sends the Jellyfin password in its body, and Kiota's
	/// client sent the body again to wherever a redirect named. A redirect is followed only on the same host, port and scheme
	/// (<see cref="FluentFin.Core.Services.RetryAfterHeader.SameServer"/>), as for the Jellyfin clients.
	/// </summary>
	public static HttpClientRequestAdapter Adapter(string url) =>
		new(new AnonymousAuthenticationProvider(), httpClient: KiotaClientFactory.Create(optionsForHandlers: [FluentFin.Core.Services.RetryAfterHeader.SameServer]))
		{
			BaseUrl = url.AppendPathSegment("/api/v1/")
		};

	public async Task<RequestGetResponse?> GetRequests()
	{
		var result = await _apiClient.Request.GetAsRequestGetResponseAsync();
		return result;
	}

	public async Task<MediaRequest?> ApproveRequest(MediaRequest request)
	{
		return await _apiClient.Request[$"{request.Id}"]["approve"].PostAsync();
	}

	public async Task<MediaRequest?> DeclineRequest(MediaRequest request)
	{
		return await _apiClient.Request[$"{request.Id}"]["decline"].PostAsync();
	}

	public async Task<MovieDetails?> GetMovieDetails(MediaRequest request)
	{
		if(request.Media?.TmdbId is not { } id)
		{
			return null;
		}

		return await _apiClient.Movie[id].GetAsync();
	}
	public async Task<TvDetails?> GetSeriesDetails(MediaRequest request)
	{
		if (request.Media?.TmdbId is not { } id)
		{
			return null;
		}

		return await _apiClient.Tv[id].GetAsync();
	}
}
